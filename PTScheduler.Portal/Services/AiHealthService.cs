using System.Net;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services;

public enum AiHealthState
{
    /// <summary>Działa (albo nikt jeszcze nie używał).</summary>
    Ok,
    /// <summary>Wyłączone włącznikiem w ustawieniach — świadomie.</summary>
    Off,
    /// <summary>Nie może działać: brak klucza, modelu albo wyczerpany budżet.</summary>
    Down,
    /// <summary>Ostatnie zapytania kończą się błędem (np. odrzucony klucz, awaria dostawcy).</summary>
    Failing,
    /// <summary>Działa, ale co najmniej połowa zapytań z ostatniej godziny kończy się błędem.</summary>
    Degraded
}

/// <param name="Reason">Dlaczego — po ludzku (z ustawień albo ostatni błąd dostawcy).</param>
public sealed record AiHealth(AiHealthState State, string Title, string? Reason, int CallsLastHour, int FailedLastHour, DateTime? LastOkAt)
{
    /// <summary>Awaria, o której właściciel powinien wiedzieć (nie: świadome wyłączenie).</summary>
    public bool IsOutage => State is AiHealthState.Down or AiHealthState.Failing;
}

/// <summary>
/// Czy AI działa — dla paska statusu, strony Alarmy i e-maila do właściciela. Bez AI funkcje mają teksty zapasowe,
/// więc awaria jest „cicha” dla trenerów; ten serwis sprawia, że nie jest cicha dla właściciela platformy.
/// Bierze pod uwagę ustawienia (włącznik, klucz, model, budżet) i ostatnie zapytania z dziennika AI (także z aplikacji trenerów).
/// </summary>
public class AiHealthService(
    IDbContextFactory<PortalDbContext> dbFactory,
    AiService ai,
    SiteSettingsService settings,
    EmailService email,
    IConfiguration config,
    ILogger<AiHealthService> logger)
{
    public const string SettingsLink = "/panel/asystent?tab=ai";
    private static readonly TimeSpan RemindEvery = TimeSpan.FromHours(24);

    public sealed record Call(bool Ok, string? Error, DateTime At);

    /// <summary>Ocena stanu (bez bazy — do testów). <paramref name="recent"/> — zapytania z ostatniej godziny, najnowsze pierwsze.</summary>
    public static AiHealth Evaluate(bool switchedOff, string? unavailableReason, IReadOnlyList<Call> recent, DateTime? lastOkAt)
    {
        var failed = recent.Count(c => !c.Ok);
        if (switchedOff) return new(AiHealthState.Off, "AI wyłączone", "Włącznik w Konfiguracja → Asystent, Leo i AI.", recent.Count, failed, lastOkAt);
        if (unavailableReason is not null) return new(AiHealthState.Down, "AI nie działa", unavailableReason, recent.Count, failed, lastOkAt);
        // Dwa ostatnie zapytania z błędem — to już nie przypadek (np. odrzucony klucz, awaria dostawcy).
        var latest = recent.Take(2).ToList();
        if (latest.Count == 2 && latest.All(c => !c.Ok))
            return new(AiHealthState.Failing, "AI nie odpowiada", latest[0].Error ?? "Błąd dostawcy AI.", recent.Count, failed, lastOkAt);
        if (recent.Count >= 4 && failed * 2 >= recent.Count)
            return new(AiHealthState.Degraded, "AI działa z błędami", recent.First(c => !c.Ok).Error, recent.Count, failed, lastOkAt);
        return new(AiHealthState.Ok, "AI działa", null, recent.Count, failed, lastOkAt);
    }

    public async Task<AiHealth> GetAsync()
    {
        var switchedOff = await settings.GetAsync(K.AiEnabled) != "true";
        var reason = switchedOff ? null : await ai.UnavailableReasonAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var since = DateTime.UtcNow.AddHours(-1);
        var recent = await db.AiUsageLogs.AsNoTracking().Where(l => l.CreatedAt >= since).OrderByDescending(l => l.Id).Take(60)
            .Select(l => new Call(l.Ok, l.Error, l.CreatedAt)).ToListAsync();
        var lastOk = await db.AiUsageLogs.AsNoTracking().Where(l => l.Ok).MaxAsync(l => (DateTime?)l.CreatedAt);
        return Evaluate(switchedOff, reason, recent, lastOk);
    }

    /// <summary>
    /// Wywoływane co kilka minut: przy przejściu w awarię — e-mail z powodem, przy powrocie — e-mail „AI znowu działa”,
    /// a gdy awaria trwa — przypomnienie raz na dobę. Stan zapisany w ustawieniach (przetrwa restart Portalu).
    /// </summary>
    public async Task<AiHealth> CheckAndNotifyAsync(CancellationToken ct = default)
    {
        var h = await GetAsync();
        var s = await settings.GetAllAsync(K.AiAlertState, K.AiAlertAt, K.AiAlertEmail, K.AdminNotificationEmail);
        var wasOutage = s[K.AiAlertState] == "outage";
        DateTime.TryParse(s[K.AiAlertAt], null, System.Globalization.DateTimeStyles.RoundtripKind, out var lastAt);
        var to = s[K.AdminNotificationEmail];
        var emailOn = s[K.AiAlertEmail] != "false" && !string.IsNullOrWhiteSpace(to);

        if (h.IsOutage && (!wasOutage || DateTime.UtcNow - lastAt.ToUniversalTime() > RemindEvery))
        {
            if (emailOn) await SendAsync(to, h, reminder: wasOutage);
            await settings.SetManyAsync(new Dictionary<string, string> { [K.AiAlertState] = "outage", [K.AiAlertAt] = DateTime.UtcNow.ToString("O") });
            logger.LogWarning("AI: {Title} — {Reason}", h.Title, h.Reason);
        }
        else if (!h.IsOutage && wasOutage)
        {
            if (emailOn && h.State == AiHealthState.Ok) await SendAsync(to, h, reminder: false);
            await settings.SetManyAsync(new Dictionary<string, string> { [K.AiAlertState] = "ok", [K.AiAlertAt] = DateTime.UtcNow.ToString("O") });
            logger.LogInformation("AI: znowu działa ({State}).", h.State);
        }
        return h;
    }

    private async Task SendAsync(string to, AiHealth h, bool reminder)
    {
        var link = PortalUrls.Public(config) + SettingsLink;
        var (subject, color, lead) = h.IsOutage
            ? ($"{(reminder ? "Nadal: " : "")}{h.Title} — {h.Reason}", "#DC2626",
               "Funkcje AI w Portalu i w aplikacjach trenerów używają teraz tekstów zapasowych (podpowiedzi, szkice, raporty działają, ale bez AI).")
            : ("AI znowu działa", "#047857", "Zapytania do AI znów kończą się sukcesem — nic nie musisz robić.");
        var html = $"""
            <div style="font-family:-apple-system,Segoe UI,Roboto,sans-serif;max-width:600px;margin:0 auto;color:#0f172a">
              <h2 style="color:{color};margin-bottom:4px">{WebUtility.HtmlEncode(h.Title)}</h2>
              {(h.Reason is null ? "" : $"<p><strong>Powód:</strong> {WebUtility.HtmlEncode(h.Reason)}</p>")}
              <p>{lead}</p>
              <p style="color:#475569;font-size:13px">Ostatnia godzina: {h.CallsLastHour} zapytań, w tym {h.FailedLastHour} z błędem.{(h.LastOkAt is { } lastOk ? $" Ostatnia udana odpowiedź: {RegistrationLockService.Friendly(lastOk)}." : "")}</p>
              <p><a href="{WebUtility.HtmlEncode(link)}" style="display:inline-block;background:#4F46E5;color:#fff;text-decoration:none;padding:10px 20px;border-radius:8px;font-weight:600">Otwórz ustawienia AI</a></p>
              <p style="color:#64748b;font-size:12px">Powiadomienia o AI wyłączysz w Portal → Alarmy.</p>
            </div>
            """;
        var (ok, error) = await email.SendAsync(to, subject.Length > 150 ? subject[..150] : subject, html);
        if (!ok) logger.LogWarning("AI: nie udało się wysłać powiadomienia e-mail: {Error}", error);
    }
}

/// <summary>Co 5 minut sprawdza, czy AI działa, i powiadamia właściciela o awarii i powrocie.</summary>
public class AiHealthBackgroundService(IServiceScopeFactory scopes, ILogger<AiHealthBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AiHealthService>().CheckAndNotifyAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Sprawdzanie AI nie powiodło się."); }
            try { await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
