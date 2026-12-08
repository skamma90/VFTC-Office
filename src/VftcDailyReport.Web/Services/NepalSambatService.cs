using System.Text.RegularExpressions;
using VftcDailyReport.Shared.Models;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.Web.Services;

/// <summary>
/// Today's नेपाल संवत, read from the government site widget (there is no API). vftc.gov.np (this office) is tried
/// first; the department and ministry sites run the same CMS widget and serve as fall-backs. Certificate checks are
/// never relaxed — a site that fails, TLS included, is skipped. The text changes once a day, so it is cached per
/// Nepal day. The वि.सं. date is computed here, not scraped.
/// </summary>
public sealed partial class NepalSambatService(IHttpClientFactory httpFactory, ILogger<NepalSambatService> log) : IOfficeDateService
{
    public const string HttpClientName = "sambat";

    private static readonly string[] Sources =
    [
        "https://www.vftc.gov.np/", // सवारी परीक्षण कार्यालय टेकु
        "https://dotm.gov.np/",     // यातायात व्यवस्था विभाग
        "https://mopit.gov.np/",    // भौतिक पूर्वाधार तथा यातायात मन्त्रालय
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateOnly Day, string Value)? _cache;

    public async Task<OfficeDateInfo> GetTodayAsync(bool refresh = false)
    {
        var today = OfficeDates.Today;
        var miti = OfficeDates.Bs(today);
        if (!refresh && _cache is { } c && c.Day == today) return new(miti, c.Value, null);

        await _gate.WaitAsync();
        try
        {
            if (!refresh && _cache is { } again && again.Day == today) return new(miti, again.Value, null);
            var failures = new List<string>();
            foreach (var url in Sources)
            {
                try
                {
                    var value = await FetchAsync(url);
                    _cache = (today, value);
                    return new(miti, value, null);
                }
                catch (Exception ex)
                {
                    failures.Add($"{url} ({ex.Message})");
                }
            }
            log.LogWarning("नेपाल संवत could not be read: {Failures}", string.Join(", ", failures));
            return new(miti, null, "Letter_SambatUnavailable");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> FetchAsync(string url)
    {
        var http = httpFactory.CreateClient(HttpClientName);
        var html = await http.GetStringAsync(url);
        var match = SambatRegex().Match(html);
        if (!match.Success) throw new InvalidOperationException("text not found");
        return match.Groups[1].Value.Trim();
    }

    // नेपाल संवत: <span> <b> ११४६ दिल्लाथ्व दशमी - १० </b> </span>
    [GeneratedRegex(@"नेपाल\s*संवत\s*:\s*<span>\s*<b>\s*([^<]+?)\s*</b>")]
    private static partial Regex SambatRegex();
}
