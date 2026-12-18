using System.Text.Json;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Wygląd pokazowy konta testowego („ustawienia fabryczne”): fikcyjne studio z nazwą „· demo”, logo z monogramem,
/// ikoną aplikacji, tłem logowania, kolorami i stroną główną z szablonu. Obrazy rysujemy tu (QuestPDF), aplikacja trenera
/// tylko je zapisuje (POST /internal/demo/showcase). Studio i dane są zmyślone — żadnych prawdziwych osób ani firm.
/// </summary>
public static class DemoShowcase
{
    static DemoShowcase() => QuestPDF.Settings.License = LicenseType.Community;

    /// <param name="Theme">Motyw aplikacji trenera (Wygląd → kolory).</param>
    /// <param name="Template">Szablon strony głównej studia (SiteWidgets.Templates).</param>
    public sealed record Preset(string Key, string Name, string Label, string Theme, string Primary, string Secondary,
        string Template, string Monogram, string Hint);

    public static readonly Preset[] Presets =
    [
        new("forma", "Forma Studio · demo", "Trener personalny", "indigo", "#4F46E5", "#7C3AED", "personal", "F",
            "uniwersalne studio treningu personalnego — najlepiej pokazuje całą aplikację"),
        new("rekord", "Rekord Training · demo", "Siła i motoryka", "sunset", "#EA580C", "#F59E0B", "sport", "R",
            "energetyczny pomarańcz, strona „Rekord” z liczbami i metamorfozami"),
        new("spokoj", "Studio Spokój · demo", "Pilates i mobilność", "teal", "#0D9488", "#06B6D4", "mindful", "S",
            "spokojny morski kolor, strona o oddechu, postawie i kręgosłupie"),
        new("ring", "Ring Gym · demo", "Sporty walki", "crimson", "#DC2626", "#F97316", "combat", "R",
            "mocna czerwień, strona dla boksu i kickboxingu"),
    ];

    public static Preset Find(string? key) => Presets.FirstOrDefault(p => p.Key == key) ?? Presets[0];

    /// <summary>Nazwa bez dopisku „· demo” (do monogramu i krótkiej nazwy aplikacji).</summary>
    public static string ShortName(string name)
    {
        var i = name.IndexOf('·');
        var core = (i > 0 ? name[..i] : name).Trim();
        return core.Length > 0 ? core : name.Trim();
    }

    /// <summary>Gotowe polecenie dla aplikacji trenera (z obrazami w base64).</summary>
    public static object Build(Preset p, string? nameOverride, string contactEmail)
    {
        var name = string.IsNullOrWhiteSpace(nameOverride) ? p.Name : nameOverride.Trim();
        var shortName = ShortName(name);
        var monogram = Monogram(shortName, p.Monogram);
        return new
        {
            companyName = name,
            themeName = p.Theme,
            themeMode = "light",
            pwaShortName = shortName.Length > 24 ? shortName[..24] : shortName,
            pwaBannerTitle = $"Dodaj {shortName} do ekranu głównego",
            pwaBannerBody = "Zapisy, karnety i plan treningowy zawsze pod ręką — jak zwykła aplikacja, bez sklepu.",
            loginTitle = $"Witaj w {shortName}",
            loginSubtitle = "Konto pokazowe Hantly: przykładowe studio, klienci i treningi. Klikaj śmiało — dane co noc wracają do początku.",
            siteTemplate = p.Template,
            contactEmail,
            logoPngBase64 = Convert.ToBase64String(Mark(monogram, p.Primary, p.Secondary, 512, rounded: true)),
            iconPngBase64 = Convert.ToBase64String(Mark(monogram, p.Primary, p.Secondary, 512, rounded: false)),
            loginBackgroundJpegBase64 = Convert.ToBase64String(LoginBackground(p)),
        };
    }

    public static string ToJson(object payload) => JsonSerializer.Serialize(payload);

    /// <summary>Pierwsza litera nazwy (albo z presetu), wielką literą.</summary>
    public static string Monogram(string name, string fallback)
    {
        var c = name.FirstOrDefault(char.IsLetter);
        return c == default ? fallback : char.ToUpperInvariant(c).ToString();
    }

    /// <summary>
    /// Znak studia: gradient w kolorach motywu, duża litera i miętowa kropka. <paramref name="rounded"/> — logo
    /// (zaokrąglony kwadrat na przezroczystym tle); bez — ikona aplikacji (pełny kwadrat, zaokrągla system).
    /// </summary>
    public static byte[] Mark(string monogram, string primary, string secondary, int px, bool rounded)
    {
        float s = px / 2f; // punkty przy 144 dpi
        var r = rounded ? px * 0.22 : 0;
        var bg = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {px} {px}">
              <defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{primary}"/><stop offset="1" stop-color="{secondary}"/></linearGradient>
              <radialGradient id="l" cx=".25" cy=".15" r=".8"><stop offset="0" stop-color="#fff" stop-opacity=".28"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></radialGradient></defs>
              <rect width="{px}" height="{px}" rx="{r}" fill="url(#g)"/>
              <rect width="{px}" height="{px}" rx="{r}" fill="url(#l)"/>
            </svg>
            """);
        var doc = Document.Create(c => c.Page(page =>
        {
            page.Size(s, s, Unit.Point);
            page.Margin(0);
            page.PageColor(Colors.Transparent);
            page.Content().Layers(l =>
            {
                l.Layer().Svg(bg).FitArea();
                // Litera z miętową kropką jak na końcu zdania („F.”) — kropka w wierszu, więc nie nachodzi na żadną literę.
                var dot = s * 0.11f;
                l.PrimaryLayer().AlignCenter().AlignMiddle().PaddingLeft(dot).Row(r =>
                {
                    r.AutoItem().Text(monogram).FontFamily("Lato").FontSize(s * 0.56f).Black().FontColor(Colors.White);
                    r.AutoItem().AlignBottom().PaddingBottom(s * 0.1f).PaddingLeft(s * 0.025f).Width(dot).Height(dot)
                        .Svg("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><circle cx="5" cy="5" r="5" fill="#06D6A0"/></svg>""").FitArea();
                });
            });
        }));
        return doc.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 144 }).First();
    }

    /// <summary>Tło strony logowania (1920×1080, JPEG): gradient motywu z kołami marki.</summary>
    public static byte[] LoginBackground(Preset p)
    {
        var palette = new BrandArt.Palette(p.Key, p.Name, Darken(p.Primary), p.Secondary, "#FFFFFF", "#E2E8F0", "#FFFFFF", p.Primary, "marka", "#FFFFFF", true);
        return BrandArt.Raster(BrandArt.BackgroundSvg(1920, 1080, palette, "marka"), 1920, 1080, palette.From, png: false).Data;
    }

    /// <summary>Ciemniejszy odcień koloru (#RRGGBB) — głębia gradientu tła.</summary>
    public static string Darken(string hex, double k = 0.55)
    {
        if (hex.Length != 7 || hex[0] != '#') return hex;
        int R(int i) => (int)(Convert.ToInt32(hex.Substring(i, 2), 16) * k);
        return $"#{R(1):X2}{R(3):X2}{R(5):X2}";
    }
}
