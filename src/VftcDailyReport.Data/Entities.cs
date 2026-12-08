using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Data;

public sealed class AppUser
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>Lower-case, trimmed e-mail — unique, used to sign in.</summary>
    public string NormalizedEmail { get; set; } = "";
    /// <summary>Optional mobile number, digits only (see MobileNumber.Normalize) — unique; can be used to sign in.</summary>
    public string? Mobile { get; set; }
    public string Designation { get; set; } = "";
    /// <summary>bcrypt hash (the same format the old Node app used, so old passwords still work).</summary>
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    /// <summary>Keys of the items a user (not admin) may enter data in.</summary>
    public List<string> AllowedModules { get; set; } = [];
    /// <summary>What a user (not admin) may do besides data entry: keys from <c>Perm</c>.</summary>
    public List<string> Permissions { get; set; } = [];
    /// <summary>An inactive user can't sign in; their records stay.</summary>
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public int? CreatedById { get; set; }
    /// <summary>The MongoDB _id it was migrated from, if any.</summary>
    public string? LegacyId { get; set; }

    public static string Normalize(string email) => email.Trim().ToLowerInvariant();
}

/// <summary>A data-entry item (vehicle fitness, pollution test …), set up by an admin.</summary>
public sealed class Item
{
    public int Id { get; set; }
    /// <summary>Stable key; never changes (permissions and report settings refer to it).</summary>
    public string Key { get; set; } = "";
    public string NameNe { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string? ShortNe { get; set; }
    public string? ShortEn { get; set; }
    public string? HintNe { get; set; }
    public string? HintEn { get; set; }
    public string Icon { get; set; } = "";
    public string Color { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsCurrency { get; set; }
    public bool AtLeastOneField { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public List<ItemField> Fields { get; set; } = [];
}

/// <summary>A number an item records ("नयाँ", "पास" …).</summary>
public sealed class ItemField
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public string Key { get; set; } = "";
    public string LabelNe { get; set; } = "";
    public string LabelEn { get; set; } = "";
    public bool Required { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>One record of one item for one office day; its numbers are in <see cref="Values"/>.</summary>
public sealed class DailyEntry
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    /// <summary>The office day the numbers belong to (AD date of the Nepali day).</summary>
    public DateOnly EntryDate { get; set; }
    public List<DailyEntryValue> Values { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }
    public int CreatedById { get; set; }
    public AppUser? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public int? UpdatedById { get; set; }
    public AppUser? UpdatedBy { get; set; }
    /// <summary>The MongoDB _id it was migrated from, if any.</summary>
    public string? LegacyId { get; set; }
}

/// <summary>One number of a record: the value of one field.</summary>
public sealed class DailyEntryValue
{
    public int EntryId { get; set; }
    public DailyEntry? Entry { get; set; }
    public int FieldId { get; set; }
    public ItemField? Field { get; set; }
    public decimal Value { get; set; }
}

/// <summary>The letter pad (one row): header / footer pictures and text for the printed letter.</summary>
public sealed class LetterPadSettings
{
    public int Id { get; set; }
    public byte[]? HeaderImage { get; set; }
    public string? HeaderContentType { get; set; }
    public byte[]? FooterImage { get; set; }
    public string? FooterContentType { get; set; }
    public string? FooterText { get; set; }
    public bool ShowHeader { get; set; } = true;
    public bool ShowFooter { get; set; } = true;
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>One line of the तपसिल report setup.</summary>
public sealed class ReportLine
{
    public int Id { get; set; }
    public int SortOrder { get; set; }
    public string Name { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    /// <summary>"itemKey.fieldKey" values added into नयाँ.</summary>
    public List<string> NayaSources { get; set; } = [];
    /// <summary>"itemKey.fieldKey" values added into नवीकरण.</summary>
    public List<string> NabikaranSources { get; set; } = [];
}
