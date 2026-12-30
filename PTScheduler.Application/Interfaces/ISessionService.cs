using PTScheduler.Application.Scheduling;
using PTScheduler.Application.DTOs;
using PTScheduler.Domain.Enums;

namespace PTScheduler.Application.Interfaces;

public interface ISessionService
{
    Task<List<SessionDto>> GetSessionsAsync(DateTime from, DateTime to, string? trainerUserId = null, int? clientId = null);
    Task<SessionDto?> GetSessionAsync(int id);
    /// <param name="allowOverlap">
    /// Gdy false (domyślnie), kolizja z inną sesją trenera rzuca
    /// <see cref="Exceptions.SlotConflictException"/>. Trener może świadomie
    /// nałożyć terminy, przekazując true.
    /// </param>
    Task<SessionDto> CreateSessionAsync(CreateSessionDto dto, bool allowAwaitingPackage = true, bool allowOverlap = false, bool sendConfirmation = true);
    /// <summary>
    /// Trening w parze: dwie powiązane wizyty (osoba z <paramref name="dto"/> i partner) o tej samej godzinie.
    /// Wspólny pakiet pary pobiera 1 trening; bez niego każda osoba korzysta z własnego pakietu.
    /// Zwraca wizytę osoby z <paramref name="dto"/>.
    /// </summary>
    Task<SessionDto> CreatePairSessionAsync(CreateSessionDto dto, int partnerClientId, bool allowAwaitingPackage = true, bool allowOverlap = false, bool sendConfirmation = true);
    /// <param name="chargeSession">Przy odwołaniu: sesja przepada (późne odwołanie klienta).</param>
    /// <param name="includePartner">Trening w parze: ten sam status dostaje też wizyta drugiej osoby.</param>
    Task UpdateStatusAsync(int id, SessionStatus status, string? cancellationReason = null, string? completionNotes = null,
        bool chargeSession = false, bool includePartner = false);
    /// <param name="includeGroupClasses">Także rodzaje treningu zajęć grupowych (np. do przypisania karnetu).</param>
    Task<List<SessionTypeDto>> GetSessionTypesAsync(bool includeGroupClasses = false);
    Task<List<ClientSummaryDto>> GetClientsAsync(string? trainerUserId = null);
    Task<List<SessionDto>> GetClientSessionsAsync(int clientId, int count = 20);
    Task<List<SessionDto>> GetUpcomingAsync(string? trainerUserId = null, int? clientId = null, int count = 10);
    Task<List<SessionDto>> GetPastSessionsAsync(string? trainerUserId = null, int? clientId = null, int count = 50);
    Task<List<SessionDto>> GetAwaitingPackageAsync(string? trainerUserId = null);
    Task RescheduleAsync(int id, DateTime newStartTime, bool allowOverlap = false);
    Task RestoreAsync(int id);
    /// <summary>
    /// Wizyty, których trener nie oznaczył, stają się „ukończone” <paramref name="grace"/> po końcu
    /// (tylko u trenerów z włączonym AutoCompleteSessions i tylko z ostatnich <paramref name="lookback"/>).
    /// </summary>
    Task<int> AutoCompletePastAsync(DateTime localNow, TimeSpan grace, TimeSpan lookback);
    /// <summary>Czy (i na jakich warunkach) klient może teraz odwołać tę wizytę.</summary>
    Task<CancellationDecision> GetClientCancellationAsync(int id, string clientUserId);
    Task<CancellationDecision> ClientCancelSessionAsync(int id, string clientUserId, string? reason = null);
}
