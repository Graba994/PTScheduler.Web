using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Site;
using PTScheduler.Domain.Constants;
using PTScheduler.Domain.Entities;
using PTScheduler.Infrastructure.Data;
using PTScheduler.Infrastructure.Services;
using PTScheduler.Infrastructure.Services.Photos;
using PTScheduler.Tests.Helpers;
using SkiaSharp;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Publiczna strona trenera: linki z wybranym terminem, podgląd linku, opis z pytań i „Zostaw kontakt”.</summary>
public class TrainerPageTests
{
    // ── Linki ──
    [Fact]
    public void Clicked_time_day_and_package_travel_in_the_link()
    {
        var at = new DateTime(2027, 1, 12, 17, 30, 0);
        SiteLinks.Slot(at, client: false).Should().Be("/book?termin=2027-01-12T17:30");
        SiteLinks.Slot(at, client: true).Should().Be("/my?termin=2027-01-12T17:30", "zalogowany klient ma swój grafik");
        SiteLinks.ParseSlot("2027-01-12T17:30").Should().Be(at);
        SiteLinks.ParseSlot("2027-01-12 17:30; drop").Should().BeNull();
        SiteLinks.Day(new(2027, 1, 12), client: false).Should().Be("/book?dzien=2027-01-12");
        SiteLinks.ParseDay("2027-01-12").Should().Be(new DateOnly(2027, 1, 12));
        SiteLinks.Package(7, client: false).Should().Be("/book?pakiet=7");
        SiteLinks.Package(7, client: true).Should().Be("/packages?kup=7");
        SiteLinks.Lead(7).Should().Be("/?pakiet=7#zostaw-kontakt");
    }

    [Fact]
    public void Hours_are_spread_over_the_whole_day()
    {
        var day = Enumerable.Range(8, 12).Select(h => new BookingSlotDto { Start = new DateTime(2027, 1, 12, h, 0, 0) }).ToList();
        SiteLinks.Spread(day, 4).Select(s => s.Label).Should().Equal("08:00", "12:00", "15:00", "19:00");
        SiteLinks.Spread(day.Take(3).ToList(), 4).Should().HaveCount(3);
        SiteLinks.Spread([], 4).Should().BeEmpty();
    }

    [Fact]
    public void Free_slots_move_under_the_hero_on_the_phone_only()
    {
        var shown = SiteWidgets.BuildTemplate("personal").Blocks;
        var order = SiteLinks.PhoneOrder(shown)!;
        var phone = shown.OrderBy(b => order[b.Id]).Select(b => b.Type).ToList();
        phone.TakeWhile(t => t != "slots").Should().OnlyContain(t => t == "hero" || t == "marquee");
        phone.Where(t => t != "slots").Should().Equal(shown.Select(b => b.Type).Where(t => t != "slots"), "reszta zostaje w kolejności trenera");

        shown.First(b => b.Type == "slots").PhoneTop = false;
        SiteLinks.PhoneOrder(shown).Should().BeNull();
        SiteLinks.PhoneOrder([new() { Type = "hero" }]).Should().BeNull();
    }

    // ── Bez zmyślonych treści ──
    [Fact]
    public void Guests_do_not_see_invented_prices_or_biography()
    {
        foreach (var t in SiteWidgets.Templates)
        {
            var site = SiteWidgets.BuildTemplate(t.Key);
            foreach (var offer in site.Blocks.Where(b => b.Type == "offer" && b.UseLiveData))
            {
                SiteWidgets.ShownToGuests(offer, 0, liveOffers: 0).Should().BeFalse($"ceny z szablonu {t.Key} nie są cenami trenera");
                offer.Sample = false; // zmiana samego tytułu nie robi z przykładu cennika
                SiteWidgets.ShownToGuests(offer, 0, liveOffers: 0).Should().BeFalse();
                SiteWidgets.ShownToGuests(offer, 0, liveOffers: 2).Should().BeTrue();
            }
            foreach (var about in site.Blocks.Where(b => b.Type == "about"))
                SiteWidgets.ShownToGuests(about, 0).Should().BeFalse($"opis z szablonu {t.Key} jest zmyślony");
        }
    }

    [Fact]
    public void Photo_alone_does_not_publish_the_template_biography()
    {
        var about = SiteWidgets.BuildTemplate("personal").Blocks.First(b => b.Type == "about");
        about.ImageUrl = "/branding/ja.jpg";
        about.Sample = false;
        SiteWidgets.ShownToGuests(about, 0).Should().BeTrue("zdjęcie jest prawdziwe");
        SiteWidgets.GuestAboutText(about).Should().Be(AboutComposer.Closing).And.NotContain("Od lat");
        SiteWidgets.GuestQualifications(about).Should().BeEmpty("certyfikaty też są z szablonu");

        about.Items = [new() { Title = "Trener boksu" }];
        SiteWidgets.GuestQualifications(about).Should().Equal("Trener boksu");
        about.Text = "Prowadzę zajęcia na Mokotowie.";
        SiteWidgets.GuestAboutText(about).Should().Be("Prowadzę zajęcia na Mokotowie.");
        SiteWidgets.IsSampleAbout(about).Should().BeFalse();

        SiteWidgets.ShownToGuests(new() { Type = "about", Title = "O mnie" }, 0).Should().BeFalse("pusty opis bez zdjęcia nic nie mówi");
    }

    [Fact]
    public void Contact_section_is_visible_when_it_has_the_form()
    {
        var contact = SiteWidgets.BuildTemplate("personal").Blocks.First(b => b.Type == "contact");
        SiteWidgets.ShownToGuests(contact, 0).Should().BeFalse();
        SiteWidgets.ShownToGuests(contact, 0, leadForm: true).Should().BeTrue();
    }

    [Theory]
    [InlineData("osobom po 40., które wracają do ruchu", "technikę i spokojne tempo", 2018,
        "Pomagam osobom po 40., które wracają do ruchu. Na treningach stawiam na technikę i spokojne tempo. Prowadzę treningi od 2018 roku.")]
    [InlineData("Pomagam kobietom po ciąży.", "Stawiam na bezpieczeństwo.", null, "Pomagam kobietom po ciąży. Na treningach stawiam na bezpieczeństwo.")]
    [InlineData("Biegaczom", null, 2090, "Pomagam biegaczom.")]
    [InlineData(null, "MMA i kondycję", null, "Na treningach stawiam na MMA i kondycję.")]
    public void About_text_uses_only_the_trainers_answers(string? who, string? how, int? since, string expected) =>
        AboutComposer.Compose(who, how, since, 2027).Should().Be(expected + "\n\n" + AboutComposer.Closing);

    [Fact]
    public void About_text_needs_an_answer()
    {
        AboutComposer.Compose(" ", "", 2018, 2027).Should().BeNull("sam rok to za mało na opis");
        AboutComposer.Title("Ola").Should().Be("Cześć, tu Ola");
        AboutComposer.Title(null).Should().Be("Kilka słów o mnie");
    }

    // ── Podgląd linku ──
    [Fact]
    public void Preview_uses_hero_text_and_changes_address_with_content()
    {
        var site = SiteWidgets.BuildTemplate("personal");
        var hero = site.Blocks.First(b => b.Type == "hero");
        hero.Eyebrow = "Trener personalny · Gdynia";
        hero.Title = "Silne plecy bez bólu";
        hero.Subtitle = "Treningi 1:1 i w parach.";
        var a = LinkPreview.Build(site, "Studio Fala", "/branding/logo.png", "#112233");
        a.Title.Should().Be("Studio Fala — Trener personalny · Gdynia");
        a.Description.Should().Be("Treningi 1:1 i w parach.");
        a.Art.Headline.Should().Be("Silne plecy bez bólu");

        var before = a.Version();
        hero.Title = "Mocne plecy bez bólu";
        LinkPreview.Build(site, "Studio Fala", "/branding/logo.png", "#112233").Version().Should().NotBe(before, "WhatsApp pamięta obrazek po adresie");
        a.Version("1|").Should().NotBe(a.Version("2|"), "podmienione zdjęcie też zmienia adres");

        site.SeoTitle = "Trener Gdynia — Studio Fala";
        site.SeoDescription = "Własny opis";
        var b = LinkPreview.Build(site, "Studio Fala", null, null);
        b.Title.Should().Be("Trener Gdynia — Studio Fala");
        b.Description.Should().Be("Własny opis");
        LinkPreview.Build(new SiteContentDto { HeroEyebrow = "", HeroSubtitle = "" }, "Nowe Studio", null, null).Title.Should().Be("Nowe Studio — treningi i zapisy online");
    }

    [Fact]
    public void Preview_image_is_a_small_jpeg_for_every_theme()
    {
        foreach (var theme in SiteWidgets.Themes)
        {
            var art = new LinkPreviewArt("Studio Żółć 💪", "Zażółć gęślą jaźń — bardzo długie hasło, które musi się zmieścić w kilku liniach 🔥", "Trener", "Umów trening",
                theme.Bg, theme.Surface, theme.Ink, string.IsNullOrEmpty(theme.Accent) ? "#0284c7" : theme.Accent, null, null);
            var jpeg = LinkPreviewRenderer.Render(art, null, null);
            jpeg.Should().NotBeNull(theme.Key);
            jpeg!.Length.Should().BeLessThan(300_000, "WhatsApp pomija ciężkie obrazki");
            using var bmp = SKBitmap.Decode(jpeg);
            (bmp.Width, bmp.Height).Should().Be((1200, 630));
        }
        LinkPreviewRenderer.Render(new("X", "Y", null, "Z", "zly-kolor", "", "", "", null, null), [1, 2, 3], [4, 5]).Should().NotBeNull("zepsuty plik nie psuje obrazka");
    }

    // ── Zostaw kontakt ──
    [Theory]
    [InlineData("600 700 800", true, false)]
    [InlineData("+48 600-700-800", true, false)]
    [InlineData("ola@example.pl", false, true)]
    [InlineData("ola@example", false, false)]
    [InlineData("12345", false, false)]
    [InlineData("zadzwoń wieczorem", false, false)]
    [InlineData("<b>600700800</b>", false, false)]
    [InlineData(null, false, false)]
    public void One_field_takes_phone_or_email(string? value, bool phone, bool email)
    {
        var (p, m) = SiteLeadRules.ParseContact(value);
        (p is not null, m is not null).Should().Be((phone, email));
    }

    [Fact]
    public void Phone_links_get_the_country_code()
    {
        SiteLeadRules.Digits("600 700 800").Should().Be("48600700800");
        SiteLeadRules.Digits("+48 600 700 800").Should().Be("48600700800");
        SiteLeadRules.Digits("0049 170 1234567").Should().Be("491701234567");
        SiteLeadRules.Digits("123").Should().BeNull();
    }

    private sealed class LeadKit
    {
        public required SiteLeadService Service { get; init; }
        public required IDbContextFactory<ApplicationDbContext> Factory { get; init; }
        public required Mock<IEmailService> Email { get; init; }
        public required Mock<IWebPushService> Push { get; init; }
        public Dictionary<string, string>? Vars { get; set; }

        public static LeadKit Create(DateTime? utc = null, bool emailOn = true)
        {
            var (factory, db) = TestDb.CreateFresh();
            db.PackageOffers.Add(new PackageOffer { Id = 5, Name = "Pakiet 10", IsActive = true, SessionsCount = 10, Price = 1000 });
            db.IntroSessionConfigs.Add(new IntroSessionConfig { TrainerUserId = "t1", IsActive = true, DurationMinutes = 60 });
            db.SaveChanges();
            var trainer = new ApplicationUser { Id = "t1", FirstName = "Ola", LastName = "Test", Email = "trener@example.com" };
            var users = MockUserManagerHelper.Create();
            users.Setup(u => u.FindByIdAsync("t1")).ReturnsAsync(trainer);
            users.Setup(u => u.GetUsersInRoleAsync(Roles.Trainer)).ReturnsAsync([trainer]);
            users.Setup(u => u.GetUsersInRoleAsync(Roles.Admin)).ReturnsAsync([]);
            var email = new Mock<IEmailService>();
            var push = new Mock<IWebPushService>();
            var templates = new Mock<IEmailTemplateService>();
            var prefs = new Mock<INotificationPreferencesService>();
            prefs.Setup(p => p.IsEnabledAsync("t1", NotificationTypes.NewClientPending)).ReturnsAsync(emailOn);
            var clock = new Mock<IAppClock>();
            clock.Setup(c => c.UtcNow).Returns(utc ?? DateTime.UtcNow);
            LeadKit kit = null!;
            templates.Setup(t => t.RenderAsync("trainer-new-lead", It.IsAny<Dictionary<string, string>>()))
                .Callback<string, Dictionary<string, string>>((_, v) => kit.Vars = v).ReturnsAsync(("Temat", "<p>treść</p>"));
            kit = new LeadKit
            {
                Factory = factory, Email = email, Push = push,
                Service = new SiteLeadService(factory, users.Object, email.Object, templates.Object, push.Object, prefs.Object, clock.Object, NullLogger<SiteLeadService>.Instance)
            };
            return kit;
        }
    }

    private static NewSiteLeadDto Lead(string contact = "600 700 800", string name = "Ania") =>
        new() { Name = name, Contact = contact, Goal = "Schudnąć", PackageOfferId = 5, AppUrl = "https://studio.example" };

    [Fact]
    public async Task Contact_is_saved_for_the_trainer_and_announced()
    {
        var kit = LeadKit.Create();
        var dto = Lead(name: "Ania <script>");
        (await kit.Service.SubmitAsync(dto)).Ok.Should().BeTrue();

        var open = await kit.Service.GetOpenAsync("t1", isAdmin: false);
        open.Should().ContainSingle();
        open[0].Phone.Should().Be("600 700 800");
        open[0].Goal.Should().Be("Schudnąć");
        open[0].Interest.Should().Be("Pakiet 10", "nazwa pakietu pochodzi z bazy");
        (await kit.Service.GetOpenAsync("inny-trener", isAdmin: false)).Should().BeEmpty();
        (await kit.Service.GetOpenAsync("admin", isAdmin: true)).Should().ContainSingle();

        kit.Push.Verify(p => p.SendAsync("t1", It.Is<PushMessageDto>(m => m.Url == "/dzis#kontakty")), Times.Once);
        kit.Email.Verify(e => e.SendAsync("trener@example.com", It.IsAny<string>(), "Temat", It.IsAny<string>()), Times.Once);
        kit.Vars!["LeadName"].Should().NotContain("<script>");
        kit.Vars["ContactRow"].Should().Contain("tel:+48600700800");
        kit.Vars["AppLink"].Should().Be("https://studio.example/dzis#kontakty");
    }

    [Fact]
    public async Task Repeated_contact_updates_the_first_one()
    {
        var kit = LeadKit.Create();
        await kit.Service.SubmitAsync(Lead());
        var second = Lead();
        second.Goal = "Mam pytanie";
        second.PackageOfferId = null;
        (await kit.Service.SubmitAsync(second)).Ok.Should().BeTrue();
        var open = await kit.Service.GetOpenAsync("t1", false);
        open.Should().ContainSingle().Which.Goal.Should().Be("Mam pytanie");
        open[0].Interest.Should().Be("Pakiet 10");
        kit.Push.Verify(p => p.SendAsync(It.IsAny<string>(), It.IsAny<PushMessageDto>()), Times.Once, "jedna osoba to jedno powiadomienie");
    }

    [Fact]
    public async Task Bots_empty_forms_and_floods_are_stopped()
    {
        var kit = LeadKit.Create();
        var bot = Lead();
        bot.Website = "http://spam.example";
        (await kit.Service.SubmitAsync(bot)).Ok.Should().BeTrue("bot nie dowiaduje się, że wpadł w pułapkę");
        (await kit.Service.SubmitAsync(Lead(name: " "))).Ok.Should().BeFalse();
        (await kit.Service.SubmitAsync(Lead(contact: "brak"))).Ok.Should().BeFalse();
        (await kit.Service.GetOpenAsync("t1", false)).Should().BeEmpty();

        var ip = "10.9.8." + Random.Shared.Next(1, 250) + "-" + Guid.NewGuid();
        for (var i = 0; i < SiteLeadRules.MaxPerIpPerHour; i++)
        {
            var ok = Lead($"60070080{i}");
            ok.ClientIp = ip;
            (await kit.Service.SubmitAsync(ok)).Ok.Should().BeTrue();
        }
        var flood = Lead("600700899");
        flood.ClientIp = ip;
        (await kit.Service.SubmitAsync(flood)).Ok.Should().BeFalse();
    }

    [Fact]
    public async Task Trainer_can_switch_the_email_off()
    {
        var kit = LeadKit.Create(emailOn: false);
        (await kit.Service.SubmitAsync(Lead())).Ok.Should().BeTrue();
        kit.Email.Verify(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Handled_contacts_leave_the_list_and_old_ones_are_deleted()
    {
        var now = new DateTime(2027, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        var kit = LeadKit.Create(now);
        await using (var db = await kit.Factory.CreateDbContextAsync())
        {
            db.SiteLeads.AddRange(
                new SiteLead { Id = 1, Name = "Świeży", Phone = "1", TrainerUserId = "t1", CreatedAt = now.AddDays(-2) },
                new SiteLead { Id = 2, Name = "Załatwiony dawno", Phone = "2", TrainerUserId = "t1", CreatedAt = now.AddDays(-50), HandledAt = now.AddDays(-31) },
                new SiteLead { Id = 3, Name = "Zapomniany", Phone = "3", TrainerUserId = "t1", CreatedAt = now.AddDays(-181) });
            await db.SaveChangesAsync();
        }
        (await kit.Service.CleanupAsync()).Should().Be(2);
        (await kit.Service.SetHandledAsync(1, true, "inny", false)).Should().BeFalse("cudzego kontaktu nie zamkniesz");
        (await kit.Service.SetHandledAsync(1, true, "t1", false)).Should().BeTrue();
        (await kit.Service.GetOpenAsync("t1", false)).Should().BeEmpty();
        (await kit.Service.SetHandledAsync(1, false, "t1", false)).Should().BeTrue();
        (await kit.Service.DeleteAsync(1, "t1", false)).Should().BeTrue();
        (await kit.Service.GetAsync(1, "t1", false)).Should().BeNull();
    }
}
