using PTScheduler.Domain.Enums;

namespace PTScheduler.Domain.Entities;

public class Session
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public int SessionTypeId { get; set; }
    public SessionType SessionType { get; set; } = null!;
    public string TrainerUserId { get; set; } = string.Empty;

    public DateTime StartTime { get; set; }
    public SessionStatus Status { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }

    /// <summary>Odwołanie po terminie bezpłatnego odwołania (polityka trenera).</summary>
    public bool IsLateCancellation { get; set; }

    /// <summary>
    /// Sesja zwolniła swoje miejsce w pakiecie (odwołanie z oddaniem lub nieobecność
    /// bez pobrania). Przywrócenie wizyty pobiera je ponownie tylko wtedy.
    /// </summary>
    public bool PackageRefunded { get; set; }

    public int? PackageId { get; set; }
    public SessionPackage? Package { get; set; }

    public int? SeriesId { get; set; }
    public SessionSeries? Series { get; set; }

    /// <summary>Dzień planu zaplanowany na tę wizytę (trener wybiera, co robicie). Null — kolejny dzień z planu.</summary>
    public int? PlanDayId { get; set; }
    public PlanDay? PlanDay { get; set; }

    public string? MeetingUrl { get; set; }
    public string? CalendarEventId { get; set; }
    /// <summary>Skrót stanu wysłanego do Google Calendar — zmiana = trzeba zaktualizować wydarzenie.</summary>
    public string? CalendarSyncFingerprint { get; set; }

    /// <summary>
    /// Ustawiane, gdy przypomnienie 24h zostało w pełni obsłużone (oba kanały
    /// wysłane, pominięte lub porzucone). Dopóki null, sesja jest kandydatem
    /// w kolejnym cyklu. Trwały dedup przeżywa restart usługi.
    /// </summary>
    public DateTime? ReminderSentAt { get; set; }
    /// <summary>Kiedy trener dostał push z kartą „przed treningiem” (jedno powiadomienie na trening).</summary>
    public DateTime? TrainerBriefSentAt { get; set; }

    /// <summary>
    /// Znacznik per-kanał: ustawiany, gdy przypomnienie e-mail zostało wysłane
    /// (lub kanał nie dotyczy tej sesji). Dzięki niemu częściowa awaria drugiego
    /// kanału nie powoduje ponownej wysyłki e-maila w kolejnym cyklu.
    /// </summary>
    public DateTime? ReminderEmailSentAt { get; set; }

    /// <summary>Znacznik per-kanał dla SMS — analogicznie do e-maila.</summary>
    public DateTime? ReminderSmsSentAt { get; set; }
    /// <summary>Dodatkowe przypomnienie 2 h przed wizytą (Client.ExtraReminder) — wysłane.</summary>
    public DateTime? ExtraReminderSentAt { get; set; }
    /// <summary>Kiedy po odwołaniu tej wizyty sprawdziliśmy, kogo zawiadomić o wolnym terminie (raz).</summary>
    public DateTime? FreedNotifiedAt { get; set; }

    /// <summary>
    /// Liczba cykli, w których wysyłka któregoś kanału zawiodła. Po przekroczeniu
    /// limitu przypomnienie jest porzucane (oznaczane jako obsłużone), żeby nie
    /// ponawiać w nieskończoność.
    /// </summary>
    public int ReminderAttempts { get; set; }

    /// <summary>
    /// Trening w parze: każda osoba ma własną wizytę (grafik, przypomnienia, odwołanie, pakiet),
    /// a wspólny identyfikator łączy je w jeden trening w kalendarzu trenera.
    /// </summary>
    public Guid? PairGroupId { get; set; }

    /// <summary>
    /// Wizyta korzysta ze wspólnego pakietu pary, który za ten trening pobrała już druga osoba
    /// (za wspólny trening z pakietu „Duet” schodzi 1, nie 2).
    /// </summary>
    public bool SharesPackageSlot { get; set; }

    /// <summary>Wizyta jednej osoby na zajęciach grupowych (wszystkie osoby z terminu mają ten sam GroupClassId i StartTime).</summary>
    public int? GroupClassId { get; set; }
    public GroupClass? GroupClass { get; set; }

    // ── Rezerwacja poza pakietem (klient nie miał pakietu na ten rodzaj treningu) ──
    /// <summary>„online” — płaci przy rezerwacji, „trainer” — płaci u trenera (gotówka, przelew). Null = z pakietu.</summary>
    public string? OffPackagePayment { get; set; }
    /// <summary>Prośba o termin z płatnością u trenera — czeka na akceptację trenera.</summary>
    public bool AwaitingApproval { get; set; }
    /// <summary>Termin trzymany do opłacenia online (UTC); po tym czasie nieopłacona rezerwacja wygasa.</summary>
    public DateTime? HoldUntil { get; set; }
    /// <summary>Kiedy trening poza pakietem został opłacony (UTC) i jak („online”, „gotówka”, „przelew”).</summary>
    public DateTime? PaidAt { get; set; }
    public string? PaidVia { get; set; }
    /// <summary>Wpłata za trening poza pakietem w ukrytych finansach (nie wlicza się do raportów i paczki dla księgowej).</summary>
    public bool IsHidden { get; set; }

    public ICollection<SessionInvitation> Invitations { get; set; } = [];
}
