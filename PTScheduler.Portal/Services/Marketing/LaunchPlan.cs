namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// Plan kampanii startu (np. 1 stycznia): fazy liczone od daty otwarcia zapisów i tematy filmów/postów w każdej fazie.
/// Czysta logika (bez bazy i AI) — agent (LaunchAgent) wybiera z niej kolejny temat, którego jeszcze nie było.
/// </summary>
public static class LaunchPlan
{
    public enum Phase { Teaser, Countdown, Launch, Growth }

    public sealed record Topic(string Key, string Brief);

    /// <summary>Ile pełnych dni (czas polski) do startu; ujemne — po starcie.</summary>
    public static int DaysTo(DateTime launchUtc, DateTime nowUtc) =>
        DateOnly.FromDateTime(InstagramRules.ToWarsaw(launchUtc)).DayNumber - DateOnly.FromDateTime(InstagramRules.ToWarsaw(nowUtc)).DayNumber;

    public static Phase PhaseOf(DateTime launchUtc, DateTime nowUtc) => DaysTo(launchUtc, nowUtc) switch
    {
        > 14 => Phase.Teaser,
        > 0 => Phase.Countdown,
        >= -7 => Phase.Launch,
        _ => Phase.Growth,
    };

    public static string Label(Phase p) => p switch
    {
        Phase.Teaser => "Zaciekawienie",
        Phase.Countdown => "Odliczanie",
        Phase.Launch => "Start",
        _ => "Wzrost",
    };

    public static string Description(Phase p) => p switch
    {
        Phase.Teaser => "Bolączki trenerów i zapowiedź — zbieramy obserwujących i zapisy na listę „powiadom mnie”.",
        Phase.Countdown => "Pokaz funkcji, cena założycielska i odliczanie do otwarcia zapisów.",
        Phase.Launch => "Zapisy otwarte: jak zacząć, ograniczone miejsca w promocji, pierwsze dni z aplikacją.",
        _ => "Stały rytm: poradniki, historie trenerów, funkcje — oferta najwyżej co kilka publikacji.",
    };

    /// <summary>Tematy reklam w fazie (brief dla scenarzysty) — kolejność = priorytet.</summary>
    public static Topic[] Topics(Phase p) => p switch
    {
        Phase.Teaser =>
        [
            new("t-chaos", "Chaos w grafiku: treningi umawiane w dziesiątkach wiadomości i przekładane w ostatniej chwili."),
            new("t-przelewy", "Gonienie klientów o przelewy i liczenie wejść z karnetów w zeszycie."),
            new("t-nieobecnosci", "Odwołania w ostatniej chwili i puste okienka, za które nikt nie płaci."),
            new("t-wizerunek", "Trener z własną aplikacją pod swoją marką wygląda profesjonalnie — zamiast prywatnego numeru i arkusza."),
            new("t-asystent", "Asystent AI, który rano mówi, kto przychodzi, kto zalega i kto może odejść."),
            new("t-excel", "Excel i notatki w telefonie kontra jedno miejsce na klientów, plany i płatności."),
        ],
        Phase.Countdown =>
        [
            new("c-zapisy", "Pokaz: klient sam zapisuje się na wolny termin i dostaje przypomnienie."),
            new("c-platnosci", "Pokaz: BLIK i pakiety, które odliczają się same."),
            new("c-plany", "Pokaz: plan treningowy w telefonie klienta z ciężarami z poprzedniego treningu."),
            new("c-aplikacja", "Pokaz: aplikacja z nazwą, logo i kolorem trenera — gotowa w kilka minut."),
            new("c-cena", "Cena założycielska dla pierwszych trenerów — tylko na starcie."),
        ],
        Phase.Launch =>
        [
            new("l-otwarte", "Zapisy otwarte — zbuduj swoją aplikację dziś, start za darmo."),
            new("l-jak-zaczac", "Jak zacząć w 5 minut: nazwa, oferta, godziny, link do klientów."),
            new("l-miejsca", "Ostatnie miejsca w cenie założycielskiej."),
        ],
        _ =>
        [
            new("g-dzien", "Dzień trenera z Hantly: od porannego planu do rozliczeń wieczorem."),
            new("g-klient", "Jak to wygląda u klienta trenera: zapis, przypomnienie, trening z planem."),
            new("g-oszczednosc", "Ile czasu w tygodniu oddaje trenerowi aplikacja — konkretne zadania, które znikają."),
            new("g-retencja", "Klienci, którzy przestają przychodzić — jak asystent wyłapuje ich na czas."),
        ],
    };

    /// <summary>Wezwanie do działania w fazie: przed startem lista „powiadom mnie”, potem rejestracja.</summary>
    public static string Cta(Phase p, string site) => p is Phase.Teaser or Phase.Countdown
        ? $"zapisz się na listę i dostań wiadomość o starcie: {site}/start"
        : $"zbuduj swoją aplikację za darmo: {site}";

    /// <summary>Brief filmu dla scenarzysty: temat + faza + odliczanie + promocja + CTA.</summary>
    public static string Brief(Phase p, Topic t, int daysTo, string? promo, string site)
    {
        var parts = new List<string> { t.Brief };
        if (p == Phase.Teaser) parts.Add("Nie zdradzaj wszystkiego — zapowiedź, że coś się zbliża.");
        if (p == Phase.Countdown && daysTo > 0) parts.Add($"Do otwarcia zapisów zostało {daysTo} {Days(daysTo)} — możesz to wykorzystać w haku albo na końcu.");
        if (p == Phase.Launch) parts.Add("Zapisy są otwarte od teraz.");
        if (promo is { Length: > 0 } && p is not Phase.Teaser) parts.Add($"Promocja: {promo}.");
        parts.Add($"Wezwanie do działania: {Cta(p, site)}.");
        return string.Join(" ", parts);
    }

    /// <summary>Brief dla autopilota postów (grafiki i karuzele) w tej fazie.</summary>
    public static string PostBrief(Phase p, int daysTo, string? promo, string site) => p switch
    {
        Phase.Teaser => $"Kampania przed startem Hantly ({daysTo} {Days(daysTo)} do otwarcia zapisów): bolączki trenerów, porady, zapowiedź. CTA: {Cta(p, site)}.",
        Phase.Countdown => $"Odliczanie do startu Hantly — zostało {daysTo} {Days(daysTo)}: konkretne funkcje{(promo is { Length: > 0 } ? $", {promo}" : "")}. CTA: {Cta(p, site)}.",
        Phase.Launch => $"Start Hantly — zapisy otwarte{(promo is { Length: > 0 } ? $", {promo}" : "")}. CTA: {Cta(p, site)}.",
        _ => $"Porady dla trenerów personalnych i funkcje Hantly; oferta najwyżej raz na 5 postów. CTA: {Cta(p, site)}.",
    };

    /// <summary>Kolejny temat fazy, którego jeszcze nie było; gdy wszystkie były — najdawniej użyty.</summary>
    public static Topic NextTopic(Phase p, IReadOnlyList<string> usedNewestFirst)
    {
        var topics = Topics(p);
        return topics.FirstOrDefault(t => !usedNewestFirst.Contains(t.Key))
            ?? topics.OrderByDescending(t => usedNewestFirst.ToList().IndexOf(t.Key)).First();
    }

    public static string Days(int n) => n == 1 ? "dzień" : "dni";
}
