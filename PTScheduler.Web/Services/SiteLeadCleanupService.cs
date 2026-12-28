using PTScheduler.Application.Interfaces;

namespace PTScheduler.Web.Services;

/// <summary>Raz na dobę usuwa kontakty ze strony po terminie przechowywania (30 dni od załatwienia, najdłużej pół roku).</summary>
public sealed class SiteLeadCleanupService(IServiceScopeFactory scopeFactory, ILogger<SiteLeadCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(12), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var removed = await scope.ServiceProvider.GetRequiredService<ISiteLeadService>().CleanupAsync();
                if (removed > 0) logger.LogInformation("Kontakty ze strony po terminie: usunięto {Count}.", removed);
            }
            catch (Exception ex) { logger.LogError(ex, "Porządkowanie kontaktów ze strony nie wyszło."); }
            await Task.Delay(TimeSpan.FromHours(24), ct);
        }
    }
}
