using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Shared.Services;

/// <summary>
/// The signed-in session. The web host keeps it in an auth cookie; another host (e.g. a future MAUI app) could keep
/// a token instead.
/// </summary>
public interface ISessionService
{
    UserInfo? CurrentUser { get; }

    /// <summary>Raised when someone signs in or out.</summary>
    event Action? Changed;

    /// <summary>Restores the session (cookie or saved token). Safe to call more than once.</summary>
    Task InitializeAsync();

    /// <summary>Returns an error to show, or null on success.</summary>
    Task<string?> LoginAsync(string email, string password, string? returnUrl);

    Task LogoutAsync();

    Task ChangePasswordAsync(string currentPassword, string newPassword);
}

/// <summary>Daily records of every module.</summary>
public interface IEntryService
{
    Task<IReadOnlyList<EntryDto>> GetAsync(string module, DateOnly from, DateOnly to);
    Task<EntryDto> CreateAsync(EntryInput input);
    Task<EntryDto> UpdateAsync(int id, EntryInput input);

    /// <summary>Removes a record (admins only).</summary>
    Task DeleteAsync(int id);

    /// <summary>The latest records across modules the user may see, newest first (dashboard activity).</summary>
    Task<IReadOnlyList<EntryDto>> GetRecentAsync(int count);

    /// <summary>Per-module sums over a date range (inclusive).</summary>
    Task<TotalsSummary> GetTotalsAsync(DateOnly from, DateOnly to);

    /// <summary>The last day before <paramref name="before"/> that has any record (skips weekends / holidays).</summary>
    Task<DateOnly?> GetLastEntryDateAsync(DateOnly before);

    /// <summary>Every day before <paramref name="before"/> that has at least one record, oldest first.</summary>
    Task<IReadOnlyList<DateOnly>> GetDatesWithDataAsync(DateOnly before);
}

public interface IUserAdminService
{
    Task<IReadOnlyList<UserDto>> GetUsersAsync();
    Task<UserDto> CreateAsync(UserEditModel model);
    Task<UserDto> UpdateAsync(int id, UserEditModel model);
}

/// <summary>The data-entry items and the तपसिल report setup. Reading needs a signed-in user; changing needs an admin.</summary>
public interface ICatalogService
{
    Task<ModuleCatalog> GetCatalogAsync();

    /// <summary>Creates (Id 0) or updates an item and its fields.</summary>
    Task<ModuleDefinition> SaveItemAsync(ItemEditModel model);

    /// <summary>Puts the items in this order (ids, first to last).</summary>
    Task ReorderItemsAsync(IReadOnlyList<int> ids);

    /// <summary>Removes an item that has no records (otherwise it can only be made inactive).</summary>
    Task DeleteItemAsync(int id);

    /// <summary>The तपसिल lines in order, hidden ones included.</summary>
    Task<IReadOnlyList<TapasilLine>> GetTapasilLinesAsync();

    /// <summary>Replaces the तपसिल setup with these lines, in this order.</summary>
    Task SaveTapasilLinesAsync(IReadOnlyList<TapasilLine> lines);

    /// <summary>The letter pad (header / footer of the printed letter).</summary>
    Task<LetterPadModel> GetLetterPadAsync();

    Task SaveLetterPadAsync(LetterPadModel model);
}

public interface IOfficeDateService
{
    /// <summary>Today's वि.सं. date and नेपाल संवत text (cached for the day).</summary>
    Task<OfficeDateInfo> GetTodayAsync(bool refresh = false);
}

/// <summary>Live notifications (SignalR) that a record changed somewhere.</summary>
public interface IRecordEvents
{
    event Action<RecordChange>? Changed;

    /// <summary>An admin changed the items or the report setup.</summary>
    event Action<SetupChange>? SetupChanged;
}

/// <summary>A file picked by the user. <see cref="WriteHandle"/> is set when the app may save back over it.</summary>
public sealed class PickedFile
{
    public required string Name { get; init; }
    public required byte[] Content { get; set; }
    public object? WriteHandle { get; init; }
    public bool CanWriteBack => WriteHandle is not null;
}

/// <summary>Opening, saving and printing files — a browser does it one way, a phone or desktop app another.</summary>
public interface IFileHost
{
    /// <summary>Lets the user choose an Excel workbook. Null if they cancelled.</summary>
    Task<PickedFile?> PickExcelAsync(bool wantWriteBack);

    /// <summary>Saves a made file: a download in the browser, the Downloads folder or share sheet in the app.</summary>
    Task<string?> SaveAsync(string fileName, byte[] content, string contentType);

    /// <summary>Writes the content over the file that was picked. False if that isn't possible.</summary>
    Task<bool> WriteBackAsync(PickedFile file, byte[] content);

    /// <summary>Whether saving back over a picked file is possible here at all.</summary>
    bool SupportsWriteBack { get; }

    Task PrintAsync();
}

public static class ContentTypes
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string Xlsm = "application/vnd.ms-excel.sheet.macroEnabled.12";
}
