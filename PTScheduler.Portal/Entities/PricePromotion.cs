namespace PTScheduler.Portal.Entities;

/// <summary>Rodzaj rabatu promocji abonamentu Hantly.</summary>
public static class PromotionKind
{
    /// <summary>−X% na zawsze (dopóki trener nie zrezygnuje z abonamentu).</summary>
    public const string PercentForever = "forever";
    /// <summary>−X% przez pierwsze N miesięcy (tylko rozliczenie miesięczne).</summary>
    public const string PercentMonths = "months";
    /// <summary>Dłuższy okres próbny o N dni.</summary>
    public const string Trial = "trial";
}

/// <summary>
/// Promocja abonamentu dla trenerów (Panel → Promocje): kod, rabat, plany, czas trwania i limit miejsc.
/// Działa z linku <c>/promo/KOD</c> (reklamy), z paska na hantly.pl i z rezerwacji na liście oczekujących.
/// Rabat trafia do Stripe (kupon) albo na rachunki Portalu (osobna pozycja „Rabat”).
/// </summary>
public class PricePromotion
{
    public int Id { get; set; }
    /// <summary>Nazwa widoczna dla trenera, np. „Cena założycielska”.</summary>
    public string Name { get; set; } = "";
    /// <summary>Kod w linku i w kreatorze — wielkie litery, cyfry i myślnik (np. ZALOZYCIEL).</summary>
    public string Code { get; set; } = "";
    public string Kind { get; set; } = PromotionKind.PercentForever;
    /// <summary>Rabat w procentach (1–90) dla rodzajów procentowych.</summary>
    public int Percent { get; set; }
    /// <summary>Ile miesięcy trwa rabat (rodzaj „months”).</summary>
    public int Months { get; set; }
    /// <summary>Dodatkowe dni okresu próbnego (rodzaj „trial”).</summary>
    public int TrialDays { get; set; }
    /// <summary>Plany objęte promocją (id po przecinku); pusto = wszystkie płatne.</summary>
    public string PlanIds { get; set; } = "";
    /// <summary>Od kiedy można skorzystać (UTC); null = od razu.</summary>
    public DateTime? StartsAt { get; set; }
    /// <summary>Do kiedy można skorzystać (UTC); null = bez końca. Rabat „na zawsze” trwa dalej u tych, którzy zdążyli.</summary>
    public DateTime? EndsAt { get; set; }
    /// <summary>Limit miejsc (0 = bez limitu). Liczą się konta z promocją i rezerwacje z listy oczekujących.</summary>
    public int MaxSeats { get; set; }
    /// <summary>Zapis na listę oczekujących (zamknięte zapisy) rezerwuje miejsce w tej promocji.</summary>
    public bool ReserveFromWaitlist { get; set; } = true;
    public bool IsActive { get; set; } = true;
    /// <summary>Pasek na górze hantly.pl i ceny promocyjne w cenniku (tylko jedna promocja naraz).</summary>
    public bool Banner { get; set; }
    /// <summary>Własny tekst paska (pusty = tekst ułożony z warunków promocji).</summary>
    public string? BannerText { get; set; }
    /// <summary>Kupony Stripe: JSON {"forever": "id"} albo {"m3": "id", "m4": "id"} (liczba miesięcy z okresem próbnym).</summary>
    public string? StripeCouponsJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public bool IsPercent => Kind is PromotionKind.PercentForever or PromotionKind.PercentMonths;

    public IReadOnlyList<string> Plans => PlanIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Czy dotyczy planu (płatnego).</summary>
    public bool AppliesTo(Plan plan) => plan.MonthlyPrice > 0 && (Plans.Count == 0 || Plans.Contains(plan.Id));

    /// <summary>„−40% na zawsze”, „−50% przez 3 miesiące”, „+30 dni za darmo”.</summary>
    public string Label => Kind switch
    {
        PromotionKind.PercentForever => $"−{Percent}% na zawsze",
        PromotionKind.PercentMonths => $"−{Percent}% przez {Months} {MonthsWord(Months)}",
        _ => $"+{TrialDays} dni za darmo",
    };

    public static string MonthsWord(int n) =>
        n == 1 ? "miesiąc" : n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? "miesiące" : "miesięcy";
}
