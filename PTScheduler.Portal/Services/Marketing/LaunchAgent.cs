using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// Agent startu: prowadzi kampanię wg <see cref="LaunchPlan"/> z gotowych narzędzi — zleca reklamy (Studio) i poradniki,
/// prowadzi je do planu publikacji (rolka + relacja), a autopilotowi postów podaje temat fazy.
/// Tryby: „drafts” — wszystko czeka na akceptację (scenariusz, wideo, post), „auto” — akceptuje sam, gdy kontrole przejdą.
/// Nie robi niczego, co kosztuje prawdziwe pieniądze poza AI i głosem (bez reklam płatnych), nie publikuje w grupach na Facebooku,
/// nie odpowiada ludziom w wiadomościach. Limity: filmy na tydzień i najwyżej <see cref="MaxInProgress"/> w produkcji naraz.
/// </summary>
public class LaunchAgent(
    IDbContextFactory<PortalDbContext> dbFactory,
    SiteSettingsService settings,
    RegistrationLockService registration,
    PromotionService promotions,
    StudioService studio,
    StudioVideos videos,
    TipVideos tips,
    StudioMedia media,
    AdWriter writer,
    AiService ai,
    FilmPublisher films,
    InstagramService ig,
    StudioNotifier notifier,
    DmService dm,
    ILogger<LaunchAgent> logger)
{
    public const string Off = "off", Drafts = "drafts", Auto = "auto";
    public const int MaxInProgress = 2;
    public const int LogSize = 40;
    /// <summary>Domyślny start, gdy zapisy nie mają ustawionej daty otwarcia: 1 stycznia, północ czasu polskiego.</summary>
    public static readonly DateTime DefaultLaunchUtc = new(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc);

    public sealed record Options(string Mode, DateTime? LaunchAt, int AdsPerWeek, int TipsPerWeek, bool Stories, bool Posts);

    public sealed record LogEntry(DateTime At, string Text);

    public async Task<Options> OptionsAsync()
    {
        var s = await settings.GetAllAsync(K.AgentMode, K.AgentLaunchAt, K.AgentAdsPerWeek, K.AgentTipsPerWeek, K.AgentStories, K.AgentPosts);
        return new(
            s[K.AgentMode] is Drafts or Auto ? s[K.AgentMode] : Off,
            DateTime.TryParse(s[K.AgentLaunchAt], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null,
            int.TryParse(s[K.AgentAdsPerWeek], out var a) ? Math.Clamp(a, 0, 7) : 2,
            int.TryParse(s[K.AgentTipsPerWeek], out var t) ? Math.Clamp(t, 0, 7) : 2,
            s[K.AgentStories] != "false",
            s[K.AgentPosts] != "false");
    }

    public Task SaveOptionsAsync(Options o) => settings.SetManyAsync(new Dictionary<string, string>
    {
        [K.AgentMode] = o.Mode is Drafts or Auto ? o.Mode : Off,
        [K.AgentLaunchAt] = o.LaunchAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? "",
        [K.AgentAdsPerWeek] = Math.Clamp(o.AdsPerWeek, 0, 7).ToString(CultureInfo.InvariantCulture),
        [K.AgentTipsPerWeek] = Math.Clamp(o.TipsPerWeek, 0, 7).ToString(CultureInfo.InvariantCulture),
        [K.AgentStories] = o.Stories ? "true" : "false",
        [K.AgentPosts] = o.Posts ? "true" : "false",
    });

    /// <summary>Data startu: ustawiona w agencie, inaczej otwarcie zapisów (Strona publiczna → Zapisy), inaczej 1 stycznia.</summary>
    public async Task<DateTime> LaunchAtAsync(Options? o = null)
    {
        o ??= await OptionsAsync();
        if (o.LaunchAt is { } own) return own;
        return (await registration.GetAsync()).OpensAt ?? DefaultLaunchUtc;
    }

    public async Task<List<LogEntry>> LogAsync()
    {
        var raw = await settings.GetAsync(K.AgentLog);
        if (string.IsNullOrWhiteSpace(raw)) return [];
        try { return JsonSerializer.Deserialize<List<LogEntry>>(raw) ?? []; } catch (JsonException) { return []; }
    }

    /// <summary>Promocja ze strony (pasek promocji) jednym zdaniem do briefu — tylko prawdziwe liczby.</summary>
    public async Task<string?> PromoLineAsync()
    {
        if (await promotions.BannerAsync() is not { Open: true } info) return null;
        var p = info.Promotion;
        var what = p.Percent > 0 ? $"-{p.Percent}%" + (p.Kind == PromotionKind.PercentForever ? " na zawsze" : p.Months > 0 ? $" przez {p.Months} mies." : "") : p.Name;
        var seats = info.SeatsLeft is int left ? $", zostało {left} miejsc" : "";
        var until = p.EndsAt is { } e ? $", do {InstagramRules.ToWarsaw(e):d.MM}" : "";
        return $"{p.Name}: {what}{seats}{until}".Trim();
    }

    /// <summary>Film agenta: temat z pola Origin („agent:t-chaos” → „t-chaos”).</summary>
    public static string? TopicOf(string? origin) => origin is { } o && o.StartsWith("agent:", StringComparison.Ordinal) ? o[6..] : null;

    /// <summary>Kontrola klatek bez poważnych usterek (albo kontrola wyłączona) — wtedy tryb „auto” może zaakceptować wideo.</summary>
    public static bool QaPassed(string? qaJson)
    {
        if (string.IsNullOrWhiteSpace(qaJson)) return true;
        try
        {
            var issues = (JsonNode.Parse(qaJson)?["issues"] as JsonArray ?? []).OfType<JsonObject>();
            return !issues.Any(i => AdRules.Str(i["severity"]).StartsWith("wys", StringComparison.OrdinalIgnoreCase) || AdRules.Str(i["severity"]) == "high");
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Jeden przebieg: nowe filmy w limicie tygodnia, prowadzenie gotowych do planu, posty fazy, powiadomienie.</summary>
    public async Task<List<string>> RunAsync(bool force = false, CancellationToken ct = default)
    {
        var o = await OptionsAsync();
        if (o.Mode == Off && !force) return ["Agent jest wyłączony."];
        var mode = o.Mode == Off ? Drafts : o.Mode; // „Uruchom teraz” przy wyłączonym agencie przygotowuje tylko szkice
        var auto = mode == Auto;
        var now = DateTime.UtcNow;
        var launch = await LaunchAtAsync(o);
        var phase = LaunchPlan.PhaseOf(launch, now);
        var days = LaunchPlan.DaysTo(launch, now);
        var site = await writer.WebsiteAsync();
        var promo = await PromoLineAsync();
        var log = new List<string>();
        if (await dm.EnsureDemoRuleAsync(promo)) log.Add("Włączona reguła „DEMO”: komentarz → link do demo w wiadomości.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var mine = await db.StudioVideos.AsNoTracking().Where(v => v.Origin != null && v.Origin.StartsWith("agent")).ToListAsync(ct);
        var weekAgo = now.AddDays(-7);
        var inProgress = mine.Count(v => v.Status is StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering);
        var voiceOff = await media.VoiceUnavailableAsync();

        // 1. Reklama na temat fazy (każdy temat raz, potem najdawniej użyty) — w limicie tygodnia.
        if (mine.Count(v => v.TipKey == null && v.CreatedAt >= weekAgo) < o.AdsPerWeek && inProgress < MaxInProgress)
        {
            if ((await ai.UnavailableReasonAsync() ?? voiceOff) is { } why) log.Add($"Reklama pominięta: {why}");
            else
            {
                var used = mine.Where(v => v.TipKey == null).OrderByDescending(v => v.CreatedAt).Select(v => TopicOf(v.Origin)).OfType<string>().ToList();
                var topic = LaunchPlan.NextTopic(phase, used);
                var brief = LaunchPlan.Brief(phase, topic, days, promo, site);
                var (promotionId, err) = await studio.CreateAsync(StudioKind.Video, brief, garmin: false, manual: false);
                var (videoId, err2) = err is null ? await videos.CreateAsync(promotionId, brief, false, false) : (0, err);
                if (err2 is not null) log.Add($"Reklama nie powstała: {err2}");
                else
                {
                    await SetOriginAsync(videoId, $"agent:{topic.Key}", ct);
                    inProgress++;
                    log.Add($"Nowa reklama #{videoId} ({LaunchPlan.Label(phase)}): {topic.Brief}");
                }
            }
        }

        // 2. Kolejny poradnik z katalogu (bez AI w scenariuszu — kroki z konta demo).
        if (mine.Count(v => v.TipKey != null && v.CreatedAt >= weekAgo) < o.TipsPerWeek && inProgress < MaxInProgress)
        {
            if (voiceOff is not null) log.Add($"Poradnik pominięty: {voiceOff}");
            else
            {
                var made = await tips.MadeAsync();
                if (TipCatalog.All.FirstOrDefault(t => !made.ContainsKey(t.Key)) is { } next)
                {
                    var (videoId, err) = await tips.CreateAsync(next.Key);
                    if (err is not null) log.Add($"Poradnik nie powstał: {err}");
                    else { await SetOriginAsync(videoId, "agent:tip", ct); log.Add($"Nowy poradnik #{videoId}: {next.Title}"); }
                }
            }
        }

        // 3. Prowadzenie filmów agenta: akceptacje (tylko „auto”), rolka i relacja do planu.
        var waiting = new List<string>();
        foreach (var v in await db.StudioVideos.AsNoTracking().Where(v => v.Origin != null && v.Origin.StartsWith("agent")
                     && (v.Status == StudioVideoStatus.ScriptReview || v.Status == StudioVideoStatus.VideoReview || v.Status == StudioVideoStatus.ReadyToPublish))
                     .OrderBy(v => v.Id).ToListAsync(ct))
        {
            switch (v.Status)
            {
                case StudioVideoStatus.ScriptReview when auto && v.Similar is null:
                    log.Add(await videos.ApproveScriptAsync(v.Id) is { } e1 ? $"#{v.Id}: scenariusz nie przeszedł — {e1}" : $"#{v.Id}: scenariusz zaakceptowany, nagrywam głos.");
                    break;
                case StudioVideoStatus.ScriptReview:
                    waiting.Add($"scenariusz #{v.Id}" + (v.Similar is not null ? " (podobny do innego filmu)" : ""));
                    break;
                case StudioVideoStatus.VideoReview when auto && QaPassed(v.QaJson):
                    log.Add(await videos.ApproveVideoAsync(v.Id) is { } e2 ? $"#{v.Id}: wideo nie przeszło — {e2}" : $"#{v.Id}: wideo zaakceptowane.");
                    break;
                case StudioVideoStatus.VideoReview:
                    waiting.Add($"wideo #{v.Id}" + (QaPassed(v.QaJson) ? "" : " (kontrola klatek znalazła usterki)"));
                    break;
                case StudioVideoStatus.ReadyToPublish when await films.PostAsync(v.Id) is null:
                    log.AddRange(await ToPlanAsync(v, auto, o.Stories));
                    break;
            }
        }

        // 4. Posty graficzne fazy — raz dziennie (autopilot uzupełnia plan do swojej liczby postów w tygodniu).
        var today = DateOnly.FromDateTime(InstagramRules.ToWarsaw(now)).ToString("O", CultureInfo.InvariantCulture);
        if (o.Posts && (force || await settings.GetAsync(K.AgentPostsRunDay) != today))
        {
            await settings.SetAsync(K.AgentPostsRunDay, today);
            var (created, note) = await ig.RunAutopilotAsync(force: true, ct, LaunchPlan.PostBrief(phase, days, promo, site), mode);
            if (created > 0) log.Add($"Posty ({LaunchPlan.Label(phase)}): {created} nowe w planie{(auto ? "" : " do akceptacji")}.");
            else if (note is not null && force) log.Add($"Posty: {note}");
        }

        // 5. Tryb szkiców: jedno powiadomienie, gdy przybyło rzeczy do akceptacji.
        if (waiting.Count > 0)
        {
            var key = string.Join(",", waiting);
            if (await settings.GetAsync(K.AgentNotified) != key)
            {
                await settings.SetAsync(K.AgentNotified, key);
                await notifier.NotifyAsync("Agent startu: czeka na Twoją akceptację", $"Do sprawdzenia: {string.Join(", ", waiting)}. Posty agenta czekają w planie Marketingu.");
            }
        }

        if (log.Count == 0) log.Add(waiting.Count > 0 ? $"Czeka na akceptację: {string.Join(", ", waiting)}." : "Wszystko na bieżąco — nic do zrobienia.");
        await AppendLogAsync(log);
        foreach (var line in log) logger.LogInformation("Agent startu: {Line}", line);
        return log;
    }

    /// <summary>Gotowy film → rolka w planie (najbliższy wolny dzień) i relacja 3 godziny po niej.</summary>
    private async Task<List<string>> ToPlanAsync(StudioVideo v, bool auto, bool stories)
    {
        var log = new List<string>();
        var (ok, message, postId) = await films.ToSocialAsync(v.Id);
        if (!ok || postId is not int pid) { log.Add($"#{v.Id}: rolka nie trafiła do planu — {message}"); return log; }
        var (planned, planMessage, at) = await ig.PlanAsync(pid, auto);
        log.Add($"#{v.Id}: rolka — {planMessage}");
        if (!stories || !planned || at is null) return log;
        var (sOk, sMessage, storyId) = await films.ToStoryAsync(v.Id);
        if (!sOk || storyId is not int sid) { log.Add($"#{v.Id}: relacja — {sMessage}"); return log; }
        var (_, storyMessage, _) = await ig.PlanAsync(sid, auto, at.Value.AddHours(3));
        log.Add($"#{v.Id}: relacja — {storyMessage}");
        return log;
    }

    private async Task SetOriginAsync(int videoId, string origin, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == videoId, ct) is { } v) { v.Origin = origin; await db.SaveChangesAsync(ct); }
    }

    private async Task AppendLogAsync(List<string> lines)
    {
        var all = await LogAsync();
        all.InsertRange(0, lines.Select(l => new LogEntry(DateTime.UtcNow, l.Length > 300 ? l[..300] : l)));
        await settings.SetAsync(K.AgentLog, JsonSerializer.Serialize(all.Take(LogSize).ToList()));
    }
}

/// <summary>Co 30 minut przebieg agenta startu (gdy włączony): filmy w produkcji kończą się o różnych porach.</summary>
public class LaunchAgentWorker(IServiceScopeFactory scopes, ILogger<LaunchAgentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<LaunchAgent>().RunAsync(force: false, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogWarning(ex, "Agent startu: przebieg nie powiódł się."); }
            try { await Task.Delay(TimeSpan.FromMinutes(30), ct); } catch (OperationCanceledException) { return; }
        }
    }
}
