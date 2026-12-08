using System.Globalization;
using System.Resources;
using NepaliTools.Blazor.Services;
using NepaliTools.Dates;
using NepaliTools.Dates.Core.Enums;
using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Shared.Services;

/// <summary>A small key / value store that outlives the session: browser localStorage, or app preferences.</summary>
public interface IPreferenceStore
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
}

/// <summary>
/// The language the app speaks: Nepali (default) or English, remembered per device. It is also the NepaliTools
/// date pickers' culture, so they switch with it.
/// </summary>
public sealed class LanguageState(IPreferenceStore store) : IDateToolsCulture
{
    private const string PreferenceKey = "vftc.language";
    private bool _loaded;

    public bool IsNepali { get; private set; } = true;
    public string Code => IsNepali ? "ne" : "en";

    public event Action? CultureChanged;

    public async Task InitializeAsync()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            var saved = await store.GetAsync(PreferenceKey);
            if (saved is "en" or "ne" && (saved == "ne") != IsNepali)
            {
                IsNepali = saved == "ne";
                CultureChanged?.Invoke();
            }
        }
        catch
        {
            // No storage yet (e.g. while the page is still connecting): stay with Nepali.
        }
    }

    public async Task SetAsync(bool nepali)
    {
        if (nepali == IsNepali) return;
        IsNepali = nepali;
        CultureChanged?.Invoke();
        try { await store.SetAsync(PreferenceKey, Code); } catch { /* remembered for this session only */ }
    }
}

/// <summary>
/// The app's words, from <c>Resources/AppText.resx</c> (English) and <c>AppText.ne.resx</c> (Nepali). Pages inject it
/// as <c>T</c>: <c>T["Key"]</c>, or <c>T["Key", arg]</c> for text with placeholders. A missing key shows the key.
/// </summary>
public sealed class AppText(LanguageState language)
{
    private static readonly ResourceManager Rm = new("VftcDailyReport.Shared.Resources.AppText", typeof(AppText).Assembly);
    private static readonly CultureInfo Nepali = new("ne");

    public bool IsNepali => language.IsNepali;

    public string this[string key] => Rm.GetString(key, language.IsNepali ? Nepali : CultureInfo.InvariantCulture) ?? key;

    public string this[string key, params object?[] args] => string.Format(this[key], args);

    /// <summary>The text in the UI language, falling back to the other language when that one is blank.</summary>
    public string Pick(string? nepali, string? english) => language.IsNepali
        ? (string.IsNullOrWhiteSpace(nepali) ? english ?? "" : nepali)
        : (string.IsNullOrWhiteSpace(english) ? nepali ?? "" : english);

    public string ModuleTitle(ModuleDefinition m) => Pick(m.NameNe, m.NameEn);
    public string ModuleShort(ModuleDefinition m) => Pick(Nz(m.ShortNe) ?? m.NameNe, Nz(m.ShortEn) ?? m.NameEn) is { Length: > 0 } s ? s : m.Key;
    public string ModuleHint(ModuleDefinition m) => Pick(m.HintNe, m.HintEn);
    public string FieldLabel(ModuleDefinition m, ModuleField f) => Pick(f.LabelNe, f.LabelEn) is { Length: > 0 } s ? s : f.Key;
    public string ColumnLabel(ModuleDefinition m, ModuleField f) => FieldLabel(m, f);

    private static string? Nz(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>A number in the UI language's digits.</summary>
    public string Num(decimal value) => language.IsNepali
        ? OfficeDates.Np(value)
        : (value == decimal.Truncate(value) ? value.ToString("#,0") : value.ToString("#,0.##"));

    public string Num(int value) => Num((decimal)value);

    /// <summary>A date in the UI language: BS with Devanagari digits in Nepali, BS with Latin digits in English.</summary>
    public string Date(DateOnly date)
    {
        if (language.IsNepali) return OfficeDates.Bs(date);
        try { return date.ToNepaliDate().Format("yyyy/MM/dd"); } catch { return date.ToString("yyyy-MM-dd"); }
    }

    public string DateLong(DateOnly date)
    {
        try
        {
            return date.ToNepaliDate().Format("d MMMM yyyy, dddd",
                language.IsNepali ? NepaliLanguage.Nepali : NepaliLanguage.English);
        }
        catch { return date.ToString("yyyy-MM-dd"); }
    }

    /// <summary>The message to show for an error.</summary>
    public string Describe(Exception ex) => ex switch
    {
        AppException app => this[app.Key, app.Args.Select(a => a is DateOnly d ? Date(d) : a).ToArray()],
        HttpRequestException => this["Error_Network"],
        TaskCanceledException => this["Error_Timeout"],
        _ => this["Error_Unexpected", ex.Message],
    };
}
