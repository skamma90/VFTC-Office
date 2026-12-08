namespace VftcDailyReport.Shared.Models;

/// <summary>
/// What a user may do besides entering data in their items. Admins may do everything; for other users each permission
/// is switched on or off on the Users page. Keys are stored with the user, so they never change.
/// </summary>
public static class Perm
{
    // Reports
    public const string RecordsView = "records.view";
    public const string RecordsExport = "records.export";
    public const string LetterPrint = "letter.print";
    public const string ReportsSummary = "reports.summary";
    // Entries
    public const string EntriesBackdate = "entries.backdate";
    public const string EntriesDelete = "entries.delete";
    // Administration
    public const string ProgressExcel = "progress.excel";
    public const string UsersManage = "users.manage";
    public const string ItemsManage = "items.manage";
    public const string ReportSettings = "reports.settings";

    public sealed record Group(string TitleKey, string Icon, IReadOnlyList<string> Keys);

    public static readonly IReadOnlyList<Group> Groups =
    [
        new("Perm_Group_Reports", MudBlazor.Icons.Material.Filled.Assessment, [RecordsView, RecordsExport, LetterPrint, ReportsSummary]),
        new("Perm_Group_Entries", MudBlazor.Icons.Material.Filled.EditNote, [EntriesBackdate, EntriesDelete]),
        new("Perm_Group_Admin", MudBlazor.Icons.Material.Filled.AdminPanelSettings, [ProgressExcel, UsersManage, ItemsManage, ReportSettings]),
    ];

    public static readonly IReadOnlyList<string> All = Groups.SelectMany(g => g.Keys).ToList();

    /// <summary>The administration permissions (any of them shows the Admin menu).</summary>
    public static readonly IReadOnlyList<string> AdminArea = [ProgressExcel, UsersManage, ItemsManage, ReportSettings];

    /// <summary>What a new user starts with — what every user could do before permissions existed.</summary>
    public static readonly IReadOnlyList<string> Defaults = [RecordsView, RecordsExport, LetterPrint];

    public static bool IsKnown(string key) => All.Contains(key);

    /// <summary>Resource key of the permission's name ("records.view" → "Perm_records_view"); add "_Hint" for its description.</summary>
    public static string TextKey(string key) => "Perm_" + key.Replace('.', '_');
}

/// <summary>Mobile numbers: stored as digits only, so "+977 984-1234567" and "9841234567" are the same number.</summary>
public static class MobileNumber
{
    /// <summary>Digits only, without the Nepal country code; null if blank. Not checked for validity.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var digits = new string(input.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("00977")) digits = digits[5..];
        else if (digits.StartsWith("977") && digits.Length > 10) digits = digits[3..];
        return digits.Length == 0 ? null : digits;
    }

    /// <summary>7–15 digits (a Nepal mobile is 10, starting with 9).</summary>
    public static bool IsValid(string? normalized) => normalized is { Length: >= 7 and <= 15 } && normalized.All(char.IsAsciiDigit);

    /// <summary>True when a login name is a mobile number rather than an e-mail.</summary>
    public static bool LooksLikeMobile(string? login) =>
        !string.IsNullOrWhiteSpace(login) && !login.Contains('@') && login.Any(char.IsAsciiDigit)
        && login.All(c => char.IsAsciiDigit(c) || c is '+' or ' ' or '-' or '(' or ')');
}
