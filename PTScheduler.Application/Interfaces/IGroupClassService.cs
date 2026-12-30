using PTScheduler.Application.DTOs;

namespace PTScheduler.Application.Interfaces;

/// <summary>Zajęcia grupowe: otwarte (zapisy + lista rezerwowa) i stałe małe grupy (ten sam skład co tydzień).</summary>
public interface IGroupClassService
{
    Task<List<GroupClassDto>> GetClassesAsync(string? trainerUserId, bool includeInactive = false);
    Task<GroupClassDto?> GetClassAsync(int id);
    /// <summary>Tworzy lub zapisuje zajęcia (z rodzajem treningu, składem i przeniesieniem przyszłych wizyt po zmianie terminu).</summary>
    Task<int> SaveClassAsync(GroupClassEditDto dto);
    /// <summary>Kończy zajęcia: przyszłe wizyty są odwoływane (z oddaniem wejść z karnetów), lista rezerwowa czyszczona.</summary>
    Task ArchiveClassAsync(int id);

    Task<List<GroupOccurrenceDto>> GetOccurrencesAsync(string? trainerUserId, DateOnly from, DateOnly to);
    Task<GroupOccurrenceDto?> GetOccurrenceAsync(int classId, DateOnly date);
    Task CancelOccurrenceAsync(int classId, DateOnly date, string? reason);
    Task RestoreOccurrenceAsync(int classId, DateOnly date);

    /// <summary>Zapis na termin: wolne miejsce → wizyta; brak miejsca → lista rezerwowa (gdy włączona).</summary>
    Task<GroupEnrollResult> EnrollAsync(int classId, DateOnly date, int clientId, bool byTrainer);
    /// <summary>Wypis z terminu wg zasad zajęć; zwolnione miejsce od razu dostaje pierwsza osoba z listy rezerwowej.</summary>
    Task<bool> LeaveAsync(int classId, DateOnly date, int clientId, bool byTrainer);
    Task LeaveWaitlistAsync(int classId, DateOnly date, int clientId);

    Task SetAttendanceAsync(int sessionId, bool present);
    Task SetAllPresentAsync(int classId, DateOnly date);

    /// <summary>Terminy zajęć dla klienta (jego trener): zapisane, wolne, lista rezerwowa.</summary>
    Task<List<ClientGroupSlotDto>> GetForClientAsync(int clientId);

    /// <summary>Otwarte zajęcia dla gości strony: terminy w oknie zapisów i liczba wolnych miejsc, bez danych osób.</summary>
    Task<List<PublicClassDto>> GetPublicScheduleAsync(int? classId = null);

    /// <summary>Wizyty stałych grup na najbliższe tygodnie (idempotentne). Zwraca liczbę nowych wizyt.</summary>
    Task<int> EnsureScheduleAsync(int? classId = null);
    /// <summary>Zwolnione miejsca → pierwsza osoba z listy (przed czasem granicznym) albo wiadomość o wolnym miejscu.</summary>
    Task<int> ProcessWaitlistAsync();
}

/// <summary>Wiadomości do klienta o zajęciach (push → e-mail, opcjonalnie SMS) — wg planu i ustawień studia.</summary>
public interface IGroupNotifier
{
    Task NotifyAsync(int clientId, string title, string body, string url, bool allowSms);
}
