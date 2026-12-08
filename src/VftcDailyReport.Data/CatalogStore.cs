using Microsoft.EntityFrameworkCore;
using VftcDailyReport.Shared.Models;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.Data;

/// <summary>
/// The data-entry items and the तपसिल report setup. The item list is read often and changed rarely, so it is cached
/// here (one instance for the whole server) and dropped whenever an admin saves.
/// </summary>
public sealed class CatalogStore(IDbContextFactory<AppDbContext> dbFactory)
{
    private ModuleCatalog? _cache;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<ModuleCatalog> GetAsync()
    {
        if (_cache is { } cached) return cached;
        await _gate.WaitAsync();
        try
        {
            if (_cache is { } again) return again;
            await using var db = await dbFactory.CreateDbContextAsync();
            var items = await db.Items.AsNoTracking().Include(i => i.Fields).ToListAsync();
            return _cache = new ModuleCatalog(items.Select(ToDefinition));
        }
        finally { _gate.Release(); }
    }

    private void Invalidate() => _cache = null;

    #region Items

    public async Task<ModuleDefinition> SaveItemAsync(UserInfo actor, ItemEditModel model)
    {
        Require(actor, Perm.ItemsManage);
        Normalize(model);
        Validate(model);

        await using var db = await dbFactory.CreateDbContextAsync();
        Item item;
        if (model.Id == 0)
        {
            if (string.IsNullOrEmpty(model.Key)) model.Key = await FreeKeyAsync(db, ModuleCatalog.ToKey(model.NameEn));
            else if (await db.Items.AnyAsync(i => i.Key == model.Key)) throw new AppException("Items_KeyTaken", model.Key);
            item = new Item
            {
                Key = model.Key,
                CreatedAtUtc = DateTime.UtcNow,
                SortOrder = (await db.Items.MaxAsync(i => (int?)i.SortOrder) ?? 0) + 1,
            };
            db.Items.Add(item);
        }
        else
        {
            item = await db.Items.Include(i => i.Fields).FirstOrDefaultAsync(i => i.Id == model.Id)
                   ?? throw new AppException("Error_RecordNotFound");
            item.UpdatedAtUtc = DateTime.UtcNow;
        }

        item.NameNe = model.NameNe;
        item.NameEn = model.NameEn;
        item.ShortNe = model.ShortNe;
        item.ShortEn = model.ShortEn;
        item.HintNe = model.HintNe;
        item.HintEn = model.HintEn;
        item.Icon = ItemIcons.All.ContainsKey(model.Icon) ? model.Icon : ItemIcons.Default;
        item.Color = model.Color;
        item.IsActive = model.IsActive;
        item.IsCurrency = model.IsCurrency;
        item.AtLeastOneField = model.AtLeastOneField;

        // Fields: update the kept ones, add the new ones; a removed field that already has numbers is only retired,
        // so old records and reports keep their values.
        var keptIds = model.Fields.Where(f => f.Id != 0).Select(f => f.Id).ToHashSet();
        foreach (var gone in item.Fields.Where(f => !keptIds.Contains(f.Id)).ToList())
        {
            if (await db.EntryValues.AnyAsync(v => v.FieldId == gone.Id)) gone.IsActive = false;
            else item.Fields.Remove(gone);
        }

        var usedKeys = item.Fields.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < model.Fields.Count; i++)
        {
            var m = model.Fields[i];
            var field = m.Id == 0 ? null : item.Fields.FirstOrDefault(f => f.Id == m.Id);
            if (field is null)
            {
                var key = string.IsNullOrEmpty(m.Key) ? ModuleCatalog.ToKey(m.LabelEn) : m.Key;
                if (string.IsNullOrEmpty(key)) key = "field";
                var unique = key;
                for (var n = 2; usedKeys.Contains(unique); n++) unique = $"{key}{n}";
                usedKeys.Add(unique);
                field = new ItemField { Key = unique };
                item.Fields.Add(field);
            }
            field.LabelNe = m.LabelNe;
            field.LabelEn = m.LabelEn;
            field.Required = m.Required;
            field.IsActive = m.IsActive;
            field.SortOrder = i + 1;
        }
        // Retired fields go after the live ones.
        foreach (var retired in item.Fields.Where(f => !keptIds.Contains(f.Id) && f.Id != 0)) retired.SortOrder = 1000 + retired.Id;

        await db.SaveChangesAsync();
        Invalidate();
        return (await GetAsync()).Find(item.Id)!;
    }

    public async Task ReorderAsync(UserInfo actor, IReadOnlyList<int> ids)
    {
        Require(actor, Perm.ItemsManage);
        await using var db = await dbFactory.CreateDbContextAsync();
        var items = await db.Items.ToListAsync();
        var order = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i + 1);
        foreach (var item in items) item.SortOrder = order.TryGetValue(item.Id, out var o) ? o : 1000 + item.SortOrder;
        await db.SaveChangesAsync();
        Invalidate();
    }

    public async Task DeleteItemAsync(UserInfo actor, int id)
    {
        Require(actor, Perm.ItemsManage);
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.Entries.AnyAsync(e => e.ItemId == id)) throw new AppException("Items_HasRecords");
        await db.Items.Where(i => i.Id == id).ExecuteDeleteAsync();
        Invalidate();
    }

    private static async Task<string> FreeKeyAsync(AppDbContext db, string wanted)
    {
        if (string.IsNullOrEmpty(wanted)) wanted = "item";
        var existing = await db.Items.Select(i => i.Key).ToListAsync();
        var set = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var key = wanted;
        for (var n = 2; set.Contains(key); n++) key = $"{wanted}{n}";
        return key;
    }

    private static void Normalize(ItemEditModel m)
    {
        static string? Opt(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        m.Key = (m.Key ?? "").Trim();
        m.NameNe = (m.NameNe ?? "").Trim();
        m.NameEn = (m.NameEn ?? "").Trim();
        m.ShortNe = Opt(m.ShortNe);
        m.ShortEn = Opt(m.ShortEn);
        m.HintNe = Opt(m.HintNe);
        m.HintEn = Opt(m.HintEn);
        m.Color = string.IsNullOrWhiteSpace(m.Color) ? ItemIcons.Colors[0] : m.Color.Trim();
        foreach (var f in m.Fields)
        {
            f.Key = (f.Key ?? "").Trim();
            f.LabelNe = (f.LabelNe ?? "").Trim();
            f.LabelEn = (f.LabelEn ?? "").Trim();
        }
        // A blank English or Nepali text takes the other one.
        if (m.NameEn.Length == 0) m.NameEn = m.NameNe;
        if (m.NameNe.Length == 0) m.NameNe = m.NameEn;
        foreach (var f in m.Fields)
        {
            if (f.LabelEn.Length == 0) f.LabelEn = f.LabelNe;
            if (f.LabelNe.Length == 0) f.LabelNe = f.LabelEn;
        }
    }

    private static void Validate(ItemEditModel m)
    {
        if (m.NameNe.Length == 0) throw new AppException("Items_NameRequired");
        if (m.Key.Length > 0 && !ModuleCatalog.IsValidKey(m.Key)) throw new AppException("Items_KeyInvalid");
        if (m.Fields.Count == 0 || !m.Fields.Any(f => f.IsActive)) throw new AppException("Items_FieldRequired");
        if (m.Fields.Any(f => f.LabelNe.Length == 0)) throw new AppException("Items_FieldNameRequired");
        if (m.Fields.Any(f => f.Key.Length > 0 && !ModuleCatalog.IsValidKey(f.Key))) throw new AppException("Items_KeyInvalid");
        if (m.Color.Length > 16 || !m.Color.StartsWith('#')) throw new AppException("Items_ColorInvalid");
    }

    #endregion

    #region तपसिल setup

    public async Task<IReadOnlyList<TapasilLine>> GetTapasilLinesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var lines = await db.ReportLines.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync();
        return lines.Select(l => new TapasilLine
        {
            Id = l.Id, Name = l.Name, IsVisible = l.IsVisible,
            NayaSources = [.. l.NayaSources], NabikaranSources = [.. l.NabikaranSources],
        }).ToList();
    }

    public async Task SaveTapasilLinesAsync(UserInfo actor, IReadOnlyList<TapasilLine> lines)
    {
        Require(actor, Perm.ReportSettings);
        if (lines.Any(l => string.IsNullOrWhiteSpace(l.Name))) throw new AppException("Report_NameRequired");

        await using var db = await dbFactory.CreateDbContextAsync();
        // Replace all lines in one transaction. With retry-on-failure the transaction must run inside the execution
        // strategy, so a retry repeats the whole replace.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.ReportLines.ExecuteDeleteAsync();
            db.ReportLines.AddRange(lines.Select((l, i) => new ReportLine
            {
                SortOrder = i + 1,
                Name = l.Name.Trim(),
                IsVisible = l.IsVisible,
                NayaSources = l.NayaSources.Distinct().ToList(),
                NabikaranSources = l.NabikaranSources.Distinct().ToList(),
            }));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
    }

    #endregion

    #region Letter pad

    public async Task<LetterPadModel> GetLetterPadAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var row = await db.LetterPad.AsNoTracking().OrderBy(l => l.Id).FirstOrDefaultAsync();
        if (row is null) return new LetterPadModel();
        return new LetterPadModel
        {
            Header = row.HeaderImage is { Length: > 0 } h ? new LetterImage(row.HeaderContentType ?? "image/png", h) : null,
            Footer = row.FooterImage is { Length: > 0 } f ? new LetterImage(row.FooterContentType ?? "image/png", f) : null,
            FooterText = row.FooterText,
            ShowHeader = row.ShowHeader,
            ShowFooter = row.ShowFooter,
        };
    }

    public async Task SaveLetterPadAsync(UserInfo actor, LetterPadModel model)
    {
        Require(actor, Perm.ReportSettings);
        CheckImage(model.Header);
        CheckImage(model.Footer);
        var text = string.IsNullOrWhiteSpace(model.FooterText) ? null : model.FooterText.Trim();
        if (text is { Length: > 500 }) throw new AppException("LetterPad_TextTooLong");

        await using var db = await dbFactory.CreateDbContextAsync();
        var row = await db.LetterPad.OrderBy(l => l.Id).FirstOrDefaultAsync();
        if (row is null) db.LetterPad.Add(row = new LetterPadSettings());
        row.HeaderImage = model.Header?.Content;
        row.HeaderContentType = model.Header?.ContentType;
        row.FooterImage = model.Footer?.Content;
        row.FooterContentType = model.Footer?.ContentType;
        row.FooterText = text;
        row.ShowHeader = model.ShowHeader;
        row.ShowFooter = model.ShowFooter;
        row.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private static void CheckImage(LetterImage? image)
    {
        if (image is null) return;
        if (!LetterImage.Allowed.Contains(image.ContentType)) throw new AppException("LetterPad_NotImage");
        if (image.Content.Length > LetterImage.MaxBytes) throw new AppException("LetterPad_TooBig");
    }

    #endregion

    /// <summary>A new database starts with the office's items and तपसिल lines (the ones the old app had built in).</summary>
    public async Task SeedAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await db.Items.AnyAsync())
        {
            db.Items.AddRange(CatalogSeed.Items());
            await db.SaveChangesAsync();
            Invalidate();
        }
        if (!await db.ReportLines.AnyAsync())
        {
            db.ReportLines.AddRange(Tapasil.DefaultLines().Select((l, i) => new ReportLine
            {
                SortOrder = i + 1, Name = l.Name, IsVisible = true, NayaSources = l.NayaSources, NabikaranSources = l.NabikaranSources,
            }));
            await db.SaveChangesAsync();
        }
    }

    private static void Require(UserInfo actor, string permission)
    {
        if (!actor.Can(permission)) throw new AppException("NotAllowed");
    }

    public static ModuleDefinition ToDefinition(Item i) => new()
    {
        Id = i.Id, Key = i.Key, NameNe = i.NameNe, NameEn = i.NameEn, ShortNe = i.ShortNe, ShortEn = i.ShortEn,
        HintNe = i.HintNe, HintEn = i.HintEn, Icon = i.Icon, Color = i.Color, SortOrder = i.SortOrder,
        IsActive = i.IsActive, IsCurrency = i.IsCurrency, AtLeastOneField = i.AtLeastOneField,
        AllFields = i.Fields.OrderBy(f => f.SortOrder).ThenBy(f => f.Id).Select(f => new ModuleField
        {
            Id = f.Id, Key = f.Key, LabelNe = f.LabelNe, LabelEn = f.LabelEn, Required = f.Required, IsActive = f.IsActive,
        }).ToList(),
    };
}
