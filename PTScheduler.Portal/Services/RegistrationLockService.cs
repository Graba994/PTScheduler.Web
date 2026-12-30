using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Zamknięte zapisy trenerów (np. kampania przed startem): publiczny kreator /register pokazuje stronę /start z odliczaniem
/// do otwarcia, formularzem „powiadom mnie” i demo. Zamknięcie może mieć początek i koniec — po godzinie otwarcia zapisy
/// ruszają same (bez zadania w tle: stan liczymy z ustawień i bieżącego czasu). Konta zakładane z Panelu
/// (Zbuduj dla trenera, Uruchom ręcznie) działają zawsze; z ważnym kodem zaproszenia — gdy tak ustawiono.
/// </summary>
public class RegistrationLockService(
    IDbContextFactory<PortalDbContext> dbFactory,
    SiteSettingsService settings,
    EmailService email,
    IConfiguration config,
    ILogger<RegistrationLockService> logger)
{
    public const string DefaultTitle = "Hantly startuje już wkrótce";
    public const string DefaultText = "Kończymy ostatnie szlify. Zostaw e-mail — damy znać, gdy tylko otworzymy zapisy. A w międzyczasie zajrzyj do konta testowego.";
    /// <summary>Po wysyłce powiadomienia adres zostaje tyle dni (np. na wypadek pytań), potem znika.</summary>
    public const int KeepDaysAfterNotify = 30;

    public sealed record LockState(bool Enabled, bool Closed, DateTime? ClosedFrom, DateTime? OpensAt, string Title, string Text,
        bool AllowInvites, bool Waitlist)
    {
        /// <summary>Zamknięcie zaplanowane na później (jeszcze otwarte).</summary>
        public bool Scheduled => Enabled && !Closed && ClosedFrom is { } f && (OpensAt is null || f < OpensAt);
    }

    public static readonly string[] Keys =
    [
        K.RegistrationClosed, K.RegistrationClosedFrom, K.RegistrationOpenAt, K.RegistrationClosedTitle, K.RegistrationClosedText,
        K.RegistrationClosedInvites, K.RegistrationWaitlist
    ];

    /// <summary>Stan z ustawień w chwili <paramref name="utcNow"/> (czysta funkcja — testowalna).</summary>
    public static LockState Evaluate(IReadOnlyDictionary<string, string> s, DateTime utcNow)
    {
        string V(string k) => s.TryGetValue(k, out var v) ? v ?? "" : "";
        var enabled = V(K.RegistrationClosed) == "true";
        var from = ParseUtc(V(K.RegistrationClosedFrom));
        var opens = ParseUtc(V(K.RegistrationOpenAt));
        var closed = enabled && (from is null || utcNow >= from) && (opens is null || utcNow < opens);
        return new LockState(enabled, closed, from, opens,
            V(K.RegistrationClosedTitle) is { Length: > 0 } t ? t : DefaultTitle,
            V(K.RegistrationClosedText) is { Length: > 0 } x ? x : DefaultText,
            V(K.RegistrationClosedInvites) != "false",
            V(K.RegistrationWaitlist) != "false");
    }

    public static DateTime? ParseUtc(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    public async Task<LockState> GetAsync() => Evaluate(await settings.GetAllAsync(Keys), DateTime.UtcNow);

    /// <summary>Czy publiczny kreator może opublikować aplikację (Panel admina nie pyta). <paramref name="validInvite"/> — kod już sprawdzony.</summary>
    public async Task<bool> AllowsPublicAsync(bool validInvite)
    {
        var s = await GetAsync();
        return !s.Closed || (validInvite && s.AllowInvites);
    }

    public async Task SaveAsync(bool enabled, DateTime? closedFromUtc, DateTime? opensAtUtc, string? title, string? text, bool allowInvites, bool waitlist)
    {
        await settings.SetAsync(K.RegistrationClosed, enabled ? "true" : "false");
        await settings.SetAsync(K.RegistrationClosedFrom, closedFromUtc?.ToString("o", CultureInfo.InvariantCulture) ?? "");
        await settings.SetAsync(K.RegistrationOpenAt, opensAtUtc?.ToString("o", CultureInfo.InvariantCulture) ?? "");
        await settings.SetAsync(K.RegistrationClosedTitle, Clip(title, 90));
        await settings.SetAsync(K.RegistrationClosedText, Clip(text, 400));
        await settings.SetAsync(K.RegistrationClosedInvites, allowInvites ? "true" : "false");
        await settings.SetAsync(K.RegistrationWaitlist, waitlist ? "true" : "false");
        logger.LogInformation("Zapisy trenerów: {Stan}, od {Od}, otwarcie {Do}.", enabled ? "zamykanie włączone" : "otwarte", closedFromUtc, opensAtUtc);
    }

    // ── Czas polski ──────────────────────────────────────────────────

    public static TimeZoneInfo Poland
    {
        get
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw"); }
            catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
        }
    }

    public static DateTime ToPoland(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Poland);

    public static DateTime FromPoland(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Poland);

    /// <summary>„15 stycznia, 12:00” — data otwarcia na stronie.</summary>
    public static string Friendly(DateTime utc) => ToPoland(utc).ToString("d MMMM, HH:mm", new CultureInfo("pl-PL"));

    /// <summary>Jak <see cref="Friendly"/>, ale przy północy sama data („1 stycznia”).</summary>
    public static string FriendlyDay(DateTime utc) =>
        ToPoland(utc) is { TimeOfDay.Ticks: 0 } day ? day.ToString("d MMMM", new CultureInfo("pl-PL")) : Friendly(utc);

    /// <summary>Ile zostało (do napisu bez JavaScriptu): dni, godziny, minuty, sekundy.</summary>
    public static (int D, int H, int M, int S) Left(DateTime target, DateTime utcNow)
    {
        var t = target - utcNow;
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return ((int)t.TotalDays, t.Hours, t.Minutes, t.Seconds);
    }

    // ── Lista „powiadom mnie” ────────────────────────────────────────

    public enum JoinResult { Added, Already, Invalid, Closed }

    public async Task<JoinResult> JoinAsync(string? address, string? source)
    {
        var mail = (address ?? "").Trim().ToLowerInvariant();
        if (!HomeLinks.IsEmail(mail) || mail.Length > 160 || RegistrationGateService.IsDisposableEmail(mail)) return JoinResult.Invalid;
        var s = await GetAsync();
        if (!s.Waitlist) return JoinResult.Closed;
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.LaunchSignups.AnyAsync(x => x.Email == mail)) return JoinResult.Already;
        db.LaunchSignups.Add(new LaunchSignup { Email = mail, Source = Social.LinkService.ValidCode(source) ? source : null });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return JoinResult.Already; } // ten sam adres wysłany dwa razy naraz
        return JoinResult.Added;
    }

    public sealed record WaitlistSummary(int Waiting, int Notified, List<LaunchSignup> Latest);

    public async Task<WaitlistSummary> WaitlistAsync(int take = 20)
    {
        await PurgeAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        return new(await db.LaunchSignups.CountAsync(x => x.NotifiedAt == null), await db.LaunchSignups.CountAsync(x => x.NotifiedAt != null),
            await db.LaunchSignups.AsNoTracking().OrderByDescending(x => x.Id).Take(take).ToListAsync());
    }

    public async Task<string> CsvAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.LaunchSignups.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        var sb = new StringBuilder("﻿e-mail;zapisano;źródło;powiadomiono\r\n");
        foreach (var r in rows)
            sb.Append(r.Email).Append(';').Append(ToPoland(r.CreatedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(';')
              .Append(r.Source).Append(';').Append(r.NotifiedAt is { } n ? ToPoland(n).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "").Append("\r\n");
        return sb.ToString();
    }

    /// <summary>Wysyła wiadomość „zapisy otwarte” do osób, które jeszcze jej nie dostały. Uruchamia administrator (przycisk w Panelu).</summary>
    public async Task<(int Sent, int Failed)> NotifyAsync(CancellationToken ct = default)
    {
        var url = PortalUrls.Public(config) + "/register";
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pending = await db.LaunchSignups.Where(x => x.NotifiedAt == null).OrderBy(x => x.Id).Take(500).ToListAsync(ct);
        var promotionIds = pending.Where(p => p.PromotionId != null).Select(p => p.PromotionId!.Value).Distinct().ToList();
        var promotions = await db.PricePromotions.AsNoTracking().Where(p => promotionIds.Contains(p.Id) && p.IsActive).ToDictionaryAsync(p => p.Id, ct);
        int sent = 0, failed = 0;
        foreach (var p in pending)
        {
            var promotion = p.PromotionId is { } pid && promotions.TryGetValue(pid, out var promo) ? promo : null;
            var query = new List<string>();
            if (p.Source is { } src) query.Add("src=" + Uri.EscapeDataString(src));
            if (promotion is not null) query.Add("promo=" + Uri.EscapeDataString(promotion.Code));
            var link = url + (query.Count > 0 ? "?" + string.Join('&', query) : "");
            var (ok, error) = await email.SendAsync(p.Email, "Zapisy do Hantly są otwarte",
                email.LaunchEmailBody(link, promotion is null ? null : $"{promotion.Name}: {promotion.Label}", KeepDaysAfterNotify));
            if (ok) { p.NotifiedAt = DateTime.UtcNow; sent++; }
            else { failed++; logger.LogWarning("Powiadomienie o starcie nie wyszło: {Error}", error); }
            await db.SaveChangesAsync(ct);
        }
        return (sent, failed);
    }

    public async Task<bool> AutoNotifyAsync() => await settings.GetAsync(K.RegistrationAutoNotify) != "false";

    public Task SetAutoNotifyAsync(bool on) => settings.SetAsync(K.RegistrationAutoNotify, on ? "true" : "false");

    /// <summary>Okno po otwarciu, w którym e-mail do listy wychodzi sam (później — tylko ręcznie z Panelu).</summary>
    public static readonly TimeSpan AutoNotifyWindow = TimeSpan.FromDays(7);

    /// <summary>Czy teraz wysłać e-mail do listy sam: zapisy właśnie się otworzyły (z zaplanowanej daty) i włączona automatyczna wysyłka.</summary>
    public static bool ShouldAutoNotify(LockState s, bool autoOn, int waiting, DateTime utcNow) =>
        autoOn && waiting > 0 && s.Enabled && !s.Closed && s.OpensAt is { } o && o <= utcNow && utcNow - o < AutoNotifyWindow;

    /// <summary>Wywoływane co kilka minut: w chwili otwarcia zapisów lista dostaje e-mail sama.</summary>
    public async Task<(int Sent, int Failed)> NotifyIfOpenedAsync(CancellationToken ct)
    {
        var state = await GetAsync();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var waiting = await db.LaunchSignups.CountAsync(x => x.NotifiedAt == null, ct);
        if (!ShouldAutoNotify(state, await AutoNotifyAsync(), waiting, DateTime.UtcNow)) return (0, 0);
        var result = await NotifyAsync(ct);
        logger.LogInformation("Zapisy otwarte: e-mail do listy oczekujących — wysłano {Sent}, nie wyszło {Failed}.", result.Sent, result.Failed);
        return result;
    }

    public async Task<int> ClearAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var all = await db.LaunchSignups.ToListAsync();
        db.LaunchSignups.RemoveRange(all);
        await db.SaveChangesAsync();
        return all.Count;
    }

    /// <summary>Adresy po wysyłce znikają po <see cref="KeepDaysAfterNotify"/> dniach.</summary>
    private async Task PurgeAsync()
    {
        var before = DateTime.UtcNow.AddDays(-KeepDaysAfterNotify);
        await using var db = await dbFactory.CreateDbContextAsync();
        var old = await db.LaunchSignups.Where(x => x.NotifiedAt != null && x.NotifiedAt < before).ToListAsync();
        if (old.Count == 0) return;
        db.LaunchSignups.RemoveRange(old);
        await db.SaveChangesAsync();
    }

    private static string Clip(string? s, int max) => (s ?? "").Trim() is var t && t.Length > max ? t[..max] : (s ?? "").Trim();
}

/// <summary>Co 5 minut: po otwarciu zapisów (data z Panelu) e-mail do listy oczekujących wychodzi sam.</summary>
public class RegistrationOpenNotifier(IServiceScopeFactory scopes, ILogger<RegistrationOpenNotifier> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<RegistrationLockService>().NotifyIfOpenedAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogWarning(ex, "Powiadomienie listy oczekujących o otwarciu zapisów nie powiodło się."); }
            try { await Task.Delay(TimeSpan.FromMinutes(5), ct); } catch (OperationCanceledException) { return; }
        }
    }
}
