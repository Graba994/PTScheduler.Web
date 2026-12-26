using Moq;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Entities;
using PTScheduler.Domain.Enums;
using PTScheduler.Tests.Helpers;
using PTScheduler.Web.Services;
using Xunit;

namespace PTScheduler.Tests;

public class TodayOverviewTests
{
    [Fact]
    public void Starts_OnlyUniqueFreeFutureTimesToday()
    {
        var now = new DateTime(2026, 12, 15, 11, 0, 0);
        AvailableSlotDto At(int minutes, bool free = true) => new() { Start = now.AddMinutes(minutes), IsAvailable = free };
        var times = TodayOverview.Starts([At(60), At(0), At(-5), At(20, false), At(1440), At(30), At(60)], now);
        Assert.Equal(new[] { now.AddMinutes(30), now.AddHours(1) }, times);
    }

    [Fact]
    public void PackageReasons_ShowClientOnce_WithoutUnrelatedDetails()
    {
        var rows = TodayOverview.Clients([new ClientAttentionDto { ClientId = 1, Reasons = [
            new(AttentionKind.PackageExpiring, AttentionSeverity.Warning, "Wygasa jutro"),
            new(AttentionKind.HealthSurvey, AttentionSeverity.Info, "Ankieta"),
            new(AttentionKind.LowCredits, AttentionSeverity.Warning, "Ostatnia wizyta")] },
            new ClientAttentionDto { ClientId = 2, Reasons = [new(AttentionKind.NoVisit, AttentionSeverity.Warning, "Kontakt")] }],
            AttentionKind.PackageExpiring, AttentionKind.LowCredits);
        Assert.Equal("Wygasa jutro · Ostatnia wizyta", Assert.Single(rows).Reason);
    }

    [Fact]
    public async Task Receipts_UseLocalDayAndTrainer_ExcludeHiddenCancelledOnlineAndUnpaid()
    {
        var (_, db) = TestDb.CreateFresh();
        await using var context = db;
        var clock = TestClock.AtDate(2026, 3, 29);
        var from = clock.UtcNow;
        var to = from.AddHours(23); // początek czasu letniego w Warszawie
        var client = new Client { TrainerUserId = "t" };
        SessionPackage Package(DateTime time) => new()
        {
            Client = client, TotalSessions = 2, PricePerSession = 110, PaidAt = time, IsPaid = true
        };
        var hidden = Package(from); hidden.IsHidden = true;
        var cancelled = Package(from); cancelled.Status = PackageStatus.Cancelled;
        var online = Package(from); online.PaidVia = "online";
        var unpaid = Package(from); unpaid.IsPaid = false;
        var other = Package(from); other.Client = new Client { TrainerUserId = "other" };
        db.SessionPackages.AddRange(Package(from), Package(to), Package(from.AddMinutes(-1)), hidden, cancelled, online, unpaid, other);
        await db.SaveChangesAsync();
        var finance = new Mock<IFinanceService>();
        finance.Setup(f => f.GetOffPackagePaymentsAsync(from, "t", false)).ReturnsAsync(new List<OffPackagePaymentDto>
        {
            new() { PaidAt = from, Amount = 75 }, new() { PaidAt = to, Amount = 99 }
        });
        Assert.Equal(295m, await TodayOverview.ManualReceiptsAsync(db, finance.Object, clock, clock.Today, "t"));
    }
}
