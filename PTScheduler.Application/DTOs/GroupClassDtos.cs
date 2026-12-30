using PTScheduler.Domain.Enums;

namespace PTScheduler.Application.DTOs;

public class GroupClassDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Location { get; set; }
    public string TrainerUserId { get; set; } = "";
    public string TrainerName { get; set; } = "";
    public int SessionTypeId { get; set; }
    public GroupClassKind Kind { get; set; }
    public DayOfWeek Day { get; set; }
    public TimeOnly StartTime { get; set; }
    public int DurationMinutes { get; set; }
    public int Capacity { get; set; }
    public decimal? PricePerPerson { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; }
    public int CancelHours { get; set; }
    public bool LateCancelCharged { get; set; }
    public bool WaitlistEnabled { get; set; }
    public int WaitlistCutoffHours { get; set; }
    public int BookAheadDays { get; set; }

    /// <summary>Stały skład (dla grupy stałej).</summary>
    public List<GroupPersonDto> Members { get; set; } = [];
    /// <summary>Najbliższy termin (nieodwołany) i jego obłożenie.</summary>
    public DateTime? NextStart { get; set; }
    public int NextBooked { get; set; }
    public int NextWaitlist { get; set; }
    public bool IsFixed => Kind == GroupClassKind.Fixed;
}

public class GroupPersonDto
{
    public int ClientId { get; set; }
    public string Name { get; set; } = "";
}

public class GroupClassEditDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Location { get; set; }
    public string TrainerUserId { get; set; } = "";
    public GroupClassKind Kind { get; set; } = GroupClassKind.Fixed;
    public DayOfWeek Day { get; set; } = DayOfWeek.Wednesday;
    public TimeOnly StartTime { get; set; } = new(18, 0);
    public int DurationMinutes { get; set; } = 60;
    public int Capacity { get; set; } = 4;
    public decimal? PricePerPerson { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public int CancelHours { get; set; } = 12;
    public bool LateCancelCharged { get; set; } = true;
    public bool WaitlistEnabled { get; set; } = true;
    public int WaitlistCutoffHours { get; set; } = 2;
    public int BookAheadDays { get; set; } = 14;
    /// <summary>Skład stałej grupy (ignorowany dla zajęć otwartych).</summary>
    public List<int> MemberIds { get; set; } = [];
}

/// <summary>Jeden termin zajęć: lista osób z obecnością i płatnością, lista rezerwowa, suma.</summary>
public class GroupOccurrenceDto
{
    public int ClassId { get; set; }
    public string Name { get; set; } = "";
    public GroupClassKind Kind { get; set; }
    public DateTime Start { get; set; }
    public int DurationMinutes { get; set; }
    public int Capacity { get; set; }
    public decimal? PricePerPerson { get; set; }
    public bool IsCancelled { get; set; }
    public string? Location { get; set; }
    public List<GroupSeatDto> People { get; set; } = [];
    public List<GroupWaitDto> Waitlist { get; set; } = [];

    public int Booked => People.Count(p => p.Status != SessionStatus.Cancelled);
    public int FreeSeats => Math.Max(0, Capacity - Booked);
    public int Present => People.Count(p => p.Status == SessionStatus.Completed);
    /// <summary>Należność za termin: obecni płacący na miejscu × cena (karnety rozliczone przy sprzedaży).</summary>
    public decimal Due => People.Where(p => p.Status == SessionStatus.Completed && !p.FromPackage).Sum(_ => PricePerPerson ?? 0);
    public decimal Collected => People.Where(p => p.PaidAt is not null && !p.FromPackage).Sum(_ => PricePerPerson ?? 0);
}

public class GroupSeatDto
{
    public int SessionId { get; set; }
    public int ClientId { get; set; }
    public string Name { get; set; } = "";
    public SessionStatus Status { get; set; }
    public bool IsLateCancellation { get; set; }
    public bool FromPackage { get; set; }
    public string? PackageName { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? PaidVia { get; set; }
    public bool FromWaitlist { get; set; }
}

public class GroupWaitDto
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? NotifiedAt { get; set; }
}

/// <summary>Termin zajęć z punktu widzenia klienta.</summary>
public class ClientGroupSlotDto
{
    public int ClassId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Location { get; set; }
    public GroupClassKind Kind { get; set; }
    public DateTime Start { get; set; }
    public int DurationMinutes { get; set; }
    public int Capacity { get; set; }
    public int Booked { get; set; }
    public decimal? PricePerPerson { get; set; }
    public int? SessionId { get; set; }
    /// <summary>Miejsce na liście rezerwowej (1 = następny), null — nie czeka.</summary>
    public int? WaitPosition { get; set; }
    public bool WaitlistEnabled { get; set; }
    public bool CanEnroll { get; set; }
    public bool FreeLeave { get; set; }
    public int CancelHours { get; set; }
    public bool HasPackage { get; set; }
    public bool IsEnrolled => SessionId is not null;
    public int FreeSeats => Math.Max(0, Capacity - Booked);
}

public enum GroupEnrollOutcome { Enrolled, Waitlisted, Full, Closed, Already }

public record GroupEnrollResult(GroupEnrollOutcome Outcome, int? SessionId = null, int? Position = null);
