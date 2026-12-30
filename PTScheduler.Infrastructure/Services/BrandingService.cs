using Microsoft.EntityFrameworkCore;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Entities;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

public class BrandingService(IDbContextFactory<ApplicationDbContext> dbFactory, IWebRootPathProvider webRoot) : IBrandingService
{
    public async Task<AppBrandingDto> GetAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var b = await db.AppBrandings.FirstOrDefaultAsync();
        if (b is null)
        {
            b = new AppBranding();
            db.AppBrandings.Add(b);
            await db.SaveChangesAsync();
        }
        return Map(b);
    }

    public async Task SaveAsync(SaveBrandingDto dto)
    {
        await using var db = dbFactory.CreateDbContext();
        var b = await db.AppBrandings.FirstOrDefaultAsync() ?? new AppBranding();
        b.ThemeName = NormalizeAccent(dto.ThemeName);
        b.ThemeMode = dto.ThemeMode is "light" or "dark" or "system" ? dto.ThemeMode : "light";
        b.CompanyName = dto.CompanyName;
        b.PwaShortName = string.IsNullOrWhiteSpace(dto.PwaShortName) ? null : dto.PwaShortName.Trim();
        b.PwaBannerEnabled = dto.PwaBannerEnabled;
        b.PwaBannerTitle = string.IsNullOrWhiteSpace(dto.PwaBannerTitle) ? null : dto.PwaBannerTitle.Trim();
        b.PwaBannerBody = string.IsNullOrWhiteSpace(dto.PwaBannerBody) ? null : dto.PwaBannerBody.Trim();
        b.PwaBannerButton = string.IsNullOrWhiteSpace(dto.PwaBannerButton) ? null : dto.PwaBannerButton.Trim();
        b.LoginTitle = string.IsNullOrWhiteSpace(dto.LoginTitle) ? null : dto.LoginTitle.Trim();
        b.LoginSubtitle = string.IsNullOrWhiteSpace(dto.LoginSubtitle) ? null : dto.LoginSubtitle.Trim();
        if (!db.AppBrandings.Local.Contains(b))
            db.AppBrandings.Add(b);
        await db.SaveChangesAsync();
    }

    private static string NormalizeAccent(string name) => PTScheduler.Application.Branding.BrandPalette.Normalize(name);

    public async Task<string> UploadLogoAsync(Stream stream, string fileName)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        var dir = Path.Combine(webRoot.WebRootPath, "branding");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, OriginalLogo + ".*")) File.Delete(old);

        // Jednolite tło (np. białe z JPG) usuwamy od razu — logo ładnie leży na kolorze marki.
        // Oryginał zostaje obok, żeby jednym kliknięciem przywrócić tło.
        string path;
        if (!fileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && Photos.LogoBackgroundRemover.TryRemove(bytes) is { } clean)
        {
            await File.WriteAllBytesAsync(Path.Combine(dir, OriginalLogo + Path.GetExtension(fileName).ToLowerInvariant()), bytes);
            path = await SaveFileAsync(new MemoryStream(clean), "logo.png", "logo");
            bytes = clean;
        }
        else path = await SaveFileAsync(new MemoryStream(bytes), fileName, "logo");

        await using var db = dbFactory.CreateDbContext();
        await UpdatePath(db, b => b.LogoPath = path);
        await IconsFromLogoAsync(db, bytes, path);
        return path;
    }

    private const string OriginalLogo = "logo-original";

    /// <summary>Czy przy wgraniu usunięto tło logo (jest oryginał do przywrócenia).</summary>
    public bool LogoBackgroundRemoved =>
        Directory.Exists(Path.Combine(webRoot.WebRootPath, "branding"))
        && Directory.GetFiles(Path.Combine(webRoot.WebRootPath, "branding"), OriginalLogo + ".*").Length > 0;

    /// <summary>Usuwa jednolite tło z obecnego logo (np. wgranego przed tą funkcją). Null = nie ma czego usunąć.</summary>
    public async Task<string?> RemoveLogoBackgroundAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var b = await db.AppBrandings.FirstOrDefaultAsync();
        if (string.IsNullOrEmpty(b?.LogoPath) || b.LogoPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return null;
        var full = Path.Combine(webRoot.WebRootPath, b.LogoPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full)) return null;
        var bytes = await File.ReadAllBytesAsync(full);
        if (Photos.LogoBackgroundRemover.TryRemove(bytes) is not { } clean) return null;
        var dir = Path.Combine(webRoot.WebRootPath, "branding");
        foreach (var old in Directory.GetFiles(dir, OriginalLogo + ".*")) File.Delete(old);
        await File.WriteAllBytesAsync(Path.Combine(dir, OriginalLogo + Path.GetExtension(full).ToLowerInvariant()), bytes);
        var path = await SaveFileAsync(new MemoryStream(clean), "logo.png", "logo");
        b.LogoPath = path;
        await db.SaveChangesAsync();
        await IconsFromLogoAsync(db, clean, path);
        return path;
    }

    /// <summary>Przywraca logo z tłem (oryginał z wgrania); ikony z logo robią się od nowa.</summary>
    public async Task<string?> RestoreLogoBackgroundAsync()
    {
        var dir = Path.Combine(webRoot.WebRootPath, "branding");
        var original = Directory.Exists(dir) ? Directory.GetFiles(dir, OriginalLogo + ".*").FirstOrDefault() : null;
        if (original is null) return null;
        var bytes = await File.ReadAllBytesAsync(original);
        var path = await SaveFileAsync(new MemoryStream(bytes), Path.GetFileName(original), "logo");
        File.Delete(original);
        await using var db = dbFactory.CreateDbContext();
        await UpdatePath(db, b => b.LogoPath = path);
        await IconsFromLogoAsync(db, bytes, path);
        return path;
    }

    // ── Ikony z logo ──
    // Trener wgrywa jedno logo, a favikona i ikona aplikacji na telefonie robią się same. Ikony zrobione automatycznie
    // poznajemy po nazwie (favicon-auto.*) i znaczniku pwa-icon.auto — tylko je odświeżamy przy nowym logo.
    // Ikony wgrane ręcznie na stronie „Wygląd” zostają nietknięte. Ekran logowania od zawsze pokazuje logo.
    private const string AutoFavicon = "favicon-auto";
    private const string AutoPwaMarker = "pwa-icon.auto";

    private bool PwaIsAuto => File.Exists(Path.Combine(webRoot.WebRootPath, "branding", AutoPwaMarker));
    private static bool FaviconIsAuto(string? path) => path?.Contains("/" + AutoFavicon + ".", StringComparison.Ordinal) == true;

    private async Task IconsFromLogoAsync(ApplicationDbContext db, byte[] logo, string logoPath)
    {
        var b = await db.AppBrandings.FirstOrDefaultAsync();
        if (b is null) return;
        var dir = Path.Combine(webRoot.WebRootPath, "branding");
        Directory.CreateDirectory(dir);
        var brand = PTScheduler.Application.Branding.BrandPalette.Primary(b.ThemeName);
        var svg = logoPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(b.FaviconPath) || FaviconIsAuto(b.FaviconPath))
        {
            foreach (var old in Directory.GetFiles(dir, AutoFavicon + ".*")) File.Delete(old);
            if (svg)
            {
                // Przeglądarki pokazują favikonę SVG — wystarczy kopia logo.
                await File.WriteAllBytesAsync(Path.Combine(dir, AutoFavicon + ".svg"), logo);
                b.FaviconPath = $"/branding/{AutoFavicon}.svg";
            }
            else if (Photos.PwaIconRenderer.RenderLogoIcon(logo, 64, brand, 0) is { } fav)
            {
                await File.WriteAllBytesAsync(Path.Combine(dir, AutoFavicon + ".png"), fav);
                b.FaviconPath = $"/branding/{AutoFavicon}.png";
            }
        }

        if (!svg && (string.IsNullOrEmpty(b.PwaIconPath) || PwaIsAuto)
            && Photos.PwaIconRenderer.RenderLogoIcon(logo, 512, brand, .14f) is { } p512
            && Photos.PwaIconRenderer.RenderLogoIcon(logo, 192, brand, .14f) is { } p192)
        {
            foreach (var old in Directory.GetFiles(dir, "pwa-icon*")) File.Delete(old);
            await File.WriteAllBytesAsync(Path.Combine(dir, "pwa-icon.png"), p512);
            await File.WriteAllBytesAsync(Path.Combine(dir, "pwa-icon-192.png"), p192);
            await File.WriteAllTextAsync(Path.Combine(dir, AutoPwaMarker), "Ikona zrobiona automatycznie z logo.");
            b.PwaIconPath = "/branding/pwa-icon.png";
        }
        await db.SaveChangesAsync();
    }

    public async Task<string> UploadFaviconAsync(Stream stream, string fileName)
    {
        var path = await SaveFileAsync(stream, fileName, "favicon");
        await using var db = dbFactory.CreateDbContext();
        await UpdatePath(db, b => b.FaviconPath = path);
        return path;
    }

    public async Task<string> UploadPwaIconAsync(Stream stream, string fileName)
    {
        // Obraz rastrowy przeskalowujemy do prawdziwych 512×512 i 192×192 (wymóg instalacji w Chrome);
        // SVG i inne formaty zapisujemy bez zmian.
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        var bytes = buffer.ToArray();

        string path;
        var png512 = Services.Photos.PwaIconRenderer.RenderSquarePng(bytes, 512);
        var png192 = png512 is null ? null : Services.Photos.PwaIconRenderer.RenderSquarePng(bytes, 192);
        if (png512 is not null && png192 is not null)
        {
            var dir = Path.Combine(webRoot.WebRootPath, "branding");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "pwa-icon*"))
                File.Delete(old); // także znacznik „auto” — ręczna ikona nie jest już podmieniana przy zmianie logo
            await File.WriteAllBytesAsync(Path.Combine(dir, "pwa-icon.png"), png512);
            await File.WriteAllBytesAsync(Path.Combine(dir, "pwa-icon-192.png"), png192);
            path = "/branding/pwa-icon.png";
        }
        else
        {
            var old192 = Path.Combine(webRoot.WebRootPath, "branding", "pwa-icon-192.png");
            if (File.Exists(old192)) File.Delete(old192);
            var marker = Path.Combine(webRoot.WebRootPath, "branding", AutoPwaMarker);
            if (File.Exists(marker)) File.Delete(marker);
            path = await SaveFileAsync(new MemoryStream(bytes), fileName, "pwa-icon");
        }
        await using var db = dbFactory.CreateDbContext();
        await UpdatePath(db, b => b.PwaIconPath = path);
        return path;
    }

    public async Task<string> UploadLoginBackgroundAsync(Stream stream, string fileName)
    {
        var path = await SaveFileAsync(stream, fileName, "login-bg");
        await using var db = dbFactory.CreateDbContext();
        await UpdatePath(db, b => b.LoginBackgroundPath = path);
        return path;
    }

    public async Task DeleteLoginBackgroundAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var b = await db.AppBrandings.FirstOrDefaultAsync();
        if (b is null) return;
        DeleteFile(b.LoginBackgroundPath);
        b.LoginBackgroundPath = null;
        await db.SaveChangesAsync();
    }

    public async Task DeleteLogoAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var b = await db.AppBrandings.FirstOrDefaultAsync();
        if (b is null) return;
        DeleteFile(b.LogoPath);
        b.LogoPath = null;
        var brandingDir = Path.Combine(webRoot.WebRootPath, "branding");
        if (Directory.Exists(brandingDir))
            foreach (var old in Directory.GetFiles(brandingDir, OriginalLogo + ".*")) File.Delete(old);
        // Ikony zrobione z tego logo znikają razem z nim (ręcznie wgrane zostają).
        if (FaviconIsAuto(b.FaviconPath)) { DeleteFile(b.FaviconPath); b.FaviconPath = null; }
        if (PwaIsAuto)
        {
            DeleteFile(b.PwaIconPath);
            DeleteFile("/branding/pwa-icon-192.png");
            DeleteFile("/branding/" + AutoPwaMarker);
            b.PwaIconPath = null;
        }
        await db.SaveChangesAsync();
    }

    public async Task DeleteFaviconAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var b = await db.AppBrandings.FirstOrDefaultAsync();
        if (b is null) return;
        DeleteFile(b.FaviconPath);
        b.FaviconPath = null;
        await db.SaveChangesAsync();
    }

    public async Task DeletePwaIconAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var b = await db.AppBrandings.FirstOrDefaultAsync();
        if (b is null) return;
        DeleteFile(b.PwaIconPath);
        DeleteFile("/branding/pwa-icon-192.png");
        DeleteFile("/branding/" + AutoPwaMarker);
        b.PwaIconPath = null;
        await db.SaveChangesAsync();
    }

    private static async Task UpdatePath(ApplicationDbContext db, Action<AppBranding> update)
    {
        var b = await db.AppBrandings.FirstOrDefaultAsync() ?? new AppBranding();
        update(b);
        if (!db.AppBrandings.Local.Contains(b)) db.AppBrandings.Add(b);
        await db.SaveChangesAsync();
    }

    private async Task<string> SaveFileAsync(Stream stream, string fileName, string prefix)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var dir = Path.Combine(webRoot.WebRootPath, "branding");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, $"{prefix}.*"))
            File.Delete(old);
        var filePath = Path.Combine(dir, $"{prefix}{ext}");
        await using var fs = File.Create(filePath);
        await stream.CopyToAsync(fs);
        return $"/branding/{prefix}{ext}";
    }

    private void DeleteFile(string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath)) return;
        var full = Path.Combine(webRoot.WebRootPath, relativePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(full)) File.Delete(full);
    }

    private AppBrandingDto Map(AppBranding b) => new()
    {
        ThemeName = b.ThemeName,
        ThemeMode = b.ThemeMode,
        CompanyName = b.CompanyName,
        LogoPath = ResolveFilePath(b.LogoPath),
        FaviconPath = ResolveFilePath(b.FaviconPath),
        PwaShortName = b.PwaShortName,
        PwaBannerEnabled = b.PwaBannerEnabled,
        PwaBannerTitle = b.PwaBannerTitle,
        PwaBannerBody = b.PwaBannerBody,
        PwaBannerButton = b.PwaBannerButton,
        PwaIconPath = ResolveFilePath(b.PwaIconPath),
        LoginTitle = b.LoginTitle,
        LoginSubtitle = b.LoginSubtitle,
        LoginBackgroundPath = ResolveFilePath(b.LoginBackgroundPath),
        SetupCompleted = b.SetupCompleted,
        SetupMode = b.SetupMode,
        SetupCompletedAt = b.SetupCompletedAt
    };

    private string? ResolveFilePath(string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath)) return null;
        var full = Path.Combine(webRoot.WebRootPath, relativePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(full) ? relativePath : null;
    }
}
