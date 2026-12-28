using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Site;
using PTScheduler.Domain.Constants;
using PTScheduler.Domain.Entities;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

/// <summary>
/// „Zostaw kontakt” ze strony trenera: zapis, powiadomienie trenera (push i e-mail) i krótka lista na ekranie „Dziś”.
/// Formularz jest anonimowy, więc pilnują go limity i pole-pułapka.
/// </summary>
public sealed class SiteLeadService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    UserManager<ApplicationUser> users,
    IEmailService email,
    IEmailTemplateService templates,
    IWebPushService push,
    INotificationPreferencesService preferences,
    IAppClock clock,
    ILogger<SiteLeadService> logger) : ISiteLeadService
{
    private static readonly ConcurrentDictionary<string, List<DateTime>> Recent = new();

    public async Task<SiteLeadResult> SubmitAsync(NewSiteLeadDto dto)
    {
        // Bot wypełnił ukryte pole: udajemy sukces, żeby nie uczyć go, co poprawić.
        if (!string.IsNullOrWhiteSpace(dto.Website))
        {
            logger.LogInformation("Kontakt ze strony odrzucony: wypełnione pole-pułapka.");
            return new(true);
        }
        var name = Clean(dto.Name, SiteLeadRules.MaxName);
        if (name is null || name.Length < 2) return new(false, "Podaj imię.");
        var (phone, mail) = SiteLeadRules.ParseContact(dto.Contact);
        if (phone is null && mail is null) return new(false, "Podaj numer telefonu albo adres e-mail.");

        var now = clock.UtcNow;
        await using var db = await dbFactory.CreateDbContextAsync();

        // Ta sama osoba wysłała formularz drugi raz: uzupełniamy poprzedni wpis zamiast dokładać kolejny.
        var dayAgo = now.AddDays(-1);
        var again = await db.SiteLeads.FirstOrDefaultAsync(l => l.HandledAt == null && l.CreatedAt >= dayAgo
            && ((phone != null && l.Phone == phone) || (mail != null && l.Email == mail)));

        if (again is null)
        {
            if (!string.IsNullOrEmpty(dto.ClientIp) && !Allow($"ip:{dto.ClientIp}", SiteLeadRules.MaxPerIpPerHour, TimeSpan.FromHours(1), now))
                return new(false, "Za dużo zgłoszeń z tego urządzenia. Spróbuj za godzinę albo zadzwoń.");
            if (await db.SiteLeads.CountAsync(l => l.CreatedAt >= dayAgo) >= SiteLeadRules.MaxPerDay)
                return new(false, "Formularz jest chwilowo wyłączony. Skontaktuj się bezpośrednio.");
        }

        // Nazwę pakietu bierzemy z bazy, nie z formularza.
        var interest = dto.PackageOfferId is int offerId
            ? await db.PackageOffers.Where(o => o.Id == offerId && o.IsActive).Select(o => o.Name).FirstOrDefaultAsync() : null;

        var lead = again ?? new SiteLead { CreatedAt = now, TrainerUserId = await RecipientAsync(db) };
        lead.Name = name;
        lead.Phone = phone ?? lead.Phone;
        lead.Email = mail ?? lead.Email;
        lead.Goal = SiteLeadRules.Goals.FirstOrDefault(g => g == dto.Goal) ?? lead.Goal;
        lead.Message = Clean(dto.Message, SiteLeadRules.MaxMessage) ?? lead.Message;
        lead.Interest = Clean(interest, 200) ?? lead.Interest;
        if (again is null) db.SiteLeads.Add(lead);
        await db.SaveChangesAsync();

        if (again is null) await NotifyAsync(lead, dto.AppUrl);
        return new(true, Counted: again is null);
    }

    public async Task<List<SiteLeadDto>> GetOpenAsync(string userId, bool isAdmin)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var oldest = clock.UtcNow.AddDays(-SiteLeadRules.KeepDays);
        var list = await Visible(db, userId, isAdmin).AsNoTracking().Where(l => l.HandledAt == null && l.CreatedAt >= oldest)
            .OrderByDescending(l => l.CreatedAt).Take(50).ToListAsync();
        return list.Select(ToDto).ToList();
    }

    public async Task<SiteLeadDto?> GetAsync(int id, string userId, bool isAdmin)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await Visible(db, userId, isAdmin).AsNoTracking().FirstOrDefaultAsync(l => l.Id == id) is { } lead ? ToDto(lead) : null;
    }

    public async Task<bool> SetHandledAsync(int id, bool handled, string userId, bool isAdmin)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await Visible(db, userId, isAdmin).FirstOrDefaultAsync(l => l.Id == id) is not { } lead) return false;
        lead.HandledAt = handled ? clock.UtcNow : null;
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id, string userId, bool isAdmin)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await Visible(db, userId, isAdmin).FirstOrDefaultAsync(l => l.Id == id) is not { } lead) return false;
        db.SiteLeads.Remove(lead);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<int> CleanupAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var oldest = clock.UtcNow.AddDays(-SiteLeadRules.KeepDays);
        var handled = clock.UtcNow.AddDays(-SiteLeadRules.KeepHandledDays);
        var old = await db.SiteLeads.Where(l => l.CreatedAt < oldest || (l.HandledAt != null && l.HandledAt < handled)).ToListAsync();
        if (old.Count == 0) return 0;
        db.SiteLeads.RemoveRange(old);
        await db.SaveChangesAsync();
        return old.Count;
    }

    private static IQueryable<SiteLead> Visible(ApplicationDbContext db, string userId, bool isAdmin) =>
        db.SiteLeads.Where(l => isAdmin || l.TrainerUserId == null || l.TrainerUserId == userId);

    private static SiteLeadDto ToDto(SiteLead l) => new(l.Id, l.Name, l.Phone, l.Email, l.Goal, l.Message, l.Interest, l.CreatedAt);

    /// <summary>Ten sam trener, który przyjmuje pierwsze spotkania ze strony; bez niego — jedyny trener studia.</summary>
    private async Task<string?> RecipientAsync(ApplicationDbContext db)
    {
        var trainers = (await users.GetUsersInRoleAsync(Roles.Trainer)).Select(u => u.Id).ToHashSet();
        var intro = await db.IntroSessionConfigs.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Id).Select(c => c.TrainerUserId).ToListAsync();
        return intro.FirstOrDefault(trainers.Contains) ?? (trainers.Count == 1 ? trainers.First() : null);
    }

    /// <summary>Powiadomienia nie mogą zepsuć zapisu — kontakt i tak czeka w „Dziś”.</summary>
    private async Task NotifyAsync(SiteLead lead, string? appUrl)
    {
        try
        {
            List<ApplicationUser> to = lead.TrainerUserId is { } id
                ? await users.FindByIdAsync(id) is { } trainer ? [trainer] : []
                : (await users.GetUsersInRoleAsync(Roles.Trainer)).Concat(await users.GetUsersInRoleAsync(Roles.Admin)).DistinctBy(u => u.Id).Take(5).ToList();
            foreach (var user in to)
            {
                try
                {
                    await push.SendAsync(user.Id, new PushMessageDto
                    {
                        Category = NotificationTypes.PushClientActivity,
                        Title = "Nowy kontakt ze strony",
                        Body = string.Join(" · ", new[] { lead.Name, lead.Goal, lead.Interest }.Where(x => !string.IsNullOrWhiteSpace(x))),
                        Url = "/dzis#kontakty"
                    });
                }
                catch (Exception ex) { logger.LogWarning(ex, "Push o kontakcie ze strony nie wyszedł."); }

                if (string.IsNullOrEmpty(user.Email) || !await preferences.IsEnabledAsync(user.Id, NotificationTypes.NewClientPending)) continue;
                var (subject, html) = await templates.RenderAsync("trainer-new-lead", new Dictionary<string, string>
                {
                    ["TrainerName"] = H(string.IsNullOrWhiteSpace(user.FirstName) ? "" : " " + user.FirstName.Trim()),
                    ["LeadName"] = H(lead.Name),
                    ["ContactRow"] = lead.Phone is { } p ? Row("Telefon", $"<a href=\"tel:+{SiteLeadRules.Digits(p)}\">{H(p)}</a>")
                        : Row("E-mail", $"<a href=\"mailto:{H(lead.Email)}\">{H(lead.Email)}</a>"),
                    ["DetailRows"] = (lead.Goal is null ? "" : Row("Cel", H(lead.Goal))) + (lead.Interest is null ? "" : Row("Pakiet", H(lead.Interest)))
                        + (lead.Message is null ? "" : Row("Wiadomość", H(lead.Message))),
                    ["AppLink"] = (appUrl ?? "").TrimEnd('/') + "/dzis#kontakty"
                });
                await email.SendAsync(user.Email, $"{user.FirstName} {user.LastName}".Trim(), subject, html);
            }
        }
        catch (Exception ex) { logger.LogError(ex, "Powiadomienie o kontakcie ze strony {LeadId} nie wyszło.", lead.Id); }
    }

    private static string Row(string label, string html) => $"<p style=\"margin:6px 0\"><strong>{label}:</strong> {html}</p>";
    private static string H(string? v) => WebUtility.HtmlEncode(v ?? "");

    private static string? Clean(string? v, int max)
    {
        v = v?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        v = new string(v.Where(c => !char.IsControl(c) || c == '\n').ToArray());
        return v.Length > max ? v[..max] : v;
    }

    private static bool Allow(string key, int limit, TimeSpan window, DateTime now)
    {
        var list = Recent.GetOrAdd(key, _ => []);
        lock (list)
        {
            list.RemoveAll(t => now - t > window);
            if (list.Count >= limit) return false;
            list.Add(now);
            return true;
        }
    }
}
