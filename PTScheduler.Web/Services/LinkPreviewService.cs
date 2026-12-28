using PTScheduler.Application.Branding;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Site;
using PTScheduler.Infrastructure.Services.Photos;

namespace PTScheduler.Web.Services;

/// <summary>Podgląd linku do strony trenera: tytuł, opis i obrazek (/podglad.jpg) z aktualnej, opublikowanej treści.</summary>
public sealed class LinkPreviewService(IBrandingService branding, ISiteContentService content, IWebRootPathProvider webRoot, ILogger<LinkPreviewService> logger)
{
    public const string ImagePath = "/podglad.jpg";

    private static readonly Lock Gate = new();
    private static (string Key, byte[]? Jpeg) _cache = ("", null);

    /// <param name="Image">Ścieżka obrazka z wersją — komunikatory pamiętają obrazek po adresie, więc zmiana treści zmienia adres.</param>
    public sealed record Info(string Company, string Title, string Description, string Image);

    public async Task<Info> GetAsync()
    {
        var (company, preview, version) = await LoadAsync();
        return new(company, preview.Title, preview.Description, $"{ImagePath}?v={version}");
    }

    public async Task<byte[]?> ImageAsync()
    {
        var (_, preview, version) = await LoadAsync();
        lock (Gate) if (_cache.Key == version) return _cache.Jpeg;
        byte[]? jpeg = null;
        try { jpeg = LinkPreviewRenderer.Render(preview.Art, Read(preview.Art.LogoPath), Read(preview.Art.PhotoPath)); }
        catch (Exception ex) { logger.LogWarning(ex, "Obrazek podglądu linku się nie narysował."); }
        lock (Gate) _cache = (version, jpeg);
        return jpeg;
    }

    private async Task<(string Company, LinkPreview Preview, string Version)> LoadAsync()
    {
        var brand = await branding.GetAsync();
        var company = string.IsNullOrWhiteSpace(brand.CompanyName) ? "Hantly" : brand.CompanyName.Trim();
        var preview = LinkPreview.Build(await content.GetAsync(), company, brand.LogoPath, BrandPalette.Primary(brand.ThemeName));
        // Podmienione zdjęcie albo logo pod tą samą nazwą pliku też daje nowy adres.
        return (company, preview, preview.Version(Stamp(preview.Art.LogoPath) + "|" + Stamp(preview.Art.PhotoPath)));
    }

    /// <summary>Tylko pliki z naszego katalogu grafik; obrazów z obcych adresów serwer nie pobiera.</summary>
    private string? Local(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("/branding/", StringComparison.Ordinal)) return null;
        var root = Path.GetFullPath(Path.Combine(webRoot.WebRootPath, "branding")) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(webRoot.WebRootPath, path.Split('?')[0].TrimStart('/')));
        return full.StartsWith(root, StringComparison.Ordinal) && File.Exists(full) ? full : null;
    }

    private string Stamp(string? path) => Local(path) is { } full ? File.GetLastWriteTimeUtc(full).Ticks.ToString() : "";
    private byte[]? Read(string? path) => Local(path) is { } full ? File.ReadAllBytes(full) : null;
}
