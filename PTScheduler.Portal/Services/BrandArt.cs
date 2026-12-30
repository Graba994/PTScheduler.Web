using System.Globalization;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Grafiki marki w wysokiej rozdzielczości: Hantelek z dodatkami na okazje (czapka Mikołaja, korona, szalik…),
/// logo (też odświętne), tła w motywach sezonowych i gotowe projekty z kreatora (nagłówek, naklejka z promocją, przycisk).
/// Wszystko powstaje z wektorów, więc jest ostre w każdym rozmiarze — render QuestPDF/Skia do PNG albo JPEG.
/// </summary>
public static class BrandArt
{
    static BrandArt() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>Najdłuższy bok gotowego pliku (więcej nie ma sensu, a plik rośnie).</summary>
    public const int MaxSide = 6000;

    public sealed record Option(string Key, string Label, string Hint = "");

    // ── Hantelek z dodatkami ─────────────────────────────────────────

    public static readonly Option[] Accessories =
    [
        new("none", "Bez dodatków"),
        new("santa", "Czapka Mikołaja", "Boże Narodzenie, grudzień"),
        new("scarf", "Szalik i śnieg", "zima, ferie"),
        new("party", "Czapka imprezowa", "Sylwester, urodziny, jubileusz"),
        new("crown", "Korona", "rekordy, najlepsza oferta, ranking"),
        new("sunglasses", "Okulary przeciwsłoneczne", "lato, wakacje"),
        new("bunny", "Uszy zajączka", "Wielkanoc"),
        new("hearts", "Serduszka", "Walentynki, podziękowania"),
        new("medal", "Medal", "osiągnięcia, wyzwania, zwycięzcy"),
    ];

    public static bool IsAccessory(string? key) => Accessories.Any(a => a.Key == key);

    /// <summary>Dodatki na głowie — zastępują ozdobniki nastroju (gwiazdki, chmurkę myśli), żeby się nie gryzły.</summary>
    private static readonly HashSet<string> Headwear = ["santa", "party", "crown", "bunny", "hearts"];

    /// <summary>Dodatek w układzie Hantelka (120×120): część za postacią i przed nią.</summary>
    private static (string Back, string Front) Accessory(string key) => key switch
    {
        "santa" => ("", SantaHat),
        "party" => ("", PartyHat),
        "crown" => ("", Crown),
        "bunny" => ("""<g stroke="#E2E8F0" stroke-width="1.5"><ellipse cx="46" cy="14" rx="8.5" ry="25" fill="#F8FAFC" transform="rotate(-13 46 40)"/><ellipse cx="74" cy="14" rx="8.5" ry="25" fill="#F8FAFC" transform="rotate(13 74 40)"/></g><ellipse cx="46" cy="16" rx="4" ry="17" fill="#F9A8D4" transform="rotate(-13 46 40)"/><ellipse cx="74" cy="16" rx="4" ry="17" fill="#F9A8D4" transform="rotate(13 74 40)"/>""", ""),
        "sunglasses" => ("", """<path d="M35 59.5 h50" stroke="#0F172A" stroke-width="3" stroke-linecap="round"/><rect x="40" y="56" width="18" height="13" rx="6" fill="#0F172A"/><rect x="62" y="56" width="18" height="13" rx="6" fill="#0F172A"/><path d="M43.5 60 l6 -2.2 M65.5 60 l6 -2.2" stroke="#fff" stroke-width="2" stroke-linecap="round" opacity=".55"/>"""),
        "scarf" => (Flakes, """<path d="M37 79 Q60 89 83 79 L82.5 88 Q60 98 37.5 88 Z" fill="#EF4444"/><path d="M45 82.6 l-.6 9 M53 84.8 l-.3 9.3 M61 85.5 v9.4 M69 84.7 l.3 9.3 M77 82.4 l.5 8.9" stroke="#fff" stroke-width="2.2" opacity=".85"/><path d="M68 88 L75.5 87 L79 105 L70.5 106.5 Z" fill="#DC2626"/><path d="M69.4 95.5 l7.9 -1.3 M70.3 100.3 l8 -1.3" stroke="#fff" stroke-width="2" opacity=".85"/><path d="M71 106.3 l-.6 3.2 M73.5 105.9 l-.4 3.3 M76 105.5 l-.2 3.3 M78.4 105.1 l.1 3.3" stroke="#DC2626" stroke-width="1.6" stroke-linecap="round"/>"""),
        "hearts" => ("", Heart(99, 14, 1.35, "#F43F5E") + Heart(19, 20, 1.05, "#F472B6") + Heart(108, 36, .75, "#FB7185") + Heart(9, 42, .6, "#FDA4AF")),
        "medal" => ("", """<path d="M44 80 L51 80 L61 99 L55 101 Z" fill="#3B82F6"/><path d="M76 80 L69 80 L59 99 L65 101 Z" fill="#EF4444"/><circle cx="60" cy="102" r="10" fill="#FBBF24" stroke="#F59E0B" stroke-width="2"/><path d="M60 96 l1.9 3.9 4.3 .6 -3.1 3 .7 4.3 -3.8 -2 -3.8 2 .7 -4.3 -3.1 -3 4.3 -.6z" fill="#FEF3C7"/>"""),
        _ => ("", ""),
    };

    private const string SantaHat =
        """<defs><linearGradient id="acs" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#F87171"/><stop offset="1" stop-color="#B91C1C"/></linearGradient></defs>""" +
        """<path d="M37 41 C37 22 49 8 66 8 C81 8 93 17 100 31 L93 35.5 C89 27.5 83 23.5 77.5 24.5 C81.5 29 83 34.5 83 41 Z" fill="url(#acs)"/>""" +
        """<path d="M51 15 C57 10.5 65 9.5 72 11" stroke="#fff" stroke-opacity=".3" stroke-width="3" fill="none" stroke-linecap="round"/>""" +
        """<rect x="30.5" y="34" width="59" height="13" rx="6.5" fill="#F1F5F9"/><rect x="30.5" y="41.5" width="59" height="5.5" rx="2.75" fill="#E2E8F0"/><rect x="34" y="35.5" width="30" height="3.4" rx="1.7" fill="#fff"/>""" +
        """<circle cx="98" cy="36" r="7.5" fill="#F1F5F9"/><circle cx="96" cy="33.5" r="3" fill="#fff"/>""";

    private const string PartyHat =
        """<g transform="rotate(-14 60 41)"><path d="M45.5 41 L60 3 L74.5 41 Z" fill="#F472B6"/><path d="M55.8 14 L64.2 14 L66.1 19 L53.9 19 Z M51.2 26 L68.8 26 L70.7 31 L49.3 31 Z" fill="#FBBF24"/>""" +
        """<path d="M57 10 L50 30" stroke="#fff" stroke-width="2" opacity=".35" stroke-linecap="round"/><rect x="43" y="37.5" width="34" height="6" rx="3" fill="#7C3AED"/><circle cx="60" cy="3.5" r="5" fill="#06D6A0"/><circle cx="58.5" cy="2" r="1.6" fill="#fff" opacity=".6"/></g>""" +
        """<g><rect x="96" y="16" width="6" height="3" rx="1" fill="#FBBF24" transform="rotate(30 99 17)"/><rect x="16" y="22" width="6" height="3" rx="1" fill="#06D6A0" transform="rotate(-25 19 23)"/><circle cx="104" cy="32" r="2.2" fill="#60A5FA"/><circle cx="24" cy="10" r="2" fill="#F472B6"/></g>""";

    private const string Crown =
        """<path d="M39 41 L36.5 18.5 L48 29 L60 12.5 L72 29 L83.5 18.5 L81 41 Z" fill="#FBBF24" stroke="#F59E0B" stroke-width="1.6" stroke-linejoin="round"/>""" +
        """<rect x="37.5" y="35.5" width="45" height="7.5" rx="2.5" fill="#F59E0B"/><path d="M45 24 L49 31" stroke="#fff" stroke-width="2" opacity=".45" stroke-linecap="round"/>""" +
        """<circle cx="60" cy="31" r="3.2" fill="#F472B6"/><circle cx="48.5" cy="34" r="2.1" fill="#06D6A0"/><circle cx="71.5" cy="34" r="2.1" fill="#60A5FA"/>""" +
        """<circle cx="36.5" cy="18.5" r="2.6" fill="#FDE68A"/><circle cx="60" cy="12.5" r="2.8" fill="#FDE68A"/><circle cx="83.5" cy="18.5" r="2.6" fill="#FDE68A"/>""";

    private const string Flakes =
        """<g fill="#93C5FD"><circle cx="14" cy="18" r="2.6"/><circle cx="104" cy="14" r="2.2"/><circle cx="24" cy="40" r="1.6"/><circle cx="112" cy="40" r="1.8"/><circle cx="96" cy="26" r="1.3"/></g>""" +
        """<g stroke="#93C5FD" stroke-width="1.6" stroke-linecap="round"><path d="M100 2 v10 M95.7 4.5 l8.6 5 M95.7 9.5 l8.6 -5"/><path d="M20 -2 v8 M16.5 0 l7 4 M16.5 4 l7 -4"/></g>""";

    private static string Heart(double cx, double cy, double s, string fill) =>
        string.Create(CultureInfo.InvariantCulture,
            $"""<path transform="translate({cx} {cy}) scale({s})" d="M0 3 C0 -1.5 -5.5 -3.5 -7.8 0 C-10 3.4 -6.8 7.6 0 12 C6.8 7.6 10 3.4 7.8 0 C5.5 -3.5 0 -1.5 0 3 Z" fill="{fill}"/>""");

    /// <summary>Hantelek w nastroju z dodatkiem — gotowy plik SVG (kwadrat z miejscem na czapkę i uszy).</summary>
    public static string MascotSvg(string mood, string? accessory = null)
    {
        mood = MascotArt.IsMood(mood) ? mood : "happy";
        var acc = IsAccessory(accessory) ? accessory! : "none";
        var (back, front) = Accessory(acc);
        return $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="-8 -18 136 136" width="136" height="136">{back}{MascotArt.Parts(mood, !Headwear.Contains(acc))}{front}</svg>""";
    }

    // ── Logo ─────────────────────────────────────────────────────────

    /// <summary>Pliki logo w wwwroot/brand, które można pobrać jako PNG w dowolnej wielkości.</summary>
    public static readonly Option[] Logos =
    [
        new("hantly-logo", "Logo — na jasne tło"),
        new("hantly-logo-dark", "Logo — na ciemne tło"),
        new("hantly-mark", "Znak (sam kwadrat)"),
        new("hantly-wordmark", "Napis — na jasne tło"),
        new("hantly-wordmark-dark", "Napis — na ciemne tło"),
    ];

    /// <summary>Dodatki, które pasują do znaku w logo (na róg kwadratu).</summary>
    public static readonly string[] LogoAccessories = ["none", "santa", "party", "crown"];

    /// <summary>
    /// Logo z ewentualną czapką na rogu znaku. <paramref name="svg"/> — oryginał z wwwroot/brand.
    /// Napis bez znaku zostaje bez dodatków.
    /// </summary>
    public static string LogoSvg(string name, string svg, string? accessory)
    {
        if (accessory is null or "none" || !LogoAccessories.Contains(accessory) || name.Contains("wordmark")) return svg;
        var hat = Accessory(accessory).Front;
        // Czapka przechylona na lewym górnym rogu znaku (kwadrat 64×64; w pełnym logo przesunięty o 4 w dół).
        var mark = name == "hantly-mark";
        var (x, y) = mark ? (17.0, 8.0) : (17.0, 12.0);
        var placed = string.Create(CultureInfo.InvariantCulture,
            $"""<g transform="translate({x} {y}) rotate(-22) scale(.5) translate(-60 -40)">{hat}</g>""");
        var (vb, wh) = mark ? ("-8 -18 80 82", """width="80" height="82" """) : ("-8 -16 228 88", """width="228" height="88" """);
        var head = System.Text.RegularExpressions.Regex.Replace(svg, """<svg[^>]*>""",
            $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="{vb}" {wh}>""", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        var end = head.LastIndexOf("</svg>", StringComparison.Ordinal);
        return end < 0 ? svg : head[..end] + placed + "</svg>";
    }

    // ── Motywy, ozdoby, formaty ──────────────────────────────────────

    public sealed record Palette(string Key, string Label, string From, string To, string Ink, string Muted, string Accent, string AccentInk,
        string Decor, string Glow, bool Dark);

    public static readonly Palette[] Palettes =
    [
        new("fiolet", "Fiolet Hantly", "#3B0764", "#7C3AED", "#FFFFFF", "#DDD6FE", "#FDE68A", "#3B0764", "marka", "#A78BFA", true),
        new("grafit", "Grafit", "#0B1120", "#1E293B", "#F8FAFC", "#94A3B8", "#A78BFA", "#0B1120", "marka", "#7C3AED", true),
        new("jasny", "Jasny", "#FAF7FF", "#EDE9FE", "#1E1B4B", "#5B5487", "#7C3AED", "#FFFFFF", "marka", "#C4B5FD", false),
        new("energia", "Energia", "#F7FEE7", "#D9F99D", "#1A2E05", "#4D6620", "#4C1D95", "#FFFFFF", "gwiazdki", "#A3E635", false),
        new("swieta", "Święta", "#052E16", "#166534", "#FFFFFF", "#BBF7D0", "#EF4444", "#FFFFFF", "snieg", "#22C55E", true),
        new("zima", "Zima", "#0C1E4A", "#1D4ED8", "#FFFFFF", "#BFDBFE", "#FDE68A", "#0C1E4A", "snieg", "#60A5FA", true),
        new("sylwester", "Sylwester", "#0F0A2E", "#312E81", "#FFFFFF", "#C7D2FE", "#FACC15", "#1E1B4B", "konfetti", "#818CF8", true),
        new("blackweek", "Black Week", "#000000", "#18181B", "#FFFFFF", "#A1A1AA", "#FACC15", "#000000", "gwiazdki", "#7C3AED", true),
        new("walentynki", "Walentynki", "#500724", "#BE185D", "#FFFFFF", "#FBCFE8", "#FDE68A", "#500724", "serca", "#F472B6", true),
        new("wiosna", "Wiosna i Wielkanoc", "#F0FDF4", "#BBF7D0", "#14532D", "#3F6B4E", "#7C3AED", "#FFFFFF", "konfetti", "#FDE68A", false),
        new("lato", "Lato", "#FFF7ED", "#FDBA74", "#431407", "#7C2D12", "#7C3AED", "#FFFFFF", "gwiazdki", "#FDE68A", false),
    ];

    public static Palette FindPalette(string? key) => Palettes.FirstOrDefault(p => p.Key == key) ?? Palettes[0];

    public static readonly Option[] Decors =
    [
        new("auto", "Jak w motywie"), new("brak", "Bez ozdób"), new("marka", "Koła marki"), new("snieg", "Śnieg"),
        new("konfetti", "Konfetti"), new("serca", "Serca"), new("gwiazdki", "Gwiazdki"),
    ];

    public sealed record Format(string Key, string Label, int W, int H, string Aspect);

    public static readonly Format[] Formats =
    [
        new("post", "Post 4:5 (Instagram, Facebook)", 1080, 1350, "4:5"),
        new("square", "Kwadrat 1:1", 1080, 1080, "1:1"),
        new("story", "Relacja, Reels, TikTok 9:16", 1080, 1920, "9:16"),
        new("link", "Link i reklama 1,91:1", 1200, 628, "16:9"),
        new("fb-cover", "Zdjęcie w tle Facebooka", 1640, 924, "16:9"),
        new("yt-banner", "Baner kanału YouTube", 2560, 1440, "16:9"),
    ];

    public static Format FindFormat(string? key) => Formats.FirstOrDefault(f => f.Key == key) ?? Formats[0];

    /// <summary>Mnożnik rozdzielczości: 1× (wymiar platformy), 2× (domyślnie, ostre na każdym ekranie), 3×, 4× (druk).</summary>
    public static readonly int[] Scales = [1, 2, 3, 4];

    public static int SafeScale(Format f, int scale) =>
        Math.Clamp(Math.Min(scale, MaxSide / Math.Max(f.W, f.H)), 1, 4);

    // ── Projekt z kreatora ───────────────────────────────────────────

    public sealed record Design
    {
        public string Format { get; init; } = "post";
        public string Palette { get; init; } = "fiolet";
        public string Decor { get; init; } = "auto";
        public bool Mascot { get; init; } = true;
        public string Mood { get; init; } = "hello";
        public string Accessory { get; init; } = "none";
        public bool Logo { get; init; } = true;
        public string? Eyebrow { get; init; }
        public string? Headline { get; init; }
        public string? Sub { get; init; }
        /// <summary>Naklejka, np. „−30%”, „GRATIS”, „NOWOŚĆ”.</summary>
        public string? Badge { get; init; }
        /// <summary>Drobny tekst na naklejce, np. „do 24.12”.</summary>
        public string? BadgeNote { get; init; }
        /// <summary>Przycisk na dole, np. „hantly.pl” albo „Link w bio”.</summary>
        public string? Cta { get; init; }
        /// <summary>Przyciemnienie zdjęcia w tle (0–80%), żeby tekst był czytelny.</summary>
        public int Shade { get; init; } = 45;
    }

    public sealed record Output(byte[] Data, int W, int H, string ContentType);

    /// <summary>Pliki logo potrzebne do projektu (ciemne i jasne wersje).</summary>
    public sealed record LogoFiles(string OnLight, string OnDark);

    /// <summary>
    /// Gotowa grafika z projektu. <paramref name="photo"/> — zdjęcie albo obraz AI na tło (przycięte do formatu).
    /// <paramref name="scale"/> 0.5 — szybki podgląd; 2 — domyślna wysoka rozdzielczość.
    /// </summary>
    public static Output Render(Design d, LogoFiles logos, int scale, byte[]? photo = null, bool preview = false)
    {
        var f = FindFormat(d.Format);
        var p = FindPalette(d.Palette);
        var dpi = preview ? 72 : 144 * SafeScale(f, scale);
        var hasPhoto = photo is { Length: > 0 } && InstagramRules.ImageSize(photo) is { W: > 0 };
        var dark = p.Dark || hasPhoto;
        var ink = hasPhoto ? "#FFFFFF" : p.Ink;
        var muted = hasPhoto ? "#E2E8F0" : p.Muted;
        var decor = d.Decor is null or "auto" ? p.Decor : d.Decor;

        var eyebrow = InstagramGraphics.Clean(d.Eyebrow, 40);
        var headline = InstagramGraphics.Clean(d.Headline, 120);
        var sub = InstagramGraphics.Clean(d.Sub, 220);
        var badge = InstagramGraphics.Clean(d.Badge, 14);
        var badgeNote = InstagramGraphics.Clean(d.BadgeNote, 24);
        var cta = InstagramGraphics.Clean(d.Cta, 32);
        var hasText = headline.Length + sub.Length + eyebrow.Length > 0;
        var mood = MascotArt.IsMood(d.Mood) ? d.Mood : "hello";

        // Układ w punktach (1 pt = 2 px przy 1×); szerokie formaty mają bezpieczny obszar (baner YouTube: środek 1546×423 px).
        var wide = f.W > f.H;
        float W = f.W / 2f, H = f.H / 2f;
        var (padX, padY, unit) = f.Key switch
        {
            "yt-banner" => ((f.W - 1546) / 4f + 8, (f.H - 423) / 4f + 4, 0.7f),
            "fb-cover" => (70f, 96f, 0.72f),
            "link" => (34f, 30f, 0.6f),
            "story" => (54f, 120f, 1.05f),
            "square" => (48f, 44f, 0.92f),
            _ => (52f, 50f, 1f),
        };

        var doc = Document.Create(c => c.Page(page =>
        {
            page.Size(W, H, Unit.Point);
            page.Margin(0);
            page.PageColor(p.From);
            page.DefaultTextStyle(x => x.FontFamily("Lato").FontColor(ink));

            page.Background().Layers(l =>
            {
                l.PrimaryLayer().Svg(BackgroundSvg(f.W, f.H, p, hasPhoto ? "brak" : decor, glow: !hasPhoto)).FitArea();
                if (hasPhoto)
                {
                    var (iw, ih) = InstagramRules.ImageSize(photo!);
                    var k = Math.Max(W / iw, H / ih);
                    float cw = iw * k, ch = ih * k;
                    l.Layer().Unconstrained().TranslateX(-(cw - W) / 2).TranslateY(-(ch - H) / 2).Width(cw).Height(ch).Image(photo!).FitUnproportionally();
                    l.Layer().Svg(ShadeSvg(f.W, f.H, Math.Clamp(d.Shade, 0, 80) / 100.0, wide)).FitArea();
                }
            });

            page.MarginHorizontal(padX);
            page.MarginVertical(padY);
            if (wide) page.Content().Element(Wide);
            else
            {
                // Naklejka w prawym górnym rogu, w tym samym wierszu co logo — nie zasłania nagłówka.
                if (d.Logo || badge.Length > 0)
                    page.Header().PaddingBottom(8 * unit).Row(r =>
                    {
                        r.RelativeItem().AlignTop().Element(c => { if (d.Logo) Logo(c, 34 * unit); });
                        if (badge.Length > 0) r.ConstantItem(150 * unit).Element(b => Badge(b, badge, badgeNote, p, 150 * unit));
                    });
                page.Content().Element(Middle);
                if (hasText && (d.Mascot || cta.Length > 0) || !hasText && cta.Length > 0) page.Footer().Element(Bottom);
            }

            if (wide && badge.Length > 0)
                page.Foreground().PaddingTop(padY - 10 * unit).PaddingRight(padX - 6)
                    .AlignRight().AlignTop().Element(b => Badge(b, badge, badgeNote, p, (wide ? 118 : 150) * unit));
        }));

        void Logo(IContainer c, float height) =>
            c.Height(height).AlignLeft().Svg(dark ? logos.OnDark : logos.OnLight).FitArea();

        void Text(ColumnDescriptor col, float size)
        {
            if (eyebrow.Length > 0)
                col.Item().PaddingBottom(12 * unit).Row(r => r.AutoItem().Background(p.Accent).CornerRadius(14 * unit)
                    .PaddingVertical(5 * unit).PaddingHorizontal(13 * unit).Text(eyebrow.ToUpperInvariant()).FontSize(14 * unit).Black().LetterSpacing(0.08f).FontColor(p.AccentInk));
            if (headline.Length > 0)
                col.Item().Text(headline).FontSize(size).Black().LineHeight(1.06f);
            if (sub.Length > 0)
                col.Item().PaddingTop(12 * unit).Text(sub).FontSize(Math.Max(15, size * 0.42f)).LineHeight(1.35f).FontColor(muted);
        }

        void Cta(IContainer c) =>
            c.Background(p.Accent).CornerRadius(24 * unit).PaddingVertical(11 * unit).PaddingHorizontal(24 * unit)
                .Text(cta).FontSize(21 * unit).Black().FontColor(p.AccentInk);

        float Headline(float baseSize) => headline.Length switch
        {
            <= 18 => baseSize * 1.2f, <= 32 => baseSize, <= 55 => baseSize * 0.84f, <= 85 => baseSize * 0.72f, _ => baseSize * 0.62f,
        } * unit;

        float MascotTall() => hasText ? (f.Key == "story" ? 260f : f.Key == "square" ? 165f : 205f) * unit : W * 0.66f;

        void Middle(IContainer box)
        {
            if (hasText)
                box.AlignMiddle().ScaleToFit().Column(t => Text(t, Headline(58)));
            else if (d.Mascot)
                box.AlignCenter().AlignMiddle().Width(MascotTall()).Height(MascotTall()).Svg(MascotSvg(mood, d.Accessory)).FitArea();
        }

        void Bottom(IContainer box)
        {
            if (!hasText)
            {
                box.AlignCenter().Row(x => x.AutoItem().Element(Cta));
                return;
            }
            box.Row(r =>
            {
                r.RelativeItem().AlignBottom().PaddingBottom(14 * unit).Column(b =>
                {
                    if (cta.Length > 0) b.Item().Row(x => x.AutoItem().Element(Cta));
                });
                if (d.Mascot) r.ConstantItem(MascotTall()).Height(MascotTall()).Svg(MascotSvg(mood, d.Accessory)).FitArea();
            });
        }

        void Wide(IContainer box)
        {
            var innerH = H - 2 * padY;
            var mascotSize = Math.Min(innerH * (hasText ? 1.0f : 1.1f), (W - 2 * padX) * 0.42f);
            box.Row(r =>
            {
                if (hasText || d.Logo || cta.Length > 0)
                    r.RelativeItem().AlignMiddle().ScaleToFit().Column(col =>
                    {
                        if (d.Logo) col.Item().PaddingBottom((hasText ? 16 : 0) * unit).Element(c => Logo(c, (hasText ? 34 : 70) * unit));
                        if (hasText) Text(col, Headline(56));
                        if (cta.Length > 0) col.Item().PaddingTop(18 * unit).Row(x => x.AutoItem().Element(Cta));
                    });
                if (d.Mascot) r.ConstantItem(mascotSize).AlignMiddle().Height(mascotSize).Svg(MascotSvg(mood, d.Accessory)).FitArea();
            });
        }

        var useJpeg = hasPhoto || preview;
        var data = doc.GenerateImages(new ImageGenerationSettings
        {
            ImageFormat = useJpeg ? ImageFormat.Jpeg : ImageFormat.Png,
            RasterDpi = dpi,
            ImageCompressionQuality = preview ? ImageCompressionQuality.High : ImageCompressionQuality.VeryHigh,
        }).First();
        var (w, h) = InstagramRules.ImageSize(data);
        return new(data, w, h, useJpeg ? "image/jpeg" : "image/png");
    }

    private static void Badge(IContainer c, string badge, string note, Palette p, float size)
    {
        var fs = badge.Length switch { <= 4 => size * 0.3f, <= 5 => size * 0.2f, <= 7 => size * 0.155f, _ => size * 0.12f };
        c.Width(size).Height(size).Rotate(-10).Layers(l =>
        {
            l.Layer().Svg(Starburst(p.Accent)).FitArea();
            l.PrimaryLayer().AlignCenter().AlignMiddle().Column(col =>
            {
                col.Item().AlignCenter().Text(badge).FontSize(fs).Black().FontColor(p.AccentInk).LineHeight(1f);
                if (note.Length > 0) col.Item().AlignCenter().Text(note).FontSize(Math.Max(9, size * 0.085f)).Bold().FontColor(p.AccentInk);
            });
        });
    }

    private static string Starburst(string fill)
    {
        var sb = new StringBuilder("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 200"><path d="M""");
        const int spikes = 18;
        for (var i = 0; i < spikes * 2; i++)
        {
            var a = Math.PI * i / spikes - Math.PI / 2;
            var r = i % 2 == 0 ? 98 : 86;
            sb.Append(CultureInfo.InvariantCulture, $"{100 + r * Math.Cos(a):0.#} {100 + r * Math.Sin(a):0.#} ");
            if (i == 0) sb.Append('L');
        }
        sb.Append(CultureInfo.InvariantCulture, $"""Z" fill="{fill}"/><circle cx="100" cy="100" r="74" fill="none" stroke="#fff" stroke-opacity=".45" stroke-width="2.5" stroke-dasharray="3 6"/></svg>""");
        return sb.ToString();
    }

    private static string ShadeSvg(int w, int h, double strength, bool wide) =>
        string.Create(CultureInfo.InvariantCulture,
            $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" preserveAspectRatio="none"><defs><linearGradient id="sh" x1="0" y1="0" x2="{(wide ? 1 : 0)}" y2="{(wide ? 0 : 1)}"><stop offset="0" stop-color="#0B0618" stop-opacity="{(wide ? strength * 1.5 : strength * 0.8):0.##}"/><stop offset=".55" stop-color="#0B0618" stop-opacity="{strength * 0.7:0.##}"/><stop offset="1" stop-color="#0B0618" stop-opacity="{(wide ? strength * 0.3 : strength * 1.4):0.##}"/></linearGradient></defs><rect width="{w}" height="{h}" fill="url(#sh)"/></svg>""");

    /// <summary>Tło marki: gradient motywu, poświata i ozdoby (śnieg, konfetti, serca, gwiazdki, koła). Deterministyczne — ten sam projekt daje ten sam obraz.</summary>
    public static string BackgroundSvg(int w, int h, Palette p, string decor, bool glow = true)
    {
        var ic = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append(ic, $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" preserveAspectRatio="none">""");
        sb.Append(ic, $"""<defs><linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{p.From}"/><stop offset="1" stop-color="{p.To}"/></linearGradient>""");
        sb.Append(ic, $"""<radialGradient id="gl" cx=".5" cy=".5" r=".5"><stop offset="0" stop-color="{p.Glow}" stop-opacity=".55"/><stop offset="1" stop-color="{p.Glow}" stop-opacity="0"/></radialGradient></defs>""");
        sb.Append(ic, $"""<rect width="{w}" height="{h}" fill="url(#bg)"/>""");
        var m = Math.Min(w, h);
        if (glow)
        {
            sb.Append(ic, $"""<circle cx="{w * 0.86:0}" cy="{h * 0.12:0}" r="{m * 0.62:0}" fill="url(#gl)"/>""");
            sb.Append(ic, $"""<circle cx="{w * 0.08:0}" cy="{h * 0.95:0}" r="{m * 0.5:0}" fill="url(#gl)" opacity=".6"/>""");
        }

        var rnd = new Random(1080 + w + h);
        double R(double a, double b) => a + rnd.NextDouble() * (b - a);
        var area = (double)w * h / (1080.0 * 1350);
        var light = p.Dark ? "#FFFFFF" : p.Accent;
        switch (decor)
        {
            case "marka":
                sb.Append(ic, $"""<g fill="none" stroke="{light}" stroke-opacity="{(p.Dark ? .10 : .14):0.##}" stroke-width="{m * 0.05:0}">""");
                sb.Append(ic, $"""<circle cx="{w * 0.92:0}" cy="{h * 0.08:0}" r="{m * 0.36:0}"/><circle cx="{w * 0.05:0}" cy="{h * 0.9:0}" r="{m * 0.26:0}"/></g>""");
                sb.Append(ic, $"""<g fill="{light}" opacity="{(p.Dark ? .12 : .16):0.##}">""");
                for (var i = 0; i < 5; i++)
                    for (var j = 0; j < 4; j++)
                        sb.Append(ic, $"""<circle cx="{w * 0.08 + i * m * 0.035:0}" cy="{h * 0.2 + j * m * 0.035:0}" r="{m * 0.006:0.#}"/>""");
                sb.Append("</g>");
                break;
            case "snieg":
                for (var i = 0; i < (int)(70 * area) + 20; i++)
                    sb.Append(ic, $"""<circle cx="{R(0, w):0}" cy="{R(0, h):0}" r="{R(m * 0.003, m * 0.011):0.#}" fill="#FFFFFF" opacity="{R(.25, .8):0.##}"/>""");
                for (var i = 0; i < (int)(7 * area) + 4; i++)
                {
                    double x = R(0, w), y = R(0, h), s = R(m * 0.012, m * 0.03);
                    sb.Append(ic, $"""<g transform="translate({x:0} {y:0}) rotate({R(0, 60):0})" stroke="#FFFFFF" stroke-opacity="{R(.35, .7):0.##}" stroke-width="{s * 0.16:0.#}" stroke-linecap="round">""");
                    for (var a = 0; a < 3; a++) sb.Append(ic, $"""<path d="M0 {-s:0.#} V{s:0.#}" transform="rotate({a * 60})"/>""");
                    sb.Append("</g>");
                }
                sb.Append(ic, $"""<path d="M0 {h * 0.94:0} Q{w * 0.25:0} {h * 0.9:0} {w * 0.5:0} {h * 0.93:0} T{w} {h * 0.91:0} V{h} H0 Z" fill="#FFFFFF" opacity=".14"/>""");
                break;
            case "konfetti":
                string[] colors = ["#FBBF24", "#F472B6", "#06D6A0", "#60A5FA", "#A78BFA", "#FFFFFF"];
                for (var i = 0; i < (int)(46 * area) + 14; i++)
                {
                    double x = R(0, w), y = R(0, h), s = R(m * 0.008, m * 0.02);
                    var col = colors[rnd.Next(colors.Length)];
                    if (rnd.Next(3) == 0) sb.Append(ic, $"""<circle cx="{x:0}" cy="{y:0}" r="{s * 0.5:0.#}" fill="{col}" opacity=".8"/>""");
                    else sb.Append(ic, $"""<rect x="{x:0}" y="{y:0}" width="{s:0.#}" height="{s * 0.45:0.#}" rx="{s * 0.1:0.#}" fill="{col}" opacity=".85" transform="rotate({R(-60, 60):0} {x:0} {y:0})"/>""");
                }
                break;
            case "serca":
                for (var i = 0; i < (int)(22 * area) + 8; i++)
                    sb.Append(Heart(R(0, w), R(0, h), R(m * 0.0025, m * 0.007), rnd.Next(2) == 0 ? "#FFFFFF" : "#F9A8D4").Replace("/>", $" opacity=\"{R(.18, .5).ToString("0.##", ic)}\"/>"));
                break;
            case "gwiazdki":
                for (var i = 0; i < (int)(26 * area) + 8; i++)
                {
                    double x = R(0, w), y = R(0, h), s = R(m * 0.008, m * 0.024);
                    sb.Append(ic, $"""<path transform="translate({x:0} {y:0}) scale({s / 10:0.##})" d="M0 -10 L2.4 -2.4 L10 0 L2.4 2.4 L0 10 L-2.4 2.4 L-10 0 L-2.4 -2.4 Z" fill="{(p.Dark ? "#FDE68A" : p.Accent)}" opacity="{R(.25, .75):0.##}"/>""");
                }
                break;
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Tło bez tekstu i postaci (do pobrania z galerii albo jako podkład do własnych grafik).</summary>
    public static Output Background(string format, string palette, string? decor, int scale)
    {
        var f = FindFormat(format);
        var p = FindPalette(palette);
        var svg = BackgroundSvg(f.W, f.H, p, decor is null or "auto" ? p.Decor : decor);
        return Raster(svg, f.W * SafeScale(f, scale), f.H * SafeScale(f, scale), p.From, png: true);
    }

    /// <summary>SVG → PNG z przezroczystym tłem (albo w kolorze <paramref name="background"/>) o zadanej wielkości w pikselach.</summary>
    public static Output Raster(string svg, int widthPx, int heightPx, string? background = null, bool png = true)
    {
        widthPx = Math.Clamp(widthPx, 16, MaxSide);
        heightPx = Math.Clamp(heightPx, 16, MaxSide);
        var doc = Document.Create(c => c.Page(page =>
        {
            page.Size(widthPx / 2f, heightPx / 2f, Unit.Point);
            page.Margin(0);
            page.PageColor(background ?? Colors.Transparent);
            page.Content().Svg(svg).FitArea();
        }));
        var data = doc.GenerateImages(new ImageGenerationSettings
        {
            ImageFormat = png ? ImageFormat.Png : ImageFormat.Jpeg, RasterDpi = 144, ImageCompressionQuality = ImageCompressionQuality.VeryHigh,
        }).First();
        var (w, h) = InstagramRules.ImageSize(data);
        return new(data, w, h, png ? "image/png" : "image/jpeg");
    }

    /// <summary>Miniatura JPEG (najdłuższy bok <paramref name="maxSide"/>) — żeby panel nie ściągał plików 4K do podglądu.</summary>
    public static byte[] Thumbnail(byte[] image, int maxSide)
    {
        var (w, h) = InstagramRules.ImageSize(image);
        if (w == 0 || Math.Max(w, h) <= maxSide) return image;
        var k = (double)maxSide / Math.Max(w, h);
        int tw = Math.Max(1, (int)(w * k)), th = Math.Max(1, (int)(h * k));
        var doc = Document.Create(c => c.Page(page =>
        {
            page.Size(tw / 2f, th / 2f, Unit.Point);
            page.Margin(0);
            page.PageColor(Colors.White);
            page.Content().Image(image).FitUnproportionally();
        }));
        return doc.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Jpeg, RasterDpi = 144, ImageCompressionQuality = ImageCompressionQuality.High }).First();
    }

    /// <summary>Hantelek jako PNG (kwadrat, przezroczyste tło).</summary>
    public static Output MascotPng(string mood, string? accessory, int px) => Raster(MascotSvg(mood, accessory), px, px);

    /// <summary>Proporcje SVG z viewBox (szerokość / wysokość).</summary>
    public static double Aspect(string svg)
    {
        var m = System.Text.RegularExpressions.Regex.Match(svg, """viewBox="\s*([-\d.]+)[\s,]+([-\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)""", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        return m.Success && double.TryParse(m.Groups[3].Value, CultureInfo.InvariantCulture, out var w) && double.TryParse(m.Groups[4].Value, CultureInfo.InvariantCulture, out var h) && h > 0
            ? w / h : 1;
    }
}
