using System.Globalization;
using System.Text.RegularExpressions;

namespace PTScheduler.Application.Branding;

/// <summary>
/// Kolory marki w jednym miejscu. AppBranding.ThemeName to klucz gotowego motywu („ocean”, „forest”…)
/// albo własny kolor zapisany jako „#RRGGBB”. Z własnego koloru liczymy odcienie (najechanie, wciśnięcie,
/// tło), kolor tekstu na przyciskach (kontrast WCAG) i wersję do trybu ciemnego — tak samo jak w gotowych
/// motywach w app.css. Korzystają z tego aplikacja (data-theme="custom"), e-maile, PDF-y i medale.
/// </summary>
public static partial class BrandPalette
{
    /// <summary>Gotowy motyw: wartości jak w app.css (tryb jasny).</summary>
    public sealed record Preset(string Key, string Name, string Primary, string Hover, string Active, string Light, string Secondary);

    public static readonly IReadOnlyList<Preset> Presets =
    [
        new("ocean", "Ocean", "#0284C7", "#0369A1", "#075985", "#E0F2FE", "#06B6D4"),
        new("forest", "Las", "#16A34A", "#15803D", "#166534", "#DCFCE7", "#10B981"),
        new("slate", "Grafit", "#475569", "#334155", "#1E293B", "#F1F5F9", "#64748B"),
        new("teal", "Morski", "#0D9488", "#0F766E", "#115E59", "#CCFBF1", "#06B6D4"),
        new("sunset", "Pomarańcz", "#EA580C", "#C2410C", "#9A3412", "#FFEDD5", "#FBBF24"),
        new("crimson", "Czerwień", "#DC2626", "#B91C1C", "#991B1B", "#FEE2E2", "#F97316"),
        new("lavender", "Fiolet", "#9333EA", "#7E22CE", "#6B21A8", "#F3E8FF", "#EC4899"),
        new("amber", "Bursztyn", "#D97706", "#B45309", "#92400E", "#FEF3C7", "#F59E0B"),
        new("indigo", "Indygo", "#4F46E5", "#4338CA", "#3730A3", "#E0E7FF", "#7C3AED"),
        new("rose", "Malina", "#E11D48", "#BE123C", "#9F1239", "#FFE4E6", "#F43F5E"),
    ];

    public const string DefaultKey = "ocean";
    /// <summary>Wartość data-theme dla własnego koloru (style liczone przez <see cref="Css"/>).</summary>
    public const string CustomKey = "custom";

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexRx();

    /// <summary>Własny kolor („#RRGGBB”), a nie klucz gotowego motywu.</summary>
    public static bool IsCustom(string? theme) => theme is not null && HexRx().IsMatch(theme.Trim());

    /// <summary>Do zapisu: klucz motywu bez „-dark”, własny kolor wielkimi literami; nieznane → domyślny.</summary>
    public static string Normalize(string? theme)
    {
        var t = (theme ?? "").Trim();
        if (IsCustom(t)) return t.ToUpperInvariant();
        if (t.EndsWith("-dark", StringComparison.Ordinal)) t = t[..^5];
        return Presets.Any(p => p.Key == t) ? t : DefaultKey;
    }

    /// <summary>Wartość atrybutu data-theme na &lt;html&gt; (własny kolor → „custom”).</summary>
    public static string DataTheme(string? theme) => IsCustom(theme) ? CustomKey : Normalize(theme);

    public static Preset Of(string? theme)
    {
        var t = Normalize(theme);
        if (!IsCustom(t)) return Presets.First(p => p.Key == t);
        return new(CustomKey, "Własny", t, Mix(t, "#000000", .15), Mix(t, "#000000", .30), Mix(t, "#FFFFFF", .88), Mix(t, "#FFFFFF", .30));
    }

    public static string Primary(string? theme) => Of(theme).Primary;

    /// <summary>Tekst na kolorze marki: biały albo prawie czarny — ten, który daje lepszy kontrast.</summary>
    public static string OnColor(string hex) =>
        Contrast(hex, "#FFFFFF") >= Contrast(hex, "#16122A") ? "#FFFFFF" : "#16122A";

    /// <summary>Kolor marki w trybie ciemnym: jaśniejszy, żeby był czytelny na ciemnym tle.</summary>
    public static string DarkPrimary(string hex)
    {
        var l = Luminance(hex);
        return l < .06 ? Mix(hex, "#FFFFFF", .45) : l < .2 ? Mix(hex, "#FFFFFF", .18) : hex.ToUpperInvariant();
    }

    /// <summary>Style motywu „custom” (jasny i ciemny) — te same zmienne co gotowe motywy w app.css.</summary>
    public static string Css(string? theme)
    {
        if (!IsCustom(theme)) return "";
        var p = Of(theme);
        var d = DarkPrimary(p.Primary);
        return $"[data-theme=\"custom\"]{{--c-primary:{p.Primary};--c-primary-hover:{p.Hover};--c-primary-active:{p.Active};" +
               $"--c-primary-light:{p.Light};--c-primary-text:{OnColor(p.Primary)};--c-focus-ring:{Rgba(p.Primary, .2)};" +
               $"--c-avatar-from:{p.Primary};--c-avatar-to:{p.Secondary}}}" +
               $"[data-theme=\"custom-dark\"]{{--c-primary:{d};--c-primary-hover:{Mix(d, "#FFFFFF", .2)};--c-primary-active:{Mix(d, "#FFFFFF", .4)};" +
               $"--c-primary-light:{Rgba(d, .15)};--c-primary-text:{OnColor(d)};--c-focus-ring:{Rgba(d, .3)};" +
               $"--c-avatar-from:{p.Primary};--c-avatar-to:{p.Secondary}}}";
    }

    // ── kolory ──

    private static (double R, double G, double B) Rgb(string hex)
    {
        var h = hex.TrimStart('#');
        return (int.Parse(h[..2], NumberStyles.HexNumber), int.Parse(h[2..4], NumberStyles.HexNumber), int.Parse(h[4..6], NumberStyles.HexNumber));
    }

    private static string Hex(double r, double g, double b) =>
        $"#{(int)Math.Round(r):X2}{(int)Math.Round(g):X2}{(int)Math.Round(b):X2}";

    /// <summary>Mieszanka dwóch kolorów: amount = udział drugiego (0–1).</summary>
    public static string Mix(string a, string b, double amount)
    {
        var (r1, g1, b1) = Rgb(a);
        var (r2, g2, b2) = Rgb(b);
        return Hex(r1 + (r2 - r1) * amount, g1 + (g2 - g1) * amount, b1 + (b2 - b1) * amount);
    }

    public static string Rgba(string hex, double alpha)
    {
        var (r, g, b) = Rgb(hex);
        return string.Create(CultureInfo.InvariantCulture, $"rgba({r:0},{g:0},{b:0},{alpha:0.##})");
    }

    public static double Luminance(string hex)
    {
        static double Ch(double v) { v /= 255; return v <= .03928 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
        var (r, g, b) = Rgb(hex);
        return .2126 * Ch(r) + .7152 * Ch(g) + .0722 * Ch(b);
    }

    public static double Contrast(string a, string b)
    {
        var (l1, l2) = (Luminance(a), Luminance(b));
        return (Math.Max(l1, l2) + .05) / (Math.Min(l1, l2) + .05);
    }
}
