using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Seo;

/// <summary>
/// Wyszukiwarki: kody weryfikacji Google Search Console i Bing (znacznik meta w &lt;head&gt; każdej strony),
/// profile marki w serwisach (dane strukturalne „Organization” dla Google) i adres publiczny do adresów kanonicznych.
/// Bez skryptów śledzących — tylko znaczniki, które czytają roboty.
/// </summary>
public partial class SeoService(SiteSettingsService settings, IMemoryCache cache, IConfiguration config,
    IHttpClientFactory http, ILogger<SeoService> log)
{
    /// <summary>Darmowe narzędzia dla trenerów (strony, do których inni chętnie linkują) — stopka i mapa strony.</summary>
    public static readonly (string Path, string Label, string Icon)[] Tools =
    [
        ("/kalkulator-stawki-trenera", "Kalkulator stawki trenera", "bi-calculator"),
        ("/wzor-regulaminu-treningow", "Wzór regulaminu treningów", "bi-file-earmark-text"),
        ("/ankieta-zdrowotna-wzor", "Ankieta zdrowotna — wzór", "bi-clipboard2-pulse")
    ];

    /// <summary>Publiczne strony do mapy strony i IndexNow.</summary>
    public static IEnumerable<string> PublicPaths =>
        new[] { "/", "/register", "/pricing" }.Concat(SeoPages.All.Keys).Concat(Tools.Select(t => t.Path))
            .Concat(["/linki", "/regulamin", "/polityka-prywatnosci", "/umowa-powierzenia"]);

    private const string IndexNowEndpoint = "https://api.indexnow.org/indexnow";

    /// <summary>Klucz IndexNow (32 znaki hex), tworzony przy pierwszym zgłoszeniu.</summary>
    public async Task<string?> IndexNowKeyAsync(bool create)
    {
        var key = await settings.GetAsync(K.IndexNowKey);
        if (key.Length == 32 || !create) return key.Length == 32 ? key : null;
        key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        await settings.SetAsync(K.IndexNowKey, key);
        return key;
    }

    /// <summary>
    /// Zgłasza wszystkie publiczne strony do IndexNow (Bing i inne wyszukiwarki dowiadują się od razu, bez czekania na robota).
    /// Klika administrator w Panelu. Google IndexNow nie obsługuje — tam mapa strony w Search Console.
    /// </summary>
    public async Task<(bool Ok, string Message)> SubmitIndexNowAsync(string requestBase, CancellationToken ct = default)
    {
        var root = PublicBase(requestBase);
        if (!Uri.TryCreate(root, UriKind.Absolute, out var site) || site.Scheme != Uri.UriSchemeHttps || site.IsLoopback)
            return (false, "IndexNow działa tylko dla publicznego adresu https (np. https://hantly.pl).");
        var key = (await IndexNowKeyAsync(create: true))!;
        var body = new
        {
            host = site.Host,
            key,
            keyLocation = root + "/indexnow-key.txt",
            urlList = PublicPaths.Select(p => root + p).ToArray()
        };
        try
        {
            using var res = await http.CreateClient().PostAsJsonAsync(IndexNowEndpoint, body, ct);
            var code = (int)res.StatusCode;
            return code switch
            {
                200 or 202 => (true, $"Zgłoszono {body.urlList.Length} stron. Bing i inne wyszukiwarki odwiedzą je w najbliższych dniach."),
                403 => (false, "Wyszukiwarka nie potwierdziła klucza — sprawdź, czy strona jest już zaktualizowana na serwerze, i spróbuj za kilka minut."),
                422 => (false, "Adresy nie pasują do domeny — sprawdź Portal:PublicUrl."),
                429 => (false, "Za dużo zgłoszeń naraz — spróbuj jutro."),
                _ => (false, $"IndexNow odpowiedział kodem {code}.")
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogInformation("IndexNow: {Error}", ex.Message);
            return (false, "Nie udało się połączyć z IndexNow. Spróbuj później.");
        }
    }

    private const string CacheKey = "seo-head";
    public const string OgImagePath = "/brand/social/hantly-og.png";
    public const string Name = "Hantly";
    public const string DefaultDescription = "Aplikacja dla trenerów personalnych: grafik i zapisy online, płatności, plany treningowe i aplikacja dla klientów pod Twoją marką.";

    public sealed record Head(string? Google, string? Bing, IReadOnlyList<string> Profiles);

    /// <summary>Adres strony publicznej bez ukośnika na końcu (Portal:PublicUrl albo adres zapytania).</summary>
    public string PublicBase(string requestBase) =>
        config.GetValue<string>("Portal:PublicUrl")?.TrimEnd('/') is { Length: > 0 } pub ? pub : requestBase.TrimEnd('/');

    public async Task<Head> HeadAsync() => await cache.GetOrCreateAsync(CacheKey, async e =>
    {
        e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
        var s = await settings.GetAllAsync(K.GoogleSiteVerification, K.BingSiteVerification, K.BrandProfiles);
        return new Head(Blank(s[K.GoogleSiteVerification]), Blank(s[K.BingSiteVerification]), Profiles(s[K.BrandProfiles]));
    }) ?? new Head(null, null, []);

    public async Task<(bool Ok, string Message)> SaveAsync(string? google, string? bing, string? profiles)
    {
        var g = VerificationCode(google);
        var b = VerificationCode(bing);
        if (!string.IsNullOrWhiteSpace(google) && g is null) return (false, "Kod Google wygląda na niepełny. Wklej cały znacznik <meta …> albo samą wartość content.");
        if (!string.IsNullOrWhiteSpace(bing) && b is null) return (false, "Kod Bing wygląda na niepełny. Wklej cały znacznik <meta …> albo samą wartość content.");
        var lines = (profiles ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var bad = lines.FirstOrDefault(l => !IsProfileUrl(l));
        if (bad is not null) return (false, $"To nie jest pełny adres profilu (https://…): {bad}");
        await settings.SetAsync(K.GoogleSiteVerification, g ?? "");
        await settings.SetAsync(K.BingSiteVerification, b ?? "");
        await settings.SetAsync(K.BrandProfiles, string.Join('\n', lines.Distinct(StringComparer.OrdinalIgnoreCase).Take(10)));
        cache.Remove(CacheKey);
        return (true, "Zapisano. Znaczniki są już na stronie — wróć do Search Console i kliknij „Zweryfikuj”.");
    }

    /// <summary>Z wklejonego znacznika &lt;meta name="…" content="X"&gt; albo samej wartości — wartość X (litery, cyfry, - i _).</summary>
    public static string? VerificationCode(string? input)
    {
        var t = (input ?? "").Trim();
        if (t.Length == 0) return null;
        if (ContentRx().Match(t) is { Success: true } m) t = m.Groups[1].Value;
        return CodeRx().IsMatch(t) ? t : null;
    }

    public static bool IsProfileUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Contains('.') && url.Length <= 200;

    private static List<string> Profiles(string raw) =>
        raw.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(IsProfileUrl).ToList();

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>Dane strukturalne strony głównej: firma (nazwa, logo, profile) i witryna.</summary>
    public static string OrganizationJsonLd(string baseUrl, IReadOnlyList<string> profiles)
    {
        var org = new Dictionary<string, object>
        {
            ["@type"] = "Organization",
            ["@id"] = baseUrl + "/#organizacja",
            ["name"] = Name,
            ["url"] = baseUrl + "/",
            ["logo"] = baseUrl + "/brand/icon-512.png",
            ["description"] = DefaultDescription
        };
        if (profiles.Count > 0) org["sameAs"] = profiles;
        var data = new Dictionary<string, object>
        {
            ["@context"] = "https://schema.org",
            ["@graph"] = new object[]
            {
                org,
                new Dictionary<string, object>
                {
                    ["@type"] = "WebSite", ["@id"] = baseUrl + "/#witryna", ["name"] = Name, ["url"] = baseUrl + "/",
                    ["inLanguage"] = "pl-PL", ["publisher"] = new Dictionary<string, object> { ["@id"] = baseUrl + "/#organizacja" }
                }
            }
        };
        // JsonSerializer koduje < i >, więc treść nie zamknie bloku <script>.
        return $"<script type=\"application/ld+json\">{JsonSerializer.Serialize(data)}</script>";
    }

    [GeneratedRegex("content\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase)]
    private static partial Regex ContentRx();
    [GeneratedRegex("^[A-Za-z0-9_-]{10,120}$")]
    private static partial Regex CodeRx();
}
