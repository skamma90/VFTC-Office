using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using MudBlazor;
using VftcDailyReport.Shared.Models;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.Shared.Components;

/// <summary>
/// Common plumbing for pages: the signed-in user, the app's words (<see cref="T"/>), messages, and running a call
/// with its error shown. Re-renders when the language changes.
/// </summary>
public abstract class AppPageBase : ComponentBase, IDisposable
{
    [Inject] protected ISessionService Session { get; set; } = default!;
    [Inject] protected ISnackbar Snackbar { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected AppText T { get; set; } = default!;
    [Inject] protected LanguageState Language { get; set; } = default!;
    [Inject] protected CatalogState Catalog { get; set; } = default!;
    [Inject] private ILoggerFactory LoggerFactory { get; set; } = default!;

    /// <summary>The data-entry items as the admin has set them up.</summary>
    protected ModuleCatalog Items => Catalog.Current;

    protected UserInfo? CurrentUser => Session.CurrentUser;
    protected bool IsAdmin => CurrentUser?.IsAdmin == true;

    /// <summary>Whether the signed-in user holds a permission (admins hold every one).</summary>
    protected bool Can(string permission) => CurrentUser?.Can(permission) == true;

    protected override void OnInitialized()
    {
        Language.CultureChanged += OnLanguageChanged;
        Catalog.Changed += OnCatalogChanged;
    }

    private void OnLanguageChanged() => InvokeAsync(StateHasChanged);

    private void OnCatalogChanged() => InvokeAsync(OnSetupChangedAsync);

    /// <summary>An admin changed the items or the report setup. By default the page just redraws.</summary>
    protected virtual Task OnSetupChangedAsync()
    {
        StateHasChanged();
        return Task.CompletedTask;
    }

    protected void Success(string message) => Snackbar.Add(message, Severity.Success);
    protected void Error(string message) => Snackbar.Add(message, Severity.Error);
    protected void Info(string message) => Snackbar.Add(message, Severity.Info);

    /// <summary>Runs <paramref name="action"/>; shows its error, if any, and returns whether it succeeded.</summary>
    protected async Task<bool> RunAsync(Func<Task> action, string? successMessage = null)
    {
        try
        {
            await action();
            if (successMessage is not null) Success(successMessage);
            return true;
        }
        catch (Exception ex)
        {
            // A user's mistake (AppException) is just shown; anything else is a bug worth logging.
            if (ex is not AppException)
                LoggerFactory.CreateLogger(GetType()).LogError(ex, "Unexpected error on {Page}", GetType().Name);
            Error(T.Describe(ex));
            return false;
        }
    }

    public void Dispose()
    {
        Language.CultureChanged -= OnLanguageChanged;
        Catalog.Changed -= OnCatalogChanged;
        OnDispose();
        GC.SuppressFinalize(this);
    }

    protected virtual void OnDispose() { }
}
