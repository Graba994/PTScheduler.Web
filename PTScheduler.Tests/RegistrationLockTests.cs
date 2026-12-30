using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PTScheduler.Portal.Components.Pages;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Services;
using Xunit;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Tests;

public class RegistrationLockTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private static RegistrationLockService.LockState At(DateTime now, bool on, DateTime? from = null, DateTime? opens = null) =>
        RegistrationLockService.Evaluate(new Dictionary<string, string>
        {
            [K.RegistrationClosed] = on ? "true" : "false",
            [K.RegistrationClosedFrom] = from?.ToString("o") ?? "",
            [K.RegistrationOpenAt] = opens?.ToString("o") ?? "",
        }, now);

    [Fact]
    public void Closed_only_inside_the_window()
    {
        At(Now, on: false).Closed.Should().BeFalse();
        At(Now, on: true).Closed.Should().BeTrue("bez dat — zamknięte do odwołania");
        At(Now, on: true, opens: Now.AddDays(7)).Closed.Should().BeTrue();
        At(Now, on: true, opens: Now.AddMinutes(-1)).Closed.Should().BeFalse("po godzinie otwarcia zapisy ruszają same");
        var scheduled = At(Now, on: true, from: Now.AddDays(1), opens: Now.AddDays(8));
        scheduled.Closed.Should().BeFalse();
        scheduled.Scheduled.Should().BeTrue();
        At(Now.AddDays(2), on: true, from: Now.AddDays(1), opens: Now.AddDays(8)).Closed.Should().BeTrue();
    }

    [Fact]
    public void Defaults_allow_invites_and_waitlist_with_friendly_texts()
    {
        var s = At(Now, on: true);
        s.AllowInvites.Should().BeTrue();
        s.Waitlist.Should().BeTrue();
        s.Title.Should().Be(RegistrationLockService.DefaultTitle);
    }

    [Fact]
    public void Countdown_parts_and_polish_time()
    {
        RegistrationLockService.Left(Now.AddDays(2).AddHours(3).AddMinutes(4).AddSeconds(5), Now).Should().Be((2, 3, 4, 5));
        RegistrationLockService.Left(Now.AddDays(-1), Now).Should().Be((0, 0, 0, 0));
        var local = new DateTime(2027, 1, 15, 12, 0, 0);
        RegistrationLockService.ToPoland(RegistrationLockService.FromPoland(local)).Should().Be(local);
        RegistrationLockService.FromPoland(local).Hour.Should().Be(11, "zimą Polska to UTC+1");
    }

    [Fact]
    public void Mascot_wears_a_seasonal_accessory()
    {
        LaunchPage.SeasonAccessory(new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc)).Should().Be("santa");
        LaunchPage.SeasonAccessory(new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc)).Should().Be("party");
        LaunchPage.SeasonAccessory(new DateTime(2027, 2, 12, 12, 0, 0, DateTimeKind.Utc)).Should().Be("hearts");
        LaunchPage.SeasonAccessory(new DateTime(2027, 5, 12, 12, 0, 0, DateTimeKind.Utc)).Should().Be("none");
    }

    [Fact]
    public async Task Waitlist_accepts_each_address_once_and_respects_switches()
    {
        var (svc, db, settings) = await BuildAsync();
        (await svc.JoinAsync("Ola.Fit@Example.com", "insta1")).Should().Be(RegistrationLockService.JoinResult.Added);
        (await svc.JoinAsync("ola.fit@example.com", null)).Should().Be(RegistrationLockService.JoinResult.Already);
        (await svc.JoinAsync("nie-email", null)).Should().Be(RegistrationLockService.JoinResult.Invalid);
        (await svc.JoinAsync("x@mailinator.com", null)).Should().Be(RegistrationLockService.JoinResult.Invalid);
        await using (var ctx = await db.CreateDbContextAsync())
        {
            var row = await ctx.LaunchSignups.SingleAsync();
            row.Email.Should().Be("ola.fit@example.com");
            row.Source.Should().Be("insta1");
        }
        (await svc.CsvAsync()).Should().Contain("ola.fit@example.com;").And.Contain(";insta1;");

        await settings.SetAsync(K.RegistrationWaitlist, "false");
        (await svc.JoinAsync("nowa@example.com", null)).Should().Be(RegistrationLockService.JoinResult.Closed);
        (await svc.WaitlistAsync()).Waiting.Should().Be(1);
        (await svc.ClearAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Public_publish_is_blocked_while_closed_but_invites_can_pass()
    {
        var (svc, _, settings) = await BuildAsync();
        (await svc.AllowsPublicAsync(false)).Should().BeTrue();
        await svc.SaveAsync(true, null, DateTime.UtcNow.AddDays(3), null, null, allowInvites: true, waitlist: true);
        (await svc.AllowsPublicAsync(false)).Should().BeFalse();
        (await svc.AllowsPublicAsync(true)).Should().BeTrue();
        await settings.SetAsync(K.RegistrationClosedInvites, "false");
        (await svc.AllowsPublicAsync(true)).Should().BeFalse();
        await svc.SaveAsync(true, null, DateTime.UtcNow.AddMinutes(-5), null, null, true, true);
        (await svc.AllowsPublicAsync(false)).Should().BeTrue("termin otwarcia minął");
    }

    private static async Task<(RegistrationLockService Svc, IDbContextFactory<PortalDbContext> Db, SiteSettingsService Settings)> BuildAsync()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<IDbContextFactory<PortalDbContext>>();
        await using (var ctx = await db.CreateDbContextAsync()) await ctx.Database.EnsureCreatedAsync();
        var settings = sp.GetRequiredService<SiteSettingsService>();
        var svc = new RegistrationLockService(db, settings, new EmailService(settings, NullLogger<EmailService>.Instance),
            sp.GetRequiredService<IConfiguration>(), NullLogger<RegistrationLockService>.Instance);
        return (svc, db, settings);
    }
}
