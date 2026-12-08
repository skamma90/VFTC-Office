namespace VftcDailyReport.Shared.Models;

public enum UserRole { User = 0, Admin = 1 }

/// <summary>The signed-in user, with the permissions the UI needs.</summary>
public sealed record UserInfo(
    int Id,
    string FullName,
    string Email,
    string Designation,
    UserRole Role,
    IReadOnlyList<string> AllowedModules,
    IReadOnlyList<string> Permissions)
{
    public bool IsAdmin => Role == UserRole.Admin;

    /// <summary>Admins may use every item; others only those granted.</summary>
    public bool HasModule(string key) => IsAdmin || AllowedModules.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the user may do this (see <see cref="Perm"/>); admins may do everything.</summary>
    public bool Can(string permission) => IsAdmin || Permissions.Contains(permission);

    public bool MayPrintLetter => Can(Perm.LetterPrint);

    /// <summary>Whether any administration page is open to the user.</summary>
    public bool HasAdminArea => IsAdmin || Perm.AdminArea.Any(Permissions.Contains);
}

/// <summary>A user as listed on the user-management page.</summary>
public sealed class UserDto
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Mobile { get; set; }
    public string Designation { get; set; } = "";
    public UserRole Role { get; set; }
    public List<string> AllowedModules { get; set; } = [];
    public List<string> Permissions { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>Create / edit form for a user. A blank password on edit keeps the old one.</summary>
public sealed class UserEditModel
{
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>Optional; the user can sign in with it instead of the e-mail.</summary>
    public string? Mobile { get; set; }
    public string Designation { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.User;
    public List<string> AllowedModules { get; set; } = [];
    public List<string> Permissions { get; set; } = [.. Perm.Defaults];
    public bool IsActive { get; set; } = true;
    public string? Password { get; set; }
}

/// <summary>One saved record of a module, e.g. one fitness entry.</summary>
public sealed class EntryDto
{
    public int Id { get; set; }
    public string Module { get; set; } = "";
    /// <summary>The office day the numbers belong to (AD calendar date of the Nepali day).</summary>
    public DateOnly EntryDate { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string CreatedByName { get; set; } = "";
    public string? UpdatedByName { get; set; }
    public Dictionary<string, decimal> Values { get; set; } = [];

    public decimal Get(string field) => Values.TryGetValue(field, out var v) ? v : 0;
    public decimal Total => Values.Values.Sum();
}

/// <summary>What a form sends to create or update a record.</summary>
public sealed class EntryInput
{
    public string Module { get; set; } = "";
    public Dictionary<string, decimal?> Values { get; set; } = [];
    /// <summary>Admins may record against a past day. Ignored for others and on update.</summary>
    public DateOnly? EntryDate { get; set; }
}

/// <summary>Sums of one module over a date range.</summary>
public sealed class ModuleTotal
{
    public int Records { get; set; }
    public Dictionary<string, decimal> Fields { get; set; } = [];

    public decimal Get(string field) => Fields.TryGetValue(field, out var v) ? v : 0;
    public decimal Total => Fields.Values.Sum();
}

/// <summary>Sums of every module over a date range.</summary>
public sealed class TotalsSummary
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public Dictionary<string, ModuleTotal> Modules { get; set; } = [];

    public ModuleTotal this[string module] => Modules.TryGetValue(module, out var t) ? t : new ModuleTotal();
    public decimal Sum(string module, string field) => this[module].Get(field);
    public bool HasAnyRecord => Modules.Values.Any(m => m.Records > 0);
}

/// <summary>Today's dates for the letter: वि.सं. (always) and नेपाल संवत (when a government site could be reached).</summary>
public sealed record OfficeDateInfo(string Miti, string? NepalSambat, string? Message);

/// <summary>A record was added or changed — sent live to every open screen.</summary>
public sealed record RecordChange(string Module, DateOnly EntryDate, string Action, string ByName);

/// <summary>What the admin changed in the setup (items or report lines) — open screens reload it.</summary>
public enum SetupChange { Items, Report, LetterPad }

/// <summary>An uploaded picture (letter-pad header or footer).</summary>
public sealed record LetterImage(string ContentType, byte[] Content)
{
    public const long MaxBytes = 2 * 1024 * 1024;
    public static readonly IReadOnlyList<string> Allowed = ["image/png", "image/jpeg", "image/webp", "image/gif"];

    public string DataUrl => $"data:{ContentType};base64,{Convert.ToBase64String(Content)}";
}

/// <summary>
/// The letter pad set by the admin: the header and footer printed on the letter. No header image = the built-in
/// office letterhead. <see cref="ShowHeader"/> / <see cref="ShowFooter"/> are the defaults; whoever prints can still
/// leave them out (e.g. on pre-printed letterhead paper).
/// </summary>
public sealed class LetterPadModel
{
    public LetterImage? Header { get; set; }
    public LetterImage? Footer { get; set; }
    /// <summary>Text under the footer image (address, phone, e-mail …); new lines are kept.</summary>
    public string? FooterText { get; set; }
    public bool ShowHeader { get; set; } = true;
    public bool ShowFooter { get; set; } = true;

    public const string DefaultHeaderUrl = "_content/VftcDailyReport.Shared/img/letterhead.png";

    public string HeaderUrl => Header?.DataUrl ?? DefaultHeaderUrl;
    public bool HasFooter => Footer is not null || !string.IsNullOrWhiteSpace(FooterText);
}

/// <summary>An API error: the resource key and its arguments (so the app can show it in its own language).</summary>
public sealed record ErrorResponse(string Key, string[] Args, string Message);
