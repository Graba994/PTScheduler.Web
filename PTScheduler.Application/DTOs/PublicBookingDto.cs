namespace PTScheduler.Application.DTOs;

/// <summary>
/// Public-facing offer card. Returned by IPublicBookingService.GetActiveOfferAsync().
/// IsAvailable=false ⇒ show graceful "currently unavailable" page; UnavailableReason is for admins.
/// </summary>
public class PublicIntroOfferDto
{
    public bool IsAvailable { get; set; }
    public string? UnavailableReason { get; set; }

    public string TrainerUserId { get; set; } = string.Empty;
    public string TrainerName { get; set; } = string.Empty;

    public int DurationMinutes { get; set; }
    public bool IsFree { get; set; }
    public decimal Price { get; set; }
    public decimal? PromoPrice { get; set; }
    public DateTime? PromoValidUntil { get; set; }
    public string? Description { get; set; }

    /// <summary>
    /// Ustawiane przez serwis budujący DTO, na podstawie
    /// <see cref="PTScheduler.Domain.Rules.PromoRules"/> i zegara aplikacji.
    /// Świadomie nie jest liczone tutaj — DTO nie ma dostępu do strefy czasowej,
    /// a poprzednia wersja porównywała z <c>DateTime.Now</c>, czyli z czasem
    /// maszyny zamiast z zegarem ściennym studia.
    /// </summary>
    public bool HasActivePromo { get; set; }

    public decimal EffectivePrice => HasActivePromo ? PromoPrice!.Value : Price;
}

public class BookingDayDto
{
    public DateOnly Date { get; set; }
    public string DayLabel { get; set; } = string.Empty;       // "pon, 12 maj"
    public List<BookingSlotDto> Slots { get; set; } = [];
}

public class BookingSlotDto
{
    public DateTime Start { get; set; }
    public string Label => Start.ToString("HH:mm");
}

public class CreatePublicBookingDto
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? TrainingGoal { get; set; }
    public DateTime SlotStart { get; set; }
    public string TrainerUserId { get; set; } = string.Empty;
    public bool AcceptedTerms { get; set; }
    /// <summary>Pakiet kliknięty na stronie („Wybieram”) — trener widzi go przy wizycie; nic nie jest kupowane.</summary>
    public int? PackageOfferId { get; set; }
    /// <summary>Zapis na zajęcia grupowe zamiast pierwszego spotkania; SlotStart to początek zajęć.</summary>
    public int? GroupClassId { get; set; }

    // Ochrona przed botami: pole-pułapka (ukryte, człowiek go nie wypełnia),
    // moment pokazania formularza i adres IP do limitu rezerwacji.
    public string? Website { get; set; }
    public DateTime? FormShownAtUtc { get; set; }
    public string? ClientIp { get; set; }
}

public class BookingResultDto
{
    public bool SlotUnavailable { get; set; }
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime? ConfirmedSlot { get; set; }
    public string? ClientEmail { get; set; }
    public string? TrainerName { get; set; }
    public int DurationMinutes { get; set; }
    public bool EmailSent { get; set; }
    /// <summary>Nowo utworzony klient (np. do zapisania polecenia).</summary>
    public int? ClientId { get; set; }
    /// <summary>Zajęcia grupowe: zapis trafił na listę rezerwową (numer miejsca w kolejce).</summary>
    public int? WaitPosition { get; set; }
    /// <summary>Ten adres e-mail ma już konto — trzeba się zalogować.</summary>
    public bool AccountExists { get; set; }
}
