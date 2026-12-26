using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Messaging;
using PTScheduler.Domain.Constants;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Web.Services;

/// <summary>
/// Wiadomości o zajęciach grupowych: push w aplikacji, a gdy nie dotarł — e-mail. SMS tylko przy ważnych
/// zmianach (wskoczenie z listy, odwołane zajęcia), gdy studio ma SMS-y w planie i włączone, a klient ich nie wyłączył.
/// </summary>
public class GroupNotifier(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    EntitlementService entitlements,
    IWebPushService push,
    IEmailService email,
    ISmsService sms,
    UserManager<ApplicationUser> users,
    ILogger<GroupNotifier> logger) : IGroupNotifier
{
    public async Task NotifyAsync(int clientId, string title, string body, string url, bool allowSms)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var client = await db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Id == clientId);
        if (client is null) return;

        var delivered = false;
        if (!string.IsNullOrEmpty(client.ApplicationUserId) && entitlements.IsAllowed("PushNotifications"))
        {
            try
            {
                if ((await push.GetSettingsAsync()).IsConfigured)
                {
                    var report = await push.SendWithReportAsync(client.ApplicationUserId, new PushMessageDto
                    {
                        Category = NotificationTypes.PushSessions,
                        Title = title,
                        Body = body,
                        Url = url
                    });
                    delivered = report.Sent > 0;
                }
            }
            catch (Exception ex) { logger.LogWarning(ex, "Zajęcia: push do klienta {ClientId} nie wyszedł.", clientId); }
        }

        if (!delivered && !string.IsNullOrEmpty(client.ApplicationUserId) && entitlements.IsAllowed("EmailReminders"))
        {
            try
            {
                var user = await users.FindByIdAsync(client.ApplicationUserId);
                if (!string.IsNullOrEmpty(user?.Email) && await email.IsEnabledAsync())
                {
                    var link = AppUrls.Absolute(url);
                    var html = $"<p>Cześć {WebUtility.HtmlEncode(client.FirstName)},</p><p>{WebUtility.HtmlEncode(body)}</p>"
                             + $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">Otwórz aplikację</a></p>";
                    await email.SendAsync(user.Email, $"{client.FirstName} {client.LastName}".Trim(), title, html);
                    delivered = true;
                }
            }
            catch (Exception ex) { logger.LogWarning(ex, "Zajęcia: e-mail do klienta {ClientId} nie wyszedł.", clientId); }
        }

        if (allowSms && !string.IsNullOrWhiteSpace(client.Phone) && entitlements.IsAllowed("SmsReminders"))
        {
            try
            {
                var prefs = string.IsNullOrEmpty(client.ApplicationUserId) ? null
                    : await db.NotificationPreferences.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == client.ApplicationUserId);
                if ((prefs?.SmsReminders ?? true) && await sms.IsEnabledAsync())
                    await sms.SendReminderAsync(client.Phone!, MessageTemplates.ForSms($"{title}. {body}"), entitlements.Limit("MaxSmsPerMonth"));
            }
            catch (Exception ex) { logger.LogWarning(ex, "Zajęcia: SMS do klienta {ClientId} nie wyszedł.", clientId); }
        }
    }
}

/// <summary>Raz dziennie dokłada wizyty stałych grup; co 10 minut przesuwa listy rezerwowe.</summary>
public class GroupClassBackgroundService(IServiceScopeFactory scopeFactory, ILogger<GroupClassBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        var lastSchedule = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<IGroupClassService>();
                if (DateTime.UtcNow - lastSchedule > TimeSpan.FromHours(6))
                {
                    var made = await svc.EnsureScheduleAsync();
                    if (made > 0) logger.LogInformation("Zajęcia grupowe: dodano {Count} wizyt stałych grup.", made);
                    lastSchedule = DateTime.UtcNow;
                }
                await svc.ProcessWaitlistAsync();
            }
            catch (Exception ex) { logger.LogError(ex, "Zajęcia grupowe: cykl nie przeszedł."); }
            await Task.Delay(TimeSpan.FromMinutes(10), ct);
        }
    }
}
