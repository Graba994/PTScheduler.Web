using Microsoft.Extensions.DependencyInjection;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Constants;
using PTScheduler.Domain.Entities;
using PTScheduler.Domain.Enums;
using PTScheduler.Domain.Rules;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

public class PublicBookingService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    UserManager<ApplicationUser> userManager,
    ITrainerAvailabilityService availabilityService,
    IEmailService emailService,
    IEmailTemplateService emailTemplateService,
    IAppClock clock,
    ILogger<PublicBookingService> logger,
    IServiceScopeFactory scopes,
    IGroupClassService groups) : IPublicBookingService
{
    private const string IntroSessionTypeName = "Sesja wstępna";
    private static readonly CultureInfo PlCulture = CultureInfo.GetCultureInfo("pl-PL");

    public async Task<PublicIntroOfferDto> GetActiveOfferAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var configs = await db.IntroSessionConfigs
            .AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Id)
            .ToListAsync();

        // Only accounts that are actually trainers may be surfaced publicly —
        // an administrator account must never appear as a trainer.
        ApplicationUser? trainer = null;
        IntroSessionConfig? cfg = null;
        foreach (var candidate in configs)
        {
            var user = await userManager.FindByIdAsync(candidate.TrainerUserId);
            if (user is null) continue;
            if (!await userManager.IsInRoleAsync(user, Roles.Trainer)) continue;
            trainer = user;
            cfg = candidate;
            break;
        }

        if (cfg is null || trainer is null)
            return new PublicIntroOfferDto
            {
                IsAvailable = false,
                UnavailableReason = "Brak skonfigurowanej oferty wstępnej. Trener musi włączyć ofertę w ustawieniach."
            };

        return new PublicIntroOfferDto
        {
            IsAvailable = true,
            TrainerUserId = cfg.TrainerUserId,
            TrainerName = ResolveTrainerName(trainer),
            DurationMinutes = cfg.DurationMinutes,
            IsFree = cfg.IsFree,
            Price = cfg.Price,
            PromoPrice = cfg.PromoPrice,
            PromoValidUntil = cfg.PromoValidUntil,
            HasActivePromo = PromoRules.IsActive(cfg.PromoPrice, cfg.PromoValidUntil, clock.Today),
            Description = cfg.Description
        };
    }

    public async Task<List<BookingDayDto>> GetUpcomingSlotsAsync(string trainerUserId, int durationMinutes, int daysAhead = 14)
    {
        var result = new List<BookingDayDto>();
        var today = clock.Today;

        for (var i = 1; i <= daysAhead; i++)
        {
            var date = today.AddDays(i);
            var slots = await availabilityService.GetAvailableSlotsAsync(trainerUserId, date, durationMinutes);
            var available = slots.Where(s => s.IsAvailable).ToList();
            if (available.Count == 0) continue;

            result.Add(new BookingDayDto
            {
                Date = date,
                DayLabel = Capitalize(date.ToDateTime(TimeOnly.MinValue).ToString("dddd, d MMMM", PlCulture)),
                Slots = available.Select(s => new BookingSlotDto { Start = s.Start }).ToList()
            });
        }

        return result;
    }

    // Limity anty-spam dla anonimowego formularza (w pamięci instancji — wystarczy,
    // bo tenant to jeden kontener). Bot bez nich mógł zająć wszystkie terminy
    // i wysyłać setki maili powitalnych przez SMTP trenera.
    private const int MaxBookingsPerIpPerHour = 3;
    private const int MaxBookingsPerTrainerPerDay = 20;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<DateTime>> RecentBookings = new();

    private static bool TryReserveQuota(string key, int limit, TimeSpan window)
    {
        var now = DateTime.UtcNow;
        var list = RecentBookings.GetOrAdd(key, _ => []);
        lock (list)
        {
            list.RemoveAll(t => now - t > window);
            if (list.Count >= limit) return false;
            list.Add(now);
            return true;
        }
    }

    /// <summary>Wspólne dla obu formularzy: ochrona przed botami, limity i wymagane pola. Null — można zapisywać.</summary>
    private BookingResultDto? Refuse(CreatePublicBookingDto dto)
    {
        if (!string.IsNullOrWhiteSpace(dto.Website))
        {
            logger.LogWarning("Public booking rejected: honeypot filled (IP {Ip}).", dto.ClientIp);
            return Fail("Nie udało się zarezerwować terminu. Spróbuj ponownie.");
        }
        if (dto.FormShownAtUtc is { } shown && DateTime.UtcNow - shown < TimeSpan.FromSeconds(3))
            return Fail("Formularz został wysłany zbyt szybko. Sprawdź dane i spróbuj ponownie.");
        if (!string.IsNullOrEmpty(dto.ClientIp)
            && !TryReserveQuota($"ip:{dto.ClientIp}", MaxBookingsPerIpPerHour, TimeSpan.FromHours(1)))
            return Fail("Zbyt wiele rezerwacji z tego urządzenia. Spróbuj za godzinę albo skontaktuj się z trenerem.");
        if (!TryReserveQuota($"trainer:{dto.TrainerUserId}", MaxBookingsPerTrainerPerDay, TimeSpan.FromDays(1)))
            return Fail("Chwilowo nie przyjmujemy nowych rezerwacji online. Skontaktuj się z trenerem.");

        if (!dto.AcceptedTerms)
            return Fail("Aby zarezerwować, musisz zaakceptować warunki.");
        if (string.IsNullOrWhiteSpace(dto.FirstName) || string.IsNullOrWhiteSpace(dto.LastName))
            return Fail("Imię i nazwisko są wymagane.");
        if (string.IsNullOrWhiteSpace(dto.Email) || !dto.Email.Contains('@'))
            return Fail("Podaj prawidłowy adres email.");
        if (string.IsNullOrWhiteSpace(dto.TrainerUserId))
            return Fail("Brak trenera dla rezerwacji.");
        return null;
    }

    public async Task<BookingResultDto> CreateBookingAsync(CreatePublicBookingDto dto, string appBaseUrl)
    {
        if (Refuse(dto) is { } refused) return refused;
        // SlotStart to zegar ścienny, więc porównanie musi iść przez zegar
        // aplikacji. DateTime.Now dałoby czas maszyny — w kontenerze UTC,
        // co przesuwało próg o offset strefy.
        // Identity i zapis wizyty korzystają z jednego kontekstu w osobnym zakresie Blazora.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var accounts = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var tx = await TrainerSchedule.BeginAsync(db, dto.TrainerUserId);
        if (dto.SlotStart < clock.LocalNow.AddMinutes(15))
            return Unavailable();

        var cfg = await db.IntroSessionConfigs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TrainerUserId == dto.TrainerUserId && c.IsActive);
        if (cfg is null)
            return Fail("Oferta sesji wstępnej jest nieaktywna.");

        var trainerAccount = await accounts.FindByIdAsync(dto.TrainerUserId);
        if (trainerAccount is null || !await accounts.IsInRoleAsync(trainerAccount, Roles.Trainer))
            return Fail("Oferta sesji wstępnej jest nieaktywna.");

        if (!await availabilityService.IsSlotFreeAsync(dto.TrainerUserId, dto.SlotStart, cfg.DurationMinutes))
            return Unavailable();

        var emailNorm = dto.Email.Trim();
        if (await accounts.FindByEmailAsync(emailNorm) is not null)
            return new() { AccountExists = true, ErrorMessage = "Konto z tym adresem email już istnieje. Zaloguj się, aby zarezerwować sesję z poziomu konta." };

        // Lazy-create or fetch the "Sesja wstępna" SessionType matching this duration.
        // Different durations get different rows so trainer with 30/60/90 intros each gets its own entry.
        var sessionType = await db.SessionTypes
            .FirstOrDefaultAsync(t => t.Name == IntroSessionTypeName && t.DurationMinutes == cfg.DurationMinutes);
        if (sessionType is null)
        {
            sessionType = new SessionType
            {
                Name = IntroSessionTypeName,
                DurationMinutes = cfg.DurationMinutes,
                IsActive = true
            };
            db.SessionTypes.Add(sessionType);
            await db.SaveChangesAsync();
        }

        var (user, client, failed) = await AddClientAsync(db, accounts, dto);
        if (failed is not null) return Fail(failed);

        // Pakiet wybrany na stronie to tylko informacja dla trenera (nazwa z bazy, nie z formularza).
        var package = dto.PackageOfferId is int offerId
            ? await db.PackageOffers.Where(o => o.Id == offerId && o.IsActive).Select(o => o.Name).FirstOrDefaultAsync() : null;

        var session = new Session
        {
            ClientId = client.Id,
            SessionTypeId = sessionType.Id,
            TrainerUserId = dto.TrainerUserId,
            StartTime = dto.SlotStart,
            Status = SessionStatus.Scheduled,
            Notes = "Pierwsza wizyta · Rezerwacja online" + (package is null ? "" : $" · Wybrany pakiet: {package}")
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();

        if (tx is not null) await tx.CommitAsync();

        // Send confirmation/notification emails. Failures here MUST NOT undo the booking —
        // the slot is already reserved. Just log so the trainer can resend manually.
        var trainer = trainerAccount;
        var trainerName = ResolveTrainerName(trainer);
        var emailSent = false;

        try
        {
            var setPwLink = await ClientInvitationService.BuildLinkAsync(accounts, user, appBaseUrl);
            var when = Capitalize(dto.SlotStart.ToString("dddd, d MMMM, HH:mm", PlCulture));
            var effectivePrice = PromoRules.IsActive(cfg.PromoPrice, cfg.PromoValidUntil, clock.Today)
                ? cfg.PromoPrice!.Value : cfg.Price;
            var price = cfg.IsFree
                ? "<strong style=\"color:#16a34a\">bezpłatnie</strong>"
                : $"<strong>{effectivePrice.ToString("N2", PlCulture)} zł</strong>";
            var clientVars = new Dictionary<string, string>
            {
                ["ClientName"] = System.Net.WebUtility.HtmlEncode(user.FirstName ?? ""),
                ["TrainerName"] = trainerName,
                ["SessionDate"] = when,
                ["Duration"] = cfg.DurationMinutes.ToString(),
                ["Price"] = price,
                ["SetPasswordLink"] = setPwLink,
                ["AccentColor"] = "#0284C7"
            };
            var (clientSubject, clientHtml) = await emailTemplateService.RenderAsync("client-welcome", clientVars);
            await emailService.SendAsync(emailNorm, $"{user.FirstName} {user.LastName}".Trim(),
                clientSubject, clientHtml);

            emailSent = true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Client confirmation failed for session {SessionId}", session.Id);
        }

        try
        {
            var when = Capitalize(dto.SlotStart.ToString("dddd, d MMMM, HH:mm", PlCulture));
            if (!string.IsNullOrEmpty(trainer?.Email))
            {
                // Dane z anonimowego formularza — kodujemy, żeby nie dało się wstrzyknąć
                // HTML/linków do maila trenera.
                static string H(string? v) => System.Net.WebUtility.HtmlEncode(v ?? "");
                var phoneRow = string.IsNullOrEmpty(dto.Phone) ? "" :
                    $"<p style=\"margin:6px 0\"><strong>📞 Telefon:</strong> {H(dto.Phone)}</p>";
                var goalRow = string.IsNullOrEmpty(dto.TrainingGoal) ? "" :
                    $"<p style=\"margin:10px 0 0;padding-top:8px;border-top:1px solid #e5e7eb\"><strong>🎯 Cel treningowy:</strong><br/>{H(dto.TrainingGoal)}</p>";
                if (package is not null)
                    goalRow = $"<p style=\"margin:6px 0\"><strong>🎟️ Wybrany pakiet:</strong> {H(package)}</p>" + goalRow;
                var trainerVars = new Dictionary<string, string>
                {
                    ["TrainerName"] = trainerName,
                    ["ClientName"] = H($"{client.FirstName} {client.LastName}"),
                    ["ClientEmail"] = H(dto.Email),
                    ["ClientPhone"] = H(dto.Phone),
                    ["PhoneRow"] = phoneRow,
                    ["SessionDate"] = when,
                    ["Duration"] = cfg.DurationMinutes.ToString(),
                    ["TrainingGoal"] = H(dto.TrainingGoal),
                    ["GoalRow"] = goalRow
                };
                var (trainerSubject, trainerHtml) = await emailTemplateService.RenderAsync("trainer-new-booking", trainerVars);
                await emailService.SendAsync(trainer.Email, trainerName, trainerSubject, trainerHtml);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Public booking emails failed (booking {BookingId} succeeded).", session.Id);
        }

        return new BookingResultDto
        {
            Success = true,
            ConfirmedSlot = dto.SlotStart,
            ClientEmail = emailNorm,
            TrainerName = trainerName,
            DurationMinutes = cfg.DurationMinutes,
            EmailSent = emailSent,
            ClientId = client.Id
        };
    }

    public async Task<BookingResultDto> CreateClassBookingAsync(CreatePublicBookingDto dto, string appBaseUrl)
    {
        // Trenera, cenę i miejsca bierzemy z grafiku, nie z formularza.
        var place = dto.GroupClassId is int classId
            ? (await groups.GetPublicScheduleAsync(classId)).FirstOrDefault(c => c.Start == dto.SlotStart) : null;
        if (place is null) return ClassUnavailable("Zapisy na ten termin są już zamknięte.");
        dto.TrainerUserId = place.TrainerUserId;
        if (Refuse(dto) is { } refused) return refused;
        if (!place.CanSignUp) return ClassUnavailable("Ktoś był szybszy i miejsc już nie ma.");

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var accounts = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var emailNorm = dto.Email.Trim();
        if (await accounts.FindByEmailAsync(emailNorm) is not null)
            return new() { AccountExists = true, ErrorMessage = "Konto z tym adresem e-mail już istnieje. Zaloguj się i zapisz się na zajęcia w „Moim grafiku”." };

        // Najpierw konto, potem miejsce: zapis na zajęcia sam blokuje grafik trenera we własnej transakcji.
        ApplicationUser user;
        Client client;
        await using (var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync() : null)
        {
            (user, client, var failed) = await AddClientAsync(db, accounts, dto);
            if (failed is not null) return Fail(failed);
            if (tx is not null) await tx.CommitAsync();
        }

        GroupEnrollResult seat;
        try { seat = await groups.EnrollAsync(place.ClassId, DateOnly.FromDateTime(place.Start), client.Id, byTrainer: false); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Zapis nowej osoby na zajęcia {ClassId} nie wyszedł.", place.ClassId);
            await RemoveNewClientAsync(db, accounts, user, client);
            return Fail("Nie udało się zapisać. Spróbuj jeszcze raz.");
        }
        if (seat.Outcome is GroupEnrollOutcome.Full or GroupEnrollOutcome.Closed)
        {
            await RemoveNewClientAsync(db, accounts, user, client);
            return ClassUnavailable(seat.Outcome == GroupEnrollOutcome.Full ? "Ktoś był szybszy i miejsc już nie ma." : "Zapisy na ten termin są już zamknięte.");
        }

        var waiting = seat.Outcome == GroupEnrollOutcome.Waitlisted ? seat.Position : (int?)null;
        var emailSent = await SendClassEmailsAsync(accounts, user, dto, place, waiting, appBaseUrl);
        return new BookingResultDto
        {
            Success = true, ConfirmedSlot = place.Start, ClientEmail = emailNorm, TrainerName = place.TrainerName,
            DurationMinutes = place.DurationMinutes, EmailSent = emailSent, ClientId = client.Id, WaitPosition = waiting
        };
    }

    /// <summary>Miejsca zabrakło między sprawdzeniem a zapisem: konto bez zajęć byłoby dla tej osoby pułapką („e-mail już istnieje”).</summary>
    private async Task RemoveNewClientAsync(ApplicationDbContext db, UserManager<ApplicationUser> accounts, ApplicationUser user, Client client)
    {
        try
        {
            db.Clients.Remove(client);
            await db.SaveChangesAsync();
            await accounts.DeleteAsync(user);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Nie udało się wycofać konta po nieudanym zapisie na zajęcia."); }
    }

    private async Task<bool> SendClassEmailsAsync(UserManager<ApplicationUser> accounts, ApplicationUser user, CreatePublicBookingDto dto,
        PublicClassDto place, int? waiting, string appBaseUrl)
    {
        static string H(string? v) => System.Net.WebUtility.HtmlEncode(v ?? "");
        static string Row(string label, string html) => $"<p style=\"margin:6px 0\"><strong>{label}:</strong> {html}</p>";
        var when = Capitalize(place.Start.ToString("dddd, d MMMM, HH:mm", PlCulture));
        var sent = false;
        try
        {
            var (subject, html) = await emailTemplateService.RenderAsync("client-class-welcome", new Dictionary<string, string>
            {
                ["ClientName"] = H(user.FirstName),
                ["ClassName"] = H(place.Name),
                ["StatusLine"] = waiting is int n
                    ? $"Jesteś na liście rezerwowej, miejsce {n}. Gdy ktoś się wypisze, dostaniesz wiadomość."
                    : "Masz miejsce na zajęciach. Do zobaczenia!",
                ["SessionDate"] = when,
                ["DetailRows"] = Row("Czas trwania", $"{place.DurationMinutes} min")
                    + (string.IsNullOrWhiteSpace(place.Location) ? "" : Row("Miejsce", H(place.Location)))
                    + (string.IsNullOrWhiteSpace(place.TrainerName) ? "" : Row("Trener", H(place.TrainerName)))
                    + (place.Price is > 0 ? Row("Cena", $"{place.Price.Value.ToString("0.##", PlCulture)} zł, płatne na miejscu") : ""),
                ["SetPasswordLink"] = await ClientInvitationService.BuildLinkAsync(accounts, user, appBaseUrl),
                ["AccentColor"] = "#0284C7"
            });
            await emailService.SendAsync(dto.Email.Trim(), $"{user.FirstName} {user.LastName}".Trim(), subject, html);
            sent = true;
        }
        catch (Exception ex) { logger.LogError(ex, "Potwierdzenie zapisu na zajęcia {ClassId} nie wyszło.", place.ClassId); }

        try
        {
            var trainer = await accounts.FindByIdAsync(place.TrainerUserId);
            if (string.IsNullOrEmpty(trainer?.Email)) return sent;
            var (subject, html) = await emailTemplateService.RenderAsync("trainer-new-booking", new Dictionary<string, string>
            {
                ["TrainerName"] = H(ResolveTrainerName(trainer)),
                ["ClientName"] = H($"{user.FirstName} {user.LastName}"),
                ["ClientEmail"] = H(dto.Email),
                ["ClientPhone"] = H(dto.Phone),
                ["PhoneRow"] = string.IsNullOrWhiteSpace(dto.Phone) ? "" : Row("📞 Telefon", H(dto.Phone)),
                ["SessionDate"] = when,
                ["Duration"] = place.DurationMinutes.ToString(),
                ["TrainingGoal"] = H(dto.TrainingGoal),
                ["GoalRow"] = Row("👥 Zajęcia", H(place.Name) + (waiting is int n ? $" (lista rezerwowa, miejsce {n})" : ""))
                    + (string.IsNullOrWhiteSpace(dto.TrainingGoal) ? "" : Row("🎯 Cel treningowy", H(dto.TrainingGoal)))
            });
            await emailService.SendAsync(trainer.Email, ResolveTrainerName(trainer), subject, html);
        }
        catch (Exception ex) { logger.LogError(ex, "Wiadomość do trenera o zapisie na zajęcia {ClassId} nie wyszła.", place.ClassId); }
        return sent;
    }

    // ---- helpers ----

    private static BookingResultDto ClassUnavailable(string why) => new() { SlotUnavailable = true, ErrorMessage = why };

    /// <summary>Konto i profil „Oczekuje” dla nowej osoby ze strony. Tekst — gdy się nie udało.</summary>
    private static async Task<(ApplicationUser User, Client Client, string? Error)> AddClientAsync(
        ApplicationDbContext db, UserManager<ApplicationUser> accounts, CreatePublicBookingDto dto)
    {
        // Create user. EmailConfirmed=true — they came via a real email-verified booking flow,
        // and the trainer will verify identity in person at first session.
        var user = new ApplicationUser
        {
            UserName = dto.Email.Trim(),
            Email = dto.Email.Trim(),
            FirstName = dto.FirstName.Trim(),
            LastName = dto.LastName.Trim(),
            EmailConfirmed = true
        };
        var tempPassword = GenerateTempPassword();
        var createResult = await accounts.CreateAsync(user, tempPassword);
        if (!createResult.Succeeded)
            return (user, new(), "Nie udało się założyć konta: " + string.Join("; ", createResult.Errors.Select(e => e.Description)));

        var role = await accounts.AddToRoleAsync(user, Roles.Client);
        if (!role.Succeeded)
            return (user, new(), "Nie udało się utworzyć profilu klienta. Spróbuj ponownie.");

        var client = new Client
        {
            ApplicationUserId = user.Id,
            FirstName = dto.FirstName.Trim(),
            LastName = dto.LastName.Trim(),
            Phone = string.IsNullOrWhiteSpace(dto.Phone) ? null : dto.Phone.Trim(),
            TrainingGoal = string.IsNullOrWhiteSpace(dto.TrainingGoal) ? null : dto.TrainingGoal.Trim(),
            Status = ClientStatus.Pending,
            AllowSelfBooking = false,
            TrainerUserId = dto.TrainerUserId,
            CreatedAt = DateTime.UtcNow
        };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return (user, client, null);
    }

    private static BookingResultDto Unavailable() => new()
    {
        SlotUnavailable = true,
        ErrorMessage = "Ten termin nie jest już dostępny. Wybierz inny. Twoje dane są nadal w formularzu."
    };

    private static string ResolveTrainerName(ApplicationUser trainer)
    {
        var fullName = $"{trainer.FirstName} {trainer.LastName}".Trim();
        if (!string.IsNullOrEmpty(fullName)) return fullName;
        return trainer.UserName ?? trainer.Email ?? "Trener";
    }

    private static BookingResultDto Fail(string err) => new() { Success = false, ErrorMessage = err };

    private static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], PlCulture) + s[1..];

    private static string GenerateTempPassword()
    {
        // Identity rules in Program.cs: ≥8 chars, requires digit. We generate 14 alpha chars + digit + special.
        const string alpha = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = RandomNumberGenerator.GetBytes(14);
        var sb = new StringBuilder(16);
        foreach (var b in bytes) sb.Append(alpha[b % alpha.Length]);
        sb.Append('1');
        sb.Append('!');
        return sb.ToString();
    }

}
