using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Shared.Services;

/// <summary>
/// The items and the तपसिल setup for this session, loaded once after sign-in and reloaded live when an admin changes
/// them (so a newly added item shows up in everyone's menu at once).
/// </summary>
public sealed class CatalogState : IDisposable
{
    private readonly ICatalogService _service;
    private readonly IRecordEvents _events;

    public CatalogState(ICatalogService service, IRecordEvents events)
    {
        _service = service;
        _events = events;
        _events.SetupChanged += OnSetupChanged;
    }

    public ModuleCatalog Current { get; private set; } = ModuleCatalog.Empty;
    public IReadOnlyList<TapasilLine> TapasilLines { get; private set; } = [];
    public bool IsLoaded { get; private set; }

    /// <summary>Raised after a reload; handlers may run off the UI thread.</summary>
    public event Action? Changed;

    public async Task LoadAsync()
    {
        var catalog = _service.GetCatalogAsync();
        var lines = _service.GetTapasilLinesAsync();
        Current = await catalog;
        TapasilLines = await lines;
        IsLoaded = true;
        Changed?.Invoke();
    }

    private async void OnSetupChanged(SetupChange change)
    {
        try
        {
            if (change == SetupChange.Items) Current = await _service.GetCatalogAsync();
            else if (change == SetupChange.Report) TapasilLines = await _service.GetTapasilLinesAsync();
            // LetterPad: nothing kept here; the letter page reads it again.
            Changed?.Invoke();
        }
        catch
        {
            // Signed out or offline; the next page load reads it again.
        }
    }

    public void Dispose() => _events.SetupChanged -= OnSetupChanged;
}
