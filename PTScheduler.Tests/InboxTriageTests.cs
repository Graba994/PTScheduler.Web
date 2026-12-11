using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Porządki w Poczcie: reguły ważności, odczyt odpowiedzi AI, kolejność listy, ręczna ważność i archiwizacja szumu.</summary>
public class InboxTriageTests
{
    private static InboxTriage.Input In(string sender, string subject, string text, bool tenant = false, bool lastFromUs = false, bool unsub = false) =>
        new(sender, subject, text, tenant, lastFromUs, unsub);

    [Fact]
    public void Rules_RankPeopleAboveNotificationsAndNewsletters()
    {
        InboxTriage.Rules(In("ola@gmail.com", "Pytanie o cennik", "Dzień dobry, ile kosztuje plan dla studia?")).Should()
            .BeEquivalentTo(new { Priority = InboxTriage.Important, Category = "klient" });
        InboxTriage.Rules(In("jan@studio.pl", "Nie działa kalendarz", "Pomocy", tenant: true)).Category.Should().Be("trener");
        InboxTriage.Rules(In("security@mail.instagram.com", "New login to Instagram", "We noticed a new login")).Should()
            .BeEquivalentTo(new { Priority = InboxTriage.Important, Category = "bezpieczenstwo" });
        InboxTriage.Rules(In("news@firma.pl", "Nowości grudnia", "Promocje", unsub: true)).Should()
            .BeEquivalentTo(new { Priority = InboxTriage.Noise, Category = "newsletter" });
        InboxTriage.Rules(In("no-reply@stripe.com", "Your invoice", "Invoice paid")).Should()
            .BeEquivalentTo(new { Priority = InboxTriage.Normal, Category = "platnosci" });
        InboxTriage.Rules(In("noreply@github.com", "Build passed", "All checks passed")).Category.Should().Be("powiadomienie");
        // Po naszej odpowiedzi nic nie trzeba robić — najwyżej „do przeczytania”.
        InboxTriage.Rules(In("ola@gmail.com", "Pytanie", "Dzięki!", lastFromUs: true)).Priority.Should().Be(InboxTriage.Normal);
    }

    [Theory]
    [InlineData("""{"priorytet": 4, "kategoria": "Platnosci", "podsumowanie": "Trenerowi nie przeszła płatność — sprawdź Stripe."}""", 4, "platnosci")]
    [InlineData("Oto ocena:\n```json\n{\"priorytet\": 9, \"kategoria\": \"cos\", \"podsumowanie\": \"Reklama SEO.\"}\n```", 4, "inne")]
    public void Parse_ReadsModelReply(string reply, int priority, string category)
    {
        var v = InboxTriage.Parse(reply);
        v.Should().NotBeNull();
        v!.Priority.Should().Be(priority);
        v.Category.Should().Be(category);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nie wiem")]
    [InlineData("""{"priorytet": "wysoki"}""")]
    [InlineData("""{"priorytet": 3, "podsumowanie": ""}""")]
    public void Parse_RejectsBadReplies(string? reply) => InboxTriage.Parse(reply).Should().BeNull();

    [Fact]
    public void Prompt_HidesSenderAddressAndContacts()
    {
        var p = InboxTriage.UserPrompt(In("ola.kowalska@gmail.com", "Pytanie", "Zadzwoń 600 100 200 albo napisz na ola.kowalska@gmail.com"));
        p.Should().Contain("gmail.com").And.NotContain("ola.kowalska").And.NotContain("600 100 200");
    }

    private static (InboxService Inbox, IDbContextFactory<PortalDbContext> Db) Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<CreditService>();
        services.AddScoped<AiService>();
        services.AddScoped<AssistantService>();
        services.AddScoped<InboxService>();
        var sp = services.BuildServiceProvider();
        return (sp.GetRequiredService<InboxService>(), sp.GetRequiredService<IDbContextFactory<PortalDbContext>>());
    }

    private static JsonElement Msg(string id, string from, string subject, string text, string? html = null) =>
        JsonDocument.Parse(JsonSerializer.Serialize(new { items = new[] { new {
            MessageId = id, From = new { Name = (string?)null, Address = from }, To = new[] { new { Address = "kontakt@hantly.pl" } },
            Subject = subject, ExtractedMarkdownMessage = text, RawHtmlBody = html } } })).RootElement;

    [Fact]
    public async Task Triage_SortsImportantFirst_AndArchivesOnlyNoiseOnRequest()
    {
        var (inbox, dbf) = Build();
        await inbox.ReceiveAsync(Msg("<n@x>", "news@sklep.pl", "Wyprzedaż", "Rabaty", "<p>Rabaty</p><a href='#'>Wypisz się</a>"));
        await inbox.ReceiveAsync(Msg("<g@x>", "noreply@github.com", "Build passed", "All checks passed"));
        await inbox.ReceiveAsync(Msg("<o@x>", "ola@gmail.com", "Pytanie o plan dla studia", "Dzień dobry, ile kosztuje plan dla 3 trenerów?"));

        (await inbox.TriagePendingAsync()).Should().Be(3); // AI wyłączone — reguły
        (await inbox.TriagePendingAsync()).Should().Be(0);

        var list = await inbox.ListAsync(InboxFolder.Inbox, null);
        list.Select(t => t.Counterpart).Should().Equal("ola@gmail.com", "noreply@github.com", "news@sklep.pl");
        list[0].Summary.Should().Be("Dzień dobry, ile kosztuje plan dla 3 trenerów?");
        list[0].TriageSource.Should().Be("reguly");

        // Ręczna ważność zostaje do nowej wiadomości.
        await inbox.SetPriorityAsync(list[1].Id, InboxTriage.Urgent);
        (await inbox.TriagePendingAsync()).Should().Be(0);
        (await inbox.ListAsync(InboxFolder.Inbox, null))[0].Counterpart.Should().Be("noreply@github.com");

        (await inbox.ArchiveNoiseAsync()).Should().Be(1);
        await using var db = await dbf.CreateDbContextAsync();
        (await db.InboxThreads.SingleAsync(t => t.Counterpart == "news@sklep.pl")).Folder.Should().Be(InboxFolder.Archived);
        (await db.InboxThreads.CountAsync()).Should().Be(3); // nic nie usunięto
    }
}
