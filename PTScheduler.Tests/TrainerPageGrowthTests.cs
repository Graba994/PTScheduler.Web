using System.Diagnostics;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Site;
using PTScheduler.Domain.Entities;
using PTScheduler.Domain.Enums;
using PTScheduler.Infrastructure.Data;
using PTScheduler.Infrastructure.Services;
using PTScheduler.Tests.Helpers;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Strona trenera, etap 2: licznik, grafik zajęć, „Jaki masz cel?” i film w nagłówku.</summary>
public class TrainerPageGrowthTests
{
    private const string Chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36";
    private const string Iphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1";
    private const string Html = "text/html,application/xhtml+xml";

    // ── Licznik ──

    [Theory]
    [InlineData("instagram", null, Chrome, "instagram")]
    [InlineData("IG", null, Chrome, "instagram")]
    [InlineData(null, "https://l.instagram.com/?u=x", Chrome, "instagram")]
    [InlineData(null, null, Iphone + " Instagram 350.0", "instagram")]
    [InlineData(null, "https://m.facebook.com/", Chrome, "facebook")]
    [InlineData(null, "https://www.google.pl/", Chrome, "google")]
    [InlineData(null, "https://blog.example/wpis", Chrome, "inne")]
    [InlineData(null, "https://notgoogle.example/", Chrome, "inne")]
    [InlineData(null, "https://studio.example/legal/terms", Chrome, "bezposrednio")]
    [InlineData(null, null, Chrome, "bezposrednio")]
    [InlineData("<script>", null, Chrome, "bezposrednio")]
    public void Source_is_one_of_known_places(string? tag, string? referrer, string ua, string expected) =>
        SiteVisits.Source(tag, referrer, ua, "studio.example").Should().Be(expected);

    [Fact]
    public void Only_real_openings_from_outside_are_counted()
    {
        bool V(string? accept = Html, string? ua = Chrome, string? from = null, string? cache = null, string? purpose = null, string? dest = "document") =>
            SiteVisits.IsVisit(accept, ua, from, "studio.example", cache, purpose, dest);
        V().Should().BeTrue();
        V(from: "https://www.google.com/").Should().BeTrue();
        V(from: "https://studio.example/book").Should().BeFalse("to przejście po stronie");
        V(cache: "max-age=0").Should().BeFalse("to odświeżenie");
        V(purpose: "prefetch;prerender").Should().BeFalse();
        V(dest: "iframe").Should().BeFalse("to podgląd w kreatorze");
        V(accept: "text/html; blazor-enhanced-nav=on").Should().BeFalse();
        V(accept: "*/*").Should().BeFalse();
        foreach (var bot in new[] { null, "", "curl/8", "Mozilla/5.0 (compatible; Googlebot/2.1)", "facebookexternalhit/1.1", "WhatsApp/2.23", "Mozilla/5.0 HeadlessChrome/140" })
            V(ua: bot).Should().BeFalse($"„{bot}” to nie człowiek");
        SiteVisits.IsPhone(Iphone).Should().BeTrue();
        SiteVisits.IsPhone(Chrome).Should().BeFalse();
    }

    [Theory]
    [InlineData("/book", "instagram", "/book?z=instagram")]
    [InlineData("/book?termin=2026-12-30T10:00", "google", "/book?termin=2026-12-30T10:00&z=google")]
    [InlineData("/book#a", "google", "/book?z=google#a")]
    [InlineData("/book", null, "/book")]
    [InlineData("/book", "bezposrednio", "/book")]
    [InlineData("/packages", "instagram", "/packages")]
    [InlineData("/?pakiet=2#zostaw-kontakt", "instagram", "/?pakiet=2&z=instagram#zostaw-kontakt")]
    [InlineData("https://obca.example/book", "instagram", "https://obca.example/book")]
    public void Source_travels_only_in_booking_links(string url, string? source, string expected) =>
        SiteLinks.WithSource(url, source).Should().Be(expected);

    private static SiteStatsService Counter(IDbContextFactory<ApplicationDbContext> factory, DateTime now) =>
        new(factory, TestClock.AtWallClock(now), NullLogger<SiteStatsService>.Instance);

    [Fact]
    public async Task Counter_keeps_only_daily_sums()
    {
        var (factory, db) = TestDb.CreateFresh();
        var stats = Counter(factory, new DateTime(2026, 12, 28, 12, 0, 0));
        for (var i = 0; i < 3; i++) stats.Count(SiteStatKinds.Visit, "instagram");
        stats.Count(SiteStatKinds.Visit, "google");
        stats.Count(SiteStatKinds.Phone);
        stats.Count(SiteStatKinds.Booking, "instagram");
        await stats.FlushAsync();
        stats.Count(SiteStatKinds.Visit, "instagram");
        stats.Count(SiteStatKinds.Goal, "Schudnąć");
        await stats.FlushAsync();
        await stats.FlushAsync();

        (await db.SiteStats.AsNoTracking().SingleAsync(s => s.Kind == SiteStatKinds.Visit && s.Key == "instagram")).Count.Should().Be(4);
        typeof(SiteStat).GetProperties().Select(p => p.Name).Should().BeEquivalentTo(["Id", "Day", "Kind", "Key", "Count"], "licznik nie zna osób");

        var r = await stats.GetReportAsync(7);
        r.Now.Should().Be(new SiteStatsTotals(5, 1, 0, 1, 0, 0));
        r.Now.Rate.Should().Be(20);
        r.Before.Should().BeNull("licznik nie działał jeszcze w poprzednim tygodniu");
        r.Daily.Should().HaveCount(7);
        r.Daily[^1].Visits.Should().Be(5);
        r.Sources[0].Should().Be(new SiteStatsSource("instagram", 4, 1));
        r.Goals.Should().ContainSingle().Which.Goal.Should().Be("Schudnąć");
    }

    [Fact]
    public async Task Report_compares_with_the_previous_period_and_old_days_are_removed()
    {
        var (factory, db) = TestDb.CreateFresh();
        var today = new DateOnly(2026, 12, 28);
        db.SiteStats.AddRange(
            new SiteStat { Day = today.AddDays(-900), Kind = SiteStatKinds.Visit, Key = "google", Count = 9 },
            new SiteStat { Day = today.AddDays(-20), Kind = SiteStatKinds.Visit, Key = "google", Count = 2 },
            new SiteStat { Day = today.AddDays(-8), Kind = SiteStatKinds.Visit, Key = "google", Count = 10 },
            new SiteStat { Day = today.AddDays(-6), Kind = SiteStatKinds.Visit, Key = "google", Count = 15 },
            new SiteStat { Day = today, Kind = SiteStatKinds.Contact, Key = "google", Count = 3 });
        await db.SaveChangesAsync();
        var stats = Counter(factory, today.ToDateTime(new TimeOnly(9, 0)));
        var r = await stats.GetReportAsync(7);
        r.Now.Visits.Should().Be(15);
        r.Now.Results.Should().Be(3);
        r.Before!.Visits.Should().Be(10);
        (await stats.CleanupAsync()).Should().Be(1);
        (await db.SiteStats.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task Counter_survives_a_database_break()
    {
        var (factory, db) = TestDb.CreateFresh();
        var broken = true;
        var flaky = new Mock<IDbContextFactory<ApplicationDbContext>>();
        flaky.Setup(f => f.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .Returns(() => broken ? throw new InvalidOperationException("baza") : factory.CreateDbContextAsync());
        var stats = Counter(flaky.Object, new DateTime(2026, 12, 28, 12, 0, 0));
        stats.Count(SiteStatKinds.Visit, "google");
        await stats.FlushAsync();
        broken = false;
        stats.Count(SiteStatKinds.Visit, "google");
        await stats.FlushAsync();
        (await db.SiteStats.AsNoTracking().SingleAsync()).Count.Should().Be(2);
    }

    // ── Grafik zajęć ──

    private static readonly DateTime Now = new(2026, 12, 14, 9, 0, 0); // poniedziałek

    private sealed record Kit(IDbContextFactory<ApplicationDbContext> Factory, GroupClassService Groups, PublicBookingService Booking,
        Mock<UserManager<ApplicationUser>> Users, Mock<IEmailService> Email, int ClassId);

    private static async Task<Kit> ClassKit(int capacity = 2, bool waitlist = true)
    {
        var (factory, db) = TestDb.CreateFresh();
        var trainerId = "t-" + Guid.NewGuid().ToString("N");
        var trainer = new ApplicationUser { Id = trainerId, FirstName = "Ola", LastName = "Nowak", Email = "ola@example.com" };
        db.Users.Add(trainer);
        for (var i = 1; i <= 4; i++) db.Clients.Add(new Client { Id = i, ApplicationUserId = $"u{i}", FirstName = $"Osoba{i}", TrainerUserId = trainerId });
        await db.SaveChangesAsync();
        var clock = TestClock.AtWallClock(Now);
        var groups = new GroupClassService(factory, clock, Mock.Of<IGroupNotifier>(), NullLogger<GroupClassService>.Instance);
        var id = await groups.SaveClassAsync(new()
        {
            Name = "Zdrowy kręgosłup", TrainerUserId = trainerId, Kind = GroupClassKind.Open, Day = DayOfWeek.Wednesday, StartTime = new(18, 0),
            DurationMinutes = 60, Capacity = capacity, PricePerPerson = 40, StartDate = new(2026, 12, 14), WaitlistEnabled = waitlist, WaitlistCutoffHours = 2, CancelHours = 12
        });

        var users = MockUserManagerHelper.Create();
        users.Setup(u => u.FindByIdAsync(trainerId)).ReturnsAsync(trainer);
        users.Setup(u => u.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
        users.Setup(u => u.AddToRoleAsync(It.IsAny<ApplicationUser>(), "Client")).ReturnsAsync(IdentityResult.Success);
        users.Setup(u => u.DeleteAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
        users.Setup(u => u.GenerateUserTokenAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync("token");
        var email = new Mock<IEmailService>();
        var templates = new Mock<IEmailTemplateService>();
        templates.Setup(t => t.RenderAsync(It.IsAny<string>(), It.IsAny<Dictionary<string, string>>()))
            .ReturnsAsync((string key, Dictionary<string, string> v) => (key, string.Join("|", v.Values)));
        var scopes = new ServiceCollection().AddScoped(_ => factory.CreateDbContext()).AddSingleton(users.Object)
            .BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var booking = new PublicBookingService(factory, users.Object, Mock.Of<ITrainerAvailabilityService>(), email.Object, templates.Object, clock,
            NullLogger<PublicBookingService>.Instance, scopes, groups);
        return new(factory, groups, booking, users, email, id);
    }

    private static CreatePublicBookingDto Guest(int classId, DateTime start, string email = "nowa@example.com") => new()
    {
        FirstName = "Iga", LastName = "Test <b>", Email = email, Phone = "600700800", AcceptedTerms = true, GroupClassId = classId, SlotStart = start,
        TrainerUserId = "podrobiony", TrainingGoal = "Schudnąć"
    };

    private static readonly DateTime Wed = new(2026, 12, 16, 18, 0, 0);

    [Fact]
    public async Task Public_schedule_counts_free_seats_without_names()
    {
        var k = await ClassKit(capacity: 3);
        await k.Groups.EnrollAsync(k.ClassId, new(2026, 12, 16), 1, byTrainer: false);
        var list = await k.Groups.GetPublicScheduleAsync();
        list.Select(c => c.Start).Should().Equal(Wed, Wed.AddDays(7));
        list[0].Free.Should().Be(2);
        list[0].SeatsLabel.Should().Be("Ostatnie 2 miejsca");
        list[0].TrainerName.Should().Be("Ola Nowak");
        list[0].Price.Should().Be(40);
        list[1].Free.Should().Be(3);
        System.Text.Json.JsonSerializer.Serialize(list).Should().NotContain("Osoba1");

        await k.Groups.CancelOccurrenceAsync(k.ClassId, new(2026, 12, 23), null);
        (await k.Groups.GetPublicScheduleAsync(k.ClassId)).Should().ContainSingle("odwołanych zajęć nie pokazujemy");
        await k.Groups.ArchiveClassAsync(k.ClassId);
        (await k.Groups.GetPublicScheduleAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task New_person_gets_an_account_and_a_seat()
    {
        var k = await ClassKit();
        var r = await k.Booking.CreateClassBookingAsync(Guest(k.ClassId, Wed), "https://studio.example/");
        r.Success.Should().BeTrue(r.ErrorMessage);
        r.WaitPosition.Should().BeNull();
        r.EmailSent.Should().BeTrue();

        await using var db = k.Factory.CreateDbContext();
        var client = await db.Clients.SingleAsync(c => c.FirstName == "Iga");
        client.Status.Should().Be(ClientStatus.Pending);
        client.TrainerUserId.Should().StartWith("t-", "trenera bierzemy z grafiku, nie z formularza");
        client.TrainingGoal.Should().Be("Schudnąć");
        var seat = await db.Sessions.SingleAsync(s => s.ClientId == client.Id);
        (seat.GroupClassId, seat.StartTime).Should().Be((k.ClassId, Wed));
        k.Email.Verify(e => e.SendAsync("nowa@example.com", It.IsAny<string>(), "client-class-welcome", It.Is<string>(h => h.Contains("Zdrowy kręgosłup") && h.Contains("40 zł"))), Times.Once);
        k.Email.Verify(e => e.SendAsync("ola@example.com", It.IsAny<string>(), "trainer-new-booking", It.Is<string>(h => h.Contains("Zdrowy kręgosłup") && !h.Contains("<b>"))), Times.Once);
    }

    [Fact]
    public async Task Full_class_offers_the_waitlist_or_refuses_without_leaving_an_account()
    {
        var k = await ClassKit(capacity: 1);
        await k.Groups.EnrollAsync(k.ClassId, new(2026, 12, 16), 1, byTrainer: false);
        (await k.Groups.GetPublicScheduleAsync())[0].SeatsLabel.Should().Be("Komplet · lista rezerwowa");
        var r = await k.Booking.CreateClassBookingAsync(Guest(k.ClassId, Wed), "https://studio.example/");
        r.Success.Should().BeTrue();
        r.WaitPosition.Should().Be(1);

        var closed = await ClassKit(capacity: 1, waitlist: false);
        await closed.Groups.EnrollAsync(closed.ClassId, new(2026, 12, 16), 1, byTrainer: false);
        var no = await closed.Booking.CreateClassBookingAsync(Guest(closed.ClassId, Wed), "https://studio.example/");
        no.Success.Should().BeFalse();
        no.SlotUnavailable.Should().BeTrue();
        closed.Users.Verify(u => u.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Losing_the_race_for_the_last_seat_removes_the_new_account()
    {
        var k = await ClassKit(capacity: 1, waitlist: false);
        var place = (await k.Groups.GetPublicScheduleAsync())[0];
        var groups = new Mock<IGroupClassService>();
        groups.Setup(g => g.GetPublicScheduleAsync(k.ClassId)).ReturnsAsync([place]);
        groups.Setup(g => g.EnrollAsync(k.ClassId, new DateOnly(2026, 12, 16), It.IsAny<int>(), false)).ReturnsAsync(new GroupEnrollResult(GroupEnrollOutcome.Full));
        var scopes = new ServiceCollection().AddScoped(_ => k.Factory.CreateDbContext()).AddSingleton(k.Users.Object)
            .BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var booking = new PublicBookingService(k.Factory, k.Users.Object, Mock.Of<ITrainerAvailabilityService>(), k.Email.Object,
            Mock.Of<IEmailTemplateService>(), TestClock.AtWallClock(Now), NullLogger<PublicBookingService>.Instance, scopes, groups.Object);
        var r = await booking.CreateClassBookingAsync(Guest(k.ClassId, Wed), "https://studio.example/");
        r.SlotUnavailable.Should().BeTrue();
        await using var db = k.Factory.CreateDbContext();
        (await db.Clients.AnyAsync(c => c.FirstName == "Iga")).Should().BeFalse();
        k.Users.Verify(u => u.DeleteAsync(It.IsAny<ApplicationUser>()), Times.Once);
    }

    [Fact]
    public async Task Class_signup_needs_a_real_term_and_a_new_email()
    {
        var k = await ClassKit();
        (await k.Booking.CreateClassBookingAsync(Guest(k.ClassId, Wed.AddDays(1)), "https://studio.example/")).SlotUnavailable.Should().BeTrue("w czwartek nie ma tych zajęć");
        (await k.Booking.CreateClassBookingAsync(Guest(9999, Wed), "https://studio.example/")).SlotUnavailable.Should().BeTrue();
        k.Users.Setup(u => u.FindByEmailAsync("stara@example.com")).ReturnsAsync(new ApplicationUser());
        var r = await k.Booking.CreateClassBookingAsync(Guest(k.ClassId, Wed, "stara@example.com"), "https://studio.example/");
        r.AccountExists.Should().BeTrue();
        r.Success.Should().BeFalse();
        var bot = Guest(k.ClassId, Wed);
        bot.Website = "http://spam.example";
        (await k.Booking.CreateClassBookingAsync(bot, "https://studio.example/")).Success.Should().BeFalse();
    }

    [Fact]
    public void Class_widget_waits_for_real_classes_and_controls_signup()
    {
        foreach (var key in new[] { "bootcamp", "kids", "combat" })
        {
            var site = SiteWidgets.BuildTemplate(key);
            var classes = site.Blocks.Single(b => b.Type == "classes");
            SiteWidgets.ShownToGuests(classes, 0).Should().BeFalse("bez zajęć nie ma czego pokazać");
            SiteWidgets.ShownToGuests(classes, 0, liveClasses: 3).Should().BeTrue();
            site.Blocks[0].Cta2Url.Should().Be("#grafik");
            ClassSchedule.SignupOpen(site).Should().BeTrue();
            classes.GuestSignup = false;
            ClassSchedule.SignupOpen(site).Should().BeFalse();
        }
        ClassSchedule.SignupOpen(SiteWidgets.BuildTemplate("personal")).Should().BeFalse("strona bez grafiku nie przyjmuje zapisów na zajęcia");

        var week = ClassSchedule.Week(ClassSchedule.Samples(new DateOnly(2026, 12, 28)));
        week.Should().HaveCount(4);
        week[0].Classes.Select(c => c.Start.Hour).Should().Equal(18, 19);
        ClassSchedule.Week([]).Should().BeEmpty();
    }

    [Fact]
    public void Phone_puts_live_sections_with_data_first()
    {
        List<SiteBlock> page = [new() { Type = "hero" }, new() { Type = "about" }, new() { Type = "slots" }, new() { Type = "classes" }, new() { Type = "faq" }];
        string[] Order(params string[] live) => SiteLinks.PhoneOrder(page, live) is { } o ? page.OrderBy(b => o[b.Id]).Select(b => b.Type).ToArray() : [];
        Order("slots", "classes").Should().Equal("hero", "slots", "classes", "about", "faq");
        Order("classes").Should().Equal("hero", "classes", "about", "slots", "faq");
        Order().Should().BeEmpty();
    }

    // ── „Jaki masz cel?” ──

    private static PackageOfferDto Offer(int id, int count, decimal price, int? days = null, bool featured = false, bool pair = false) =>
        new() { Id = id, Name = $"Pakiet {count}", SessionsCount = count, Price = price, ValidDays = days, IsFeatured = featured, IsForPair = pair };

    [Fact]
    public void Package_fits_the_pace()
    {
        PackageOfferDto[] offers = [Offer(1, 1, 120), Offer(2, 5, 550, 50), Offer(3, 10, 1000, 100, featured: true), Offer(4, 20, 1800, 200), Offer(5, 8, 500, 80, pair: true)];
        GoalPlan.PackageFor(offers, "1")!.Offer.Id.Should().Be(3);
        GoalPlan.PackageFor(offers, "2")!.Why.Should().Be("Przy dwóch treningach w tygodniu wystarczy mniej więcej na 5 tygodni.");
        GoalPlan.PackageFor(offers, "3")!.Offer.Id.Should().Be(4, "10 treningów to przy tym tempie tylko trzy tygodnie");
        GoalPlan.PackageFor(offers, GoalPlan.UnknownPace)!.Offer.Id.Should().Be(3);
        GoalPlan.PackageFor([Offer(1, 10, 1000, 30), Offer(2, 4, 480, 30)], "1")!.Offer.Id.Should().Be(2, "10 treningów w 30 dni przepadłoby przy jednym w tygodniu");
        GoalPlan.PackageFor([Offer(1, 1, 120)], "2")!.Why.Should().StartWith("Jeden trening");
        GoalPlan.PackageFor([Offer(5, 8, 500, pair: true)], "1").Should().BeNull();
        GoalPlan.PackageFor([], "1").Should().BeNull();
    }

    [Fact]
    public void Slots_fit_the_time_of_day()
    {
        BookingDayDto Day(int d, params int[] hours) => new() { Date = new(2026, 12, d), Slots = hours.Select(h => new BookingSlotDto { Start = new(2026, 12, d, h, 0, 0) }).ToList() };
        BookingDayDto[] days = [Day(15, 8, 9, 17, 18, 19), Day(16, 10, 18), Day(19, 9, 10, 11)];
        GoalPlan.SlotsFor(days, "wieczor").Slots.Should().HaveCount(3).And.Contain([new(2026, 12, 15, 18, 0, 0), new DateTime(2026, 12, 16, 18, 0, 0)]);
        GoalPlan.SlotsFor([Day(19, 8, 9, 10, 11, 12, 13, 14)], "weekend").Slots.Select(s => s.Hour).Should().Equal([8, 11, 14], "trzy sąsiednie godziny to żaden wybór");
        GoalPlan.SlotsFor(days, "weekend").Slots.Should().OnlyContain(s => s.DayOfWeek == DayOfWeek.Saturday).And.HaveCount(3);
        GoalPlan.SlotsFor(days, "rano").Slots.Select(s => s.Day).Should().Equal(15, 16, 19);
        var none = GoalPlan.SlotsFor(days, "dzien");
        none.Exact.Should().BeFalse("od 12 do 17 nic nie ma, więc pokazujemy inne godziny i mówimy o tym");
        none.Slots.Should().HaveCount(3);
        GoalPlan.SlotsFor([], "rano").Slots.Should().BeEmpty();
    }

    [Fact]
    public void Answers_from_the_address_become_a_sentence_for_the_trainer()
    {
        var site = SiteWidgets.BuildTemplate("personal");
        GoalPlan.Read(site, "0", "2", "wieczor").Text.Should().BeNull("strona bez pytania o cel");
        site.Blocks.Add(SiteWidgets.Create("quiz"));
        GoalPlan.Read(site, "0", "2", "wieczor").Should().Be(("Schudnąć", "Schudnąć · 2 razy w tygodniu · wieczorem"));
        GoalPlan.Read(site, "1.0.obojetnie").Text.Should().Be("Nabrać siły · tempo do ustalenia · pora bez różnicy");
        GoalPlan.Read(site, "0", "<b>", "x").Text.Should().Be("Schudnąć");
        GoalPlan.Read(site, "99", "1", "rano").Text.Should().BeNull();
        GoalPlan.Read(site, "-1", "1", "rano").Text.Should().BeNull();
        GoalPlan.Read(site, "śmieci").Text.Should().BeNull();
        var quiz = site.Blocks[^1];
        SiteWidgets.ShownToGuests(quiz, 0).Should().BeTrue();
        quiz.Items.RemoveRange(1, 3);
        SiteWidgets.ShownToGuests(quiz, 0).Should().BeFalse("jeden cel to nie wybór");
    }

    // ── Film w nagłówku ──

    [Fact]
    public void Header_film_is_only_a_local_file()
    {
        HeroVideoRules.Local("/branding/site/abc.mp4").Should().NotBeNull();
        foreach (var bad in new[] { null, "https://obca.example/a.mp4", "/branding/site/../../a.mp4", "/branding/site/a.mp4?x", "/branding/site/a'.mp4", "https://www.youtube.com/watch?v=x" })
            HeroVideoRules.Local(bad).Should().BeNull();
        HeroVideoRules.Format("\0\0\0 ftypisom"u8).Should().Be("mov");
        HeroVideoRules.Format([0x1A, 0x45, 0xDF, 0xA3, 0, 0, 0, 0, 0, 0, 0, 0]).Should().Be("matroska");
        HeroVideoRules.Format("#EXTM3U\nfile:///etc/passwd"u8).Should().BeNull("playlista mogłaby sięgnąć do plików serwera");
    }

    [Fact]
    public async Task Header_film_is_cut_muted_and_shrunk()
    {
        var root = Directory.CreateTempSubdirectory("film-test-");
        try
        {
            var paths = Mock.Of<IWebRootPathProvider>(p => p.WebRootPath == root.FullName);
            var content = new SiteContentService(paths);
            var svc = new SiteVideoService(paths, content, NullLogger<SiteVideoService>.Instance);
            await FluentActions.Awaiting(() => svc.SaveAsync(new MemoryStream("to nie film, tylko tekst"u8.ToArray()))).Should().ThrowAsync<InvalidDataException>();
            if (!svc.CanConvert) return; // komputer bez ffmpeg sprawdza tylko odrzucanie

            var site = Directory.CreateDirectory(Path.Combine(root.FullName, "branding", "site")).FullName;
            var orphan = Path.Combine(site, "stary.mp4");
            await File.WriteAllTextAsync(orphan, "x");
            File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-3));

            var source = Path.Combine(root.FullName, "in.mov");
            Run("ffmpeg", "-v error -f lavfi -i testsrc=s=1081x1921:r=10:d=18 -f lavfi -i sine=d=18 -c:v libx264 -preset ultrafast -pix_fmt yuv444p -c:a aac " + source);
            await using var upload = File.OpenRead(source);
            long seen = 0;
            var r = await svc.SaveAsync(upload, new Direct(n => seen = n));
            seen.Should().Be(new FileInfo(source).Length);
            HeroVideoRules.Local(r.VideoUrl).Should().NotBeNull();
            r.Seconds.Should().Be(15);
            File.Exists(Path.Combine(root.FullName, r.PosterUrl!.TrimStart('/'))).Should().BeTrue();
            var info = Run("ffprobe", "-v error -show_entries stream=codec_type,width,height,pix_fmt:format=duration -of default=nw=1 " + Path.Combine(root.FullName, r.VideoUrl.TrimStart('/')));
            info.Should().Contain("height=1280").And.Contain("pix_fmt=yuv420p").And.NotContain("codec_type=audio").And.Contain("duration=15");
            File.Exists(orphan).Should().BeFalse("filmu, którego nie ma na stronie, nie trzymamy");
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class Direct(Action<long> on) : IProgress<long> { public void Report(long value) => on(value); }

    private static string Run(string tool, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(tool, args) { RedirectStandardOutput = true })!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        p.ExitCode.Should().Be(0);
        return text;
    }
}
