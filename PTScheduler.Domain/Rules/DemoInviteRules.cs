using System.Globalization;

namespace PTScheduler.Domain.Rules;

/// <summary>Stan zapisów na hantly.pl, który Portal przekazuje instancji demo (POST /internal/demo/launch).</summary>
/// <param name="Closed">Zapisy były zamknięte w chwili wysłania.</param>
/// <param name="OpensAtUtc">Kiedy się otworzą; null — bez podanej daty.</param>
/// <param name="Waitlist">Działa lista „powiadom mnie”.</param>
/// <param name="Offer">Gotowe zdanie o promocji dla tego stanu, np. „−50% przez 3 miesiące dla pierwszych 50 osób z listy”.</param>
public sealed record DemoLaunch(bool Closed, DateTime? OpensAtUtc, bool Waitlist, string? Offer);

/// <summary>
/// Do czego zaprasza baner w demo: przed startem — do zapisania się na listę, po starcie — do zbudowania własnej aplikacji.
/// O godzinie otwarcia baner zmienia się sam, bo datę zna z góry (nie czeka na wiadomość z Portalu).
/// </summary>
public static class DemoInviteRules
{
    /// <param name="Path">Adres na hantly.pl.</param>
    /// <param name="When">Krótko o terminie, np. „Zamówienia od 1 stycznia, za 2 dni”; null — zapisy otwarte.</param>
    public sealed record View(bool Waiting, string Title, string Text, string Button, string Path, string? When, string? Offer);

    private const string WaitTitle = "Chcesz taką aplikację dla siebie?";
    private static readonly CultureInfo Pl = new("pl-PL");

    public static View For(DemoLaunch? launch, DateTime utcNow)
    {
        if (launch is not { Closed: true } wait || (wait.OpensAtUtc is { } at && utcNow >= at))
            return new(false, "Podoba Ci się? Zbuduj własną aplikację",
                "Twoje logo, kolory i cennik. Trzy kroki, około 5\u00a0minut, bez instalowania.",
                "Zbuduj swoją aplikację", "/register", null,
                // Promocja „dla osób z listy” po starcie już nie obowiązuje nowych — czekamy na aktualną z Portalu.
                launch is { Closed: false } open ? open.Offer : null);

        var when = wait.OpensAtUtc is { } opens ? $"Zamówienia od {Day(opens)}, {Left(opens, utcNow)}" : "Zamówienia ruszają wkrótce";
        return wait.Waitlist
            ? new(true, WaitTitle, "Zapisz się na listę, a damy znać, gdy będzie można ją zamówić.", "Zapisz się na listę", "/start#zapis", when, wait.Offer)
            : new(true, WaitTitle, "Własną zbudujesz w około 5\u00a0minut, z Twoim logo, kolorami i cennikiem.", "Zobacz, kiedy start", "/start", when, null);
    }

    /// <summary>„1 stycznia” albo z godziną, gdy to nie północ.</summary>
    private static string Day(DateTime utc)
    {
        var local = ToPoland(utc);
        return local.TimeOfDay == TimeSpan.Zero ? local.ToString("d MMMM", Pl) : local.ToString("d MMMM 'o' HH:mm", Pl);
    }

    /// <summary>Ile dni kalendarzowych zostało w czasie polskim.</summary>
    private static string Left(DateTime opensUtc, DateTime utcNow) => (ToPoland(opensUtc).Date - ToPoland(utcNow).Date).Days switch
    {
        <= 0 => "już dziś",
        1 => "już jutro",
        var n => $"za {n} dni",
    };

    private static DateTime ToPoland(DateTime utc)
    {
        try { return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw")); }
        catch (TimeZoneNotFoundException) { return utc.AddHours(1); }
    }
}
