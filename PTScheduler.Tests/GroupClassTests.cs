using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Scheduling;
using PTScheduler.Domain.Entities;
using PTScheduler.Domain.Enums;
using PTScheduler.Infrastructure.Data;
using PTScheduler.Infrastructure.Services;
using PTScheduler.Tests.Helpers;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Zajęcia grupowe: stałe grupy, zapisy z listą rezerwową, rozliczenie od osoby.</summary>
public class GroupClassTests
{
    // Poniedziałek 14 grudnia 2026, 10:00 — najbliższa środa to 16 grudnia.
    private static readonly DateTime Now = new(2026, 12, 14, 10, 0, 0);
    private static readonly DateOnly Wed = new(2026, 12, 16);

    // ── Terminy i zasady ──

    private static GroupClass Cls(string cancelled = "", DateOnly? end = null) => new()
    {
        Day = DayOfWeek.Wednesday, StartTime = new TimeOnly(18, 0), StartDate = new DateOnly(2026, 12, 1),
        EndDate = end, CancelledDates = cancelled, DurationMinutes = 90, Capacity = 4,
        CancelHours = 12, LateCancelCharged = true, WaitlistEnabled = true, WaitlistCutoffHours = 2, BookAheadDays = 14, IsActive = true
    };

    [Fact]
    public void Occurrences_are_weekly_on_the_day_and_skip_cancelled_and_end()
    {
        var list = GroupSchedule.Occurrences(Cls("2026-12-23", end: new DateOnly(2027, 1, 6)), new DateOnly(2026, 12, 14), new DateOnly(2027, 1, 31)).ToList();
        list.Should().Equal(new DateTime(2026, 12, 16, 18, 0, 0), new DateTime(2026, 12, 30, 18, 0, 0), new DateTime(2027, 1, 6, 18, 0, 0));
        GroupSchedule.IsOccurrence(Cls("2026-12-23"), new DateOnly(2026, 12, 23)).Should().BeFalse();
        GroupSchedule.IsOccurrence(Cls(), new DateOnly(2026, 12, 17)).Should().BeFalse();
    }

    [Fact]
    public void Cancelled_dates_round_trip_and_old_ones_are_dropped()
    {
        var csv = GroupSchedule.WithCancelled("2024-01-03", new DateOnly(2026, 12, 23), true, new DateOnly(2026, 12, 14));
        csv.Should().Be("2026-12-23");
        GroupSchedule.WithCancelled(csv, new DateOnly(2026, 12, 23), false, new DateOnly(2026, 12, 14)).Should().BeEmpty();
    }

    [Fact]
    public void Moving_class_keeps_the_same_week()
    {
        GroupSchedule.Moved(new DateTime(2026, 12, 16, 18, 0, 0), DayOfWeek.Friday, new TimeOnly(17, 30)).Should().Be(new DateTime(2026, 12, 18, 17, 30, 0));
        GroupSchedule.Moved(new DateTime(2026, 12, 16, 18, 0, 0), DayOfWeek.Sunday, new TimeOnly(9, 0)).Should().Be(new DateTime(2026, 12, 20, 9, 0, 0));
        GroupSchedule.Moved(new DateTime(2026, 12, 20, 9, 0, 0), DayOfWeek.Monday, new TimeOnly(9, 0)).Should().Be(new DateTime(2026, 12, 14, 9, 0, 0));
    }

    [Fact]
    public void Leave_and_waitlist_windows_follow_class_rules()
    {
        var start = new DateTime(2026, 12, 16, 18, 0, 0);
        GroupSchedule.IsFreeLeave(Cls(), start, start.AddHours(-13)).Should().BeTrue();
        GroupSchedule.IsFreeLeave(Cls(), start, start.AddHours(-11)).Should().BeFalse();
        var lenient = Cls(); lenient.LateCancelCharged = false;
        GroupSchedule.IsFreeLeave(lenient, start, start.AddMinutes(-5)).Should().BeTrue();
        GroupSchedule.CanAutoPromote(Cls(), start, start.AddHours(-3)).Should().BeTrue();
        GroupSchedule.CanAutoPromote(Cls(), start, start.AddHours(-1)).Should().BeFalse();
        GroupSchedule.CanEnroll(Cls(), start, start.AddDays(-20)).Should().BeFalse();
        GroupSchedule.CanEnroll(Cls(), start, start.AddDays(-3)).Should().BeTrue();
    }

    [Fact]
    public void Revenue_counts_people_present_times_price() =>
        GroupSchedule.Revenue(3, 50m).Should().Be(150m); // Łukasz: 3 osoby × 50 zł

    // ── Serwis ──

    private sealed record Ctx(IDbContextFactory<ApplicationDbContext> F, GroupClassService Svc, Mock<IGroupNotifier> Notifier, TestClock Clock);

    private static Ctx Setup(DateTime? now = null, int clients = 5)
    {
        var (factory, db) = TestDb.CreateFresh();
        for (var i = 1; i <= clients; i++)
            db.Clients.Add(new Client { Id = i, ApplicationUserId = $"u{i}", FirstName = $"Osoba{i}", TrainerUserId = "t1" });
        db.SaveChanges();
        var clock = TestClock.AtWallClock(now ?? Now);
        var notifier = new Mock<IGroupNotifier>();
        var svc = new GroupClassService(factory, clock, notifier.Object, NullLogger<GroupClassService>.Instance);
        return new(factory, svc, notifier, clock);
    }

    private static GroupClassEditDto Fixed(params int[] members) => new()
    {
        Name = "Gimnastyka", TrainerUserId = "t1", Kind = GroupClassKind.Fixed, Day = DayOfWeek.Wednesday,
        StartTime = new TimeOnly(18, 0), DurationMinutes = 90, Capacity = 4, PricePerPerson = 50,
        StartDate = new DateOnly(2026, 12, 14), MemberIds = members.ToList()
    };

    private static GroupClassEditDto Open(int capacity = 2, bool waitlist = true) => new()
    {
        Name = "Zdrowy kręgosłup", TrainerUserId = "t1", Kind = GroupClassKind.Open, Day = DayOfWeek.Wednesday,
        StartTime = new TimeOnly(18, 0), DurationMinutes = 60, Capacity = capacity, PricePerPerson = 40,
        StartDate = new DateOnly(2026, 12, 14), WaitlistEnabled = waitlist, WaitlistCutoffHours = 2, CancelHours = 12
    };

    [Fact]
    public async Task Fixed_group_gets_weekly_visits_for_six_weeks_once()
    {
        var c = Setup();
        var id = await c.Svc.SaveClassAsync(Fixed(1, 2, 3));

        await using var db = c.F.CreateDbContext();
        var seats = await db.Sessions.Where(s => s.GroupClassId == id).ToListAsync();
        seats.Should().HaveCount(18); // 6 śród × 3 osoby
        seats.Should().OnlyContain(s => s.Status == SessionStatus.Scheduled && s.OffPackagePayment == "trainer" && s.StartTime.DayOfWeek == DayOfWeek.Wednesday);
        var type = await db.SessionTypes.SingleAsync();
        type.IsGroup.Should().BeTrue();
        type.SinglePrice.Should().Be(50);
        type.MaxParticipants.Should().Be(4);

        (await c.Svc.EnsureScheduleAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Group_pass_is_used_instead_of_paying_on_site()
    {
        var c = Setup();
        var id = await c.Svc.SaveClassAsync(Fixed());
        int typeId;
        await using (var db = c.F.CreateDbContext())
        {
            typeId = (await db.GroupClasses.SingleAsync()).SessionTypeId;
            db.SessionPackages.Add(new SessionPackage { Id = 7, ClientId = 1, SessionTypeId = typeId, Name = "Karnet 4 wejścia", TotalSessions = 4, Status = PackageStatus.Active });
            await db.SaveChangesAsync();
        }
        var dto = Fixed(1); dto.Id = id;
        await c.Svc.SaveClassAsync(dto);

        await using var check = c.F.CreateDbContext();
        var seats = await check.Sessions.Where(s => s.ClientId == 1).OrderBy(s => s.StartTime).ToListAsync();
        seats.Take(4).Should().OnlyContain(s => s.PackageId == 7 && s.OffPackagePayment == null);
        seats.Skip(4).Should().OnlyContain(s => s.PackageId == null && s.OffPackagePayment == "trainer");
        (await check.SessionPackages.FindAsync(7))!.Status.Should().Be(PackageStatus.Depleted);
    }

    [Fact]
    public async Task Removing_member_cancels_future_visits_and_refunds_pass()
    {
        var c = Setup();
        var id = await c.Svc.SaveClassAsync(Fixed(1, 2));
        var dto = Fixed(1); dto.Id = id;
        await c.Svc.SaveClassAsync(dto);

        await using var db = c.F.CreateDbContext();
        (await db.Sessions.Where(s => s.ClientId == 2).AllAsync(s => s.Status == SessionStatus.Cancelled)).Should().BeTrue();
        (await db.Sessions.CountAsync(s => s.ClientId == 1 && s.Status == SessionStatus.Scheduled)).Should().Be(6);
        (await db.GroupClassMembers.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Too_many_members_for_capacity_is_refused()
    {
        var c = Setup();
        var dto = Fixed(1, 2, 3); dto.Capacity = 2;
        var act = () => c.Svc.SaveClassAsync(dto);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*3 osób*2*");
    }

    [Fact]
    public async Task Open_class_fills_then_waitlist_and_leaving_promotes_first_in_line()
    {
        var c = Setup();
        var id = await c.Svc.SaveClassAsync(Open(capacity: 2));

        (await c.Svc.EnrollAsync(id, Wed, 1, false)).Outcome.Should().Be(GroupEnrollOutcome.Enrolled);
        (await c.Svc.EnrollAsync(id, Wed, 2, false)).Outcome.Should().Be(GroupEnrollOutcome.Enrolled);
        var third = await c.Svc.EnrollAsync(id, Wed, 3, false);
        third.Outcome.Should().Be(GroupEnrollOutcome.Waitlisted);
        third.Position.Should().Be(1);
        (await c.Svc.EnrollAsync(id, Wed, 4, false)).Position.Should().Be(2);
        (await c.Svc.EnrollAsync(id, Wed, 1, false)).Outcome.Should().Be(GroupEnrollOutcome.Already);

        (await c.Svc.LeaveAsync(id, Wed, 2, false)).Should().BeTrue(); // 2 dni przed — bez konsekwencji

        var occ = (await c.Svc.GetOccurrenceAsync(id, Wed))!;
        occ.Booked.Should().Be(2);
        occ.People.Where(p => p.Status != SessionStatus.Cancelled).Select(p => p.ClientId).Should().BeEquivalentTo([1, 3]);
        occ.People.Single(p => p.ClientId == 3).FromWaitlist.Should().BeTrue();
        occ.Waitlist.Select(w => w.ClientId).Should().Equal(4);
        c.Notifier.Verify(n => n.NotifyAsync(3, It.Is<string>(t => t.Contains("Wskakujesz")), It.IsAny<string>(), It.IsAny<string>(), true), Times.Once);
    }

    [Fact]
    public async Task Someone_outside_the_waitlist_cannot_jump_the_queue()
    {
        var c = Setup();
        var id = await c.Svc.SaveClassAsync(Open(capacity: 1));
        await c.Svc.EnrollAsync(id, Wed, 1, false);
        await c.Svc.EnrollAsync(id, Wed, 2, false); // lista: 2
        // Miejsce zwalnia się po czasie na automat (np. 1 h przed) — osoba 2 dostaje tylko wiadomość.
        var late = Setup(Wed.ToDateTime(new TimeOnly(17, 0)));
        await using (var src = c.F.CreateDbContext())
        await using (var dst = late.F.CreateDbContext())
        {
            dst.GroupClasses.AddRange(await src.GroupClasses.AsNoTracking().ToListAsync());
            dst.SessionTypes.AddRange(await src.SessionTypes.AsNoTracking().ToListAsync());
            dst.Sessions.AddRange(await src.Sessions.AsNoTracking().ToListAsync());
            dst.GroupWaitlist.AddRange(await src.GroupWaitlist.AsNoTracking().ToListAsync());
            await dst.SaveChangesAsync();
        }
        (await late.Svc.LeaveAsync(id, Wed, 1, false)).Should().BeFalse(); // po terminie bezpłatnego wypisu
        late.Notifier.Verify(n => n.NotifyAsync(2, It.Is<string>(t => t.Contains("Wolne miejsce")), It.IsAny<string>(), It.IsAny<string>(), false), Times.Once);

        // Osoba spoza listy nie wchodzi przed czekającą; czekająca — tak.
        (await late.Svc.EnrollAsync(id, Wed, 3, false)).Outcome.Should().Be(GroupEnrollOutcome.Waitlisted);
        (await late.Svc.EnrollAsync(id, Wed, 2, false)).Outcome.Should().Be(GroupEnrollOutcome.Enrolled);
    }

    [Fact]
    public async Task Late_leave_keeps_pass_entry_and_marks_late()
    {
        var c = Setup(Wed.ToDateTime(new TimeOnly(10, 0)));
        var id = await c.Svc.SaveClassAsync(Open(capacity: 3));
        int typeId;
        await using (var db = c.F.CreateDbContext())
        {
            typeId = (await db.GroupClasses.SingleAsync()).SessionTypeId;
            db.SessionPackages.Add(new SessionPackage { Id = 9, ClientId = 1, SessionTypeId = typeId, Name = "Karnet", TotalSessions = 8, Status = PackageStatus.Active });
            await db.SaveChangesAsync();
        }
        await c.Svc.EnrollAsync(id, Wed, 1, false);
        (await c.Svc.LeaveAsync(id, Wed, 1, false)).Should().BeFalse(); // 8 h przed, bezpłatnie do 12 h

        await using var check = c.F.CreateDbContext();
        var s = await check.Sessions.SingleAsync();
        s.Status.Should().Be(SessionStatus.Cancelled);
        s.IsLateCancellation.Should().BeTrue();
        (await check.SessionPackages.FindAsync(9))!.UsedSessions.Should().Be(1);
    }

    [Fact]
    public async Task Clients_cannot_enroll_beyond_booking_window_or_into_fixed_groups()
    {
        var c = Setup();
        var open = await c.Svc.SaveClassAsync(Open());
        (await c.Svc.EnrollAsync(open, Wed.AddDays(28), 1, false)).Outcome.Should().Be(GroupEnrollOutcome.Closed);
        (await c.Svc.EnrollAsync(open, Wed.AddDays(1), 1, false)).Outcome.Should().Be(GroupEnrollOutcome.Closed); // czwartek — brak zajęć

        var fixedId = await c.Svc.SaveClassAsync(Fixed(1));
        var mine = await c.Svc.GetForClientAsync(2);
        mine.Should().NotContain(s => s.ClassId == fixedId);
        mine.Should().Contain(s => s.ClassId == open && s.CanEnroll);
        (await c.Svc.GetForClientAsync(1)).Where(s => s.ClassId == fixedId).Should().OnlyContain(s => s.IsEnrolled);
    }

    [Fact]
    public async Task Attendance_and_payment_give_per_person_revenue()
    {
        var c = Setup(Wed.ToDateTime(new TimeOnly(20, 0)));
        var dto = Fixed(1, 2, 3, 4); dto.StartDate = Wed;
        var id = await c.Svc.SaveClassAsync(dto);
        // Zajęcia już były — wizyty na dziś dokładamy ręcznie, jak trener dopisujący po fakcie.
        foreach (var cl in new[] { 1, 2, 3, 4 }) await c.Svc.EnrollAsync(id, Wed, cl, byTrainer: true);
        var occ = (await c.Svc.GetOccurrenceAsync(id, Wed))!;
        occ.Booked.Should().Be(4);

        await c.Svc.SetAllPresentAsync(id, Wed);
        await c.Svc.SetAttendanceAsync(occ.People.Single(p => p.ClientId == 4).SessionId, present: false);

        occ = (await c.Svc.GetOccurrenceAsync(id, Wed))!;
        occ.Present.Should().Be(3);
        occ.Due.Should().Be(150m);
    }

    [Fact]
    public async Task Absence_with_lenient_rules_returns_pass_entry_and_presence_takes_it_again()
    {
        var c = Setup(Wed.ToDateTime(new TimeOnly(20, 0)));
        var dto = Open(capacity: 4); dto.LateCancelCharged = false;
        var id = await c.Svc.SaveClassAsync(dto);
        await using (var db = c.F.CreateDbContext())
        {
            var typeId = (await db.GroupClasses.SingleAsync()).SessionTypeId;
            db.SessionPackages.Add(new SessionPackage { Id = 5, ClientId = 1, SessionTypeId = typeId, Name = "Karnet", TotalSessions = 4, Status = PackageStatus.Active });
            await db.SaveChangesAsync();
        }
        var seat = (await c.Svc.EnrollAsync(id, Wed, 1, byTrainer: true)).SessionId!.Value;

        await c.Svc.SetAttendanceAsync(seat, present: false);
        await using (var db = c.F.CreateDbContext()) (await db.SessionPackages.FindAsync(5))!.UsedSessions.Should().Be(0);
        await c.Svc.SetAttendanceAsync(seat, present: true);
        await using (var db = c.F.CreateDbContext()) (await db.SessionPackages.FindAsync(5))!.UsedSessions.Should().Be(1);
    }

    [Fact]
    public async Task Cancelled_occurrence_releases_everyone_and_is_not_regenerated()
    {
        var c = Setup();
        var id = await c.Svc.SaveClassAsync(Fixed(1, 2));
        await c.Svc.CancelOccurrenceAsync(id, Wed, "Wigilia firmowa");

        await using var db = c.F.CreateDbContext();
        var wed = Wed.ToDateTime(new TimeOnly(18, 0));
        (await db.Sessions.Where(s => s.StartTime == wed).AllAsync(s => s.Status == SessionStatus.Cancelled)).Should().BeTrue();
        (await c.Svc.EnsureScheduleAsync()).Should().Be(0);
        (await c.Svc.GetOccurrencesAsync("t1", Wed, Wed)).Should().BeEmpty();
        c.Notifier.Verify(n => n.NotifyAsync(It.IsAny<int>(), It.Is<string>(t => t.StartsWith("Odwołane")), It.Is<string>(b => b.Contains("Wigilia")), It.IsAny<string>(), true), Times.Exactly(2));

        await c.Svc.RestoreOccurrenceAsync(id, Wed);
        (await c.Svc.GetOccurrenceAsync(id, Wed))!.Booked.Should().Be(2);
    }

    [Fact]
    public async Task Changing_day_moves_future_visits()
    {
        var c = Setup();
        var dto = Fixed(1);
        dto.Id = await c.Svc.SaveClassAsync(dto);
        dto.Day = DayOfWeek.Thursday;
        dto.StartTime = new TimeOnly(17, 0);
        await c.Svc.SaveClassAsync(dto);

        await using var db = c.F.CreateDbContext();
        var seats = await db.Sessions.Where(s => s.Status == SessionStatus.Scheduled).ToListAsync();
        seats.Should().HaveCount(6);
        seats.Should().OnlyContain(s => s.StartTime.DayOfWeek == DayOfWeek.Thursday && s.StartTime.Hour == 17);
    }

    [Fact]
    public async Task Class_blocks_the_slot_even_before_anyone_enrolls()
    {
        var c = Setup();
        await c.Svc.SaveClassAsync(Open());
        var availability = new TrainerAvailabilityService(c.F);

        var conflict = await availability.FindConflictAsync("t1", Wed.ToDateTime(new TimeOnly(18, 30)), 60);
        conflict.Should().NotBeNull();
        conflict!.ClientName.Should().Contain("Zdrowy kręgosłup");
        (await availability.FindConflictAsync("t1", Wed.ToDateTime(new TimeOnly(16, 0)), 60)).Should().BeNull();
        (await availability.FindConflictAsync("t1", Wed.AddDays(1).ToDateTime(new TimeOnly(18, 0)), 60)).Should().BeNull();
    }

    [Fact]
    public async Task Class_session_type_is_hidden_from_one_to_one_booking_and_calendar_shows_one_card()
    {
        var c = Setup();
        await using (var db = c.F.CreateDbContext())
        {
            db.SessionTypes.Add(new SessionType { Name = "Trening personalny", DurationMinutes = 60, IsActive = true });
            await db.SaveChangesAsync();
        }
        await c.Svc.SaveClassAsync(Fixed(1, 2, 3));
        var sessions = new SessionService(c.F,
            new Mock<IEmailService>().Object, new Mock<IEmailTemplateService>().Object,
            new Mock<INotificationPreferencesService>().Object, new Mock<IGoogleMeetService>().Object,
            new TrainerAvailabilityService(c.F), c.Clock, NullLogger<SessionService>.Instance);

        (await sessions.GetSessionTypesAsync()).Select(t => t.Name).Should().Equal("Trening personalny");
        (await sessions.GetSessionTypesAsync(includeGroupClasses: true)).Should().Contain(t => t.ForGroupClass && t.Name == "Gimnastyka");

        var day = await sessions.GetSessionsAsync(Wed.ToDateTime(TimeOnly.MinValue), Wed.ToDateTime(TimeOnly.MaxValue), "t1");
        day.Should().HaveCount(3);
        var lead = day.Where(s => !s.IsPairFollower).Should().ContainSingle().Subject;
        lead.DisplayName.Should().Be("Gimnastyka · 3/4");
    }
}
