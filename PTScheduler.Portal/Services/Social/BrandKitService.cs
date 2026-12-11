using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Galeria marki: logo, Hantelek i tła do pobrania w wysokiej rozdzielczości (z dodatkami na okazje),
/// kreator grafik (AI podpowiada projekt, rysunek jest wektorowy) i obrazy z modelu AI (tła, Hantelek w nowych scenach).
/// Zapisane grafiki trafiają do Biblioteki (tagi „kreator”, „ai”), więc od razu można ich użyć w poście.
/// AI dostaje tylko opis od trenera (bez danych klientów — e-maile i telefony są wycinane).
/// </summary>
public class BrandKitService(
    IDbContextFactory<PortalDbContext> dbFactory,
    AiService ai,
    SiteSettingsService settings,
    IWebHostEnvironment env)
{
    /// <summary>Największy zapisany plik (grafika 4× w PNG potrafi mieć kilkanaście MB).</summary>
    public const int MaxBytes = 40 * 1024 * 1024;

    public static readonly int[] MascotSizes = [512, 1024, 2048, 4096];
    public static readonly int[] LogoWidths = [1024, 2048, 4096];

    public static readonly (string Key, string Label, string Hint)[] ImageKinds =
    [
        ("tlo", "Tło do grafiki", "zdjęcie albo ilustracja z miejscem na tekst — potem dodasz napisy w kreatorze"),
        ("hantelek", "Hantelek w nowej scenie", "AI rysuje naszą maskotkę na podstawie wzoru, np. „jeździ na nartach”"),
        ("ilustracja", "Dowolna ilustracja", "np. sprzęt na siłowni, kalendarz, telefon z aplikacją — w kolorach marki"),
    ];

    private string BrandDir => Path.Combine(env.WebRootPath ?? "wwwroot", "brand");

    /// <summary>Oryginał logo (SVG) z wwwroot/brand — tylko z listy <see cref="BrandArt.Logos"/>.</summary>
    public string? LogoSource(string name)
    {
        if (!BrandArt.Logos.Any(l => l.Key == name)) return null;
        var path = Path.Combine(BrandDir, name + ".svg");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public BrandArt.LogoFiles Logos() => new(LogoSource("hantly-logo") ?? "", LogoSource("hantly-logo-dark") ?? "");

    public BrandArt.Output? Logo(string name, string? accessory, int width)
    {
        if (LogoSource(name) is not { Length: > 0 } svg) return null;
        var withHat = BrandArt.LogoSvg(name, svg, accessory);
        width = Math.Clamp(width, 64, 4096);
        return BrandArt.Raster(withHat, width, (int)Math.Round(width / BrandArt.Aspect(withHat)));
    }

    /// <summary>Podgląd projektu (mały JPEG) — do panelu, przy każdej zmianie.</summary>
    public BrandArt.Output Preview(BrandArt.Design d, byte[]? photo) => BrandArt.Render(d, Logos(), 1, photo, preview: true);

    /// <summary>Gotowy projekt w wysokiej rozdzielczości do Biblioteki.</summary>
    public async Task<(bool Ok, string Message, int? Id)> SaveDesignAsync(BrandArt.Design d, int scale, byte[]? photo, string? title)
    {
        var o = BrandArt.Render(d, Logos(), scale, photo);
        var f = BrandArt.FindFormat(d.Format);
        var name = string.IsNullOrWhiteSpace(title) ? (string.IsNullOrWhiteSpace(d.Headline) ? $"Grafika — {f.Label}" : d.Headline!) : title;
        return await SaveAsync(o.Data, name, $"kreator, {d.Palette}, {f.Key}");
    }

    public async Task<(bool Ok, string Message, int? Id)> SaveAsync(byte[] data, string title, string tags)
    {
        if (data.Length > MaxBytes) return (false, "Plik wyszedł za duży — wybierz mniejszą rozdzielczość.", null);
        var (w, h) = InstagramRules.ImageSize(data);
        if (w == 0) return (false, "To nie jest obraz.", null);
        await using var db = await dbFactory.CreateDbContextAsync();
        var item = new LibraryItem
        {
            Source = "upload", Ref = Guid.NewGuid().ToString("N"), Title = Clip(title.Trim(), 200),
            Tags = string.Join(',', LibraryService.ParseTags(tags)), Data = data, Width = w, Height = h
        };
        db.LibraryItems.Add(item);
        await db.SaveChangesAsync();
        return (true, $"Zapisano w Bibliotece ({w}×{h} px).", item.Id);
    }

    /// <summary>Zapisane grafiki z kreatora i AI (najnowsze pierwsze).</summary>
    public async Task<List<LibraryItem>> SavedAsync(int take = 60)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.LibraryItems.AsNoTracking()
            .Where(i => i.Source == "upload" && (i.Tags.Contains("kreator") || i.Tags.Contains("ai")))
            .OrderByDescending(i => i.Id).Take(take)
            .Select(i => new LibraryItem { Id = i.Id, Title = i.Title, Tags = i.Tags, Width = i.Width, Height = i.Height, CreatedAt = i.CreatedAt })
            .ToListAsync();
    }

    /// <summary>Wszystkie własne pliki z Biblioteki (zdjęcia, obrazy AI, grafiki) — do wyboru tła w kreatorze.</summary>
    public async Task<List<LibraryItem>> UploadsAsync(int take = 150)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.LibraryItems.AsNoTracking().Where(i => i.Source == "upload" && i.Data != null)
            .OrderByDescending(i => i.Id).Take(take)
            .Select(i => new LibraryItem { Id = i.Id, Title = i.Title, Tags = i.Tags, Width = i.Width, Height = i.Height, CreatedAt = i.CreatedAt })
            .ToListAsync();
    }

    public async Task<(string Ref, string Title)?> RefAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var r = await db.LibraryItems.AsNoTracking().Where(i => i.Id == id && i.Source == "upload").Select(i => new { i.Ref, i.Title }).FirstOrDefaultAsync();
        return r is null ? null : (r.Ref, r.Title);
    }

    public async Task<byte[]?> BytesAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.LibraryItems.AsNoTracking().Where(i => i.Id == id && i.Source == "upload").Select(i => i.Data).FirstOrDefaultAsync();
    }

    // ── AI ───────────────────────────────────────────────────────────

    public async Task<(string Model, string Size)> ImageSettingsAsync()
    {
        var s = await settings.GetAllAsync(K.BrandImageModel, K.BrandImageSize);
        return (s[K.BrandImageModel], s[K.BrandImageSize]);
    }

    public async Task SaveImageSettingsAsync(string model, string size)
    {
        await settings.SetAsync(K.BrandImageModel, Clip(model.Trim(), 120));
        await settings.SetAsync(K.BrandImageSize, size is "1K" or "2K" or "4K" ? size : "4K");
    }

    private const string DesignSystem = """
        Projektujesz grafiki do mediów społecznościowych marki Hantly — aplikacji dla trenerów personalnych i małych studiów
        (grafik, rezerwacje, karnety, płatności, plany treningowe). Maskotka to Hantelek: fioletowy hantelek z buzią.
        Na podstawie opisu wypełnij projekt grafiki. Odpowiedz WYŁĄCZNIE obiektem JSON z polami:
        format: post | square | story | link | fb-cover | yt-banner (jeśli opis nie mówi inaczej: post)
        palette: fiolet | grafit | jasny | energia | swieta | zima | sylwester | blackweek | walentynki | wiosna | lato
        decor: auto | brak | marka | snieg | konfetti | serca | gwiazdki
        mood: hello | happy | celebrate | think | remind | sleep
        accessory: none | santa | scarf | party | crown | sunglasses | bunny | hearts | medal
        eyebrow: krótka etykieta nad nagłówkiem, do 28 znaków (może być pusta)
        headline: nagłówek, do 45 znaków, konkretny i chwytliwy
        sub: jedno zdanie rozwinięcia, do 110 znaków (może być puste)
        badge: naklejka do 8 znaków, np. "−30%", "GRATIS", "NOWOŚĆ" — tylko gdy pasuje (promocja, nowość), inaczej pusta
        badgeNote: drobny tekst pod naklejką, do 12 znaków, np. "do 24.12" (może być pusty)
        cta: tekst przycisku, do 22 znaków, np. "hantly.pl" albo "Link w bio"
        Zasady: po polsku, neutralnie płciowo (bez form „zrobiłeś/zrobiłaś”), bez wymyślonych cen, liczb i dat, których nie ma w opisie,
        bez obietnic zdrowotnych. Okazja → pasujący motyw i dodatek (święta: swieta + santa; Sylwester: sylwester + party; walentynki: walentynki + hearts).
        """;

    /// <summary>AI wypełnia projekt z opisu („promocja świąteczna −20% na plan roczny do 24.12”). Rysunek dalej jest wektorowy.</summary>
    public async Task<(BrandArt.Design? Design, string? Error)> SuggestAsync(string brief, BrandArt.Design current)
    {
        brief = DmService.Scrub((brief ?? "").Trim());
        if (brief.Length < 3) return (null, "Opisz, czego potrzebujesz (np. „promocja świąteczna −20% do 24.12”).");
        if (brief.Length > 600) brief = brief[..600];
        var r = await ai.CompleteAsync("brand-design", null, DesignSystem,
            $"Opis grafiki: {brief}\nObecny format: {current.Format}. Odpowiedz samym JSON.", maxTokens: 400);
        if (r.Text is null) return (null, r.Error ?? "AI nie odpowiedziało.");
        return ParseDesign(r.Text, current) is { } d ? (d, null) : (null, "AI odpowiedziało w nieczytelnej formie — spróbuj jeszcze raz.");
    }

    /// <summary>Projekt z odpowiedzi AI: tylko znane wartości, teksty przycięte; czego brak — zostaje z obecnego projektu.</summary>
    public static BrandArt.Design? ParseDesign(string text, BrandArt.Design current)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var doc = JsonDocument.Parse(text[start..(end + 1)]);
            var o = doc.RootElement;
            string? S(string name, int max) =>
                o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? InstagramGraphics.Clean(v.GetString(), max) : null;
            string Pick(string name, IEnumerable<string> allowed, string fallback) =>
                S(name, 40) is { } v && allowed.Contains(v) ? v : fallback;
            return current with
            {
                Format = Pick("format", BrandArt.Formats.Select(f => f.Key), current.Format),
                Palette = Pick("palette", BrandArt.Palettes.Select(p => p.Key), current.Palette),
                Decor = Pick("decor", BrandArt.Decors.Select(x => x.Key), "auto"),
                Mood = Pick("mood", MascotArt.Moods.Select(m => m.Key), current.Mood),
                Accessory = Pick("accessory", BrandArt.Accessories.Select(a => a.Key), "none"),
                Eyebrow = S("eyebrow", 40) ?? "",
                Headline = S("headline", 120) ?? current.Headline,
                Sub = S("sub", 220) ?? "",
                Badge = S("badge", 14) ?? "",
                BadgeNote = S("badgeNote", 24) ?? "",
                Cta = S("cta", 32) ?? current.Cta,
            };
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Polecenie dla modelu obrazów: opis trenera + zasady marki (bez napisów — teksty dodaje kreator, ostre i z polskimi znakami).</summary>
    public static string ImagePrompt(string kind, string brief, string aspect, string? accessory)
    {
        var brand = "Brand colours: violet #7C3AED, deep indigo #1E1B4B, mint #06D6A0, soft lavender #EDE9FE. ";
        var noText = "Do not add any text, letters, numbers, logos or watermarks. ";
        return kind switch
        {
            "hantelek" =>
                "The attached image is Hantelek, the mascot of the fitness app Hantly: a cute rounded violet dumbbell character with dark slate weight plates " +
                "on both sides, a mint green headband, big friendly eyes, pink cheeks. Draw exactly this character — same shape, colours and friendly face, " +
                $"clean modern 3D-ish vector illustration style — in a new scene: {brief}. " +
                (accessory is { Length: > 0 } and not "none" ? "Keep the accessory it wears in the reference. " : "") +
                $"High detail, crisp edges, aspect ratio {aspect}. " + noText,
            "ilustracja" =>
                $"Modern, friendly illustration for a social media post of a fitness / personal trainer app: {brief}. " + brand +
                $"Clean composition, soft lighting, aspect ratio {aspect}. " + noText,
            _ =>
                $"Background image for a social media graphic of a fitness / personal trainer app: {brief}. " +
                "Leave calm, uncluttered space in the upper and middle part for a headline. Photographic or soft 3D look, high quality, " +
                $"aspect ratio {aspect}. " + noText,
        };
    }

    /// <summary>Obraz z modelu AI → Biblioteka (tag „ai”). Dla Hantelka wysyła wzór (PNG z wybranym dodatkiem).</summary>
    public async Task<(bool Ok, string Message, int? Id)> ImageAsync(string kind, string brief, string format, string mood, string accessory)
    {
        brief = DmService.Scrub((brief ?? "").Trim());
        if (brief.Length < 3) return (false, "Opisz, co ma być na obrazie.", null);
        if (brief.Length > 800) brief = brief[..800];
        if (!ImageKinds.Any(k => k.Key == kind)) kind = "tlo";
        var f = BrandArt.FindFormat(format);
        var (model, size) = await ImageSettingsAsync();
        var refs = kind == "hantelek" ? new List<byte[]> { BrandArt.Raster(BrandArt.MascotSvg(mood, accessory), 1024, 1024, "#FFFFFF").Data } : null;
        var r = await ai.ImageAsync("brand-image", ImagePrompt(kind, brief, f.Aspect, accessory), model, f.Aspect, size, refs);
        if (r.Data is null) return (false, r.Error ?? "Model nie zwrócił obrazu.", null);
        var label = ImageKinds.First(k => k.Key == kind).Label;
        var (ok, message, id) = await SaveAsync(r.Data, $"AI: {Clip(brief, 80)}", $"ai, {kind}, {f.Key}");
        return ok ? (true, $"{label} gotowe — {message}" + (r.CostUsd > 0 ? $" Koszt: {r.CostUsd:0.###} $." : ""), id) : (false, message, null);
    }

    private static string Clip(string s, int max) => s.Length > max ? s[..max] : s;
}
