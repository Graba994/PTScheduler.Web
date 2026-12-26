namespace PTScheduler.Portal.Entities;

/// <summary>
/// Adres z darmowego narzędzia (kalkulator stawki, wzór regulaminu, ankieta zdrowotna) z osobną zgodą na serię maili.
/// Bez zgody adresu nie zapisujemy (wysyłamy tylko to, o co ktoś poprosił). Wypisanie usuwa wiersz.
/// </summary>
public class MarketingLead
{
    public int Id { get; set; }
    /// <summary>Adres małymi literami.</summary>
    public string Email { get; set; } = "";
    /// <summary>Narzędzie: kalkulator | regulamin | ankieta.</summary>
    public string Tool { get; set; } = "";
    /// <summary>Kod linku śledzącego, z którego przyszła osoba (src), jeśli był.</summary>
    public string? Source { get; set; }
    /// <summary>Ile maili serii już wyszło (0 — tylko wynik).</summary>
    public int Step { get; set; }
    public DateTime? NextAt { get; set; }
    /// <summary>Losowy token do wypisania jednym kliknięciem.</summary>
    public string Token { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSentAt { get; set; }
    /// <summary>Założyła konto trenera na ten adres — seria się kończy.</summary>
    public DateTime? ConvertedAt { get; set; }
}
