using PTScheduler.Domain.Enums;

namespace PTScheduler.Domain.Entities;

/// <summary>
/// Zajęcia grupowe w stałym terminie tygodnia (np. gimnastyka w środy o 18:00).
/// Każda osoba na zajęciach ma własną wizytę (Session z GroupClassId) — dzięki temu
/// przypomnienia, pakiety, odwołania i rozliczenie od osoby działają jak przy treningu 1:1.
/// </summary>
public class GroupClass
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Location { get; set; }
    public string TrainerUserId { get; set; } = string.Empty;

    /// <summary>Rodzaj treningu tworzony razem z zajęciami — po nim schodzą karnety grupowe i liczy się cena.</summary>
    public int SessionTypeId { get; set; }
    public SessionType SessionType { get; set; } = null!;

    public GroupClassKind Kind { get; set; }
    public DayOfWeek Day { get; set; }
    public TimeOnly StartTime { get; set; }
    public int DurationMinutes { get; set; } = 60;
    public int Capacity { get; set; } = 6;
    /// <summary>Cena za jedną osobę za jedne zajęcia (bez karnetu). Null — tylko z karnetem lub bez opłat.</summary>
    public decimal? PricePerPerson { get; set; }

    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; } = true;

    // ── Zasady zajęć (osobne od treningów 1:1) ──
    /// <summary>Bezpłatny wypis do tylu godzin przed zajęciami.</summary>
    public int CancelHours { get; set; } = 12;
    /// <summary>Wypis po terminie — zajęcia przepadają (z karnetu albo do zapłaty).</summary>
    public bool LateCancelCharged { get; set; } = true;
    public bool WaitlistEnabled { get; set; } = true;
    /// <summary>Do tylu godzin przed zajęciami pierwsza osoba z listy rezerwowej wskakuje sama.</summary>
    public int WaitlistCutoffHours { get; set; } = 2;
    /// <summary>Na ile dni do przodu klienci widzą terminy zajęć otwartych i mogą się zapisać.</summary>
    public int BookAheadDays { get; set; } = 14;

    /// <summary>Odwołane terminy (yyyy-MM-dd, po przecinku) — np. święta. Nie tworzą wizyt i nie blokują grafiku.</summary>
    public string CancelledDates { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<GroupClassMember> Members { get; set; } = [];
}

/// <summary>Osoba w stałym składzie grupy — od FromDate dostaje wizyty co tydzień.</summary>
public class GroupClassMember
{
    public int Id { get; set; }
    public int GroupClassId { get; set; }
    public GroupClass GroupClass { get; set; } = null!;
    public int ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public DateOnly FromDate { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Miejsce na liście rezerwowej konkretnego terminu zajęć.</summary>
public class GroupWaitlistEntry
{
    public int Id { get; set; }
    public int GroupClassId { get; set; }
    public GroupClass GroupClass { get; set; } = null!;
    public int ClientId { get; set; }
    public Client Client { get; set; } = null!;
    /// <summary>Początek terminu (zegar ścienny studia, jak Session.StartTime).</summary>
    public DateTime StartTime { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Wskoczył na zajęcia z listy (UTC).</summary>
    public DateTime? PromotedAt { get; set; }
    /// <summary>Po czasie na automatyczne wskakiwanie dostał tylko wiadomość o wolnym miejscu (UTC).</summary>
    public DateTime? NotifiedAt { get; set; }
}
