using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Scheduling;
using PTScheduler.Domain.Entities;
using PTScheduler.Domain.Enums;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

/// <summary>
/// Zajęcia grupowe. Każda osoba na terminie ma własną wizytę (Session z GroupClassId) — z niej działają
/// przypomnienia, karnety (rodzaj treningu zajęć), zaległości i finanse (cena za osobę = SinglePrice).
/// </summary>
public class GroupClassService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IAppClock clock,
    IGroupNotifier notifier,
    ILogger<GroupClassService> logger) : IGroupClassService
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");
    private const string PayAtTrainer = "trainer";

    // ── Zajęcia ──

    public async Task<List<GroupClassDto>> GetClassesAsync(string? trainerUserId, bool includeInactive = false)
    {
        await using var db = dbFactory.CreateDbContext();
        var classes = await db.GroupClasses.AsNoTracking()
            .Include(c => c.Members).ThenInclude(m => m.Client)
            .Where(c => (trainerUserId == null || c.TrainerUserId == trainerUserId) && (includeInactive || c.IsActive))
            .ToListAsync();
        if (classes.Count == 0) return [];

        var trainerIds = classes.Select(c => c.TrainerUserId).Distinct().ToList();
        var trainers = await db.Users.AsNoTracking().Where(u => trainerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email }).ToListAsync();

        var today = DateOnly.FromDateTime(clock.LocalNow);
        var now = clock.LocalNow;
        var result = new List<GroupClassDto>();
        foreach (var c in classes)
        {
            var dto = Map(c);
            var t = trainers.FirstOrDefault(x => x.Id == c.TrainerUserId);
            dto.TrainerName = t is null ? "" : $"{t.FirstName} {t.LastName}".Trim() is { Length: > 0 } n ? n : t.Email ?? "";
            var next = GroupSchedule.Occurrences(c, today, today.AddDays(13))
                .FirstOrDefault(d => d.AddMinutes(c.DurationMinutes) > now);
            if (next != default)
            {
                dto.NextStart = next;
                dto.NextBooked = await db.Sessions.CountAsync(s => s.GroupClassId == c.Id && s.StartTime == next && s.Status != SessionStatus.Cancelled);
                dto.NextWaitlist = await db.GroupWaitlist.CountAsync(w => w.GroupClassId == c.Id && w.StartTime == next && w.PromotedAt == null);
            }
            result.Add(dto);
        }
        return result.OrderByDescending(c => c.IsActive).ThenBy(c => ((int)c.Day + 6) % 7).ThenBy(c => c.StartTime).ToList();
    }

    public async Task<GroupClassDto?> GetClassAsync(int id)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.AsNoTracking().Include(x => x.Members).ThenInclude(m => m.Client)
            .FirstOrDefaultAsync(x => x.Id == id);
        return c is null ? null : Map(c);
    }

    public async Task<int> SaveClassAsync(GroupClassEditDto dto)
    {
        var name = (dto.Name ?? "").Trim();
        if (name.Length == 0) throw new InvalidOperationException("Podaj nazwę zajęć.");
        if (dto.Capacity is < 1 or > 200) throw new InvalidOperationException("Liczba miejsc musi być od 1 do 200.");
        if (dto.DurationMinutes is < 10 or > 600) throw new InvalidOperationException("Czas zajęć musi być od 10 do 600 minut.");
        if (dto.PricePerPerson is < 0) throw new InvalidOperationException("Cena nie może być ujemna.");
        if (dto.EndDate is { } end && end < dto.StartDate) throw new InvalidOperationException("Koniec zajęć nie może być przed startem.");
        if (string.IsNullOrEmpty(dto.TrainerUserId)) throw new InvalidOperationException("Wybierz trenera.");
        var memberIds = dto.Kind == GroupClassKind.Fixed ? dto.MemberIds.Distinct().ToList() : [];
        if (memberIds.Count > dto.Capacity)
            throw new InvalidOperationException($"W grupie jest {memberIds.Count} osób, a miejsc {dto.Capacity}. Zwiększ liczbę miejsc albo usuń kogoś ze składu.");

        await using var db = dbFactory.CreateDbContext();
        GroupClass c;
        var moved = false;
        if (dto.Id == 0)
        {
            var type = new SessionType { IsActive = true, IsGroup = true };
            db.SessionTypes.Add(type);
            c = new GroupClass { SessionType = type, CreatedAt = DateTime.UtcNow };
            db.GroupClasses.Add(c);
        }
        else
        {
            c = await db.GroupClasses.Include(x => x.SessionType).Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == dto.Id)
                ?? throw new InvalidOperationException("Nie znaleziono zajęć.");
            moved = c.Day != dto.Day || c.StartTime != dto.StartTime;
        }

        var oldDay = c.Day;
        var oldTime = c.StartTime;
        c.Name = name;
        c.Description = Clean(dto.Description, 1000);
        c.Location = Clean(dto.Location, 200);
        c.TrainerUserId = dto.TrainerUserId;
        c.Kind = dto.Kind;
        c.Day = dto.Day;
        c.StartTime = dto.StartTime;
        c.DurationMinutes = dto.DurationMinutes;
        c.Capacity = dto.Capacity;
        c.PricePerPerson = dto.PricePerPerson is > 0 ? dto.PricePerPerson : null;
        c.StartDate = dto.StartDate == default ? DateOnly.FromDateTime(clock.LocalNow) : dto.StartDate;
        c.EndDate = dto.EndDate;
        c.CancelHours = Math.Clamp(dto.CancelHours, 0, 168);
        c.LateCancelCharged = dto.LateCancelCharged;
        c.WaitlistEnabled = dto.Kind == GroupClassKind.Open && dto.WaitlistEnabled;
        c.WaitlistCutoffHours = Math.Clamp(dto.WaitlistCutoffHours, 0, 72);
        c.BookAheadDays = Math.Clamp(dto.BookAheadDays, 1, 90);
        c.IsActive = true;

        // Rodzaj treningu zajęć: po nim schodzą karnety, z niego bierze się cena za osobę i czas.
        c.SessionType.Name = name;
        c.SessionType.DurationMinutes = dto.DurationMinutes;
        c.SessionType.IsGroup = true;
        c.SessionType.IsPair = false;
        c.SessionType.MaxParticipants = dto.Capacity;
        c.SessionType.SinglePrice = c.PricePerPerson;
        c.SessionType.IsActive = true;

        await db.SaveChangesAsync();

        // Nowy dzień albo godzina — przyszłe wizyty i lista rezerwowa przechodzą na nowy termin w tym samym tygodniu.
        if (moved)
        {
            var now = clock.LocalNow;
            var future = await db.Sessions.Where(s => s.GroupClassId == c.Id && s.StartTime > now).ToListAsync();
            foreach (var s in future) s.StartTime = GroupSchedule.Moved(s.StartTime, c.Day, c.StartTime);
            var waits = await db.GroupWaitlist.Where(w => w.GroupClassId == c.Id && w.StartTime > now).ToListAsync();
            foreach (var w in waits) w.StartTime = GroupSchedule.Moved(w.StartTime, c.Day, c.StartTime);
            c.CancelledDates = "";
            await db.SaveChangesAsync();
            logger.LogInformation("Zajęcia {Id} przeniesione z {OldDay} {OldTime} na {Day} {Time}", c.Id, oldDay, oldTime, c.Day, c.StartTime);
        }

        await SyncMembersAsync(db, c, memberIds);
        await EnsureScheduleAsync(c.Id);
        return c.Id;
    }

    // Skład stałej grupy: nowi dostają wizyty od najbliższego terminu, usunięci tracą przyszłe (z oddaniem wejść).
    private async Task SyncMembersAsync(ApplicationDbContext db, GroupClass c, List<int> memberIds)
    {
        var current = await db.GroupClassMembers.Where(m => m.GroupClassId == c.Id).ToListAsync();
        var today = DateOnly.FromDateTime(clock.LocalNow);
        foreach (var m in current.Where(m => !memberIds.Contains(m.ClientId)))
        {
            db.GroupClassMembers.Remove(m);
            // Grupa stała → otwarta: zapisani zostają na swoich terminach; inaczej usunięty ze składu traci przyszłe.
            if (c.Kind == GroupClassKind.Fixed) await CancelFutureAsync(db, c.Id, m.ClientId, "Zmiana składu grupy");
        }
        var known = current.Select(m => m.ClientId).ToHashSet();
        var allowed = await db.Clients.Where(x => memberIds.Contains(x.Id)).Select(x => x.Id).ToListAsync();
        foreach (var id in allowed.Where(id => !known.Contains(id)))
            db.GroupClassMembers.Add(new GroupClassMember { GroupClassId = c.Id, ClientId = id, FromDate = today });
        await db.SaveChangesAsync();
    }

    public async Task ArchiveClassAsync(int id)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.Include(x => x.SessionType).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new InvalidOperationException("Nie znaleziono zajęć.");
        c.IsActive = false;
        c.SessionType.IsActive = false;
        await CancelFutureAsync(db, c.Id, null, "Zajęcia zakończone");
        db.GroupWaitlist.RemoveRange(db.GroupWaitlist.Where(w => w.GroupClassId == id && w.PromotedAt == null));
        await db.SaveChangesAsync();
    }

    private async Task CancelFutureAsync(ApplicationDbContext db, int classId, int? clientId, string reason)
    {
        var now = clock.LocalNow;
        var future = await db.Sessions
            .Where(s => s.GroupClassId == classId && s.StartTime > now && (clientId == null || s.ClientId == clientId)
                        && s.Status != SessionStatus.Cancelled && s.Status != SessionStatus.Completed)
            .ToListAsync();
        foreach (var s in future) await CancelSeatAsync(db, s, reason, charged: false);
        await db.SaveChangesAsync();
    }

    // ── Terminy ──

    public async Task<List<GroupOccurrenceDto>> GetOccurrencesAsync(string? trainerUserId, DateOnly from, DateOnly to)
    {
        await using var db = dbFactory.CreateDbContext();
        var classes = await db.GroupClasses.AsNoTracking()
            .Where(c => c.IsActive && (trainerUserId == null || c.TrainerUserId == trainerUserId))
            .ToListAsync();
        var result = new List<GroupOccurrenceDto>();
        foreach (var c in classes)
            foreach (var start in GroupSchedule.Occurrences(c, from, to))
                result.Add(await LoadOccurrenceAsync(db, c, start));
        return result.OrderBy(o => o.Start).ToList();
    }

    public async Task<GroupOccurrenceDto?> GetOccurrenceAsync(int classId, DateOnly date)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == classId);
        if (c is null || date.DayOfWeek != c.Day) return null;
        var occ = await LoadOccurrenceAsync(db, c, date.ToDateTime(c.StartTime));
        occ.IsCancelled = GroupSchedule.CancelledSet(c.CancelledDates).Contains(date);
        return occ;
    }

    private static async Task<GroupOccurrenceDto> LoadOccurrenceAsync(ApplicationDbContext db, GroupClass c, DateTime start)
    {
        var seats = await db.Sessions.AsNoTracking()
            .Where(s => s.GroupClassId == c.Id && s.StartTime == start)
            .Select(s => new GroupSeatDto
            {
                SessionId = s.Id,
                ClientId = s.ClientId,
                Name = (s.Client.FirstName + " " + s.Client.LastName).Trim(),
                Status = s.Status,
                IsLateCancellation = s.IsLateCancellation,
                FromPackage = s.PackageId != null && !s.PackageRefunded,
                PackageName = s.Package != null ? s.Package.Name : null,
                PaidAt = s.PaidAt,
                PaidVia = s.PaidVia
            })
            .ToListAsync();
        var waits = await db.GroupWaitlist.AsNoTracking()
            .Where(w => w.GroupClassId == c.Id && w.StartTime == start)
            .OrderBy(w => w.CreatedAt).ThenBy(w => w.Id)
            .Select(w => new { w.Id, w.ClientId, Name = (w.Client.FirstName + " " + w.Client.LastName).Trim(), w.CreatedAt, w.NotifiedAt, w.PromotedAt })
            .ToListAsync();
        var promoted = waits.Where(w => w.PromotedAt != null).Select(w => w.ClientId).ToHashSet();
        foreach (var s in seats) s.FromWaitlist = promoted.Contains(s.ClientId);

        // Jedna osoba może mieć kilka wizyt na termin (wypis i ponowny zapis) — pokazujemy aktualną.
        var people = seats.GroupBy(s => s.ClientId)
            .Select(g => g.OrderBy(s => s.Status == SessionStatus.Cancelled ? 1 : 0).ThenByDescending(s => s.SessionId).First())
            .OrderBy(s => s.Status == SessionStatus.Cancelled ? 1 : 0).ThenBy(s => s.Name, StringComparer.Create(Pl, true))
            .ToList();

        return new GroupOccurrenceDto
        {
            ClassId = c.Id,
            Name = c.Name,
            Kind = c.Kind,
            Start = start,
            DurationMinutes = c.DurationMinutes,
            Capacity = c.Capacity,
            PricePerPerson = c.PricePerPerson,
            Location = c.Location,
            People = people,
            Waitlist = waits.Where(w => w.PromotedAt == null)
                .Select(w => new GroupWaitDto { Id = w.Id, ClientId = w.ClientId, Name = w.Name, CreatedAt = w.CreatedAt, NotifiedAt = w.NotifiedAt })
                .ToList()
        };
    }

    public async Task CancelOccurrenceAsync(int classId, DateOnly date, string? reason)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.FirstOrDefaultAsync(x => x.Id == classId)
            ?? throw new InvalidOperationException("Nie znaleziono zajęć.");
        var start = date.ToDateTime(c.StartTime);
        c.CancelledDates = GroupSchedule.WithCancelled(c.CancelledDates, date, true, DateOnly.FromDateTime(clock.LocalNow));
        var seats = await db.Sessions.Where(s => s.GroupClassId == classId && s.StartTime == start && s.Status != SessionStatus.Cancelled).ToListAsync();
        var why = string.IsNullOrWhiteSpace(reason) ? "Zajęcia odwołane" : reason.Trim();
        foreach (var s in seats) await CancelSeatAsync(db, s, why, charged: false);
        var waits = await db.GroupWaitlist.Where(w => w.GroupClassId == classId && w.StartTime == start && w.PromotedAt == null).ToListAsync();
        db.GroupWaitlist.RemoveRange(waits);
        await db.SaveChangesAsync();

        var when = WhenText(start);
        foreach (var clientId in seats.Select(s => s.ClientId).Concat(waits.Select(w => w.ClientId)).Distinct())
            await SafeNotifyAsync(clientId, $"Odwołane: {c.Name}", $"{when} — {why}. Wejście z karnetu wraca na konto.", "/my", allowSms: true);
    }

    public async Task RestoreOccurrenceAsync(int classId, DateOnly date)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.FirstOrDefaultAsync(x => x.Id == classId)
            ?? throw new InvalidOperationException("Nie znaleziono zajęć.");
        c.CancelledDates = GroupSchedule.WithCancelled(c.CancelledDates, date, false, DateOnly.FromDateTime(clock.LocalNow));
        await db.SaveChangesAsync();
        // Stała grupa: osoby ze składu wracają na termin (odwołane wizyty zostają w historii).
        if (c.Kind == GroupClassKind.Fixed)
        {
            var start = date.ToDateTime(c.StartTime);
            var members = await db.GroupClassMembers.Where(m => m.GroupClassId == classId && m.FromDate <= date).Select(m => m.ClientId).ToListAsync();
            foreach (var clientId in members)
            {
                if (await db.Sessions.AnyAsync(s => s.GroupClassId == classId && s.StartTime == start && s.ClientId == clientId && s.Status != SessionStatus.Cancelled)) continue;
                await NewSeatAsync(db, c, clientId, start);
            }
            await db.SaveChangesAsync();
        }
    }

    // ── Zapisy ──

    public async Task<GroupEnrollResult> EnrollAsync(int classId, DateOnly date, int clientId, bool byTrainer)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.FirstOrDefaultAsync(x => x.Id == classId)
            ?? throw new InvalidOperationException("Nie znaleziono zajęć.");
        if (!GroupSchedule.IsOccurrence(c, date) || !c.IsActive) return new(GroupEnrollOutcome.Closed);
        var start = date.ToDateTime(c.StartTime);
        var now = clock.LocalNow;
        if (!byTrainer && !GroupSchedule.CanEnroll(c, start, now)) return new(GroupEnrollOutcome.Closed);
        if (byTrainer && start.AddMinutes(c.DurationMinutes) < now.AddDays(-30)) return new(GroupEnrollOutcome.Closed);

        await using var tx = await TrainerSchedule.BeginAsync(db, c.TrainerUserId);
        var existing = await db.Sessions.FirstOrDefaultAsync(s => s.GroupClassId == classId && s.StartTime == start && s.ClientId == clientId && s.Status != SessionStatus.Cancelled);
        if (existing is not null) return new(GroupEnrollOutcome.Already, existing.Id);

        var booked = await db.Sessions.CountAsync(s => s.GroupClassId == classId && s.StartTime == start && s.Status != SessionStatus.Cancelled);
        var waiting = await db.GroupWaitlist.Where(w => w.GroupClassId == classId && w.StartTime == start && w.PromotedAt == null)
            .OrderBy(w => w.CreatedAt).ThenBy(w => w.Id).ToListAsync();
        var mine = waiting.FirstOrDefault(w => w.ClientId == clientId);
        // Wolne miejsce bierze pierwszy z listy — klient spoza listy wskakuje tylko, gdy wolnych jest więcej niż czekających.
        var queueAhead = mine is null ? waiting.Count : waiting.IndexOf(mine);
        var seatFree = booked < c.Capacity && (byTrainer || c.Capacity - booked > queueAhead);

        if (!seatFree)
        {
            if (!c.WaitlistEnabled) return new(GroupEnrollOutcome.Full);
            if (mine is null)
            {
                mine = new GroupWaitlistEntry { GroupClassId = classId, ClientId = clientId, StartTime = start, CreatedAt = DateTime.UtcNow };
                db.GroupWaitlist.Add(mine);
                await db.SaveChangesAsync();
                waiting.Add(mine);
            }
            if (tx is not null) await tx.CommitAsync();
            return new(GroupEnrollOutcome.Waitlisted, Position: waiting.IndexOf(mine) + 1);
        }

        var seat = await NewSeatAsync(db, c, clientId, start);
        if (mine is not null) mine.PromotedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (tx is not null) await tx.CommitAsync();
        return new(GroupEnrollOutcome.Enrolled, seat.Id);
    }

    public async Task<bool> LeaveAsync(int classId, DateOnly date, int clientId, bool byTrainer)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.FirstOrDefaultAsync(x => x.Id == classId)
            ?? throw new InvalidOperationException("Nie znaleziono zajęć.");
        var start = date.ToDateTime(c.StartTime);
        var now = clock.LocalNow;
        if (!byTrainer && start <= now) throw new InvalidOperationException("Zajęcia już się zaczęły — napisz do trenera.");
        var seat = await db.Sessions.FirstOrDefaultAsync(s => s.GroupClassId == classId && s.StartTime == start && s.ClientId == clientId && s.Status != SessionStatus.Cancelled);
        if (seat is null)
        {
            await LeaveWaitlistAsync(classId, date, clientId);
            return true;
        }
        var free = byTrainer || GroupSchedule.IsFreeLeave(c, start, now);
        await CancelSeatAsync(db, seat, byTrainer ? "Wypisany przez trenera" : free ? "Wypis z zajęć" : "Wypis po terminie", charged: !free);
        await db.SaveChangesAsync();
        await FillSeatsAsync(db, c, start);
        return free;
    }

    public async Task LeaveWaitlistAsync(int classId, DateOnly date, int clientId)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == classId);
        if (c is null) return;
        var start = date.ToDateTime(c.StartTime);
        db.GroupWaitlist.RemoveRange(db.GroupWaitlist.Where(w => w.GroupClassId == classId && w.StartTime == start && w.ClientId == clientId && w.PromotedAt == null));
        await db.SaveChangesAsync();
    }

    // ── Obecność ──

    public async Task SetAttendanceAsync(int sessionId, bool present)
    {
        await using var db = dbFactory.CreateDbContext();
        var s = await db.Sessions.Include(x => x.GroupClass).FirstOrDefaultAsync(x => x.Id == sessionId && x.GroupClassId != null)
            ?? throw new InvalidOperationException("Nie znaleziono osoby na zajęciach.");
        if (s.Status == SessionStatus.Cancelled) throw new InvalidOperationException("Ta osoba jest wypisana.");
        await MarkAsync(db, s, present);
        await db.SaveChangesAsync();
    }

    public async Task SetAllPresentAsync(int classId, DateOnly date)
    {
        await using var db = dbFactory.CreateDbContext();
        var c = await db.GroupClasses.FirstOrDefaultAsync(x => x.Id == classId)
            ?? throw new InvalidOperationException("Nie znaleziono zajęć.");
        var start = date.ToDateTime(c.StartTime);
        var seats = await db.Sessions.Include(x => x.GroupClass)
            .Where(s => s.GroupClassId == classId && s.StartTime == start && s.Status != SessionStatus.Cancelled).ToListAsync();
        foreach (var s in seats) await MarkAsync(db, s, true);
        await db.SaveChangesAsync();
    }

    private static async Task MarkAsync(ApplicationDbContext db, Session s, bool present)
    {
        if (present)
        {
            // Wcześniej „nie był” z oddanym wejściem — teraz był, więc wejście schodzi z karnetu.
            if (s.PackageRefunded && s.PackageId is int pid && await db.SessionPackages.FindAsync(pid) is { } pkg
                && pkg.Status != PackageStatus.Cancelled && pkg.UsedSessions < pkg.TotalSessions)
            {
                Consume(pkg);
                s.PackageRefunded = false;
            }
            s.Status = SessionStatus.Completed;
        }
        else
        {
            // Nieobecność bez wypisu traktujemy jak wypis po terminie: wg zasad zajęć wejście przepada albo wraca.
            if (s.GroupClass is { LateCancelCharged: false }) await RefundAsync(db, s);
            s.Status = SessionStatus.NoShow;
        }
    }

    // ── Klient ──

    public async Task<List<ClientGroupSlotDto>> GetForClientAsync(int clientId)
    {
        await using var db = dbFactory.CreateDbContext();
        var client = await db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Id == clientId);
        if (client is null) return [];
        var now = clock.LocalNow;
        var today = DateOnly.FromDateTime(now);
        var memberOf = await db.GroupClassMembers.Where(m => m.ClientId == clientId).Select(m => m.GroupClassId).ToListAsync();
        var classes = await db.GroupClasses.AsNoTracking()
            .Where(c => c.IsActive && ((c.Kind == GroupClassKind.Open && c.TrainerUserId == client.TrainerUserId) || memberOf.Contains(c.Id)))
            .ToListAsync();
        if (classes.Count == 0) return [];
        var ids = classes.Select(c => c.Id).ToList();

        var mySeats = await db.Sessions.AsNoTracking()
            .Where(s => s.ClientId == clientId && s.GroupClassId != null && ids.Contains(s.GroupClassId.Value) && s.StartTime > now && s.Status != SessionStatus.Cancelled)
            .Select(s => new { s.Id, ClassId = s.GroupClassId!.Value, s.StartTime })
            .ToListAsync();
        var counts = await db.Sessions.AsNoTracking()
            .Where(s => s.GroupClassId != null && ids.Contains(s.GroupClassId.Value) && s.StartTime > now && s.Status != SessionStatus.Cancelled)
            .GroupBy(s => new { ClassId = s.GroupClassId!.Value, s.StartTime })
            .Select(g => new { g.Key.ClassId, g.Key.StartTime, Count = g.Count() })
            .ToListAsync();
        var waits = await db.GroupWaitlist.AsNoTracking()
            .Where(w => ids.Contains(w.GroupClassId) && w.StartTime > now && w.PromotedAt == null)
            .OrderBy(w => w.CreatedAt).ThenBy(w => w.Id)
            .Select(w => new { w.GroupClassId, w.StartTime, w.ClientId })
            .ToListAsync();
        var typeIds = classes.Select(c => c.SessionTypeId).ToList();
        var packTypes = (await db.SessionPackages.AsNoTracking()
            .Where(p => p.ClientId == clientId && p.PartnerClientId == null && p.Status == PackageStatus.Active && p.UsedSessions < p.TotalSessions && typeIds.Contains(p.SessionTypeId))
            .Select(p => p.SessionTypeId).ToListAsync()).ToHashSet();

        var result = new List<ClientGroupSlotDto>();
        foreach (var c in classes)
        {
            var horizon = c.Kind == GroupClassKind.Fixed ? today.AddDays(28) : today.AddDays(Math.Max(1, c.BookAheadDays));
            foreach (var start in GroupSchedule.Occurrences(c, today, horizon).Where(s => s > now))
            {
                var seat = mySeats.FirstOrDefault(x => x.ClassId == c.Id && x.StartTime == start);
                var queue = waits.Where(w => w.GroupClassId == c.Id && w.StartTime == start).ToList();
                var pos = queue.FindIndex(w => w.ClientId == clientId);
                // Stała grupa: klient widzi tylko swoje terminy (zapis na stałe robi trener).
                if (c.Kind == GroupClassKind.Fixed && seat is null) continue;
                result.Add(new ClientGroupSlotDto
                {
                    ClassId = c.Id,
                    Name = c.Name,
                    Description = c.Description,
                    Location = c.Location,
                    Kind = c.Kind,
                    Start = start,
                    DurationMinutes = c.DurationMinutes,
                    Capacity = c.Capacity,
                    Booked = counts.FirstOrDefault(x => x.ClassId == c.Id && x.StartTime == start)?.Count ?? 0,
                    PricePerPerson = c.PricePerPerson,
                    SessionId = seat?.Id,
                    WaitPosition = pos >= 0 ? pos + 1 : null,
                    WaitlistEnabled = c.WaitlistEnabled,
                    CanEnroll = c.Kind == GroupClassKind.Open && GroupSchedule.CanEnroll(c, start, now),
                    FreeLeave = GroupSchedule.IsFreeLeave(c, start, now),
                    CancelHours = c.CancelHours,
                    HasPackage = packTypes.Contains(c.SessionTypeId)
                });
            }
        }
        return result.OrderBy(r => r.Start).ToList();
    }

    public async Task<List<PublicClassDto>> GetPublicScheduleAsync(int? classId = null)
    {
        await using var db = dbFactory.CreateDbContext();
        var classes = await db.GroupClasses.AsNoTracking()
            .Where(c => c.IsActive && c.Kind == GroupClassKind.Open && (classId == null || c.Id == classId)).ToListAsync();
        if (classes.Count == 0) return [];
        var now = clock.LocalNow;
        var today = DateOnly.FromDateTime(now);
        var ids = classes.Select(c => c.Id).ToList();
        var trainerIds = classes.Select(c => c.TrainerUserId).Distinct().ToList();
        var trainers = await db.Users.AsNoTracking().Where(u => trainerIds.Contains(u.Id)).Select(u => new { u.Id, u.FirstName, u.LastName }).ToListAsync();
        var seats = await db.Sessions.AsNoTracking()
            .Where(s => s.GroupClassId != null && ids.Contains(s.GroupClassId.Value) && s.StartTime > now && s.Status != SessionStatus.Cancelled)
            .GroupBy(s => new { ClassId = s.GroupClassId!.Value, s.StartTime })
            .Select(g => new { g.Key.ClassId, g.Key.StartTime, Count = g.Count() }).ToListAsync();
        var waits = await db.GroupWaitlist.AsNoTracking()
            .Where(w => ids.Contains(w.GroupClassId) && w.StartTime > now && w.PromotedAt == null)
            .GroupBy(w => new { w.GroupClassId, w.StartTime })
            .Select(g => new { g.Key.GroupClassId, g.Key.StartTime, Count = g.Count() }).ToListAsync();

        var result = new List<PublicClassDto>();
        foreach (var c in classes)
        {
            var t = trainers.FirstOrDefault(x => x.Id == c.TrainerUserId);
            var trainer = $"{t?.FirstName} {t?.LastName}".Trim();
            foreach (var start in GroupSchedule.Occurrences(c, today, today.AddDays(Math.Max(1, c.BookAheadDays))).Where(s => GroupSchedule.CanEnroll(c, s, now)))
            {
                // Miejsce, na które ktoś czeka z listy rezerwowej, nie jest wolne dla nowej osoby (tak samo liczy zapis).
                var taken = (seats.FirstOrDefault(x => x.ClassId == c.Id && x.StartTime == start)?.Count ?? 0)
                    + (waits.FirstOrDefault(x => x.GroupClassId == c.Id && x.StartTime == start)?.Count ?? 0);
                result.Add(new(c.Id, c.Name, c.Description, c.Location, start, c.DurationMinutes, c.Capacity,
                    Math.Max(0, c.Capacity - taken), c.WaitlistEnabled, c.PricePerPerson, c.TrainerUserId, trainer));
            }
        }
        return result.OrderBy(r => r.Start).ThenBy(r => r.Name).ToList();
    }

    // ── Automaty ──

    public async Task<int> EnsureScheduleAsync(int? classId = null)
    {
        await using var db = dbFactory.CreateDbContext();
        var today = DateOnly.FromDateTime(clock.LocalNow);
        var now = clock.LocalNow;
        var classes = await db.GroupClasses.Include(c => c.Members)
            .Where(c => c.IsActive && c.Kind == GroupClassKind.Fixed && (classId == null || c.Id == classId))
            .ToListAsync();
        var created = 0;
        foreach (var c in classes)
        {
            if (c.Members.Count == 0) continue;
            var starts = GroupSchedule.Occurrences(c, today, today.AddDays(GroupSchedule.FixedHorizonDays)).Where(s => s > now).ToList();
            if (starts.Count == 0) continue;
            var first = starts[0];
            // Każda wizyta (także odwołana) blokuje ponowne utworzenie — wypis z jednego terminu jest trwały.
            var existing = (await db.Sessions.Where(s => s.GroupClassId == c.Id && s.StartTime >= first)
                .Select(s => new { s.ClientId, s.StartTime }).ToListAsync())
                .Select(x => (x.ClientId, x.StartTime)).ToHashSet();
            foreach (var start in starts)
                foreach (var m in c.Members.Where(m => m.FromDate <= DateOnly.FromDateTime(start)))
                {
                    if (existing.Contains((m.ClientId, start))) continue;
                    await NewSeatAsync(db, c, m.ClientId, start);
                    created++;
                }
            await db.SaveChangesAsync();
        }
        return created;
    }

    public async Task<int> ProcessWaitlistAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var now = clock.LocalNow;
        var keys = await db.GroupWaitlist.Where(w => w.PromotedAt == null && w.StartTime > now)
            .Select(w => new { w.GroupClassId, w.StartTime }).Distinct().ToListAsync();
        var moved = 0;
        foreach (var k in keys)
        {
            var c = await db.GroupClasses.FirstOrDefaultAsync(x => x.Id == k.GroupClassId);
            if (c is null || !c.IsActive) continue;
            try { moved += await FillSeatsAsync(db, c, k.StartTime); }
            catch (Exception ex) { logger.LogWarning(ex, "Lista rezerwowa: zajęcia {Id} {Start} nie przeszły.", c.Id, k.StartTime); }
        }
        return moved;
    }

    // Wolne miejsca: przed czasem granicznym wskakuje pierwsza osoba z listy (z wiadomością),
    // potem — tylko wiadomość „zwolniło się miejsce” do wszystkich czekających (raz).
    private async Task<int> FillSeatsAsync(ApplicationDbContext db, GroupClass c, DateTime start)
    {
        if (!c.WaitlistEnabled) return 0;
        var now = clock.LocalNow;
        if (start <= now || !GroupSchedule.IsOccurrence(c, DateOnly.FromDateTime(start))) return 0;
        var booked = await db.Sessions.CountAsync(s => s.GroupClassId == c.Id && s.StartTime == start && s.Status != SessionStatus.Cancelled);
        var free = c.Capacity - booked;
        if (free <= 0) return 0;
        var waiting = await db.GroupWaitlist.Where(w => w.GroupClassId == c.Id && w.StartTime == start && w.PromotedAt == null)
            .OrderBy(w => w.CreatedAt).ThenBy(w => w.Id).ToListAsync();
        if (waiting.Count == 0) return 0;
        var when = WhenText(start);

        if (GroupSchedule.CanAutoPromote(c, start, now))
        {
            var promoted = new List<GroupWaitlistEntry>();
            foreach (var w in waiting.Take(free))
            {
                var taken = await db.Sessions.AnyAsync(s => s.GroupClassId == c.Id && s.StartTime == start && s.ClientId == w.ClientId && s.Status != SessionStatus.Cancelled);
                if (!taken) await NewSeatAsync(db, c, w.ClientId, start);
                w.PromotedAt = DateTime.UtcNow;
                promoted.Add(w);
            }
            await db.SaveChangesAsync();
            foreach (var w in promoted)
                await SafeNotifyAsync(w.ClientId, $"Wskakujesz na {c.Name}!", $"{when} — zwolniło się miejsce i jest Twoje. Nie możesz? Wypisz się w aplikacji, żeby wszedł ktoś kolejny.", "/my#zajecia", allowSms: true);
            return promoted.Count;
        }

        var toNotify = waiting.Where(w => w.NotifiedAt == null).ToList();
        foreach (var w in toNotify) w.NotifiedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        foreach (var w in toNotify)
            await SafeNotifyAsync(w.ClientId, $"Wolne miejsce: {c.Name}", $"{when} — zwolniło się miejsce. Kto pierwszy się zapisze, ten wchodzi.", "/my#zajecia", allowSms: false);
        return 0;
    }

    // ── Pomocnicze ──

    private async Task<Session> NewSeatAsync(ApplicationDbContext db, GroupClass c, int clientId, DateTime start)
    {
        var startUtc = clock.ToUtc(start);
        var pkg = await db.SessionPackages
            .Where(p => p.ClientId == clientId && p.PartnerClientId == null && p.SessionTypeId == c.SessionTypeId
                        && p.Status == PackageStatus.Active && p.UsedSessions < p.TotalSessions
                        && (p.ExpiresAt == null || p.ExpiresAt >= startUtc))
            .OrderBy(p => p.ExpiresAt ?? DateTime.MaxValue)
            .FirstOrDefaultAsync();
        var s = new Session
        {
            ClientId = clientId,
            SessionTypeId = c.SessionTypeId,
            TrainerUserId = c.TrainerUserId,
            StartTime = start,
            Status = SessionStatus.Scheduled,
            GroupClassId = c.Id,
            PackageId = pkg?.Id,
            // Bez karnetu: płatność u trenera za to jedno wejście (trafia do zaległości po zajęciach).
            OffPackagePayment = pkg is null && c.PricePerPerson is > 0 ? PayAtTrainer : null,
            CreatedAt = DateTime.UtcNow
        };
        if (pkg is not null) Consume(pkg);
        db.Sessions.Add(s);
        await db.SaveChangesAsync();
        return s;
    }

    private static async Task CancelSeatAsync(ApplicationDbContext db, Session s, string reason, bool charged)
    {
        s.Status = SessionStatus.Cancelled;
        s.CancelledAt = DateTime.UtcNow;
        s.CancellationReason = reason;
        s.IsLateCancellation = charged;
        if (!charged) await RefundAsync(db, s);
    }

    private static async Task RefundAsync(ApplicationDbContext db, Session s)
    {
        if (s.PackageId is not int pid || s.PackageRefunded) return;
        var pkg = await db.SessionPackages.FindAsync(pid);
        if (pkg is null || pkg.Status == PackageStatus.Cancelled) return;
        if (pkg.UsedSessions > 0) pkg.UsedSessions--;
        if (pkg.Status == PackageStatus.Depleted && pkg.UsedSessions < pkg.TotalSessions) pkg.Status = PackageStatus.Active;
        s.PackageRefunded = true;
    }

    private static void Consume(SessionPackage pkg)
    {
        pkg.UsedSessions++;
        if (pkg.UsedSessions >= pkg.TotalSessions) pkg.Status = PackageStatus.Depleted;
    }

    private async Task SafeNotifyAsync(int clientId, string title, string body, string url, bool allowSms)
    {
        try { await notifier.NotifyAsync(clientId, title, body, url, allowSms); }
        catch (Exception ex) { logger.LogWarning(ex, "Zajęcia: wiadomość do klienta {ClientId} nie wyszła.", clientId); }
    }

    private static string WhenText(DateTime start)
    {
        var day = start.ToString("dddd d MMMM", Pl);
        return $"{char.ToUpper(day[0])}{day[1..]}, {start:HH:mm}";
    }

    private static string? Clean(string? s, int max) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : s.Trim();

    private static GroupClassDto Map(GroupClass c) => new()
    {
        Id = c.Id,
        Name = c.Name,
        Description = c.Description,
        Location = c.Location,
        TrainerUserId = c.TrainerUserId,
        SessionTypeId = c.SessionTypeId,
        Kind = c.Kind,
        Day = c.Day,
        StartTime = c.StartTime,
        DurationMinutes = c.DurationMinutes,
        Capacity = c.Capacity,
        PricePerPerson = c.PricePerPerson,
        StartDate = c.StartDate,
        EndDate = c.EndDate,
        IsActive = c.IsActive,
        CancelHours = c.CancelHours,
        LateCancelCharged = c.LateCancelCharged,
        WaitlistEnabled = c.WaitlistEnabled,
        WaitlistCutoffHours = c.WaitlistCutoffHours,
        BookAheadDays = c.BookAheadDays,
        Members = c.Members
            .Select(m => new GroupPersonDto { ClientId = m.ClientId, Name = m.Client is null ? "" : $"{m.Client.FirstName} {m.Client.LastName}".Trim() })
            .OrderBy(m => m.Name, StringComparer.Create(Pl, true))
            .ToList()
    };
}

/// <summary>Bez kanałów wiadomości (aplikacja trenera podmienia na prawdziwe powiadomienia).</summary>
public sealed class NullGroupNotifier : IGroupNotifier
{
    public Task NotifyAsync(int clientId, string title, string body, string url, bool allowSms) => Task.CompletedTask;
}
