using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Demo i konta testowe nie piszą do administratora, nie dostają rachunków i nie liczą się w raportach.</summary>
public class QuietTenantsTests
{
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<TenantMailRelay>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Test_accounts_and_the_demo_tenant_are_quiet()
    {
        using var sp = Build();
        await using var db = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();
        db.Tenants.AddRange(
            new Tenant { Id = 1, Slug = "real", CompanyName = "Prawdziwe studio", OwnerEmail = "a@x.pl" },
            new Tenant { Id = 2, Slug = "test", CompanyName = "Testowe", OwnerEmail = "b@x.pl", IsTestAccount = true },
            new Tenant { Id = 3, Slug = "demo", CompanyName = "Forma Studio", OwnerEmail = "c@x.pl" });
        await db.SaveChangesAsync();
        var settings = sp.GetRequiredService<SiteSettingsService>();

        (await QuietTenants.IdsAsync(db, settings)).Should().BeEquivalentTo([2]);

        await settings.SetAsync(SiteSettingsService.Keys.DemoTenantId, "3");
        (await QuietTenants.IdsAsync(db, settings)).Should().BeEquivalentTo([2, 3]);
        (await QuietTenants.IsQuietAsync(db, settings, 3)).Should().BeTrue();
        (await QuietTenants.IsQuietAsync(db, settings, 1)).Should().BeFalse();
        (await QuietTenants.IsQuietAsync(db, settings, null)).Should().BeFalse();
        QuietTenants.Is(new Tenant { Id = 1 }, 3).Should().BeFalse();
        QuietTenants.Is(new Tenant { Id = 3 }, 3).Should().BeTrue();
    }

    [Fact]
    public async Task Test_account_instance_mail_is_dropped_without_sending_or_counting()
    {
        using var sp = Build();
        await using var db = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();
        var demo = new Tenant { Id = 5, Slug = "demo", CompanyName = "Forma Studio", OwnerEmail = "admin@x.pl" };
        var test = new Tenant { Id = 6, Slug = "test", CompanyName = "Testowe", OwnerEmail = "admin@x.pl", IsTestAccount = true };
        db.Tenants.AddRange(demo, test);
        await db.SaveChangesAsync();
        var settings = sp.GetRequiredService<SiteSettingsService>();
        await settings.SetAsync(SiteSettingsService.Keys.SmtpHost, "smtp.invalid");
        await settings.SetAsync(SiteSettingsService.Keys.DemoTenantId, "5");
        var relay = sp.GetRequiredService<TenantMailRelay>();
        var mail = new MailRelayRequest("admin@x.pl", null, "Podsumowanie dnia", "<p>3 treningi</p>", null, null);

        (await relay.SendAsync(demo, mail)).Should().Be((200, (string?)null));
        (await relay.SendAsync(test, mail)).Should().Be((200, (string?)null));
        (await relay.SentTodayAsync(5)).Should().Be(0, "nic nie zostało wysłane");
        (await relay.SentTodayAsync(6)).Should().Be(0);
        (await relay.SendAsync(test, mail with { To = "zły adres" })).Status.Should().Be(400, "zła wiadomość nadal jest odrzucana");
    }
}
