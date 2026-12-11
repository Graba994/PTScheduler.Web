using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Dane do paska statusu nad panelem — „jak na pasku telefonu”: czy instancje działają,
/// co czeka na decyzję, czy jest aktualizacja, stan kopii, dzisiejsze wpłaty i bezpieczeństwo.
/// Wynik trzymamy 30 s, żeby pasek na każdej karcie przeglądarki nie odpytywał bazy co chwilę.
/// </summary>
public class PanelStatusService(
    IDbContextFactory<PortalDbContext> dbFactory,
    DockerService docker,
    UpdateNotifier updates,
    IServiceScopeFactory scopes,
    ILogger<PanelStatusService> logger)
{
    public sealed record Snapshot(
        int ActiveTenants,
        int DownTenants,
        int PendingRegistrations,
        int PendingOrders,
        bool UpdateAvailable,
        string? UpdateCommit,
        DateTime? LastBackupAt,
        bool LastBackupFailed,
        bool BackupRunning,
        decimal PaidToday,
        int PaymentsFailedToday,
        int FailedLogins24h,
        bool DockerReachable,
        int ContainersRunning,
        int ContainersTotal,
        DateTime TakenAt,
        AiHealth? Ai = null);

    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Snapshot? _cached;

    /// <summary>Po wymuszonym odświeżeniu (np. „Oznacz jako sprawdzone”) — pasek przerysowuje się od razu.</summary>
    public event Action<Snapshot>? Changed;

    public async Task<Snapshot> GetAsync(bool refresh = false)
    {
        if (!refresh && _cached is { } c && DateTime.UtcNow - c.TakenAt < CacheFor) return c;
        await _lock.WaitAsync();
        try
        {
            if (!refresh && _cached is { } c2 && DateTime.UtcNow - c2.TakenAt < CacheFor) return c2;
            _cached = await BuildAsync();
            if (refresh) Changed?.Invoke(_cached);
            return _cached;
        }
        finally { _lock.Release(); }
    }

    /// <summary>Północ dziś w Polsce (kontener zwykle działa w UTC).</summary>
    private static DateTime StartOfTodayUtc(DateTime utcNow)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw"); }
        catch { tz = TimeZoneInfo.Local; }
        var localMidnight = TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz).Date;
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localMidnight, DateTimeKind.Unspecified), tz);
    }

    private async Task<Snapshot> BuildAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = DateTime.UtcNow;
        var todayUtc = StartOfTodayUtc(now);

        var active = await db.Tenants.CountAsync(t => t.Status == TenantStatus.Active);
        var down = await db.Tenants.CountAsync(t => t.Status == TenantStatus.Active && t.IsHealthy == false);
        var pendingRegs = await db.Tenants.CountAsync(t => t.Status == TenantStatus.Pending);
        var pendingOrders = await db.ServiceOrders.CountAsync(o => o.Status == ServiceOrderStatus.Pending);

        var lastBackup = await db.BackupEntries.AsNoTracking()
            .Where(b => b.Status != BackupStatus.Running)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new { b.CreatedAt, b.Status })
            .FirstOrDefaultAsync();
        var lastGoodBackup = await db.BackupEntries.AsNoTracking()
            .Where(b => b.Status == BackupStatus.Completed)
            .MaxAsync(b => (DateTime?)b.CreatedAt);
        var backupRunning = await db.BackupEntries.AnyAsync(b => b.Status == BackupStatus.Running && b.CreatedAt > now.AddHours(-3));

        var paidToday = await db.PaymentRecords
            .Where(p => p.Status == PaymentRecordStatus.Paid && p.CreatedAt >= todayUtc)
            .SumAsync(p => (decimal?)p.Amount) ?? 0m;
        var failedToday = await db.PaymentRecords.CountAsync(p => p.Status == PaymentRecordStatus.Failed && p.CreatedAt >= todayUtc);
        // Nieudane logowania z 24 h, ale tylko po ostatnim „Oznacz jako sprawdzone”.
        var failedSince = now.AddHours(-24);
        var ack = await db.SiteSettings.AsNoTracking().Where(s => s.Key == SiteSettingsService.Keys.LoginFailuresAckAt).Select(s => s.Value).FirstOrDefaultAsync();
        if (DateTime.TryParse(ack, null, System.Globalization.DateTimeStyles.RoundtripKind, out var ackAt) && ackAt.ToUniversalTime() > failedSince)
            failedSince = ackAt.ToUniversalTime();
        var failedLogins = await db.LoginLogs.CountAsync(l => !l.Success && l.CreatedAt >= failedSince);

        bool dockerOk = false;
        int running = 0, total = 0;
        try
        {
            var sys = await docker.GetSystemInfoAsync().WaitAsync(TimeSpan.FromSeconds(4));
            (dockerOk, running, total) = (true, sys.RunningContainers, sys.TotalContainers);
        }
        catch (Exception ex) { logger.LogDebug(ex, "Pasek statusu: Docker niedostępny."); }

        // AI: awaria jest „cicha” (funkcje mają teksty zapasowe), więc pokazujemy ją na pasku.
        AiHealth? aiHealth = null;
        try
        {
            using var scope = scopes.CreateScope();
            aiHealth = await scope.ServiceProvider.GetRequiredService<AiHealthService>().GetAsync();
        }
        catch (Exception ex) { logger.LogDebug(ex, "Pasek statusu: nie udało się sprawdzić AI."); }

        return new Snapshot(active, down, pendingRegs, pendingOrders, updates.UpgradeAvailable, updates.RemoteCommitShort,
            lastGoodBackup, lastBackup?.Status == BackupStatus.Failed, backupRunning,
            paidToday, failedToday, failedLogins, dockerOk, running, total, now, aiHealth);
    }
}
