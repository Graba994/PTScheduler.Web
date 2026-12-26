namespace PTScheduler.Portal.Services;

/// <summary>
/// Panel admina jako aplikacja na telefonie i komputerze. Manifest dostaje tylko zalogowany admin
/// (osobny od manifestu strony publicznej), zakres to /panel — strona publiczna się w nim nie otwiera.
/// </summary>
public static class PanelPwa
{
    public const string ManifestPath = "/panel.webmanifest";
    public const string ThemeColor = "#120B24";

    /// <summary>Strony panelu: /panel i wszystko pod nim (nie np. /panelek).</summary>
    public static bool IsPanelPath(string? path) =>
        path is not null && (path.Equals("/panel", StringComparison.OrdinalIgnoreCase)
                             || path.StartsWith("/panel/", StringComparison.OrdinalIgnoreCase));

    public static object Manifest() => new
    {
        id = "/panel",
        name = "Hantly Panel",
        short_name = "Panel",
        description = "Panel administratora Hantly: trenerzy, płatności, marketing, kopie.",
        lang = "pl",
        start_url = "/panel?pwa=1",
        scope = "/panel",
        display = "standalone",
        background_color = ThemeColor,
        theme_color = ThemeColor,
        icons = new object[]
        {
            new { src = "/brand/panel-icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
            new { src = "/brand/panel-icon-512.png", sizes = "512x512", type = "image/png", purpose = "any" },
            new { src = "/brand/panel-icon-512.png", sizes = "512x512", type = "image/png", purpose = "maskable" },
            new { src = "/brand/panel-favicon.svg", sizes = "any", type = "image/svg+xml", purpose = "any" }
        },
        shortcuts = new object[]
        {
            new { name = "Trenerzy", url = "/panel/tenants", icons = new[] { new { src = "/brand/panel-icon-192.png", sizes = "192x192" } } },
            new { name = "Płatności", url = "/panel/orders", icons = new[] { new { src = "/brand/panel-icon-192.png", sizes = "192x192" } } },
            new { name = "Kopie zapasowe", url = "/panel/backups", icons = new[] { new { src = "/brand/panel-icon-192.png", sizes = "192x192" } } }
        }
    };
}
