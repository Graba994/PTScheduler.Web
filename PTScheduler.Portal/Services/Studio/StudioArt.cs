using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Ilustracje AI do ujęcia „ad-scene”: pełnoekranowa scena z życia trenera (pion 9:16), opcjonalnie z Hantelkiem
/// (rysunek maskotki idzie do modelu jako wzór). Plik art-{scena}-{skrót opisu}.png w katalogu filmu — ten sam opis
/// = ten sam plik, więc poprawka tekstu nie generuje obrazu od nowa. Bez napisów w obrazie (dodaje je renderer).
/// W ujęciu oprócz opisu („art”) są pola Grafika: „look” (wspólny styl i postać filmu), „fix” (co poprawić), „take” (które podejście),
/// „prev” (poprzednie podejście, do cofnięcia) i „artError” (dlaczego ostatnie malowanie się nie udało).
/// </summary>
public class StudioArt(AiService ai, SiteSettingsService settings, ILogger<StudioArt> logger)
{
    public const string Template = "ad-scene";
    public const int MaxPerFilm = 4;

    /// <summary>Pola ujęcia, którymi zarządza kod i Grafik — nie są tekstem dla widza ani częścią scenariusza dla AI.</summary>
    public static readonly string[] Technical = ["look", "fix", "take", "prev", "artError"];

    /// <summary>Nazwa pliku ilustracji sceny (null — scena bez opisu obrazu).</summary>
    public static string? FileFor(int order, JsonObject story)
    {
        if (AdRules.Template(story) != Template) return null;
        var art = AdRules.Str(story["art"]).Trim();
        if (art.Length < 8) return null;
        // Pola dochodzą do klucza tylko, gdy są — obrazki filmów sprzed Grafika zachowują swoje nazwy.
        var key = art + (Mascot(story) ? "|hantelek" : "") + Part(story, "look") + Part(story, "fix") + (Take(story) is > 0 and var t ? $"|take:{t}" : "");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..10].ToLowerInvariant();
        return $"art-{order}-{hash}.png";

        static string Part(JsonObject story, string name) => AdRules.Str(story[name]).Trim() is { Length: > 0 } v ? $"|{name}:{v}" : "";
    }

    public static bool IsArtFile(string name) =>
        name.StartsWith("art-", StringComparison.Ordinal) && name.EndsWith(".png", StringComparison.Ordinal) && name.Length <= 40
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.');

    public static bool Mascot(JsonObject story) => story["hantelek"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static int Take(JsonObject? story) => story?["take"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;

    // ── Podejścia ────────────────────────────────────────────────────

    /// <summary>Nowe podejście do obrazka: inny plik, a poprzednie zostaje do cofnięcia.</summary>
    public static void Again(JsonObject story, string? fix)
    {
        var prev = story["prev"] as JsonObject;
        var next = Math.Max(Take(story), Take(prev)) + 1;
        story["prev"] = State(story);
        story["take"] = next;
        SetFix(story, fix);
        story.Remove("artError");
    }

    public static void SetFix(JsonObject story, string? fix)
    {
        if (string.IsNullOrWhiteSpace(fix)) story.Remove("fix");
        else story["fix"] = AdRules.Cut(fix.Trim(), 300);
    }

    /// <summary>Zamiana z poprzednim podejściem (drugie cofnięcie przywraca nowsze). False — nie ma do czego wracać.</summary>
    public static bool Undo(JsonObject story)
    {
        if (story["prev"] is not JsonObject prev) return false;
        var now = State(story);
        if (Take(prev) > 0) story["take"] = Take(prev); else story.Remove("take");
        SetFix(story, AdRules.Str(prev["fix"]));
        story["prev"] = now;
        story.Remove("artError");
        return true;
    }

    /// <summary>Plik poprzedniego podejścia (null — nie było).</summary>
    public static string? PreviousFile(int order, JsonObject story)
    {
        var copy = (JsonObject)story.DeepClone();
        return Undo(copy) ? FileFor(order, copy) : null;
    }

    private static JsonObject State(JsonObject story)
    {
        var o = new JsonObject { ["take"] = Take(story) };
        if (AdRules.Str(story["fix"]) is { Length: > 0 } fix) o["fix"] = fix;
        return o;
    }

    /// <summary>
    /// Po przepisaniu scenariusza przez AI: ten sam opis w tej samej scenie = ten sam obrazek (razem z poprawkami),
    /// a nowe opisy dostają wspólny styl filmu.
    /// </summary>
    public static void Carry(IReadOnlyList<JsonObject> old, IReadOnlyList<JsonObject> now)
    {
        var look = old.Select(o => AdRules.Str(o["look"])).FirstOrDefault(l => l.Length > 0);
        for (var i = 0; i < now.Count; i++)
        {
            foreach (var key in Technical) now[i].Remove(key);
            if (AdRules.Template(now[i]) != Template) continue;
            if (look is not null) now[i]["look"] = look;
            if (i >= old.Count || AdRules.Template(old[i]) != Template || AdRules.Str(old[i]["art"]) != AdRules.Str(now[i]["art"]) || Mascot(old[i]) != Mascot(now[i])) continue;
            foreach (var key in Technical) if (old[i][key] is { } value) now[i][key] = value.DeepClone();
        }
    }

    // ── Malowanie ────────────────────────────────────────────────────

    /// <summary>Polecenie dla modelu obrazów: kinowa ilustracja 9:16, kolory marki, spokojny dół kadru pod napisy, zero tekstu.</summary>
    /// <param name="look">Wspólny styl i postać filmu (ustala Grafik).</param>
    /// <param name="fix">Co poprawić względem poprzedniego podejścia — od reżysera (po angielsku) albo właściciela (po polsku).</param>
    /// <param name="keyFrame">Do polecenia dołączony jest pierwszy obrazek filmu jako wzór postaci i światła.</param>
    public static string Prompt(string art, bool mascot, string? look = null, string? fix = null, bool keyFrame = false) =>
        "Vertical 9:16 key visual for a short video ad (Instagram Reels / TikTok) of Hantly, a Polish app for personal trainers. " +
        $"Scene: {art}. " +
        (string.IsNullOrWhiteSpace(look) ? "" : $"Shared look of the whole film (recurring people, light, palette) — follow it exactly: {look.Trim().TrimEnd('.')}. ") +
        (mascot
            ? $"{(keyFrame ? "The first attached image" : "The attached image")} is Hantelek, the app's mascot: a cute rounded violet dumbbell character with dark slate weight plates on both sides, " +
              "a mint green headband, big friendly eyes and pink cheeks. Put exactly this character in the scene as the main hero — same shape, colours and face. "
            : "") +
        (keyFrame
            ? $"{(mascot ? "The second attached image" : "The attached image")} is an earlier frame of the same film: keep the same art style, lighting and colour grade, and if the same person appears, " +
              "keep their face, hair, body and clothes identical. Make a NEW composition — do not copy its pose, camera angle or background. "
            : "") +
        (string.IsNullOrWhiteSpace(fix) ? "" : $"Important correction to the previous attempt (may be written in Polish): {fix.Trim().TrimEnd('.')}. ") +
        "Style: premium stylised 3D illustration, soft cinematic lighting, shallow depth of field, rich but clean, like a modern animated film still. " +
        "Colour grade towards the brand: deep indigo #1E1B4B shadows, violet #7C3AED and mint #06D6A0 accents. " +
        "People, if any, are illustrated (not photorealistic), adults, diverse, natural poses, correct hands and anatomy, in a gym, studio or everyday Polish setting. " +
        "Composition: main subject in the middle third; keep the top 12% and the bottom 30% calmer and darker for headlines and captions. " +
        "Phone or computer screens, if visible, are blurred or turned away — never show an app interface. " +
        "Do not add any text, letters, numbers, logos, brand names, watermarks or UI text. No real brands, no celebrities.";

    /// <summary>Dlaczego teraz nie da się malować (null — można).</summary>
    public async Task<string?> UnavailableAsync()
    {
        if (await ai.UnavailableReasonAsync() is { } reason) return reason;
        return (await settings.GetAsync(K.BrandImageModel)).Trim().Length == 0 ? "Nie wybrano modelu obrazów (Marketing → Marka i grafiki → Obrazy AI)." : null;
    }

    public async Task<string> ModelAsync() => (await settings.GetAsync(K.BrandImageModel)).Trim();

    public sealed record Painted(string? File, decimal CostUsd, string? Error, string Model = "");

    /// <summary>Maluje obrazek jednej sceny. <paramref name="keyFrame"/> — wcześniejszy obrazek filmu jako wzór postaci i światła.</summary>
    public async Task<Painted> PaintAsync(string dir, int order, JsonObject story, string? keyFrame, CancellationToken ct)
    {
        if (FileFor(order, story) is not { } file) return new(null, 0, "Scena nie ma opisu obrazka.");
        var path = Path.Combine(dir, file);
        if (File.Exists(path)) return new(file, 0, null);
        if (await UnavailableAsync() is { } reason) return new(null, 0, reason);
        Directory.CreateDirectory(dir);
        var model = (await settings.GetAsync(K.BrandImageModel)).Trim();
        var mascot = Mascot(story);
        var frame = keyFrame is not null && File.Exists(Path.Combine(dir, keyFrame)) ? await File.ReadAllBytesAsync(Path.Combine(dir, keyFrame), ct) : null;
        var refs = new List<byte[]>();
        if (mascot) refs.Add(BrandArt.MascotPng(MascotMood(story), null, 1024).Data);
        if (frame is not null) refs.Add(Small(frame, 1024));
        var r = await ai.ImageAsync("studio-art", Prompt(AdRules.Str(story["art"]).Trim(), mascot, AdRules.Str(story["look"]), AdRules.Str(story["fix"]), frame is not null),
            model, "9:16", "2K", refs.Count > 0 ? refs : null, ct);
        if (r.Data is null)
        {
            logger.LogWarning("Studio: ilustracja {File} nie wyszła: {Error}", file, r.Error);
            return new(null, r.CostUsd, r.Error ?? "Model nie zwrócił obrazka.", r.Model);
        }
        // Zapis przez plik roboczy — podgląd i renderer nie mogą trafić na niedokończony obraz.
        var tmp = Path.Combine(dir, $"_{file}.tmp");
        await File.WriteAllBytesAsync(tmp, r.Data, ct);
        File.Move(tmp, path, overwrite: true);
        return new(file, r.CostUsd, null, r.Model);
    }

    /// <summary>Zmniejszony obraz (JPEG) — wzór dla modelu albo podgląd do oceny; oryginał ma kilka MB.</summary>
    public static byte[] Small(byte[] image, int side)
    {
        try { return BrandArt.Thumbnail(image, side); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return image; } // nietypowy plik — trudno, idzie w całości
    }

    /// <summary>Gotowy obrazek innej sceny, na którym wzorujemy następne: najpierw z ludźmi (postać ma być ta sama), potem dowolny.</summary>
    public static string? KeyFrame(string dir, IReadOnlyList<(int Order, JsonObject Story)> scenes, int except) =>
        scenes.Where(s => s.Order != except && AdRules.Str(s.Story["look"]).Length > 0)
            .Select(s => (s.Story, File: FileFor(s.Order, s.Story))).Where(x => x.File is not null && File.Exists(Path.Combine(dir, x.File)))
            .OrderBy(x => Mascot(x.Story)).Select(x => x.File).FirstOrDefault();

    /// <summary>Brakujące ilustracje filmu (najwyżej <see cref="MaxPerFilm"/>). Błąd jednej sceny nie zatrzymuje filmu — renderer pokaże tło.</summary>
    public async Task<int> EnsureAsync(string dir, IReadOnlyList<(int Order, JsonObject Story)> scenes, CancellationToken ct)
    {
        var todo = scenes.Where(s => FileFor(s.Order, s.Story) is not null).Take(MaxPerFilm).ToList();
        var made = 0;
        foreach (var (order, story) in todo)
        {
            if (File.Exists(Path.Combine(dir, FileFor(order, story)!))) continue;
            if ((await PaintAsync(dir, order, story, KeyFrame(dir, scenes, order), ct)).File is not null) made++;
        }
        Clean(dir, scenes);
        return made;
    }

    /// <summary>Usuwa obrazki, do których nic już nie prowadzi (zostają bieżące i poprzednie podejście).</summary>
    public static void Clean(string dir, IReadOnlyList<(int Order, JsonObject Story)> scenes)
    {
        if (!Directory.Exists(dir)) return;
        var keep = scenes.SelectMany(s => new[] { FileFor(s.Order, s.Story), PreviousFile(s.Order, s.Story) }).OfType<string>().ToHashSet();
        if (keep.Count == 0) return;
        foreach (var old in Directory.EnumerateFiles(dir, "art-*.png").Where(f => !keep.Contains(Path.GetFileName(f))))
            try { File.Delete(old); } catch (IOException) { }
    }

    private static string MascotMood(JsonObject story) =>
        MascotArt.IsMood(AdRules.Str(story["mood"])) ? AdRules.Str(story["mood"]) : "happy";
}
