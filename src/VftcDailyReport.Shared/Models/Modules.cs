using System.Text;
using MudBlazor;

namespace VftcDailyReport.Shared.Models;

/// <summary>A number an item records, e.g. "नयाँ" or "पास". Items and their fields are kept in the database.</summary>
public sealed record ModuleField
{
    public int Id { get; init; }
    /// <summary>Stable key, unique within its item (used in report settings and the Excel mapping).</summary>
    public required string Key { get; init; }
    public string LabelNe { get; init; } = "";
    public string LabelEn { get; init; } = "";
    /// <summary>The form refuses to save while this is empty (unless the item asks for "at least one").</summary>
    public bool Required { get; init; } = true;
    /// <summary>A retired field keeps its old values but is no longer asked for.</summary>
    public bool IsActive { get; init; } = true;
}

/// <summary>
/// One data-entry item (vehicle fitness, pollution test, patake …) — added and arranged by an admin on the Items page.
/// Users are granted items by <see cref="Key"/>.
/// </summary>
public sealed record ModuleDefinition
{
    public int Id { get; init; }
    /// <summary>Stable key; never changes once created (permissions, links and report settings refer to it).</summary>
    public required string Key { get; init; }
    public string NameNe { get; init; } = "";
    public string NameEn { get; init; } = "";
    /// <summary>Short name for menus and cards; falls back to the name.</summary>
    public string? ShortNe { get; init; }
    public string? ShortEn { get; init; }
    public string? HintNe { get; init; }
    public string? HintEn { get; init; }
    /// <summary>A name from <see cref="ItemIcons"/>.</summary>
    public string Icon { get; init; } = ItemIcons.Default;
    public string Color { get; init; } = "#1d4ed8";
    public int SortOrder { get; init; }
    /// <summary>An inactive item is hidden from menus and forms; its records stay viewable.</summary>
    public bool IsActive { get; init; } = true;
    /// <summary>Amounts in rupees (2 decimals) rather than counts.</summary>
    public bool IsCurrency { get; init; }
    /// <summary>Any one field filled is enough (instead of every required field).</summary>
    public bool AtLeastOneField { get; init; }
    /// <summary>Every field, retired ones included, in order.</summary>
    public IReadOnlyList<ModuleField> AllFields { get; init; } = [];

    /// <summary>The fields asked for now.</summary>
    public IReadOnlyList<ModuleField> Fields => AllFields.Where(f => f.IsActive).ToList();

    public string IconSvg => ItemIcons.Svg(Icon);
    public string EntryUrl => $"entry/{Key}";
    public string RecordsUrl => $"records/{Key}";
}

/// <summary>The items as they are now, in the admin's order.</summary>
public sealed class ModuleCatalog
{
    private readonly Dictionary<string, ModuleDefinition> _byKey;
    private readonly Dictionary<int, ModuleDefinition> _byId;

    public ModuleCatalog(IEnumerable<ModuleDefinition> items)
    {
        Everything = items.OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToList();
        All = Everything.Where(m => m.IsActive).ToList();
        Keys = All.Select(m => m.Key).ToList();
        _byKey = Everything.ToDictionary(m => m.Key, StringComparer.OrdinalIgnoreCase);
        _byId = Everything.ToDictionary(m => m.Id);
    }

    public static readonly ModuleCatalog Empty = new([]);

    /// <summary>Every item, inactive ones included (records and reports of old data).</summary>
    public IReadOnlyList<ModuleDefinition> Everything { get; }

    /// <summary>The active items — menus, forms, the dashboard.</summary>
    public IReadOnlyList<ModuleDefinition> All { get; }

    public IReadOnlyList<string> Keys { get; }

    public ModuleDefinition? Find(string? key) => key is not null && _byKey.TryGetValue(key, out var m) ? m : null;
    public ModuleDefinition? Find(int id) => _byId.GetValueOrDefault(id);

    public ModuleDefinition Get(string key) => Find(key) ?? throw new AppException("Error_UnknownModule", key);

    /// <summary>The active items a user may enter data in.</summary>
    public IEnumerable<ModuleDefinition> For(UserInfo? user) => user is null ? [] : All.Where(m => user.HasModule(m.Key));

    /// <summary>Checks a form's values against the item's rules; returns the resource key of the problem, or null.</summary>
    public static string? Validate(ModuleDefinition module, IReadOnlyDictionary<string, decimal?> values)
    {
        decimal? V(string k) => values.TryGetValue(k, out var v) ? v : null;
        var fields = module.Fields;

        if (fields.Any(f => V(f.Key) is < 0)) return "Error_Negative";
        if (module.AtLeastOneField)
            return fields.Any(f => V(f.Key) is not null) ? null : "Entry_AtLeastOne";
        return fields.Where(f => f.Required).All(f => V(f.Key) is not null) ? null : "Entry_FillRequired";
    }

    /// <summary>
    /// Turns a name into a key: ASCII letters and digits in camelCase ("Route permit" → "routePermit").
    /// Empty if nothing usable is left (e.g. an all-Nepali name).
    /// </summary>
    public static string ToKey(string? text)
    {
        var sb = new StringBuilder();
        var upper = false;
        foreach (var c in text ?? "")
        {
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                if (sb.Length == 0 && char.IsDigit(c)) continue;
                sb.Append(sb.Length == 0 ? char.ToLowerInvariant(c) : upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else upper = sb.Length > 0;
        }
        return sb.Length > 32 ? sb.ToString(0, 32) : sb.ToString();
    }

    public static bool IsValidKey(string? key) =>
        !string.IsNullOrEmpty(key) && key.Length <= 32 && key[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
        && key.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9');
}

/// <summary>Icons an admin can choose for an item.</summary>
public static class ItemIcons
{
    public const string Default = "Assignment";

    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["Assignment"] = Icons.Material.Filled.Assignment,
        ["DirectionsCar"] = Icons.Material.Filled.DirectionsCar,
        ["DirectionsBus"] = Icons.Material.Filled.DirectionsBus,
        ["LocalShipping"] = Icons.Material.Filled.LocalShipping,
        ["TwoWheeler"] = Icons.Material.Filled.TwoWheeler,
        ["AltRoute"] = Icons.Material.Filled.AltRoute,
        ["FactCheck"] = Icons.Material.Filled.FactCheck,
        ["Air"] = Icons.Material.Filled.Air,
        ["Build"] = Icons.Material.Filled.Build,
        ["Bolt"] = Icons.Material.Filled.Bolt,
        ["VerifiedUser"] = Icons.Material.Filled.VerifiedUser,
        ["Factory"] = Icons.Material.Filled.Factory,
        ["AccountBalance"] = Icons.Material.Filled.AccountBalance,
        ["Payments"] = Icons.Material.Filled.Payments,
        ["Description"] = Icons.Material.Filled.Description,
        ["Badge"] = Icons.Material.Filled.Badge,
        ["Speed"] = Icons.Material.Filled.Speed,
        ["Policy"] = Icons.Material.Filled.Policy,
        ["Inventory"] = Icons.Material.Filled.Inventory,
        ["Groups"] = Icons.Material.Filled.Groups,
        ["Event"] = Icons.Material.Filled.Event,
        ["Star"] = Icons.Material.Filled.Star,
    };

    public static readonly IReadOnlyList<string> Colors =
    [
        "#1d4ed8", "#047857", "#7e22ce", "#b45309", "#c2410c", "#be123c", "#0f766e", "#0e7490", "#4338ca", "#4d7c0f",
        "#a21caf", "#334155",
    ];

    public static string Svg(string? name) => name is not null && All.TryGetValue(name, out var svg) ? svg : All[Default];
}

/// <summary>Admin form for an item. <see cref="Id"/> 0 = a new item.</summary>
public sealed class ItemEditModel
{
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public string NameNe { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string? ShortNe { get; set; }
    public string? ShortEn { get; set; }
    public string? HintNe { get; set; }
    public string? HintEn { get; set; }
    public string Icon { get; set; } = ItemIcons.Default;
    public string Color { get; set; } = ItemIcons.Colors[0];
    public bool IsActive { get; set; } = true;
    public bool IsCurrency { get; set; }
    public bool AtLeastOneField { get; set; }
    /// <summary>In display order.</summary>
    public List<FieldEditModel> Fields { get; set; } = [new()];

    public static ItemEditModel From(ModuleDefinition m) => new()
    {
        Id = m.Id, Key = m.Key, NameNe = m.NameNe, NameEn = m.NameEn, ShortNe = m.ShortNe, ShortEn = m.ShortEn,
        HintNe = m.HintNe, HintEn = m.HintEn, Icon = m.Icon, Color = m.Color, IsActive = m.IsActive,
        IsCurrency = m.IsCurrency, AtLeastOneField = m.AtLeastOneField,
        Fields = m.AllFields.Select(f => new FieldEditModel
        {
            Id = f.Id, Key = f.Key, LabelNe = f.LabelNe, LabelEn = f.LabelEn, Required = f.Required, IsActive = f.IsActive,
        }).ToList(),
    };
}

public sealed class FieldEditModel
{
    /// <summary>0 = a new field.</summary>
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public string LabelNe { get; set; } = "";
    public string LabelEn { get; set; } = "";
    public bool Required { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// One line of the तपसिल report, set up by an admin: its name, whether it shows, and which item fields add up into
/// its नयाँ and नवीकरण columns. Sources are written "itemKey.fieldKey".
/// </summary>
public sealed class TapasilLine
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public List<string> NayaSources { get; set; } = [];
    public List<string> NabikaranSources { get; set; } = [];

    public static string Source(string item, string field) => $"{item}.{field}";

    public static (string Item, string Field) Parse(string source)
    {
        var dot = source.IndexOf('.');
        return dot < 0 ? (source, "") : (source[..dot], source[(dot + 1)..]);
    }

    public TapasilLine Clone() => new()
    {
        Id = Id, Name = Name, IsVisible = IsVisible, NayaSources = [.. NayaSources], NabikaranSources = [.. NabikaranSources],
    };
}

/// <summary>
/// An error meant for the user. <see cref="Key"/> names a resource (the message in the user's language);
/// <see cref="Args"/> fill its placeholders.
/// </summary>
public sealed class AppException(string key, params object?[] args) : Exception(key)
{
    public string Key { get; } = key;
    public object?[] Args { get; } = args;
}
