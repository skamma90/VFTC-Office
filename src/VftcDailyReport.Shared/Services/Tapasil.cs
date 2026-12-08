using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Shared.Services;

/// <summary>One line of the तपसिल table on the official letter.</summary>
public sealed class TapasilRow
{
    public required string Sn { get; init; }
    public required string Name { get; set; }
    public decimal Naya { get; set; }
    public decimal Nabikaran { get; set; }
    public decimal Total => Naya + Nabikaran;
}

/// <summary>
/// Turns the sums of a period into the तपसिल lines, as the admin set them up on the report settings page (which lines,
/// in which order, and which item fields add into नयाँ and नवीकरण). The letter and the summary both use this.
/// </summary>
public static class Tapasil
{
    public static List<TapasilRow> Build(TotalsSummary t, IEnumerable<TapasilLine> lines)
    {
        decimal Sum(IEnumerable<string> sources) => sources.Sum(s =>
        {
            var (item, field) = TapasilLine.Parse(s);
            return t.Sum(item, field);
        });

        return lines.Where(l => l.IsVisible)
            .Select((l, i) => new TapasilRow
            {
                Sn = OfficeDates.Np(i + 1),
                Name = l.Name,
                Naya = Sum(l.NayaSources),
                Nabikaran = Sum(l.NabikaranSources),
            })
            .ToList();
    }

    /// <summary>The lines the office has always sent — the setup a new database starts with.</summary>
    public static List<TapasilLine> DefaultLines() =>
    [
        L("अन्तर प्रदेशीय रुट इजाजतपत्र", ["routePermit.naya"], ["routePermit.nabikaran"]),
        L("सवारी जाँचपास", ["fitness.naya"], ["fitness.nabikaran"]),
        L("पटके", ["patake.count"], []),
        L("यान्त्रिक परीक्षण (Vehicle Fitness Test Center)", ["mechanicalTest.count"], []),
        // प्रदुषण: pass + fail together under नयाँ.
        L("प्रदुषण जाँचपास", ["pollution.pass", "pollution.fail"], []),
        L("Road Worthiness Test", [], ["roadworthiness.count"]),
        // पञ्जीकरण: नयाँ + थप under नयाँ.
        L("यातायात सेवा पञ्जीकरण संख्या", ["transportRegistration.naya", "transportRegistration.thap"], ["transportRegistration.nabikaran"]),
        L("स्तर कायम", ["starkayam.naya"], ["starkayam.nabikaran"]),
        L("कारखाना वर्कसप / सवारी परीक्षण केन्द्रमा अनुगमन", ["monitoring.naya"], ["monitoring.nabikaran"]),
    ];

    private static TapasilLine L(string name, List<string> naya, List<string> nabikaran) =>
        new() { Name = name, NayaSources = naya, NabikaranSources = nabikaran };

    public const string OfficeName = "सवारी परीक्षण कार्यालय टेकु";
}
