namespace PTScheduler.Domain.Entities;

/// <summary>
/// Dzienna suma zdarzeń na stronie trenera (wejścia, zapisy, kontakty). Tylko liczby: bez adresów IP,
/// ciasteczek i jakiegokolwiek identyfikatora osoby — z tej tabeli nie da się odczytać, kto wszedł.
/// </summary>
public class SiteStat
{
    public int Id { get; set; }
    /// <summary>Dzień według zegara studia.</summary>
    public DateOnly Day { get; set; }
    /// <summary>Rodzaj zdarzenia (SiteStatKinds).</summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>Skąd przyszło wejście albo wybrany cel; puste, gdy nie dotyczy.</summary>
    public string Key { get; set; } = string.Empty;
    public int Count { get; set; }
}
