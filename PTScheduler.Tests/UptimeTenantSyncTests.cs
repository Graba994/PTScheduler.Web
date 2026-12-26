using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Dostępność: monitor usuniętego trenera znika z listy razem z historią, zawieszony zostaje.</summary>
public class UptimeTenantSyncTests
{
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<CreditService>();
        services.AddScoped<UptimeService>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Destroyed_and_missing_tenants_lose_their_monitors_suspended_keep_them()
    {
        using var sp = Build();
        var factory = sp.GetRequiredService<IDbContextFactory<PortalDbContext>>();
        int active, suspended, destroyed;
        await using (var db = await factory.CreateDbContextAsync())
        {
            var a = new Tenant { Slug = "demo", Domain = "demo.hantly.pl", CompanyName = "Demo", Status = TenantStatus.Active };
            var s = new Tenant { Slug = "pauza", Domain = "pauza.hantly.pl", CompanyName = "Pauza", Status = TenantStatus.Suspended };
            var d = new Tenant { Slug = "test", Domain = "test.hantly.pl", CompanyName = "Test", Status = TenantStatus.Destroyed };
            db.Tenants.AddRange(a, s, d);
            await db.SaveChangesAsync();
            (active, suspended, destroyed) = (a.Id, s.Id, d.Id);
            foreach (var id in new[] { active, suspended, destroyed, 999 })
                db.UptimeMonitors.Add(new UptimeMonitor { TenantId = id, Name = $"t{id}", Url = $"https://t{id}/health" });
            await db.SaveChangesAsync();
            var gone = await db.UptimeMonitors.Where(m => m.TenantId == destroyed || m.TenantId == 999).Select(m => m.Id).ToListAsync();
            foreach (var mid in gone)
            {
                db.UptimeBeats.Add(new UptimeBeat { MonitorId = mid, At = DateTime.UtcNow, Up = true });
                db.UptimeIncidents.Add(new UptimeIncident { MonitorId = mid, StartedAt = DateTime.UtcNow });
            }
            await db.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
            await scope.ServiceProvider.GetRequiredService<UptimeService>().SyncTenantsAsync();

        await using var check = await factory.CreateDbContextAsync();
        (await check.UptimeMonitors.Where(m => m.TenantId != null).Select(m => m.TenantId).ToListAsync()).Should().BeEquivalentTo(new int?[] { active, suspended });
        (await check.UptimeBeats.CountAsync()).Should().Be(0);
        (await check.UptimeIncidents.CountAsync()).Should().Be(0);
    }
}
