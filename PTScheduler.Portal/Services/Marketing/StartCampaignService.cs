using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;
using S = PTScheduler.Portal.Services.Marketing.StartCampaign;

namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// Kampania Start: stan etapów, zamawianie filmów u ekipy, zamknięcie na stałe i analityk AI.
/// Stan kampanii i filmów czytamy z ich tabel, a w ustawieniach trzymamy tylko decyzje właściciela (JSON) — bez migracji, bo plan jest jednorazowy.
/// Po zamknięciu każda zmiana jest odrzucana tutaj, a nie tylko ukryta na stronie. Pieniędzy plan nie rusza: reklamy uruchamia człowiek w kreatorze.
/// </summary>
public class StartCampaignService(
    IDbContextFactory<PortalDbContext> dbFactory,
    SiteSettingsService settings,
    CampaignService campaigns,
    StudioService studio,
    StudioVideos videos,
    SpotVideos spots,
    StudioCrew crew,
    RegistrationLockService registration,
    AiService ai,
    ILogger<StartCampaignService> logger)
{
    // ── Stan ─────────────────────────────────────────────────────────

    public sealed class State
    {
        public HashSet<string> Skipped { get; set; } = [];
        public HashSet<string> Finished { get; set; } = [];
        public HashSet<string> Confirmed { get; set; } = [];
        /// <summary>Etap → film ze Studia.</summary>
        public Dictionary<string, int> Films { get; set; } = [];
        public DateTime? ClosedAt { get; set; }
        /// <summary>Zamknięta ręcznie (false — sama, po terminie).</summary>
        public bool ByOwner { get; set; }
    }

    public sealed record Item(S.Live Live, S.Step Step, bool Enough);

    /// <param name="Current">Jeden krok „na teraz”; null — nic nie czeka na właściciela.</param>
    /// <param name="Next">Najbliższe, co się wydarzy samo.</param>
    /// <param name="Warnings">Etap → co w scenariuszu nie zgadza się już z Cennikiem.</param>
    public sealed record View(State State, List<Item> Items, S.Step? Current, S.Step? Next, Dictionary<string, string> Warnings, CampaignAnalyst.Report? Report)
    {
        public bool Closed => State.ClosedAt is not null;
        public decimal Spend => Items.Sum(i => i.Live.Row?.Stats.Spend ?? 0);
        public int Clicks => Items.Sum(i => i.Live.Row?.Stats.Clicks ?? 0);
        /// <summary>Kontakty do trenerów: formularze osób, które trenują, zapisy na listę i założone konta.</summary>
        public int Trainers => Items.Sum(i => i.Live.Row?.Stats.Trainers ?? 0);
        /// <summary>Formularze osób, które zaznaczyły „Nie jestem trenerem”.</summary>
        public int NotTrainers => Items.Sum(i => i.Live.Row?.Stats.NotTrainers ?? 0);
        public int Paid => Items.Sum(i => i.Live.Row?.Stats.Paid ?? 0);
        public decimal? CostPerTrainer => Trainers > 0 && Spend > 0 ? Math.Round(Spend / Trainers, 2) : null;
        public Item Of(string key) => Items.First(i => i.Live.Stage.Key == key);
    }

    private async Task<T?> ReadAsync<T>(string key) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(await settings.GetAsync(key) is { Length: > 0 } raw ? raw : "null"); }
        catch (JsonException) { return null; }
    }

    private Task SaveAsync(State state) => settings.SetAsync(K.StartCampaign, JsonSerializer.Serialize(state));

    /// <summary>Czy plan jest jeszcze otwarty (tani odczyt dla kart i odsyłaczy).</summary>
    public async Task<bool> OpenAsync() => (await ReadAsync<State>(K.StartCampaign))?.ClosedAt is null;

    public async Task<View> ViewAsync(DateTime? at = null)
    {
        var now = at ?? DateTime.UtcNow;
        var state = await ReadAsync<State>(K.StartCampaign) ?? new();
        var rows = (await campaigns.ListAsync())
            .Where(r => S.OfTemplate(r.Campaign.Template) is not null && r.Campaign.CreatedAt >= S.SinceUtc && (state.ClosedAt is null || r.Campaign.CreatedAt <= state.ClosedAt)).ToList();
        var picked = S.Stages.ToDictionary(s => s.Key, s => Pick(rows.Where(r => r.Campaign.Template == s.Template)));

        await using var db = await dbFactory.CreateDbContextAsync();
        var filmOf = S.Stages.ToDictionary(s => s.Key, s => s.NeedsFilm ? picked[s.Key]?.Campaign.FilmId ?? (state.Films.TryGetValue(s.Key, out var f) ? f : null) : null);
        var ids = filmOf.Values.OfType<int>().ToList();
        var films = (await db.StudioVideos.AsNoTracking().Include(v => v.Scenes).Where(v => ids.Contains(v.Id)).ToListAsync()).ToDictionary(v => v.Id, FilmOf);

        var live = S.Stages.Select(s => new S.Live(s, filmOf[s.Key] is int id ? films.GetValueOrDefault(id) : null, picked[s.Key],
            state.Skipped.Contains(s.Key), state.Finished.Contains(s.Key), state.Confirmed.Contains(s.Key))).ToList();
        var reg = await registration.GetAsync();
        var steps = S.StepsOf(live, now, reg.Closed ? reg.OpensAt ?? S.NoDate : null);
        var plans = await db.Plans.AsNoTracking().Where(p => p.IsActive).ToListAsync();
        return new(state, [.. live.Select((l, i) => new Item(l, steps[i], S.Enough(l, now)))],
            state.ClosedAt is null ? S.NowOf(steps) : null, state.ClosedAt is null ? S.NextOf(steps, now) : null,
            OfferWarnings(plans, await settings.GetAsync(K.TrialPlanId)), await ReadAsync<CampaignAnalyst.Report>(K.StartCampaignReport));
    }

    /// <summary>Która kampania należy do etapu: działająca, potem gotowa, zakończona, szkic i nieudana — zawsze najnowsza.</summary>
    public static CampaignService.Row? Pick(IEnumerable<CampaignService.Row> rows) => rows.OrderBy(r => r.Campaign.Status switch
    {
        AdCampaignStatus.Active => 0, AdCampaignStatus.Paused => 1, AdCampaignStatus.Ended => 2, AdCampaignStatus.Draft => 3, _ => 4,
    }).ThenByDescending(r => r.Campaign.Id).FirstOrDefault();

    private static S.Film FilmOf(StudioVideo v) => new(v.Id,
        SpotCatalog.FromOrigin(v.Origin)?.Spot.Title ?? (string.IsNullOrWhiteSpace(v.Title) ? ScriptOf(v.Origin)?.Title ?? $"Film #{v.Id}" : v.Title), v.Status, v.LastError,
        string.Join(" ", v.Scenes.OrderBy(s => s.Order).Select(s => s.Text.Trim()).Where(t => t.Length > 0)) is { Length: > 0 } text ? text
            // Ekipa jeszcze pisze albo to film bez lektora: scenariusz wstępny lub opis z katalogu.
            : ScriptOf(v.Origin) is { } script ? string.Join(" ", script.Beats.Select(b => b.Say)) : SpotText(v.Origin));

    private const string OriginPrefix = "plan:";

    private static S.Script? ScriptOf(string? origin) => origin?.StartsWith(OriginPrefix, StringComparison.Ordinal) == true ? S.FindScript(origin[OriginPrefix.Length..]) : null;

    private static string? SpotText(string? origin) =>
        SpotCatalog.FromOrigin(origin) is { } r ? $"{r.Spot.Text} {string.Join(" ", r.Spot.Voice.Select(l => l.Shows))}" : null;

    /// <summary>Scenariusz „My się chyba znamy” podaje liczby z Cennika — gdy je zmienisz, film mówiłby nieprawdę.</summary>
    public static Dictionary<string, string> OfferWarnings(IReadOnlyList<Plan> plans, string? trialPlanId)
    {
        var free = plans.FirstOrDefault(p => p.MonthlyPrice <= 0);
        var trial = plans.FirstOrDefault(p => p.Id == trialPlanId);
        var wrong = new List<string>();
        if (free is null) wrong.Add("w Cenniku nie ma darmowego planu");
        else if (free.MaxClients != S.FreeClients) wrong.Add($"darmowy plan ma teraz limit {free.MaxClients} klientów zamiast {S.FreeClients}");
        if (trial is null || trial.TrialDays <= 0) wrong.Add("okres próbny wyższego planu jest wyłączony");
        else
        {
            if (trial.TrialDays != S.TrialDays) wrong.Add($"okres próbny trwa {trial.TrialDays} dni zamiast {S.TrialDays}");
            if (!trial.Name.Contains("Pro", StringComparison.Ordinal)) wrong.Add($"okres próbny dotyczy planu „{trial.Name}”, a nie „Pro”");
        }
        return wrong.Count == 0 ? [] : new() { ["ciepli"] = $"Scenariusz nie zgadza się z Cennikiem: {string.Join(", ", wrong)}. Dopisz to w uwagach dla ekipy." };
    }

    // ── Decyzje właściciela ──────────────────────────────────────────

    public const string ClosedText = "Ta kampania jest zamknięta. Możesz ją oglądać, ale nic już nie zmienisz.";

    /// <summary>Jedna zmiana naraz: dwa szybkie kliknięcia nie zamówią dwóch filmów.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private async Task<(bool Ok, string Message)> ChangeAsync(string stageKey, Func<S.Live, State, Task<(bool, string)>> act)
    {
        if (S.Find(stageKey) is null) return (false, "Nie ma takiego etapu.");
        await Gate.WaitAsync();
        try
        {
            var view = await ViewAsync();
            if (view.Closed) return (false, ClosedText);
            var (ok, message) = await act(view.Of(stageKey).Live, view.State);
            if (ok) await SaveAsync(view.State);
            return (ok, message);
        }
        finally { Gate.Release(); }
    }

    /// <summary>„Oddaj ekipie”: film ze scenariusza wstępnego — narada, akceptacja, głos i render idą dalej jak przy każdym filmie.</summary>
    public Task<(bool Ok, string Message)> OrderAsync(string stageKey, string scriptKey, string? notes) => ChangeAsync(stageKey, async (l, state) =>
    {
        if (!l.CanOrder) return (false, "Ten etap ma już film albo kampanię.");
        if (!l.Stage.Scripts.Contains(scriptKey) || S.FindScript(scriptKey) is not { } script) return (false, "Nie ma takiego scenariusza w tym etapie.");
        if (await studio.KnowledgeAsync() is null) return (false, "Ekipa nie zna jeszcze Hantly. W Studiu kliknij „Zbuduj wiedzę”, a potem wróć tutaj.");
        var brief = S.BriefOf(script, l.Stage.Signup, notes);
        var (promotionId, error) = await studio.CreateAsync(StudioKind.Video, brief, garmin: false, manual: false);
        if (error is not null) return (false, error);
        // Podobieństwo do gotowych reklam jest tu zamierzone (te same bolączki), więc bez kontroli powtórek.
        var (videoId, videoError) = await videos.CreateAsync(promotionId, brief, garmin: false, manual: false, allowSimilar: true);
        if (videoError is not null) { await studio.DeleteAsync(promotionId); return (false, videoError); }
        await videos.SetOriginAsync(videoId, OriginPrefix + script.Key);
        state.Films[stageKey] = videoId;
        return (true, "Scenariusz jest u ekipy. Gdy skończą naradę, dostaniesz go do akceptacji.");
    });

    /// <summary>Gotowa reklama z katalogu zamiast narady (główna 9:16, krótka 4:5; z lektorem, gdy głos działa).</summary>
    public Task<(bool Ok, string Message)> UseSpotAsync(string stageKey, string spotKey) => ChangeAsync(stageKey, async (l, state) =>
    {
        if (!l.CanOrder) return (false, "Ten etap ma już film albo kampanię.");
        if (!l.Stage.Spots.Contains(spotKey) || SpotCatalog.Find(spotKey) is not { } spot) return (false, "Nie ma takiej reklamy w tym etapie.");
        var voice = await spots.VoiceUnavailableAsync() is null;
        var (id, error) = await spots.CreateAsync(spotKey, spot.Main ? SpotCatalog.Wide : SpotCatalog.Feed, l.Stage.Signup ? SpotEnding.Signup : SpotEnding.Demo, voice);
        if (error is not null) return (false, error);
        state.Films[stageKey] = id;
        return (true, "Reklama się składa. Za kilka minut obejrzysz ją i zatwierdzisz.");
    });

    /// <summary>Inny film dla etapu — poprzedni zostaje w Studiu.</summary>
    public Task<(bool Ok, string Message)> DropFilmAsync(string stageKey) => ChangeAsync(stageKey, (l, state) =>
    {
        if (l.Row is not null) return Result(false, "Kampania już powstała — film zmienisz tylko w nowej.");
        state.Films.Remove(stageKey);
        return Result(true, "Możesz wybrać inny scenariusz. Poprzedni film zostaje w Studiu.");
    });

    public Task<(bool Ok, string Message)> SkipAsync(string stageKey, bool skip) => ChangeAsync(stageKey, (l, state) =>
    {
        if (skip && l.Status == AdCampaignStatus.Active) return Result(false, "Ta kampania działa. Najpierw ją wstrzymaj.");
        if (skip) state.Skipped.Add(stageKey); else state.Skipped.Remove(stageKey);
        return Result(true, skip ? "Etap pominięty. Możesz go przywrócić." : "Etap wrócił do planu.");
    });

    public Task<(bool Ok, string Message)> ConfirmAsync(string stageKey) => ChangeAsync(stageKey, (_, state) =>
    {
        state.Confirmed.Add(stageKey);
        return Result(true, "Zapisane. Możesz tworzyć kampanię.");
    });

    /// <summary>Kampania w panelu innej platformy skończyła się — Portal sam tego nie wie.</summary>
    public Task<(bool Ok, string Message)> FinishAsync(string stageKey) => ChangeAsync(stageKey, (l, state) =>
    {
        if (!l.ByHand) return Result(false, "Ten etap kończy się sam razem z kampanią.");
        state.Finished.Add(stageKey);
        return Result(true, "Etap zakończony.");
    });

    private static Task<(bool, string)> Result(bool ok, string message) => Task.FromResult((ok, message));

    /// <summary>Szkic kampanii etapu dla kreatora (cel, odbiorcy, teksty, budżet i film z planu).</summary>
    public async Task<(AdCampaign? Campaign, S.Stage? Stage, string? Error)> PrefillAsync(string? stageKey)
    {
        if (S.Find(stageKey) is not { } stage) return (null, null, "Nie ma takiego etapu w planie.");
        var view = await ViewAsync();
        if (view.Closed) return (null, stage, ClosedText);
        var l = view.Of(stage.Key).Live;
        if (l.Done) return (null, stage, "Ten etap jest już zamknięty.");
        if (l.Row is not null) return (null, stage, "Ten etap ma już kampanię — otwórz ją z planu.");
        if (stage.Confirm is not null && !l.Confirmed) return (null, stage, "Najpierw potwierdź w planie, że masz opinię i zgodę.");
        if (stage.NeedsFilm && l.Film?.Status is not (StudioVideoStatus.ReadyToPublish or StudioVideoStatus.Published)) return (null, stage, "Najpierw zatwierdź film do tego etapu.");
        return (S.Prefill(stage, l.Film?.Id), stage, null);
    }

    /// <summary>Etap, do którego należy film albo kampania (odsyłacz „Wróć do planu”); null — spoza planu albo plan zamknięty.</summary>
    public async Task<S.Stage?> StageOfAsync(int? filmId, AdCampaign? campaign)
    {
        if (await ReadAsync<State>(K.StartCampaign) is { ClosedAt: not null }) return null;
        if (campaign is not null) return campaign.CreatedAt >= S.SinceUtc ? S.OfTemplate(campaign.Template) : null;
        return filmId is int id && (await ReadAsync<State>(K.StartCampaign))?.Films.FirstOrDefault(f => f.Value == id).Key is { } key ? S.Find(key) : null;
    }

    // ── Zamknięcie ───────────────────────────────────────────────────

    /// <summary>
    /// Zamyka plan na stałe. Działające reklamy planu najpierw wstrzymujemy; gdy któraś się nie wstrzyma, plan zostaje otwarty —
    /// nie zamykamy czegoś, co dalej wydaje pieniądze.
    /// </summary>
    public async Task<(bool Ok, string Message)> CloseAsync(bool byOwner, DateTime? at = null, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var view = await ViewAsync(at);
            if (view.Closed) return (false, ClosedText);
            foreach (var l in view.Items.Select(i => i.Live).Where(l => l.Status == AdCampaignStatus.Active))
            {
                var (ok, message) = await campaigns.PauseAsync(l.Row!.Campaign.Id, ct);
                if (!ok) return (false, $"Nie udało się wstrzymać kampanii „{l.Stage.Name}”: {message} Plan zostaje otwarty.");
            }
            view.State.ClosedAt = at ?? DateTime.UtcNow;
            view.State.ByOwner = byOwner;
            await SaveAsync(view.State);
            logger.LogInformation("Kampania Start: zamknięta ({Who}).", byOwner ? "ręcznie" : "po terminie");
            return (true, "Kampania zamknięta. Wyniki i scenariusze zostają do wglądu.");
        }
        finally { Gate.Release(); }
    }

    // ── Analityk ─────────────────────────────────────────────────────

    /// <summary>Model analityka: własny → kierownika marketingu → reżysera ekipy → domyślny (null).</summary>
    public async Task<string?> AnalystModelAsync()
    {
        var s = await settings.GetAllAsync(K.StartCampaignModel, K.BrainModel);
        if (s[K.StartCampaignModel].Trim() is { Length: > 0 } own) return own;
        if (s[K.BrainModel].Trim() is { Length: > 0 } brain) return brain;
        return (await crew.OptionsAsync()).Models.GetValueOrDefault(CrewRules.Director) is { Length: > 0 } director ? director : null;
    }

    public async Task SaveAnalystModelAsync(string model) => await settings.SetAsync(K.StartCampaignModel, CampaignService.Clip(model, 120));
    public Task<string> OwnAnalystModelAsync() => settings.GetAsync(K.StartCampaignModel);

    private static readonly SemaphoreSlim Reading = new(1, 1);

    /// <summary>AI czyta całą kampanię i zapisuje ocenę. Po zamknięciu planu powstaje jeszcze jedna, końcowa — i na tym koniec.</summary>
    public async Task<(bool Ok, string Message)> AnalyzeAsync(DateTime? at = null, CancellationToken ct = default)
    {
        if (await ai.UnavailableReasonAsync() is { } off) return (false, off);
        if (!await Reading.WaitAsync(0, ct)) return (false, "Analityk już czyta kampanię. Poczekaj chwilę.");
        try
        {
            var now = at ?? DateTime.UtcNow;
            var view = await ViewAsync(now);
            if (view.Closed && view.Report?.Final == true) return (false, "Końcowa analiza jest już gotowa.");
            var reg = await registration.GetAsync();
            var user = CampaignAnalyst.Describe(view, now, reg.Closed ? reg.OpensAt ?? S.NoDate : null);
            var model = await AnalystModelAsync();
            var r = await ai.CompleteAsync(CampaignAnalyst.Feature, null, CampaignAnalyst.System, user, maxTokens: 8000, ct: ct, modelOverride: model, timeoutSeconds: 240, reasoningEffort: "medium");
            if (r.Text is null && r.Error?.StartsWith("HTTP 400", StringComparison.Ordinal) == true) // model bez regulacji namysłu
                r = await ai.CompleteAsync(CampaignAnalyst.Feature, null, CampaignAnalyst.System, user, maxTokens: 8000, ct: ct, modelOverride: model, timeoutSeconds: 240);
            if (r.Text is null) return (false, $"Analityk nie odpowiedział: {r.Error}");
            if (CampaignAnalyst.Parse(r.Text, view, now) is not { } report) return (false, "Analityk odpowiedział nieczytelnie. Spróbuj jeszcze raz albo wybierz inny model.");
            await settings.SetAsync(K.StartCampaignReport, JsonSerializer.Serialize(report with { At = now, Model = r.Model, CostUsd = r.CostUsd, Final = view.Closed }));
            return (true, "Analiza gotowa.");
        }
        finally { Reading.Release(); }
    }

    /// <summary>Czy pora na analizę bez pytania: raz na dobę, gdy reklama działa, i raz po zamknięciu.</summary>
    public static bool AnalysisDue(View v, DateTime now) =>
        v.Closed ? v.Report?.Final != true && now < v.State.ClosedAt!.Value.AddDays(3)
        : v.Items.Any(i => i.Live.Running) && (v.Report is null || now - v.Report.At >= TimeSpan.FromHours(22));

    /// <summary>Przebieg w tle: zamknięcie po terminie i codzienna analiza.</summary>
    public async Task TickAsync(DateTime now, bool mayAnalyze, CancellationToken ct = default)
    {
        var view = await ViewAsync(now);
        if (!view.Closed && S.ShouldClose([.. view.Items.Select(i => i.Live)], now))
        {
            await CloseAsync(byOwner: false, now, ct);
            view = await ViewAsync(now);
        }
        if (mayAnalyze && AnalysisDue(view, now) && await AnalyzeAsync(now, ct) is { Ok: false } r) logger.LogInformation("Kampania Start: analiza nie wyszła — {Message}", r.Message);
    }
}

/// <summary>Co pół godziny w godzinach pracy: zamknięcie planu po terminie i analiza raz na dobę (po nieudanej — przerwa 6 godzin, żeby nie płacić w kółko).</summary>
public class StartCampaignWorker(IServiceScopeFactory scopes, ILogger<StartCampaignWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(7), ct);
        var tried = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.UtcNow;
                if (MarketingBrain.WorkingHours(now))
                {
                    using var scope = scopes.CreateScope();
                    var plan = scope.ServiceProvider.GetRequiredService<StartCampaignService>();
                    var may = now - tried >= TimeSpan.FromHours(6);
                    if (may && StartCampaignService.AnalysisDue(await plan.ViewAsync(now), now)) tried = now;
                    await plan.TickAsync(now, may, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Kampania Start: przebieg nie wyszedł."); }
            await Task.Delay(TimeSpan.FromMinutes(30), ct);
        }
    }
}
