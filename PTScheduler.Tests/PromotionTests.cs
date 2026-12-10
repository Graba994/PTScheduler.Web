using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Promocje abonamentu: stan, ceny, miejsca i rezerwacje z listy, przypisanie do trenera, koniec przy rezygnacji.</summary>
public class PromotionTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private static PricePromotion Founder(int seats = 30) => new()
    {
        Name = "Cena założycielska", Code = "ZALOZYCIEL", Kind = PromotionKind.PercentForever, Percent = 40, MaxSeats = seats,
        EndsAt = new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc), IsActive = true,
    };

    [Fact]
    public void State_FollowsSwitchDatesAndSeats()
    {
        var p = Founder();
        PromotionService.StateOf(p, 0, Now).Should().Be(PromotionService.State.Active);
        PromotionService.StateOf(p, 30, Now).Should().Be(PromotionService.State.SoldOut);
        PromotionService.StateOf(p, 0, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)).Should().Be(PromotionService.State.Ended);
        PromotionService.StateOf(new PricePromotion { IsActive = true, StartsAt = Now.AddDays(1) }, 0, Now).Should().Be(PromotionService.State.Scheduled);
        PromotionService.StateOf(new PricePromotion { IsActive = false }, 0, Now).Should().Be(PromotionService.State.Off);
        PromotionService.StateOf(new PricePromotion { IsActive = true, MaxSeats = 0 }, 999, Now).Should().Be(PromotionService.State.Active, "0 = bez limitu");
    }

    [Fact]
    public void Prices_OnlyForPaidPlansInPromotion()
    {
        var pro = new Plan { Id = "pro", MonthlyPrice = 119, YearlyPrice = 1190 };
        var free = new Plan { Id = "start", MonthlyPrice = 0 };
        var p = Founder();
        PromotionService.MonthlyPrice(p, pro).Should().Be(71.40m);
        PromotionService.YearlyPrice(p, pro).Should().Be(714m);
        PromotionService.MonthlyPrice(p, free).Should().BeNull();
        PromotionService.Money(71.40m).Should().Be("71,40");
        PromotionService.Money(714m).Should().Be("714");

        p.PlanIds = "solo";
        PromotionService.MonthlyPrice(p, pro).Should().BeNull("promocja tylko na Solo");

        var months = new PricePromotion { Kind = PromotionKind.PercentMonths, Percent = 50, Months = 3 };
        PromotionService.MonthlyPrice(months, pro).Should().Be(59.50m);
        PromotionService.YearlyPrice(months, pro).Should().BeNull("rabat na miesiące nie dotyczy roku");
        PromotionService.MonthlyPrice(new PricePromotion { Kind = PromotionKind.Trial, TrialDays = 30 }, pro).Should().BeNull();
    }

    [Theory]
    [InlineData(1, "zostało ostatnie miejsce")]
    [InlineData(3, "zostały 3 miejsca")]
    [InlineData(5, "zostało 5 miejsc")]
    [InlineData(12, "zostało 12 miejsc")]
    [InlineData(22, "zostały 22 miejsca")]
    [InlineData(0, "brak miejsc")]
    public void SeatsText_PolishPlurals(int left, string expected)
    {
        var info = new PromotionService.Info(Founder(30), PromotionService.State.Active, 30 - left, 0);
        PromotionService.SeatsText(info).Should().Be(expected);
    }

    [Fact]
    public void Labels_AreReadable()
    {
        Founder().Label.Should().Be("−40% na zawsze");
        new PricePromotion { Kind = PromotionKind.PercentMonths, Percent = 50, Months = 3 }.Label.Should().Be("−50% przez 3 miesiące");
        new PricePromotion { Kind = PromotionKind.PercentMonths, Percent = 20, Months = 6 }.Label.Should().Be("−20% przez 6 miesięcy");
        new PricePromotion { Kind = PromotionKind.Trial, TrialDays = 30 }.Label.Should().Be("+30 dni za darmo");
        PromotionService.BannerText(new PromotionService.Info(Founder(), PromotionService.State.Active, 0, 0))
            .Should().Be("Cena założycielska: −40% na zawsze dla pierwszych 30 trenerów");
    }

    [Fact]
    public void EndLocal_MidnightShowsAsPreviousMinute()
    {
        var end = RegistrationLockService.FromPoland(new DateTime(2027, 1, 1, 0, 0, 0));
        PromotionService.EndLocal(end).Should().Be(new DateTime(2026, 12, 31, 23, 59, 0));
        PromotionService.UntilText(new PricePromotion { EndsAt = end }).Should().Be("do 31 grudnia, 23:59");
    }

    [Theory]
    [InlineData("zalozyciel", "ZALOZYCIEL")]
    [InlineData(" start-50 ", "START-50")]
    [InlineData("ab", null)]
    [InlineData("zła spacja", null)]
    [InlineData("<script>", null)]
    public void NormalizeCode(string input, string? expected) => PromotionService.NormalizeCode(input).Should().Be(expected);

    [Fact]
    public void Validate_RejectsBadInput()
    {
        PromotionService.Validate(new PromotionService.Form { Name = "Cena", Code = "OK-1", Percent = 40 }).Should().BeNull();
        PromotionService.Validate(new PromotionService.Form { Name = "", Code = "OK-1" }).Should().Contain("nazwę");
        PromotionService.Validate(new PromotionService.Form { Name = "X", Code = "x" }).Should().Contain("Kod");
        PromotionService.Validate(new PromotionService.Form { Name = "X", Code = "OK-1", Percent = 95 }).Should().Contain("90");
        PromotionService.Validate(new PromotionService.Form { Name = "X", Code = "OK-1", Kind = PromotionKind.PercentMonths, Percent = 10, Months = 0 }).Should().Contain("miesięcy");
        PromotionService.Validate(new PromotionService.Form { Name = "X", Code = "OK-1", Percent = 10, StartsAt = Now, EndsAt = Now.AddDays(-1) }).Should().Contain("Koniec");
    }

    [Fact]
    public void Tenant_SnapshotAndCancel()
    {
        var t = new Tenant();
        PromotionService.Apply(t, new PricePromotion { Id = 7, Name = "Cena założycielska", Code = "ZALOZYCIEL", Kind = PromotionKind.PercentForever, Percent = 40 });
        t.PromotionName.Should().Be("Cena założycielska (ZALOZYCIEL)");
        PromotionService.ActivePercent(t).Should().Be(40);
        PromotionService.TenantLabel(t).Should().Be("−40% na zawsze");

        PromotionService.EndOnCancel(t);
        t.PromotionEndedAt.Should().NotBeNull();
        PromotionService.ActivePercent(t).Should().BeNull("rezygnacja kończy promocję");

        var trial = new Tenant();
        PromotionService.Apply(trial, new PricePromotion { Id = 8, Name = "Dłużej", Code = "DLUZEJ", Kind = PromotionKind.Trial, TrialDays = 30 });
        PromotionService.ActivePercent(trial).Should().BeNull();
        trial.PromotionTrialDays.Should().Be(30);
    }

    // ── Z bazą: miejsca, rezerwacje, rozstrzygnięcie dla nowego konta ──

    private static (ServiceProvider Sp, IDbContextFactory<PortalDbContext> Db) Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<FunnelService>();
        services.AddScoped<PromotionService>();
        var sp = services.BuildServiceProvider();
        return (sp, sp.GetRequiredService<IDbContextFactory<PortalDbContext>>());
    }

    private static async Task<int> AddPromoAsync(IDbContextFactory<PortalDbContext> db, PricePromotion p)
    {
        await using var ctx = await db.CreateDbContextAsync();
        p.EndsAt = DateTime.UtcNow.AddDays(10);
        ctx.PricePromotions.Add(p);
        await ctx.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task Seats_CountAccountsAndUnusedReservations()
    {
        var (sp, db) = Build();
        var id = await AddPromoAsync(db, Founder(3));
        await using (var ctx = await db.CreateDbContextAsync())
        {
            ctx.LaunchSignups.Add(new LaunchSignup { Email = "a@x.pl", PromotionId = id });
            ctx.LaunchSignups.Add(new LaunchSignup { Email = "b@x.pl", PromotionId = id });
            // b@x.pl założył już konto z promocją — rezerwacja nie liczy się drugi raz
            ctx.Tenants.Add(new Tenant { Slug = "b", Domain = "b.hantly.pl", Port = 9001, CompanyName = "B", OwnerEmail = "b@x.pl", PlanId = "pro", PromotionId = id });
            await ctx.SaveChangesAsync();
        }
        var promos = sp.GetRequiredService<PromotionService>();
        var info = await promos.GetAsync(id);
        info!.Used.Should().Be(1);
        info.Reserved.Should().Be(1);
        info.SeatsLeft.Should().Be(1);
        info.State.Should().Be(PromotionService.State.Active);

        await using (var ctx = await db.CreateDbContextAsync())
        {
            ctx.Tenants.Add(new Tenant { Slug = "c", Domain = "c.hantly.pl", Port = 9002, CompanyName = "C", OwnerEmail = "c@x.pl", PlanId = "pro", PromotionId = id });
            await ctx.SaveChangesAsync();
        }
        (await promos.GetAsync(id))!.State.Should().Be(PromotionService.State.SoldOut);
        (await promos.ResolveAsync("ZALOZYCIEL", "d@x.pl", null)).Should().BeNull("brak miejsc dla nowych");
        (await promos.ResolveAsync(null, "a@x.pl", null))!.Id.Should().Be(id, "rezerwacja z listy działa mimo braku miejsc");
    }

    [Fact]
    public async Task Waitlist_ReservesWhileSeatsLast()
    {
        var (sp, db) = Build();
        var id = await AddPromoAsync(db, Founder(1));
        await using (var ctx = await db.CreateDbContextAsync())
        {
            ctx.LaunchSignups.Add(new LaunchSignup { Email = "a@x.pl" });
            ctx.LaunchSignups.Add(new LaunchSignup { Email = "b@x.pl" });
            await ctx.SaveChangesAsync();
        }
        var promos = sp.GetRequiredService<PromotionService>();
        (await promos.ReserveAsync("A@x.pl"))!.Id.Should().Be(id);
        (await promos.ReserveAsync("b@x.pl")).Should().BeNull("jedno miejsce — już zajęte");
        (await promos.ReservationOfAsync("a@x.pl"))!.Code.Should().Be("ZALOZYCIEL");
        (await promos.WaitlistOfferAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Resolve_RespectsPlansAndBanner()
    {
        var (sp, db) = Build();
        var p = Founder(0);
        p.PlanIds = "solo";
        p.Banner = true;
        var id = await AddPromoAsync(db, p);
        var promos = sp.GetRequiredService<PromotionService>();
        (await promos.ResolveAsync("ZALOZYCIEL", null, new Plan { Id = "pro", MonthlyPrice = 119 })).Should().BeNull();
        (await promos.ResolveAsync("zalozyciel", null, new Plan { Id = "solo", MonthlyPrice = 59 }))!.Id.Should().Be(id);
        (await promos.BannerAsync())!.Promotion.Id.Should().Be(id);
        (await promos.ForVisitorAsync("NIEMA-TAKIEJ"))!.Promotion.Id.Should().Be(id, "bez ważnego kodu — promocja z paska");

        await promos.SetBannerAsync(null);
        (await promos.BannerAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Save_KeepsCodeUnique_AndDeleteProtectsUsers()
    {
        var (sp, db) = Build();
        var promos = sp.GetRequiredService<PromotionService>();
        var (ok, _, id) = await promos.SaveAsync(null, new PromotionService.Form { Name = "A", Code = "AAA", Percent = 10 });
        ok.Should().BeTrue();
        (await promos.SaveAsync(null, new PromotionService.Form { Name = "B", Code = "aaa", Percent = 10 })).Ok.Should().BeFalse();
        await using (var ctx = await db.CreateDbContextAsync())
        {
            ctx.Tenants.Add(new Tenant { Slug = "x", Domain = "x.hantly.pl", Port = 9003, CompanyName = "X", OwnerEmail = "x@x.pl", PlanId = "pro", PromotionId = id });
            await ctx.SaveChangesAsync();
        }
        (await promos.DeleteAsync(id)).Ok.Should().BeFalse("trener korzysta z promocji");
    }
}
