namespace PTScheduler.Application.Demo;

/// <summary>
/// „Ustawienia fabryczne” konta testowego (POST /internal/demo/showcase): wygląd pokazowy przygotowany w Portalu —
/// nazwa studia, kolory, logo, ikona aplikacji, tło logowania i strona główna z szablonu. Obrazy przychodzą jako PNG/JPEG w base64.
/// </summary>
public sealed class ShowcaseDto
{
    public string CompanyName { get; set; } = "";
    public string ThemeName { get; set; } = "indigo";
    public string ThemeMode { get; set; } = "light";
    public string? PwaShortName { get; set; }
    public string? PwaBannerTitle { get; set; }
    public string? PwaBannerBody { get; set; }
    public string? LoginTitle { get; set; }
    public string? LoginSubtitle { get; set; }
    /// <summary>Szablon strony głównej (SiteWidgets.Templates); pusty — strona bez zmian.</summary>
    public string? SiteTemplate { get; set; }
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public string? LogoPngBase64 { get; set; }
    public string? IconPngBase64 { get; set; }
    public string? LoginBackgroundJpegBase64 { get; set; }
}
