using PTScheduler.Application.Interfaces;

namespace PTScheduler.Web.Services;

/// <summary>Co minutę zapisuje dzienne sumy licznika strony (i przy zamykaniu aplikacji), raz na dobę usuwa bardzo stare.</summary>
public sealed class SiteStatsFlushService(ISiteStatsService stats, ILogger<SiteStatsFlushService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        for (var minute = 1; !ct.IsCancellationRequested; minute++)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), ct);
            await stats.FlushAsync();
            if (minute % 1440 != 20) continue;
            try { await stats.CleanupAsync(); }
            catch (Exception ex) { logger.LogWarning(ex, "Licznik strony: porządkowanie nie wyszło."); }
        }
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        await stats.FlushAsync();
    }
}
