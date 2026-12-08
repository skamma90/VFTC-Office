using Microsoft.EntityFrameworkCore;
using MongoDB.Bson;
using VftcDailyReport.Data;
using VftcDailyReport.Shared.Models;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.MongoMigrator;

/// <summary>
/// Copies the old Node app's MongoDB data into SQL Server: users first (bcrypt hashes carry over, so passwords keep
/// working), then every record of the ten modules. Each record's office day is the Nepal date of its createdAt.
/// </summary>
public sealed class MongoImporter(IDocumentSource mongo, IDbContextFactory<AppDbContext> dbFactory, bool dryRun, TextWriter log)
{
    /// <summary>An old collection, the item it becomes, and which Mongo field fills which item field.</summary>
    /// <param name="Collection">The name Mongoose gives it.</param>
    /// <param name="Item">The new item's key.</param>
    /// <param name="Fields">Mongo field → item field.</param>
    /// <param name="Aliases">Other names it has been found under (e.g. the live database has "pollution").</param>
    private sealed record Source(string Collection, string Item, IReadOnlyDictionary<string, string> Fields, params string[] Aliases)
    {
        public IEnumerable<string> Names => Aliases.Prepend(Collection);
    }

    private static Dictionary<string, string> Map(params string[] pairs) =>
        pairs.Select(p => p.Split('>')).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : p[0]);

    // Mongoose names collections by lower-casing and pluralising the model name.
    private static readonly Source[] Sources =
    [
        new("fitnesses", "fitness", Map("naya", "nabikaran", "pratilipi")),
        new("routepermits", "routePermit", Map("naya", "nabikaran", "pratilipi")),
        new("roadworthinesses", "roadworthiness", Map("roadworthiness_test_done>count")),
        new("pollutions", "pollution", Map("pass", "fail"), "pollution"),
        new("mechanicaltests", "mechanicalTest", Map("count")),
        new("patakes", "patake", Map("count")),
        new("starkayams", "starkayam", Map("naya", "nabikaran")),
        new("monitorings", "monitoring", Map("naya", "nabikaran")),
        new("transportregistrations", "transportRegistration", Map("naya", "nabikaran", "thap")),
        new("revenues", "revenue", Map("amount")),
    ];

    /// <summary>The old app's module keys; a user without an allowedModules list had all of them.</summary>
    private static readonly string[] OldModuleKeys =
        ["fitness", "routePermit", "roadworthiness", "pollution", "mechanicalTest", "patake", "starkayam", "monitoring", "transportRegistration", "revenue"];

    private const int BatchSize = 500;
    private const int MaxProblemsShown = 15;

    public sealed class Report
    {
        public int Read, Added, AlreadyThere, Failed;
    }

    public async Task<Report> RunAsync()
    {
        var total = new Report();
        var collections = (await mongo.CollectionNamesAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        log.WriteLine($"Reading {mongo.Describe()}");
        log.WriteLine($"Collections: {string.Join(", ", collections.Order())}");
        var known = Sources.SelectMany(s => s.Names).Append("users").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var other in collections.Where(c => !known.Contains(c) && !c.StartsWith("system.")))
            log.WriteLine($"  (not copied: '{other}' is not part of the old app's data)");
        log.WriteLine();

        await PrepareSqlAsync();

        var users = await ImportUsersAsync(collections.Contains("users"));
        Add(total, users.Report);

        foreach (var source in Sources)
        {
            var found = source.Names.Where(collections.Contains).ToList();
            if (found.Count == 0)
            {
                log.WriteLine($"{source.Collection,-24} not in MongoDB — skipped");
                continue;
            }
            foreach (var name in found)
                Add(total, await ImportEntriesAsync(source, name, users.IdMap, users.FallbackAuthorId));
        }

        log.WriteLine();
        log.WriteLine($"Done{(dryRun ? " (dry run — nothing written)" : "")}: read {total.Read}, " +
                      $"{(dryRun ? "would add" : "added")} {total.Added}, already there {total.AlreadyThere}, failed {total.Failed}.");
        return total;
    }

    private static void Add(Report total, Report r)
    {
        total.Read += r.Read;
        total.Added += r.Added;
        total.AlreadyThere += r.AlreadyThere;
        total.Failed += r.Failed;
    }

    #region SQL side

    private ModuleCatalog _catalog = ModuleCatalog.Empty;
    private bool _sqlExists;

    /// <summary>
    /// Creates or upgrades the SQL schema and the starting items, as the web app does on start-up. A dry run changes
    /// nothing: it checks against the existing database, or the starting items if there is none yet.
    /// </summary>
    private async Task PrepareSqlAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!dryRun)
        {
            await db.Database.MigrateAsync();
            await new CatalogStore(dbFactory).SeedAsync();
            _sqlExists = true;
        }
        else
        {
            _sqlExists = await db.Database.CanConnectAsync() && !(await db.Database.GetPendingMigrationsAsync()).Any();
            if (!_sqlExists) log.WriteLine("SQL database is missing or not up to date; checking against the starting items.");
        }

        if (_sqlExists)
        {
            _catalog = await new CatalogStore(dbFactory).GetAsync();
        }
        else
        {
            // Give the seed items stand-in ids so the mapping can be checked.
            var id = 0;
            _catalog = new ModuleCatalog(CatalogSeed.Items().Select(i =>
            {
                i.Id = ++id;
                foreach (var f in i.Fields) f.Id = ++id;
                return CatalogStore.ToDefinition(i);
            }));
        }

        foreach (var source in Sources)
        {
            var item = _catalog.Find(source.Item)
                ?? throw new InvalidOperationException($"The SQL database has no item '{source.Item}'. It must exist (it is created on first start) before migrating.");
            foreach (var field in source.Fields.Values.Where(f => item.AllFields.All(x => x.Key != f)))
                throw new InvalidOperationException($"Item '{source.Item}' has no field '{field}'.");
        }
    }

    #endregion

    #region Users

    private sealed record UserResult(Report Report, Dictionary<string, int> IdMap, int FallbackAuthorId);

    private async Task<UserResult> ImportUsersAsync(bool present)
    {
        var report = new Report();
        var idMap = new Dictionary<string, int>();   // Mongo _id → SQL Users.Id
        var problems = new List<string>();

        await using var db = await dbFactory.CreateDbContextAsync();
        var existing = _sqlExists ? await db.Users.ToListAsync() : [];
        foreach (var u in existing.Where(u => u.LegacyId is not null)) idMap[u.LegacyId!] = u.Id;
        var byEmail = existing.ToDictionary(u => u.NormalizedEmail);

        var docs = new List<BsonDocument>();
        if (present) await foreach (var doc in mongo.ReadAsync("users")) docs.Add(doc);
        var added = new List<(AppUser User, string? CreatedBy)>();
        foreach (var doc in docs)
        {
            report.Read++;
            var legacyId = doc["_id"].ToString()!;
            if (idMap.ContainsKey(legacyId)) { report.AlreadyThere++; continue; }

            var email = Str(doc, "email");
            if (string.IsNullOrWhiteSpace(email))
            {
                report.Failed++;
                problems.Add($"{legacyId}: no e-mail");
                continue;
            }

            var normalized = AppUser.Normalize(email);
            if (byEmail.TryGetValue(normalized, out var same))
            {
                if (same.LegacyId is null)
                {
                    // Already made in the new app (e.g. the first admin) — link it, keep its new settings and password.
                    if (!dryRun) { db.Users.Attach(same); same.LegacyId = legacyId; }
                    idMap[legacyId] = same.Id;
                    report.AlreadyThere++;
                    problems.Add($"{email}: already in SQL — linked, its SQL password and settings kept");
                }
                else
                {
                    report.Failed++;
                    problems.Add($"{email}: e-mail used by another migrated user ({same.LegacyId})");
                }
                continue;
            }

            var hash = Str(doc, "password") ?? "";
            if (!hash.StartsWith("$2")) problems.Add($"{email}: password is not a bcrypt hash — this user must get a new password");

            var role = string.Equals(Str(doc, "userType"), "admin", StringComparison.OrdinalIgnoreCase) ? UserRole.Admin : UserRole.User;
            var modules = doc.TryGetValue("allowedModules", out var am) && am.IsBsonArray
                ? am.AsBsonArray.Where(v => v.IsString).Select(v => v.AsString).Where(k => _catalog.Find(k) is not null).Distinct().ToList()
                : [.. OldModuleKeys];

            var user = new AppUser
            {
                FullName = Clip(Str(doc, "fullName") ?? email, 150),
                Email = Clip(email.Trim(), 256),
                NormalizedEmail = normalized,
                Designation = Clip(Str(doc, "designation") ?? "", 150),
                PasswordHash = hash,
                Role = role,
                AllowedModules = modules,
                Permissions = !doc.TryGetValue("canPrintLetter", out var cp) || !cp.IsBoolean || cp.AsBoolean
                    ? [Perm.RecordsView, Perm.RecordsExport, Perm.LetterPrint]
                    : [Perm.RecordsView, Perm.RecordsExport],
                IsActive = true,
                CreatedAtUtc = CreatedAt(doc),
                UpdatedAtUtc = Date(doc, "updatedAt"),
                LegacyId = legacyId,
            };
            byEmail[normalized] = user;
            added.Add((user, Ref(doc, "createdBy")));
            report.Added++;
        }

        if (dryRun)
        {
            // Nothing is saved, so give the would-be users stand-in ids for linking their records.
            var next = -1;
            foreach (var (user, _) in added) idMap[user.LegacyId!] = next--;
        }
        else if (added.Count > 0)
        {
            db.Users.AddRange(added.Select(a => a.User));
            await db.SaveChangesAsync();
            foreach (var (user, _) in added) idMap[user.LegacyId!] = user.Id;
            // Who created whom, now that everyone has an id.
            foreach (var (user, createdBy) in added)
                if (createdBy is not null && idMap.TryGetValue(createdBy, out var by)) user.CreatedById = by;
        }
        if (!dryRun) await db.SaveChangesAsync();

        // Records whose author is unknown (deleted user) are credited to the first admin.
        var fallback = dryRun
            ? 0
            : await db.Users.Where(u => u.Role == UserRole.Admin).OrderBy(u => u.Id).Select(u => u.Id).FirstOrDefaultAsync();
        if (!dryRun && fallback == 0 && idMap.Count == 0)
            throw new InvalidOperationException("No users in SQL or MongoDB to credit records to.");
        if (fallback == 0)
        {
            var admins = added.Where(a => a.User.Role == UserRole.Admin).Select(a => idMap[a.User.LegacyId!]);
            fallback = admins.Concat(idMap.Values).DefaultIfEmpty(0).First();
        }

        Print("users", report, problems);
        return new UserResult(report, idMap, fallback);
    }

    #endregion

    #region Records

    private async Task<Report> ImportEntriesAsync(Source source, string collection, Dictionary<string, int> users, int fallbackAuthor)
    {
        var report = new Report();
        var problems = new List<string>();
        var item = _catalog.Get(source.Item);
        var fields = source.Fields.ToDictionary(p => p.Key, p => item.AllFields.First(f => f.Key == p.Value));

        HashSet<string> done = [];
        if (_sqlExists)
        {
            await using var check = await dbFactory.CreateDbContextAsync();
            done = (await check.Entries.Where(e => e.ItemId == item.Id && e.LegacyId != null).Select(e => e.LegacyId!).ToListAsync()).ToHashSet();
        }

        var batch = new List<DailyEntry>();
        var unknownAuthors = 0;
        await foreach (var doc in mongo.ReadAsync(collection))
        {
            {
                report.Read++;
                var legacyId = doc["_id"].ToString()!;
                if (done.Contains(legacyId)) { report.AlreadyThere++; continue; }

                try
                {
                    var createdAt = CreatedAt(doc);
                    var updatedAt = Date(doc, "updatedAt");
                    var author = Ref(doc, "createdBy") is { } by && users.TryGetValue(by, out var id) ? id : 0;
                    if (author == 0) { author = fallbackAuthor; unknownAuthors++; }

                    var entry = new DailyEntry
                    {
                        ItemId = item.Id,
                        EntryDate = OfficeDates.DayOf(createdAt),
                        CreatedAtUtc = createdAt,
                        CreatedById = author,
                        // Mongoose sets updatedAt = createdAt on insert; only a later time means it was edited.
                        UpdatedAtUtc = updatedAt is { } u && u - createdAt > TimeSpan.FromSeconds(1) ? u : null,
                        LegacyId = legacyId,
                    };
                    foreach (var (mongoField, field) in fields)
                    {
                        var value = Number(doc, mongoField) ?? 0;
                        if (value < 0) throw new FormatException($"{mongoField} is negative ({value})");
                        var rounded = item.IsCurrency ? decimal.Round(value, 2) : decimal.Round(value);
                        if (rounded != value) problems.Add($"{legacyId}: {mongoField} {value} rounded to {rounded}");
                        entry.Values.Add(new DailyEntryValue { FieldId = field.Id, Value = rounded });
                    }
                    batch.Add(entry);
                    report.Added++;
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    report.Failed++;
                    problems.Add($"{legacyId}: {ex.Message}");
                }

                if (batch.Count >= BatchSize) await SaveAsync(batch);
            }
        }
        await SaveAsync(batch);

        if (unknownAuthors > 0)
            problems.Insert(0, $"{unknownAuthors} record(s) had an unknown author — credited to the first admin");
        Print(collection, report, problems);
        return report;
    }

    private async Task SaveAsync(List<DailyEntry> batch)
    {
        if (batch.Count == 0) return;
        if (!dryRun)
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            db.Entries.AddRange(batch);
            await db.SaveChangesAsync();
        }
        batch.Clear();
    }

    #endregion

    #region BSON helpers

    private static string? Str(BsonDocument doc, string name) =>
        doc.TryGetValue(name, out var v) && !v.IsBsonNull ? v.IsString ? v.AsString : v.ToString() : null;

    private static string? Ref(BsonDocument doc, string name) =>
        doc.TryGetValue(name, out var v) && !v.IsBsonNull ? v.ToString() : null;

    private static DateTime? Date(BsonDocument doc, string name) =>
        doc.TryGetValue(name, out var v) && v.IsValidDateTime ? v.ToUniversalTime() : null;

    /// <summary>When the record was made: createdAt, or else the time inside its ObjectId.</summary>
    private static DateTime CreatedAt(BsonDocument doc) =>
        Date(doc, "createdAt") ?? (doc["_id"].IsObjectId ? doc["_id"].AsObjectId.CreationTime : throw new FormatException("no createdAt"));

    private static decimal? Number(BsonDocument doc, string name)
    {
        if (!doc.TryGetValue(name, out var v) || v.IsBsonNull) return null;
        return v.BsonType switch
        {
            BsonType.Int32 => v.AsInt32,
            BsonType.Int64 => v.AsInt64,
            BsonType.Double => (decimal)v.AsDouble,
            BsonType.Decimal128 => (decimal)v.AsDecimal128,
            BsonType.String when decimal.TryParse(v.AsString, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var s) => s,
            _ => throw new FormatException($"{name} is not a number ({v})"),
        };
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

    #endregion

    private void Print(string name, Report r, List<string> problems)
    {
        log.WriteLine($"{name,-24} read {r.Read,6}   {(dryRun ? "would add" : "added")} {r.Added,6}   already there {r.AlreadyThere,6}   failed {r.Failed,4}");
        foreach (var p in problems.Take(MaxProblemsShown)) log.WriteLine($"    - {p}");
        if (problems.Count > MaxProblemsShown) log.WriteLine($"    … and {problems.Count - MaxProblemsShown} more");
    }
}
