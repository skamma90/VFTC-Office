using MudBlazor;

namespace VftcDailyReport.Shared.Layout;

/// <summary>Government blue and crimson, with a font stack that renders Devanagari well on Windows and Android.</summary>
public static class AppTheme
{
    private static readonly string[] Fonts = ["Mukta", "Noto Sans Devanagari", "Nirmala UI", "Mangal", "Segoe UI", "Roboto", "sans-serif"];

    public static readonly MudTheme Theme = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#1e3a8a",
            Secondary = "#dc2626",
            Tertiary = "#047857",
            AppbarBackground = "#1e3a8a",
            Background = "#f5f7fb",
            DrawerBackground = "#ffffff",
            DrawerText = "#334155",
            DrawerIcon = "#1e3a8a",
            TextPrimary = "#0f172a",
            TextSecondary = "#475569",
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#60a5fa",
            Secondary = "#f87171",
            Tertiary = "#34d399",
            AppbarBackground = "#111827",
            Background = "#0b1120",
            Surface = "#111827",
            DrawerBackground = "#0f172a",
        },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = Fonts },
            H4 = new H4Typography { FontFamily = Fonts, FontWeight = "700" },
            H5 = new H5Typography { FontFamily = Fonts, FontWeight = "700" },
            H6 = new H6Typography { FontFamily = Fonts, FontWeight = "600" },
        },
        LayoutProperties = new LayoutProperties { DefaultBorderRadius = "10px", DrawerWidthLeft = "270px" },
    };
}
