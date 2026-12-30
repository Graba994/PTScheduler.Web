using PTScheduler.Domain.Enums;

namespace PTScheduler.Application.DTOs;

public class SessionDto
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public string ClientEmail { get; set; } = string.Empty;
    public int SessionTypeId { get; set; }
    public string SessionTypeName { get; set; } = string.Empty;
    public int DurationMinutes { get; set; }
    public string TrainerUserId { get; set; } = string.Empty;
    public string TrainerName { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime => StartTime.AddMinutes(DurationMinutes);
    public SessionStatus Status { get; set; }
    public string? Notes { get; set; }
    public string? CancellationReason { get; set; }
    public bool IsLateCancellation { get; set; }
    public string? MeetingUrl { get; set; }

    // ── Trening w parze ──
    public Guid? PairGroupId { get; set; }
    /// <summary>Wizyta drugiej osoby z pary (ten sam trening).</summary>
    public int? PartnerSessionId { get; set; }
    public int? PartnerClientId { get; set; }
    public string? PartnerName { get; set; }
    public SessionStatus? PartnerStatus { get; set; }
    /// <summary>
    /// Druga wizyta tego samego treningu — w kalendarzu trenera pokazujemy trening raz
    /// (na wizycie prowadzącej), a tę pomijamy.
    /// </summary>
    public bool IsPairFollower { get; set; }
    /// <summary>Wizyta korzysta ze wspólnego pakietu, który za ten trening pobrała druga osoba.</summary>
    public bool SharesPackageSlot { get; set; }

    // ── Zajęcia grupowe ──
    public int? GroupClassId { get; set; }
    public string? GroupName { get; set; }
    /// <summary>Ile osób jest zapisanych na ten termin zajęć (bez wypisanych).</summary>
    public int GroupCount { get; set; }
    public int GroupCapacity { get; set; }
    public bool IsGroupClass => GroupClassId.HasValue;

    // Rezerwacja poza pakietem
    public string? OffPackagePayment { get; set; }
    public bool AwaitingApproval { get; set; }
    public DateTime? HoldUntil { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? PaidVia { get; set; }
    /// <summary>Trening poza pakietem do rozliczenia u trenera (potwierdzony, jeszcze nieopłacony).</summary>
    public bool UnpaidAtTrainer => OffPackagePayment == "trainer" && PaidAt is null && !AwaitingApproval
        && Status is not SessionStatus.Cancelled;
    /// <summary>Trening rozliczany ze wspólnego pakietu pary (1 za trening).</summary>
    public bool PackageShared { get; set; }
    public bool IsPair => PairGroupId.HasValue;
    /// <summary>Partner nadal jest na treningu (nie odwołał).</summary>
    public bool PartnerActive => PartnerStatus is not null and not SessionStatus.Cancelled;
    /// <summary>„Ola + Piotr” dla treningu w parze, gdy obie osoby są zapisane.</summary>
    public string DisplayName => GroupName is not null && !IsPair
        ? $"{GroupName} · {GroupCount}/{GroupCapacity}"
        : PartnerName is not null && PartnerActive && Status != SessionStatus.Cancelled
        ? $"{ClientName} + {PartnerName}" : ClientName;
}

public class CreateSessionDto
{
    public int ClientId { get; set; }
    public int SessionTypeId { get; set; }
    public string TrainerUserId { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public string? Notes { get; set; }
}

public class SessionTypeDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int DurationMinutes { get; set; }
    public bool IsGroup { get; set; }
    public int? MaxParticipants { get; set; }
    public bool IsPair { get; set; }
    public bool IsActive { get; set; } = true;
    public int SessionCount { get; set; }
    /// <summary>Cena pojedynczego treningu online (poza pakietem). Null = nie można kupić pojedynczo.</summary>
    public decimal? SinglePrice { get; set; }
    /// <summary>Tylko z pakietem.</summary>
    public bool RequiresPackage { get; set; }
    /// <summary>Rodzaj treningu zajęć grupowych — nie do rezerwacji 1:1, ale można na niego sprzedać karnet.</summary>
    public bool ForGroupClass { get; set; }
}

public class CreateSessionTypeDto
{
    public string Name { get; set; } = string.Empty;
    public int DurationMinutes { get; set; } = 60;
    public bool IsGroup { get; set; }
    public int? MaxParticipants { get; set; }
    public bool IsPair { get; set; }
    public decimal? SinglePrice { get; set; }
    public bool RequiresPackage { get; set; }
}

public class ClientSummaryDto
{
    public int Id { get; set; }
    public string ApplicationUserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? TrainerUserId { get; set; }
}
