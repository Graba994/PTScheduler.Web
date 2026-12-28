namespace PTScheduler.Domain.Entities;

/// <summary>
/// Kontakt zostawiony na stronie trenera („Zostaw kontakt”) — ktoś, kto nie jest jeszcze gotowy na rezerwację.
/// To nie jest konto ani klient: tylko imię, telefon albo e-mail i to, w czym pomóc. Żyje krótko
/// (SiteLeadRules) — załatwione znika po miesiącu, każde najpóźniej po pół roku.
/// </summary>
public class SiteLead
{
    public int Id { get; set; }
    /// <summary>Trener, który odbiera kontakt (null — widzą go wszyscy trenerzy studia).</summary>
    public string? TrainerUserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    /// <summary>„Schudnąć”, „Mam pytanie”… — wybrane w formularzu.</summary>
    public string? Goal { get; set; }
    public string? Message { get; set; }
    /// <summary>Nazwa pakietu, od którego zaczął się kontakt (kliknięte „Wybieram”).</summary>
    public string? Interest { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? HandledAt { get; set; }
}
