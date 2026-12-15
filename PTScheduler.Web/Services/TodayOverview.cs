using Microsoft.EntityFrameworkCore;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Enums;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Web.Services;

public static class TodayOverview
{
    public record TaskRow(int ClientId, string Name, string Reason);

    public static List<TaskRow> Clients(IEnumerable<ClientAttentionDto> clients, params AttentionKind[] kinds) =>
        clients.Select(c => new TaskRow(c.ClientId, c.ClientName,
            string.Join(" · ", c.Reasons.Where(r => kinds.Contains(r.Kind)).Select(r => r.Text))))
            .Where(c => c.Reason.Length > 0).ToList();

    public static List<DateTime> Starts(IEnumerable<AvailableSlotDto> slots, DateTime now) =>
        slots.Where(s => s.IsAvailable && s.Start > now && s.Start.Date == now.Date)
            .Select(s => s.Start).Distinct().Order().ToList();

    // Tylko rozliczenia ręczne. Zamówienia online i karnety mają osobny rejestr.
    public static async Task<decimal> ManualReceiptsAsync(ApplicationDbContext db, IFinanceService finance,
        IAppClock clock, DateOnly day, string? trainerId)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        var from = clock.ToUtc(midnight);
        var to = clock.ToUtc(midnight.AddDays(1));
        var packages = await db.SessionPackages.AsNoTracking()
            .Where(p => p.IsPaid && !p.IsHidden && p.Status != PackageStatus.Cancelled
                && (trainerId == null || p.Client.TrainerUserId == trainerId)
                && p.PaidVia != "online" && (p.PaymentReference == null || p.PaymentReference == "")
                && !db.MembershipPeriods.Any(m => m.PackageId == p.Id)
                && (p.PaidAt ?? p.PurchasedAt) >= from && (p.PaidAt ?? p.PurchasedAt) < to)
            .SumAsync(p => p.TotalSessions * p.PricePerSession);
        var single = await finance.GetOffPackagePaymentsAsync(from, trainerId, hidden: false);
        return packages + single.Where(s => s.PaidAt < to).Sum(s => s.Amount);
    }
}
