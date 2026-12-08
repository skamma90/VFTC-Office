using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using NepaliTools.Blazor;
using NepaliTools.Blazor.Services;

namespace VftcDailyReport.Shared.Services;

public static class SharedServices
{
    /// <summary>
    /// UI services both hosts need: MudBlazor (with the extensions NepaliTools' pickers use), the NepaliTools date
    /// tools following the app's language, and the app's UI state. The host registers the data services
    /// (ISessionService, IEntryService …) and an <see cref="IPreferenceStore"/>.
    /// </summary>
    public static IServiceCollection AddDailyReportUi(this IServiceCollection services)
    {
        services.AddMudServicesWithExtensions((MudServicesConfiguration config) =>
        {
            config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.TopRight;
            config.SnackbarConfiguration.VisibleStateDuration = 5000;
        });
        services.AddScoped<LanguageState>();
        services.AddScoped<IDateToolsCulture>(sp => sp.GetRequiredService<LanguageState>());
        services.AddScoped<AppText>();
        services.AddNepaliToolsServices();
        services.AddScoped<UiState>();
        services.AddScoped<CatalogState>();
        return services;
    }
}

/// <summary>Per-session UI preferences.</summary>
public sealed class UiState
{
    public bool DarkMode { get; set; }
    public event Action? Changed;
    public void Toggle() { DarkMode = !DarkMode; Changed?.Invoke(); }
}
