namespace PTScheduler.Portal.Entities;

/// <summary>
/// Adres z formularza „powiadom mnie o starcie” (gdy zapisy trenerów są zamknięte). Służy tylko do jednej wiadomości
/// o otwarciu zapisów; po wysyłce adres jest usuwany automatycznie po <see cref="Services.RegistrationLockService.KeepDaysAfterNotify"/> dniach.
/// </summary>
public class LaunchSignup
{
    public int Id { get; set; }
    /// <summary>Adres małymi literami.</summary>
    public string Email { get; set; } = "";
    /// <summary>Skąd przyszła osoba (parametr src linków śledzących), np. „instagram”, „reklama”.</summary>
    public string? Source { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? NotifiedAt { get; set; }
    /// <summary>Promocja zarezerwowana przy zapisie (np. cena założycielska dla pierwszych osób z listy).</summary>
    public int? PromotionId { get; set; }
}
