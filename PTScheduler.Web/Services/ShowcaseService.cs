using PTScheduler.Application.Demo;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;

namespace PTScheduler.Web.Services;

/// <summary>
/// Wygląd pokazowy konta testowego (publiczne demo, prezentacje): Portal przysyła nazwę, kolory, logo, ikonę, tło logowania
/// i szablon strony — tu zapisujemy je tak, jakby trener ustawił je sam w Wyglądzie i na Stronie. Wywołuje tylko Portal
/// (POST /internal/demo/showcase z sekretem instancji) i tylko dla kont oznaczonych jako testowe.
/// </summary>
public sealed class ShowcaseService(IBrandingService branding, ISiteContentService site, ILogger<ShowcaseService> logger)
{
    /// <summary>Największy obraz w poleceniu (logo, ikona, tło) — po zdekodowaniu.</summary>
    public const int MaxImageBytes = 6 * 1024 * 1024;

    public async Task<(bool Ok, string Message)> ApplyAsync(ShowcaseDto dto)
    {
        var name = (dto.CompanyName ?? "").Trim();
        if (name.Length is < 2 or > 80) return (false, "Nazwa studia musi mieć 2–80 znaków.");

        var current = await branding.GetAsync();
        await branding.SaveAsync(new SaveBrandingDto
        {
            CompanyName = name,
            ThemeName = string.IsNullOrWhiteSpace(dto.ThemeName) ? current.ThemeName : dto.ThemeName.Trim(),
            ThemeMode = dto.ThemeMode is "light" or "dark" or "system" ? dto.ThemeMode : "light",
            PwaShortName = Clip(dto.PwaShortName, 24),
            PwaBannerEnabled = true,
            PwaBannerTitle = Clip(dto.PwaBannerTitle, 80),
            PwaBannerBody = Clip(dto.PwaBannerBody, 200),
            PwaBannerButton = "Zainstaluj",
            LoginTitle = Clip(dto.LoginTitle, 80),
            LoginSubtitle = Clip(dto.LoginSubtitle, 200),
        });

        var changed = new List<string> { "nazwa i kolory" };
        if (Decode(dto.LogoPngBase64) is { } logo) { await branding.UploadLogoAsync(new MemoryStream(logo), "logo.png"); changed.Add("logo"); }
        if (Decode(dto.IconPngBase64) is { } icon)
        {
            await branding.UploadFaviconAsync(new MemoryStream(icon), "favicon.png");
            await branding.UploadPwaIconAsync(new MemoryStream(icon), "pwa-icon.png");
            changed.Add("ikona");
        }
        if (Decode(dto.LoginBackgroundJpegBase64) is { } bg) { await branding.UploadLoginBackgroundAsync(new MemoryStream(bg), "login-bg.jpg"); changed.Add("tło logowania"); }
        else await branding.DeleteLoginBackgroundAsync();

        if (!string.IsNullOrWhiteSpace(dto.SiteTemplate) && SiteWidgets.Templates.Any(t => t.Key == dto.SiteTemplate))
        {
            var content = SiteWidgets.BuildTemplate(dto.SiteTemplate);
            SiteWidgets.Personalize(content, dto.ContactEmail, dto.ContactPhone);
            content.SeoDescription = $"{name} — treningi, wolne terminy i zapisy online.";
            await site.SaveAsync(content);
            await site.DiscardDraftAsync();
            changed.Add("strona główna");
        }
        logger.LogInformation("Wygląd pokazowy: {Name} ({Changed}).", name, string.Join(", ", changed));
        return (true, "Ustawiono wygląd pokazowy: " + string.Join(", ", changed) + ".");
    }

    private static byte[]? Decode(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64) || base64.Length > MaxImageBytes * 4 / 3 + 16) return null;
        try
        {
            var bytes = Convert.FromBase64String(base64);
            // Tylko PNG albo JPEG (po nagłówku) — nic innego nie trafia do katalogu wyglądu.
            var png = bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == (byte)'P';
            var jpg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8;
            return png || jpg ? bytes : null;
        }
        catch (FormatException) { return null; }
    }

    private static string? Clip(string? s, int max) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();
}
