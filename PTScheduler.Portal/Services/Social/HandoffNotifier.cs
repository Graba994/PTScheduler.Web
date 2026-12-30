using System.Net;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// E-mail do właściciela, gdy rozmowa czeka na człowieka (ktoś o niego poprosił albo temat nie jest dla AI). Raz na sprawę,
/// bez treści wiadomości i nazwy osoby — tylko powód i czas, bo Meta pozwala odpisać z Portalu przez 24 h.
/// Tylko gdy asystent odpowiada na wiadomości — bez niego wszystkie rozmowy i tak czekają na człowieka.
/// </summary>
public class HandoffNotifier(
    IDbContextFactory<PortalDbContext> dbFactory,
    SiteSettingsService settings,
    EmailService email,
    IConfiguration config)
{
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAllAsync(K.BrainMode, K.BrainPermissions);
        if (s[K.BrainMode] != "on" || (s[K.BrainPermissions].Length > 0 && !s[K.BrainPermissions].Split(',').Contains("messages"))) return 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var open = DateTime.UtcNow.AddHours(-DmService.ReplyWindowHours);
        var waiting = await db.SocialThreads.Where(t => t.HumanReason != null && t.HumanNotifiedAt == null && !t.Done && t.LastInboundAt > open).OrderBy(t => t.LastInboundAt).Take(20).ToListAsync(ct);
        if (waiting.Count == 0) return 0;
        var to = await settings.GetAsync(K.AdminNotificationEmail);
        if (string.IsNullOrWhiteSpace(to)) return 0;
        var items = string.Join("", waiting.Select(t =>
            $"<li>{(t.Platform == "facebook" ? "Messenger" : "Instagram")}: {WebUtility.HtmlEncode(t.HumanReason)}"
            + (t.LastInboundAt is { } at ? $" — odpisz do {InstagramRules.ToWarsaw(at.AddHours(DmService.ReplyWindowHours)):d.MM HH:mm}" : "") + "</li>"));
        var link = $"{PortalUrls.Public(config).TrimEnd('/')}/panel/marketing?t=wiadomosci";
        var (ok, _) = await email.SendAsync(to,
            waiting.Count == 1 ? "Rozmowa czeka na Ciebie" : $"Rozmowy czekające na Ciebie: {waiting.Count}",
            $"<p>Asystent AI nie odpowiada w tych rozmowach — czekają na człowieka:</p><ul>{items}</ul><p><a href=\"{WebUtility.HtmlEncode(link)}\">Otwórz wiadomości w Portalu</a></p>");
        if (!ok) return 0; // poczta nie działa — spróbujemy przy następnym pobraniu wiadomości
        foreach (var t in waiting) t.HumanNotifiedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return waiting.Count;
    }
}
