namespace PTScheduler.Application.Interfaces;

/// <summary>Kontakty zostawione na publicznej stronie trenera (formularz „Zostaw kontakt”).</summary>
public interface ISiteLeadService
{
    Task<SiteLeadResult> SubmitAsync(NewSiteLeadDto dto);
    /// <summary>Kontakty czekające na odpowiedź, najnowsze na górze. Trener widzi swoje i bez trenera, administrator wszystkie.</summary>
    Task<List<SiteLeadDto>> GetOpenAsync(string userId, bool isAdmin);
    Task<SiteLeadDto?> GetAsync(int id, string userId, bool isAdmin);
    Task<bool> SetHandledAsync(int id, bool handled, string userId, bool isAdmin);
    Task<bool> DeleteAsync(int id, string userId, bool isAdmin);
    /// <summary>Usuwa kontakty po terminie przechowywania.</summary>
    Task<int> CleanupAsync();
}

public sealed class NewSiteLeadDto
{
    public string? Name { get; set; }
    /// <summary>Telefon albo e-mail — jedno pole.</summary>
    public string? Contact { get; set; }
    public string? Goal { get; set; }
    public string? Message { get; set; }
    public int? PackageOfferId { get; set; }
    /// <summary>Pole-pułapka na boty.</summary>
    public string? Website { get; set; }
    public string? ClientIp { get; set; }
    /// <summary>Adres aplikacji do linku w e-mailu dla trenera.</summary>
    public string? AppUrl { get; set; }
}

/// <param name="Counted">Prawdziwy, nowy kontakt (nie bot i nie poprawka wysłana drugi raz) — dopisujemy go do licznika.</param>
public sealed record SiteLeadResult(bool Ok, string? Error = null, bool Counted = false);

public sealed record SiteLeadDto(int Id, string Name, string? Phone, string? Email, string? Goal, string? Message, string? Interest, DateTime CreatedAt);
