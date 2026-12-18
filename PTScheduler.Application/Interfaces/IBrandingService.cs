using PTScheduler.Application.DTOs;

namespace PTScheduler.Application.Interfaces;

public interface IBrandingService
{
    Task<AppBrandingDto> GetAsync();
    Task SaveAsync(SaveBrandingDto dto);
    Task<string> UploadLogoAsync(Stream stream, string fileName);
    Task<string> UploadFaviconAsync(Stream stream, string fileName);
    Task<string> UploadPwaIconAsync(Stream stream, string fileName);
    Task<string> UploadLoginBackgroundAsync(Stream stream, string fileName);
    Task DeleteLogoAsync();
    Task DeleteFaviconAsync();
    Task DeletePwaIconAsync();
    Task DeleteLoginBackgroundAsync();

    /// <summary>Konfigurator startu: zmienia tylko nazwę studia i/lub kolor marki (null = bez zmian), resztę zostawia.</summary>
    async Task SetIdentityAsync(string? companyName, string? theme)
    {
        var b = await GetAsync();
        await SaveAsync(new SaveBrandingDto
        {
            ThemeName = theme ?? b.ThemeName,
            ThemeMode = b.ThemeMode,
            CompanyName = string.IsNullOrWhiteSpace(companyName) ? b.CompanyName : companyName.Trim(),
            PwaShortName = b.PwaShortName,
            PwaBannerEnabled = b.PwaBannerEnabled,
            PwaBannerTitle = b.PwaBannerTitle,
            PwaBannerBody = b.PwaBannerBody,
            PwaBannerButton = b.PwaBannerButton,
            LoginTitle = b.LoginTitle,
            LoginSubtitle = b.LoginSubtitle,
        });
    }
}
