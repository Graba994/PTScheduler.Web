using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Ilustracje AI do ujęcia „ad-scene”: pełnoekranowa scena z życia trenera (pion 9:16), opcjonalnie z Hantelkiem
/// (rysunek maskotki idzie do modelu jako wzór). Plik art-{scena}-{skrót opisu}.png w katalogu filmu — ten sam opis
/// = ten sam plik, więc poprawka tekstu nie generuje obrazu od nowa. Bez napisów w obrazie (dodaje je renderer).
/// </summary>
public class StudioArt(AiService ai, SiteSettingsService settings, ILogger<StudioArt> logger)
{
    public const string Template = "ad-scene";
    public const int MaxPerFilm = 4;

    /// <summary>Nazwa pliku ilustracji sceny (null — scena bez opisu obrazu).</summary>
    public static string? FileFor(int order, JsonObject story)
    {
        if (AdRules.Template(story) != Template) return null;
        var art = AdRules.Str(story["art"]).Trim();
        if (art.Length < 8) return null;
        var key = art + (Mascot(story) ? "|hantelek" : "");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..10].ToLowerInvariant();
        return $"art-{order}-{hash}.png";
    }

    public static bool IsArtFile(string name) =>
        name.StartsWith("art-", StringComparison.Ordinal) && name.EndsWith(".png", StringComparison.Ordinal) && name.Length <= 40
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.');

    private static bool Mascot(JsonObject story) => story["hantelek"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>Polecenie dla modelu obrazów: kinowa ilustracja 9:16, kolory marki, spokojny dół kadru pod napisy, zero tekstu.</summary>
    public static string Prompt(string art, bool mascot) =>
        "Vertical 9:16 key visual for a short video ad (Instagram Reels / TikTok) of Hantly, a Polish app for personal trainers. " +
        $"Scene: {art}. " +
        (mascot
            ? "The attached image is Hantelek, the app's mascot: a cute rounded violet dumbbell character with dark slate weight plates on both sides, " +
              "a mint green headband, big friendly eyes and pink cheeks. Put exactly this character in the scene as the main hero — same shape, colours and face. "
            : "") +
        "Style: premium stylised 3D illustration, soft cinematic lighting, shallow depth of field, rich but clean, like a modern animated film still. " +
        "Colour grade towards the brand: deep indigo #1E1B4B shadows, violet #7C3AED and mint #06D6A0 accents. " +
        "People, if any, are illustrated (not photorealistic), adults, diverse, natural poses, in a gym, studio or everyday Polish setting. " +
        "Composition: main subject in the middle third; keep the top 12% and the bottom 30% calmer and darker for headlines and captions. " +
        "Do not add any text, letters, numbers, logos, brand names, watermarks or UI text. No real brands, no celebrities.";

    /// <summary>Brakujące ilustracje filmu (najwyżej <see cref="MaxPerFilm"/>). Błąd jednej sceny nie zatrzymuje filmu — renderer pokaże tło.</summary>
    public async Task<int> EnsureAsync(string dir, IReadOnlyList<(int Order, JsonObject Story)> scenes, CancellationToken ct)
    {
        var todo = scenes.Select(s => (s.Story, File: FileFor(s.Order, s.Story))).Where(x => x.File is not null).Take(MaxPerFilm).ToList();
        if (todo.Count == 0) return 0;
        Directory.CreateDirectory(dir);
        var s = await settings.GetAllAsync(K.BrandImageModel, K.BrandImageSize);
        var model = s[K.BrandImageModel].Trim();
        if (model.Length == 0) { logger.LogWarning("Studio: brak modelu obrazów (Marka → Obrazy AI) — sceny ad-scene bez ilustracji."); return 0; }
        var made = 0;
        foreach (var (story, file) in todo)
        {
            var path = Path.Combine(dir, file!);
            if (File.Exists(path)) continue;
            var mascot = Mascot(story);
            var refs = mascot ? new List<byte[]> { BrandArt.MascotPng(MascotMood(story), null, 1024).Data } : null;
            var r = await ai.ImageAsync("studio-art", Prompt(AdRules.Str(story["art"]).Trim(), mascot), model, "9:16", "2K", refs, ct);
            if (r.Data is null) { logger.LogWarning("Studio: ilustracja {File} nie wyszła: {Error}", file, r.Error); continue; }
            await File.WriteAllBytesAsync(path, r.Data, ct);
            made++;
        }
        // Stare wersje (inny opis) tej samej sceny tylko zajmują miejsce.
        var keep = todo.Select(t => t.File!).ToHashSet();
        foreach (var old in Directory.EnumerateFiles(dir, "art-*.png").Where(f => !keep.Contains(Path.GetFileName(f))))
            try { File.Delete(old); } catch (IOException) { }
        return made;
    }

    private static string MascotMood(JsonObject story) =>
        MascotArt.IsMood(AdRules.Str(story["mood"])) ? AdRules.Str(story["mood"]) : "happy";
}
