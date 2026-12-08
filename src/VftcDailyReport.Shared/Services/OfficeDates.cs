using NepaliTools.Dates;
using NepaliTools.Dates.Core.Enums;

namespace VftcDailyReport.Shared.Services;

/// <summary>
/// Dates as the office sees them: Nepal time whatever the server's or phone's own time zone, shown in Bikram
/// Sambat with Devanagari digits.
/// </summary>
public static class OfficeDates
{
    /// <summary>Today's office day (the AD date of today in Nepal).</summary>
    public static DateOnly Today => DateOnly.FromDateTime(NepalTime.Today);

    /// <summary>The office day a moment (UTC) falls on.</summary>
    public static DateOnly DayOf(DateTime utc) => NepalTime.LocalDate(utc);

    /// <summary>BS date in Devanagari digits, e.g. २०८३/०८/२२.</summary>
    public static string Bs(DateOnly date, string format = "yyyy/MM/dd")
    {
        try { return NepaliText.ToNepaliDigits(date.ToNepaliDate().Format(format)); }
        catch { return date.ToString("yyyy-MM-dd"); }
    }

    /// <summary>BS date with month name, e.g. २२ मंसिर २०८३, सोमबार.</summary>
    public static string BsLong(DateOnly date)
    {
        try { return date.ToNepaliDate().Format("d MMMM yyyy, dddd", NepaliLanguage.Nepali); }
        catch { return date.ToString("yyyy-MM-dd"); }
    }

    /// <summary>A UTC moment as Nepal clock time, HH:mm:ss.</summary>
    public static string Time(DateTime utc) =>
        NepalTime.ToNepalTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToString("HH:mm:ss");

    public static NepaliDate ToBs(DateOnly date) => date.ToNepaliDate();
    public static DateOnly ToAd(NepaliDate date) => date.ToDateOnly();

    /// <summary>A number in Devanagari digits (keeps a decimal part when there is one).</summary>
    public static string Np(decimal value) =>
        NepaliText.ToNepaliDigits(value == decimal.Truncate(value) ? value.ToString("0") : value.ToString("0.##"));

    public static string Np(int value) => NepaliText.ToNepaliDigits(value.ToString());

    /// <summary>The range label used on reports: "मिति X" or "मिति X देखि Y सम्म".</summary>
    public static string RangeLabel(DateOnly from, DateOnly to) =>
        from == to ? $"मिति {Bs(from)}" : $"मिति {Bs(from)} देखि {Bs(to)} सम्म";
}
