namespace VftcDailyReport.Data;

/// <summary>
/// The ten items the office started with (the old app had them built in). Keys match the old app, so old permission
/// lists and migrated records line up. After the first start, admins change items on the Items page.
/// </summary>
public static class CatalogSeed
{
    private static ItemField F(string key, string ne, string en, bool required = true) =>
        new() { Key = key, LabelNe = ne, LabelEn = en, Required = required };

    private static List<ItemField> NewRenewal(bool required = true) =>
        [F("naya", "नयाँ", "New", required), F("nabikaran", "नवीकरण", "Renewal", required)];

    public static List<Item> Items()
    {
        var now = DateTime.UtcNow;
        var items = new List<Item>
        {
            new()
            {
                Key = "fitness", NameNe = "सवारी फिटनेस", NameEn = "Vehicle fitness", ShortEn = "Fitness",
                HintNe = "आज जारी गरिएका सवारी फिटनेस प्रमाणपत्र।", HintEn = "Fitness certificates issued today.",
                Icon = "DirectionsCar", Color = "#1d4ed8",
                Fields = [.. NewRenewal(), F("pratilipi", "प्रतिलिपि", "Duplicate", false)],
            },
            new()
            {
                Key = "routePermit", NameNe = "अन्तर प्रदेशीय रुट इजाजत", NameEn = "Inter-provincial route permit",
                ShortNe = "रुट इजाजत", ShortEn = "Route permit",
                HintNe = "आज जारी गरिएका अन्तर प्रदेशीय रुट इजाजत।", HintEn = "Inter-provincial route permits issued today.",
                Icon = "AltRoute", Color = "#047857",
                Fields = [.. NewRenewal(), F("pratilipi", "प्रतिलिपि", "Duplicate", false)],
            },
            new()
            {
                Key = "roadworthiness", NameNe = "सडक योग्यता (Road Worthiness)", NameEn = "Roadworthiness",
                ShortNe = "सडक योग्यता",
                HintNe = "आज सम्पन्न सडक योग्यता परीक्षण।", HintEn = "Roadworthiness tests completed today.",
                Icon = "FactCheck", Color = "#7e22ce",
                Fields = [F("count", "परीक्षण सम्पन्न", "Tests done")],
            },
            new()
            {
                Key = "pollution", NameNe = "प्रदुषण परीक्षण", NameEn = "Pollution test", ShortEn = "Pollution",
                HintNe = "सवारी प्रदुषण जाँच — पास र फेल।", HintEn = "Vehicle emission tests, passed and failed.",
                Icon = "Air", Color = "#b45309",
                Fields = [F("pass", "पास", "Pass"), F("fail", "फेल", "Fail")],
            },
            new()
            {
                Key = "mechanicalTest", NameNe = "यान्त्रिक परीक्षण", NameEn = "Mechanical test",
                HintNe = "आज भएका यान्त्रिक परीक्षण।", HintEn = "Mechanical tests done today.",
                Icon = "Build", Color = "#c2410c",
                Fields = [F("count", "संख्या", "Count")],
            },
            new()
            {
                Key = "patake", NameNe = "पटके", NameEn = "One-time permit (Patake)", ShortEn = "Patake",
                HintNe = "आज जारी गरिएका पटके इजाजत।", HintEn = "One-time permits issued today.",
                Icon = "Bolt", Color = "#be123c",
                Fields = [F("count", "संख्या", "Count")],
            },
            new()
            {
                Key = "starkayam", NameNe = "स्तर कायम", NameEn = "Standard certification", ShortEn = "Standard",
                HintNe = "सवारी स्तर कायम — नयाँ र नवीकरण।", HintEn = "Vehicle standard certifications, new and renewed.",
                Icon = "VerifiedUser", Color = "#0f766e",
                Fields = NewRenewal(),
            },
            new()
            {
                Key = "monitoring", NameNe = "कारखाना वर्कसप / सवारी परीक्षण केन्द्र अनुगमन", NameEn = "Workshop / test centre monitoring",
                ShortNe = "कारखाना अनुगमन", ShortEn = "Monitoring",
                HintNe = "कारखाना वर्कसप तथा सवारी परीक्षण केन्द्रको अनुगमन।", HintEn = "Monitoring of workshops and vehicle test centres.",
                Icon = "Factory", Color = "#0e7490", AtLeastOneField = true,
                Fields = NewRenewal(required: false),
            },
            new()
            {
                Key = "transportRegistration", NameNe = "यातायात सेवा पञ्जीकरण", NameEn = "Transport service registration",
                ShortNe = "यातायात पञ्जीकरण", ShortEn = "Transport reg.",
                HintNe = "यातायात सेवा पञ्जीकरण — नयाँ, नवीकरण र थप।", HintEn = "Transport service registrations: new, renewal and additions.",
                Icon = "DirectionsBus", Color = "#4338ca", AtLeastOneField = true,
                Fields = [.. NewRenewal(required: false), F("thap", "थप", "Additional", false)],
            },
            new()
            {
                Key = "revenue", NameNe = "जम्मा राजश्व", NameEn = "Total revenue", ShortEn = "Revenue",
                HintNe = "आज संकलन भएको जम्मा राजश्व।", HintEn = "Total revenue collected today.",
                Icon = "AccountBalance", Color = "#4d7c0f", IsCurrency = true,
                Fields = [F("amount", "रकम", "Amount")],
            },
        };
        for (var i = 0; i < items.Count; i++)
        {
            items[i].SortOrder = i + 1;
            items[i].CreatedAtUtc = now;
            for (var j = 0; j < items[i].Fields.Count; j++) items[i].Fields[j].SortOrder = j + 1;
        }
        return items;
    }
}
