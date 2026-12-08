using Microsoft.EntityFrameworkCore;
using VftcDailyReport.Shared.Models;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.Data;

/// <summary>
/// Daily records of every item. The rules: a user enters data only in items granted to them; recording against a past
/// day or changing a past day's record needs <see cref="Perm.EntriesBackdate"/>, deleting <see cref="Perm.EntriesDelete"/>;
/// numbers are never negative; no day in the future.
/// </summary>
public sealed class EntryStore(IDbContextFactory<AppDbContext> dbFactory, CatalogStore catalogs)
{
    /// <summary>Records of one item: for those who enter its data, or who may view records.</summary>
    public async Task<IReadOnlyList<EntryDto>> GetAsync(UserInfo actor, string module, DateOnly from, DateOnly to)
    {
        var catalog = await catalogs.GetAsync();
        var def = catalog.Get(module);
        if (!actor.HasModule(def.Key) && !actor.Can(Perm.RecordsView)) throw new AppException("NotAllowed");
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await Query(db)
            .Where(e => e.ItemId == def.Id && e.EntryDate >= from && e.EntryDate <= to)
            .OrderBy(e => e.EntryDate).ThenBy(e => e.CreatedAtUtc)
            .ToListAsync();
        return rows.Select(e => ToDto(catalog, e)).ToList();
    }

    public async Task<IReadOnlyList<EntryDto>> GetRecentAsync(int count)
    {
        var catalog = await catalogs.GetAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await Query(db)
            .OrderByDescending(e => e.UpdatedAtUtc ?? e.CreatedAtUtc)
            .Take(Math.Clamp(count, 1, 100))
            .ToListAsync();
        return rows.Select(e => ToDto(catalog, e)).ToList();
    }

    public async Task<EntryDto> CreateAsync(UserInfo actor, EntryInput input)
    {
        var catalog = await catalogs.GetAsync();
        var def = catalog.Get(input.Module);
        if (!def.IsActive) throw new AppException("Items_Inactive");
        RequireModule(actor, def);
        Validate(def, input);

        var today = OfficeDates.Today;
        var day = actor.Can(Perm.EntriesBackdate) && input.EntryDate is { } wanted ? wanted : today;
        if (day > today) throw new AppException("Error_FutureDate");

        var entry = new DailyEntry { ItemId = def.Id, EntryDate = day, CreatedAtUtc = DateTime.UtcNow, CreatedById = actor.Id };
        SetValues(entry, def, input);

        await using var db = await dbFactory.CreateDbContextAsync();
        db.Entries.Add(entry);
        await db.SaveChangesAsync();
        return await LoadDtoAsync(db, catalog, entry.Id);
    }

    public async Task<EntryDto> UpdateAsync(UserInfo actor, int id, EntryInput input)
    {
        var catalog = await catalogs.GetAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var entry = await db.Entries.Include(e => e.Values).FirstOrDefaultAsync(e => e.Id == id)
                    ?? throw new AppException("Error_RecordNotFound");
        var def = catalog.Find(entry.ItemId) ?? throw new AppException("Error_RecordNotFound");
        RequireModule(actor, def);
        if (!actor.Can(Perm.EntriesBackdate) && entry.EntryDate != OfficeDates.Today) throw new AppException("Entry_OnlyToday");
        Validate(def, input);

        SetValues(entry, def, input);
        entry.UpdatedAtUtc = DateTime.UtcNow;
        entry.UpdatedById = actor.Id;
        await db.SaveChangesAsync();
        return await LoadDtoAsync(db, catalog, entry.Id);
    }

    /// <summary>Deletes a record; returns it as it was (for the live notification).</summary>
    public async Task<EntryDto> DeleteAsync(UserInfo actor, int id)
    {
        if (!actor.Can(Perm.EntriesDelete)) throw new AppException("NotAllowed");
        var catalog = await catalogs.GetAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var dto = await LoadDtoAsync(db, catalog, id);
        await db.Entries.Where(e => e.Id == id).ExecuteDeleteAsync();
        return dto;
    }

    /// <summary>Per-item record counts and per-field sums over a range, computed by the database.</summary>
    public async Task<TotalsSummary> GetTotalsAsync(DateOnly from, DateOnly to)
    {
        var catalog = await catalogs.GetAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var counts = await db.Entries.AsNoTracking()
            .Where(e => e.EntryDate >= from && e.EntryDate <= to)
            .GroupBy(e => e.ItemId)
            .Select(g => new { ItemId = g.Key, Records = g.Count() })
            .ToListAsync();
        var sums = await db.EntryValues.AsNoTracking()
            .Where(v => v.Entry!.EntryDate >= from && v.Entry.EntryDate <= to)
            .GroupBy(v => v.FieldId)
            .Select(g => new { FieldId = g.Key, Sum = g.Sum(v => v.Value) })
            .ToDictionaryAsync(x => x.FieldId, x => x.Sum);

        var summary = new TotalsSummary { From = from, To = to };
        foreach (var c in counts)
        {
            if (catalog.Find(c.ItemId) is not { } def) continue;
            summary.Modules[def.Key] = new ModuleTotal
            {
                Records = c.Records,
                Fields = def.AllFields.ToDictionary(f => f.Key, f => sums.GetValueOrDefault(f.Id)),
            };
        }
        return summary;
    }

    public async Task<DateOnly?> GetLastEntryDateAsync(DateOnly before)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Entries.Where(e => e.EntryDate < before).MaxAsync(e => (DateOnly?)e.EntryDate);
    }

    public async Task<IReadOnlyList<DateOnly>> GetDatesWithDataAsync(DateOnly before)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Entries.Where(e => e.EntryDate < before).Select(e => e.EntryDate).Distinct().OrderBy(d => d).ToListAsync();
    }

    #region Helpers

    private static IQueryable<DailyEntry> Query(AppDbContext db) => db.Entries.AsNoTracking()
        .Include(e => e.CreatedBy).Include(e => e.UpdatedBy).Include(e => e.Values)
        .AsSplitQuery();

    private static void RequireModule(UserInfo actor, ModuleDefinition def)
    {
        if (!actor.HasModule(def.Key)) throw new AppException("NotAllowed");
    }

    private static void Validate(ModuleDefinition def, EntryInput input)
    {
        if (ModuleCatalog.Validate(def, input.Values) is { } problem) throw new AppException(problem);
    }

    /// <summary>Writes the item's live fields (blank = 0); values of retired fields are left as they were.</summary>
    private static void SetValues(DailyEntry entry, ModuleDefinition def, EntryInput input)
    {
        foreach (var f in def.Fields)
        {
            var given = input.Values.TryGetValue(f.Key, out var v) ? v ?? 0 : 0;
            var value = def.IsCurrency ? decimal.Round(given, 2) : decimal.Round(given);
            var existing = entry.Values.FirstOrDefault(x => x.FieldId == f.Id);
            if (existing is null) entry.Values.Add(new DailyEntryValue { FieldId = f.Id, Value = value });
            else existing.Value = value;
        }
    }

    private static async Task<EntryDto> LoadDtoAsync(AppDbContext db, ModuleCatalog catalog, int id)
    {
        var e = await Query(db).FirstOrDefaultAsync(x => x.Id == id) ?? throw new AppException("Error_RecordNotFound");
        return ToDto(catalog, e);
    }

    public static EntryDto ToDto(ModuleCatalog catalog, DailyEntry e)
    {
        var def = catalog.Find(e.ItemId);
        var byField = e.Values.ToDictionary(v => v.FieldId, v => v.Value);
        return new EntryDto
        {
            Id = e.Id,
            Module = def?.Key ?? "",
            EntryDate = e.EntryDate,
            CreatedAtUtc = DateTime.SpecifyKind(e.CreatedAtUtc, DateTimeKind.Utc),
            UpdatedAtUtc = e.UpdatedAtUtc is { } u ? DateTime.SpecifyKind(u, DateTimeKind.Utc) : null,
            CreatedByName = e.CreatedBy?.FullName ?? "System",
            UpdatedByName = e.UpdatedBy?.FullName,
            Values = def?.AllFields.Where(f => f.IsActive || byField.ContainsKey(f.Id))
                         .ToDictionary(f => f.Key, f => byField.GetValueOrDefault(f.Id)) ?? [],
        };
    }

    #endregion
}
