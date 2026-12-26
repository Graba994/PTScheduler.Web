using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Konta „ciche”: oznaczone jako testowe i to, na którym działa publiczne demo. Nie wysyłają administratorowi e-maili
/// (awarie, fale błędów, zgłoszenia, nowy trener, zaległe rachunki), nie dostają rachunków i nie liczą się w raportach.
/// Zdarzenia zapisują się dalej w historii instancji — po prostu bez powiadomień.
/// </summary>
public static class QuietTenants
{
    public static bool Is(Tenant t, int? demoTenantId) => t.IsTestAccount || (demoTenantId is int d && t.Id == d);

    public static async Task<int?> DemoIdAsync(SiteSettingsService settings) =>
        int.TryParse(await settings.GetAsync(SiteSettingsService.Keys.DemoTenantId), out var id) ? id : null;

    public static async Task<HashSet<int>> IdsAsync(PortalDbContext db, SiteSettingsService settings, CancellationToken ct = default)
    {
        var demo = await DemoIdAsync(settings);
        var ids = await db.Tenants.AsNoTracking().Where(t => t.IsTestAccount || (demo != null && t.Id == demo)).Select(t => t.Id).ToListAsync(ct);
        return [.. ids];
    }

    public static async Task<bool> IsQuietAsync(PortalDbContext db, SiteSettingsService settings, int? tenantId, CancellationToken ct = default)
    {
        if (tenantId is not int id) return false;
        var demo = await DemoIdAsync(settings);
        return id == demo || await db.Tenants.AnyAsync(t => t.Id == id && t.IsTestAccount, ct);
    }
}
