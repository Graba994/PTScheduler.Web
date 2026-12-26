namespace PTScheduler.Web.Services;

/// <summary>
/// Co z aplikacji trenera może trafić do Google. Indeksujemy tylko publiczną stronę trenera („/”) i dokumenty prawne —
/// logowanie, rejestracja (z dziesiątkami wariantów ?ReturnUrl=…) i wnętrze aplikacji dostają „noindex”. Instancja
/// w trybie publicznego demo jest w całości poza wyszukiwarką (inaczej robot wchodził przez linki /demo/start i
/// indeksował konto pokazowe). Nagłówek X-Robots-Tag zamiast blokady w robots.txt — robot musi stronę odwiedzić,
/// żeby zobaczyć „noindex” i ją usunąć z indeksu.
/// </summary>
public static class SearchIndexRules
{
    public static readonly string[] PublicPaths = ["/", "/legal/terms", "/legal/privacy", "/legal/cookies"];

    public static bool IsIndexable(string? path, bool demo) =>
        !demo && PublicPaths.Contains(Normalize(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Nagłówek X-Robots-Tag dla odpowiedzi HTML (null — bez nagłówka, strona może być w Google).</summary>
    public static string? RobotsHeader(string? path, bool demo) =>
        demo ? "noindex, nofollow" : IsIndexable(path, false) ? null : "noindex";

    /// <summary>Demo: bez blokady — robot ma zobaczyć „noindex, nofollow” i usunąć wcześniej zaindeksowane adresy.</summary>
    public static string RobotsTxt(string baseUrl, bool demo) => demo
        ? "User-agent: *\nDisallow:\n"
        : "User-agent: *\nDisallow: /demo/\nDisallow: /api/\nDisallow: /internal/\nDisallow: /r/\nDisallow: /calendar/\nAllow: /\n\n" +
          $"Sitemap: {baseUrl.TrimEnd('/')}/sitemap.xml\n";

    public static string SitemapXml(string baseUrl) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">" +
        string.Concat(PublicPaths.Select(p => $"<url><loc>{System.Security.SecurityElement.Escape(baseUrl.TrimEnd('/') + p)}</loc></url>")) +
        "</urlset>";

    private static string Normalize(string? path)
    {
        var p = string.IsNullOrEmpty(path) ? "/" : path;
        return p.Length > 1 ? p.TrimEnd('/') : p;
    }
}
