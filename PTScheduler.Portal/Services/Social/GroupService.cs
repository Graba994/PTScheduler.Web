using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Grupy i społeczności (np. grupy trenerów na Facebooku). Portal NIE publikuje w grupach — Meta nie pozwala na to aplikacjom,
/// a automat groziłby blokadą konta i strony marki. Zamiast tego: zasady grupy, przypomnienie o dniu autopromocji,
/// szkic posta pod zasady (AI albo gotowe teksty), osobny link śledzący i historia — publikuje właściciel.
/// </summary>
public class GroupService(IDbContextFactory<PortalDbContext> dbFactory, LinkService links, AiService ai, RegistrationLockService registration)
{
    public sealed record Tone(string Key, string Label, string Hint);

    public static readonly Tone[] Tones =
    [
        new("wartosc", "Najpierw wartość", "Konkretna rada dla trenerów, aplikacja dopiero na końcu."),
        new("pytanie", "Pytanie do grupy", "Pytanie, które otwiera rozmowę; aplikacja jako kontekst."),
        new("krotko", "Krótka informacja", "Dla grup, gdzie wolno się promować.")
    ];

    public static readonly string[] SearchPhrases =
        ["trener personalny", "trenerzy personalni biznes", "instruktorzy fitness", "studio treningowe właściciele", "trener online"];

    public static readonly string[] DayNames = ["", "poniedziałki", "wtorki", "środy", "czwartki", "piątki", "soboty", "niedziele"];

    public static List<int> Days(CommunityGroup g) =>
        g.PromoDays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => int.TryParse(d, out var n) ? n : 0).Where(n => n is >= 1 and <= 7).Distinct().Order().ToList();

    /// <summary>Kiedy wolno się promować — po ludzku.</summary>
    public static string When(CommunityGroup g) => g.Rule switch
    {
        GroupRule.Allowed => "zawsze (zgodnie z zasadami)",
        GroupRule.Banned => "bez autopromocji — tylko po zgodzie admina",
        _ => Days(g) is { Count: > 0 } d ? string.Join(", ", d.Select(n => DayNames[n])) : "w wybrane dni (uzupełnij)"
    };

    public static (string Label, string Tone) RuleChip(CommunityGroup g) => g.Rule switch
    {
        GroupRule.Allowed => ("Wolno", "ok"),
        GroupRule.Banned => ("Zakaz", "danger"),
        _ => ("W wybrane dni", "warn")
    };

    /// <summary>Czy dziś (czas polski) jest dzień, w którym wolno opublikować.</summary>
    public static bool CanPostOn(CommunityGroup g, DateTime polandNow) => g.Rule switch
    {
        GroupRule.Allowed => true,
        GroupRule.Banned => false,
        _ => Days(g).Contains(polandNow.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)polandNow.DayOfWeek)
    };

    public static DateTime PolandNow() => RegistrationLockService.ToPoland(DateTime.UtcNow);

    public async Task<List<CommunityGroup>> ListAsync(bool archived = false)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CommunityGroups.AsNoTracking().Where(g => g.Archived == archived).OrderBy(g => g.Name).ToListAsync();
    }

    /// <summary>Grupy, w których dziś jest dzień autopromocji (do „Co dalej” w Przeglądzie).</summary>
    public async Task<List<CommunityGroup>> DueTodayAsync()
    {
        var now = PolandNow();
        return (await ListAsync()).Where(g => g.Rule == GroupRule.Days && CanPostOn(g, now)).ToList();
    }

    public static string? Validate(CommunityGroup g)
    {
        if (string.IsNullOrWhiteSpace(g.Name)) return "Podaj nazwę grupy.";
        if (!string.IsNullOrWhiteSpace(g.Url) && (!Uri.TryCreate(g.Url.Trim(), UriKind.Absolute, out var u) || u.Scheme != "https"))
            return "Link do grupy powinien zaczynać się od https://";
        if (g.Rule == GroupRule.Days && Days(g).Count == 0) return "Zaznacz dni, w które grupa pozwala na autopromocję.";
        return null;
    }

    public async Task<(bool Ok, string Message, int Id)> SaveAsync(CommunityGroup g)
    {
        if (Validate(g) is { } err) return (false, err, g.Id);
        await using var db = await dbFactory.CreateDbContextAsync();
        g.Name = CampaignService.Clip(g.Name, 160);
        g.Url = (g.Url ?? "").Trim();
        g.Members = CampaignService.Clip(g.Members, 40);
        g.Rules = CampaignService.Clip(g.Rules, 1000);
        g.Notes = CampaignService.Clip(g.Notes, 1000);
        g.PromoDays = string.Join(",", Days(g));
        if (g.Id == 0)
        {
            var (link, _) = await links.CreateAsync($"Grupa: {g.Name}", "grupa", "/start");
            g.LinkId = link?.Id;
            db.CommunityGroups.Add(g);
        }
        else
        {
            var cur = await db.CommunityGroups.FirstOrDefaultAsync(x => x.Id == g.Id);
            if (cur is null) return (false, "Nie ma takiej grupy.", 0);
            (cur.Name, cur.Url, cur.Members, cur.Rule, cur.PromoDays, cur.Rules, cur.Notes) = (g.Name, g.Url, g.Members, g.Rule, g.PromoDays, g.Rules, g.Notes);
        }
        await db.SaveChangesAsync();
        return (true, "Zapisano grupę.", g.Id);
    }

    public async Task ArchiveAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.CommunityGroups.Where(g => g.Id == id).ExecuteUpdateAsync(u => u.SetProperty(g => g.Archived, true));
    }

    /// <summary>Link śledzący grupy (krótki adres do wklejenia) i liczby: kliknięcia, zapisy na listę, konta.</summary>
    public async Task<(string? Url, int Clicks, int Signups)> LinkAsync(CommunityGroup g)
    {
        if (g.LinkId is not int lid) return (null, 0, 0);
        await using var db = await dbFactory.CreateDbContextAsync();
        var l = await db.TrackedLinks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lid);
        if (l is null) return (null, 0, 0);
        var signups = await db.LaunchSignups.CountAsync(s => s.Source == l.Code) + await db.Tenants.CountAsync(t => t.SignupSource == l.Code);
        return (links.ShortUrl(l.Code), l.Clicks, signups);
    }

    public async Task<List<CommunityGroupPost>> HistoryAsync(int groupId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CommunityGroupPosts.AsNoTracking().Where(p => p.GroupId == groupId).OrderByDescending(p => p.Id).Take(10).ToListAsync();
    }

    /// <summary>Zapis „opublikowane”: tekst do historii i data ostatniego posta.</summary>
    public async Task MarkPostedAsync(int groupId, string tone, string text)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        db.CommunityGroupPosts.Add(new CommunityGroupPost { GroupId = groupId, Tone = tone, Text = CampaignService.Clip(text, 3000) });
        await db.CommunityGroups.Where(g => g.Id == groupId).ExecuteUpdateAsync(u => u.SetProperty(g => g.LastPostAt, DateTime.UtcNow));
        await db.SaveChangesAsync();
    }

    /// <summary>Szkic posta pod zasady grupy. Bez AI — gotowy tekst w wybranym stylu.</summary>
    public async Task<(string Text, string? Note)> DraftAsync(CommunityGroup g, string tone, string? linkUrl)
    {
        var start = await StartLineAsync();
        var fallback = Fallback(tone, start);
        var t = Tones.FirstOrDefault(x => x.Key == tone) ?? Tones[0];
        var r = await ai.CompleteAsync("group-post", null,
            "Piszesz po polsku posty do grup trenerów personalnych na Facebooku w imieniu twórcy Hantly — aplikacji dla trenerów (grafik, rezerwacje klientów, przypomnienia, płatności). " +
            "Post ma być pomocny dla grupy, szczery i krótki (najwyżej 700 znaków), bez wymyślonych liczb, bez wykrzykników i emotek, w formie neutralnej płciowo. " +
            "Ściśle trzymaj się zasad grupy. Nie dodawaj linku — zostanie dopisany na końcu. Zwróć tylko treść posta.",
            $"Grupa: {g.Name}. Zasady grupy: {(string.IsNullOrWhiteSpace(g.Rules) ? "brak opisu" : g.Rules)}. Styl: {t.Label} — {t.Hint}. {start}",
            maxTokens: 450);
        var body = r.Text?.Trim();
        var text = string.IsNullOrWhiteSpace(body) ? fallback : CampaignService.Clip(body, 1500);
        if (linkUrl is not null) text += $"\n\n{linkUrl}";
        return (text, r.Text is null ? $"AI nie działa ({r.Error ?? "brak odpowiedzi"}) — gotowy tekst do poprawienia." : null);
    }

    private async Task<string> StartLineAsync()
    {
        var s = await registration.GetAsync();
        return s.Closed && s.OpensAt is { } at
            ? $"Hantly startuje {RegistrationLockService.ToPoland(at).ToString("d MMMM", new System.Globalization.CultureInfo("pl-PL"))} — osoby z listy oczekujących dostaną wiadomość w dniu startu."
            : "Hantly jest już dostępne — jest też konto demo bez zakładania konta.";
    }

    public static string Fallback(string tone, string start) => tone switch
    {
        "pytanie" => "Pytanie do trenerów: w czym trzymacie grafik i płatności klientów — zeszyt, arkusz, WhatsApp?\n\n" +
                     "Pytam, bo budujemy Hantly: klient sam umawia się na wolny termin, a przypomnienia i płatności dzieją się same. Chętnie posłucham, czego Wam brakuje. " + start,
        "krotko" => "Hantly — grafik, płatności i przypomnienia dla trenerów personalnych w jednej aplikacji. " + start,
        _ => "Jak ograniczyć odwołane treningi? Najlepiej działają trzy rzeczy: przypomnienie dzień wcześniej, jasne zasady odwołań i płatność z góry za pakiet.\n\n" +
             "Piszę o tym, bo kończę Hantly — aplikację, która robi te trzy rzeczy automatycznie. " + start
    };

    /// <summary>Wiadomość do administratora grupy, w której nie wolno się reklamować.</summary>
    public static string AdminMessage(CommunityGroup g) =>
        $"Dzień dobry, tworzę Hantly — aplikację do grafiku i płatności dla trenerów personalnych. Czy mogę przygotować dla grupy „{g.Name}” coś wartościowego, " +
        "np. kod z dłuższym okresem próbnym dla członków albo krótki live z pytaniami? Chętnie dostosuję się do zasad grupy.";
}
