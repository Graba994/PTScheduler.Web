using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// Darmowe narzędzia → e-mail: wynik kalkulatora albo link do wzoru od razu, a ze zgodą — seria 5 maili (dni 1, 3, 6, 9, 13).
/// Bez zgody adresu nie zapisujemy. Seria kończy się, gdy ktoś założy konto trenera na ten adres albo się wypisze (wiersz znika).
/// Wynik kalkulatora liczymy na serwerze z liczb — formularz nie przenosi cudzego tekstu do maila.
/// </summary>
public class LeadService(
    IDbContextFactory<PortalDbContext> dbFactory,
    EmailService email,
    LinkService links,
    PromotionService promotions,
    SiteSettingsService settings,
    IConfiguration config,
    ILogger<LeadService> logger)
{
    public const string Calculator = "kalkulator", Rules = "regulamin", Survey = "ankieta";
    public static readonly string[] Tools = [Calculator, Rules, Survey];
    /// <summary>Formularz kontaktowy w reklamie Meta (adresy pobiera <see cref="Social.AdsService.ImportLeadsAsync"/>, nie formularz na stronie).</summary>
    public const string MetaForm = "meta";
    /// <summary>Dni od zapisu, w których wychodzą maile serii 1–5.</summary>
    public static readonly int[] SeriesDays = [1, 3, 6, 9, 13];
    public const int MaxPerRun = 50;
    /// <summary>Mail serii nie wyszedł: następna próba za 6 godzin, a po 45 dniach od zapisu adres usuwamy.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(6);
    public const int GiveUpDays = 45;

    public static string ToolLabel(string tool) => tool switch
    {
        Calculator => "kalkulatora stawki",
        Rules => "wzoru regulaminu",
        Survey => "ankiety zdrowotnej",
        MetaForm => "formularza w reklamie Meta",
        _ => tool
    };

    public static string PagePath(string tool) => tool switch
    {
        Calculator => "/kalkulator-stawki-trenera",
        Rules => "/wzor-regulaminu-treningow",
        MetaForm => "/demo",
        _ => "/ankieta-zdrowotna-wzor",
    };

    // ── Kalkulator (ten sam wzór co rate-calc.js) ────────────────────

    public sealed record RateInput(decimal Goal, decimal Costs, decimal TaxPercent, decimal PerWeek, decimal Weeks, decimal CancelPercent, decimal OtherHours);
    public sealed record RateResult(decimal Price, decimal Pack8, decimal Pack12, decimal Pair, decimal Hourly, decimal Sessions, decimal Revenue);

    private static decimal Up5(decimal x) => Math.Ceiling(x / 5) * 5;

    public static RateResult? Rate(RateInput i)
    {
        var tax = Math.Min(Math.Max(i.TaxPercent, 0), 60) / 100;
        var weeks = Math.Min(Math.Max(i.Weeks, 0), 52);
        var cancel = Math.Min(Math.Max(i.CancelPercent, 0), 90) / 100;
        var revenue = (Math.Max(i.Goal, 0) + Math.Max(i.Costs, 0)) / (1 - tax);
        var real = Math.Max(i.PerWeek, 0) * weeks / 12 * (1 - cancel);
        if (real < 1) return null;
        var price = Up5(revenue / real);
        var hours = (Math.Max(i.PerWeek, 0) * (1 - cancel) + Math.Max(i.OtherHours, 0)) * weeks / 12;
        return new RateResult(price, Up5(price * 8 * 0.95m), Up5(price * 12 * 0.9m), Up5(price * 0.65m),
            hours > 0 ? Math.Round(Math.Max(i.Goal, 0) / hours) : 0, Math.Round(real), Up5(revenue));
    }

    public static string Query(RateInput i) =>
        $"?cel={i.Goal:0}&koszty={i.Costs:0}&podatek={i.TaxPercent.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}&treningi={i.PerWeek:0}&tygodnie={i.Weeks:0}&odwolania={i.CancelPercent:0}&poza={i.OtherHours:0}";

    // ── Formularz ────────────────────────────────────────────────────

    /// <summary>Rejected — serwer odbiorcy odrzucił adres (ponawianie nic nie da); Failed — nasza poczta nie zadziałała.</summary>
    public enum CaptureResult { Sent, Joined, Invalid, Rejected, Failed }

    private static bool Rejected(string? error) => error?.StartsWith(EmailService.RecipientRejected, StringComparison.Ordinal) == true;

    public async Task<bool> SeriesOnAsync() => await settings.GetAsync(K.LeadSeries) != "false";

    /// <summary>Wysyła wynik / wzór; ze zgodą (i włączoną serią) zapisuje adres do serii.</summary>
    public async Task<CaptureResult> CaptureAsync(string? address, string tool, bool consent, RateInput? rate, string? source)
    {
        var mail = (address ?? "").Trim().ToLowerInvariant();
        if (!HomeLinks.IsEmail(mail) || mail.Length > 160 || RegistrationGateService.IsDisposableEmail(mail) || !(Tools.Contains(tool) || tool == MetaForm)) return CaptureResult.Invalid;
        var result = tool == Calculator && rate is not null ? Rate(rate) : null;
        if (tool == Calculator && result is null) return CaptureResult.Invalid;

        await using var db = await dbFactory.CreateDbContextAsync();
        MarketingLead? lead = null;
        var join = consent && await SeriesOnAsync() && !await db.Tenants.AnyAsync(t => t.OwnerEmail.ToLower() == mail);
        if (join)
        {
            lead = await db.MarketingLeads.FirstOrDefaultAsync(l => l.Email == mail);
            if (lead is null)
            {
                lead = new MarketingLead
                {
                    Email = mail, Tool = tool, Source = LinkService.ValidCode(source) ? source : null,
                    Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
                    NextAt = DateTime.UtcNow.AddDays(SeriesDays[0]),
                };
                db.MarketingLeads.Add(lead);
                try { await db.SaveChangesAsync(); }
                catch (DbUpdateException) { db.ChangeTracker.Clear(); lead = await db.MarketingLeads.FirstOrDefaultAsync(l => l.Email == mail); }
            }
        }

        var site = PortalUrls.Public(config).TrimEnd('/');
        var page = site + PagePath(tool) + (rate is not null && tool == Calculator ? Query(rate) + "#kalkulator" : "");
        var start = await LinkUrlAsync(0, "/demo");
        var (subject, body) = email.LeadToolEmail(tool, result, page, start, lead is null ? null : UnsubUrl(lead.Token));
        var (ok, error) = await email.SendAsync(mail, subject, body);
        if (!ok)
        {
            logger.LogWarning("Wynik narzędzia {Tool} nie wyszedł: {Error}", tool, error);
            if (!Rejected(error)) return CaptureResult.Failed;
            if (lead is not null)
            {
                // Skrzynka nie istnieje — nie trzymamy adresu w serii.
                db.MarketingLeads.Remove(lead);
                await db.SaveChangesAsync();
            }
            return CaptureResult.Rejected;
        }
        if (lead is not null)
        {
            lead.LastSentAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return lead is null ? CaptureResult.Sent : CaptureResult.Joined;
    }

    public string UnsubUrl(string token) => $"{PortalUrls.Public(config).TrimEnd('/')}/wypisz/{token}";

    /// <summary>Wypisanie jednym kliknięciem: usuwa adres. Zwraca false, gdy tokenu nie ma (już wypisany).</summary>
    public async Task<bool> UnsubscribeAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 40) return false;
        await using var db = await dbFactory.CreateDbContextAsync();
        var lead = await db.MarketingLeads.FirstOrDefaultAsync(l => l.Token == token);
        if (lead is null) return false;
        db.MarketingLeads.Remove(lead);
        await db.SaveChangesAsync();
        return true;
    }

    // ── Seria ────────────────────────────────────────────────────────

    /// <summary>Czy teraz wolno wysyłać (8:00–20:00 czasu polskiego) — maile nie przychodzą w nocy.</summary>
    public static bool SendingHours(DateTime utc) => InstagramRules.ToWarsaw(utc).Hour is >= 8 and < 20;

    /// <summary>Termin następnego maila po wysłaniu kroku <paramref name="sent"/> (null — seria skończona).</summary>
    public static DateTime? NextAt(DateTime created, int sent) => sent >= SeriesDays.Length ? null : created.AddDays(SeriesDays[sent]);

    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        await CleanAsync(now, ct); // zawsze — także gdy nic nie czeka albo seria jest wyłączona
        if (!SendingHours(now) || !await SeriesOnAsync()) return 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var due = await db.MarketingLeads.Where(l => l.NextAt != null && l.NextAt <= now && l.ConvertedAt == null)
            .OrderBy(l => l.NextAt).Take(MaxPerRun).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var emails = due.Select(l => l.Email).ToList();
        var owners = (await db.Tenants.AsNoTracking().Select(t => t.OwnerEmail.ToLower()).Where(e => emails.Contains(e)).ToListAsync(ct)).ToHashSet();
        var promo = await PromoAsync();
        int sent = 0, failedInRow = 0;
        foreach (var l in due)
        {
            if (owners.Contains(l.Email)) { l.ConvertedAt = now; l.NextAt = null; continue; } // już trener — koniec serii
            if (failedInRow >= Social.MetaLeadImport.OutageAfter) break; // poczta nie działa — reszta w następnym przebiegu
            var step = l.Step + 1;
            var link = await LinkUrlAsync(step, step >= 3 ? "/register" : "/demo");
            var (subject, body) = email.LeadSeriesEmail(step, link, promo, UnsubUrl(l.Token));
            var (ok, error) = await email.SendAsync(l.Email, subject, body);
            if (!ok)
            {
                logger.LogWarning("Mail serii {Step} nie wyszedł: {Error}", step, error);
                if (Rejected(error) || l.CreatedAt < now.AddDays(-GiveUpDays)) db.MarketingLeads.Remove(l);
                else
                {
                    l.NextAt = now + RetryAfter; // zły adres nie może stać na początku kolejki i blokować innych
                    failedInRow++;
                }
                await db.SaveChangesAsync(CancellationToken.None);
                continue;
            }
            failedInRow = 0;
            l.Step = step;
            l.LastSentAt = now;
            l.NextAt = NextAt(l.CreatedAt, step);
            if (l.NextAt is { } next && next <= now) l.NextAt = now.AddDays(1); // zaległe — najwyżej jeden mail dziennie
            sent++;
            await db.SaveChangesAsync(CancellationToken.None); // od razu — restart w trakcie nie wyśle tego samego maila drugi raz
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }

    /// <summary>Skończone serie usuwamy po 30 dniach — adres nie jest już potrzebny (tak obiecuje polityka prywatności).</summary>
    public async Task<int> CleanAsync(DateTime now, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cutoff = now.AddDays(-30);
        var old = await db.MarketingLeads.Where(l => l.NextAt == null && (l.LastSentAt ?? l.CreatedAt) < cutoff).ToListAsync(ct);
        if (old.Count == 0) return 0;
        db.MarketingLeads.RemoveRange(old);
        await db.SaveChangesAsync(ct);
        return old.Count;
    }

    private async Task<string?> PromoAsync()
    {
        if (await promotions.BannerAsync() is not { Open: true } info) return null;
        var p = info.Promotion;
        var what = p.Percent > 0 ? $"-{p.Percent}%" + (p.Kind == PromotionKind.PercentForever ? " na zawsze" : p.Months > 0 ? $" przez {p.Months} mies." : "") : "";
        var seats = info.SeatsLeft is int left ? $" — zostało {left} miejsc" : "";
        return $"{p.Name} {what}{seats}".Trim();
    }

    /// <summary>Link śledzący kroku (0 — mail z wynikiem): jeden na krok, tworzony przy pierwszym użyciu.</summary>
    private async Task<string> LinkUrlAsync(int step, string target)
    {
        var raw = await settings.GetAsync(K.LeadLinks);
        Dictionary<string, int> map;
        try { map = string.IsNullOrWhiteSpace(raw) ? [] : JsonSerializer.Deserialize<Dictionary<string, int>>(raw) ?? []; }
        catch (JsonException) { map = []; }
        await using var db = await dbFactory.CreateDbContextAsync();
        if (map.TryGetValue(step.ToString(), out var id) && await db.TrackedLinks.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id) is { } existing)
            return links.Url(existing.Code);
        var (link, _) = await links.CreateAsync(step == 0 ? "Narzędzia: mail z wynikiem" : $"Narzędzia: seria maili {step}/5", "email", target);
        if (link is null) return PortalUrls.Public(config).TrimEnd('/') + target;
        map[step.ToString()] = link.Id;
        await settings.SetAsync(K.LeadLinks, JsonSerializer.Serialize(map));
        return links.Url(link.Code);
    }

    // ── Panel ────────────────────────────────────────────────────────

    public sealed record Stats(int InSeries, int Finished, int Converted, Dictionary<string, int> ByTool);

    public async Task<Stats> StatsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.MarketingLeads.AsNoTracking().Select(l => new { l.Tool, l.NextAt, l.ConvertedAt }).ToListAsync();
        return new(rows.Count(r => r.NextAt != null && r.ConvertedAt == null), rows.Count(r => r.NextAt == null && r.ConvertedAt == null),
            rows.Count(r => r.ConvertedAt != null), rows.GroupBy(r => r.Tool).ToDictionary(g => g.Key, g => g.Count()));
    }
}

/// <summary>Co 20 minut wysyła zaległe maile serii (tylko 8:00–20:00).</summary>
public class LeadWorker(IServiceScopeFactory scopes, ILogger<LeadWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(3), ct);
        while (!ct.IsCancellationRequested)
        {
            // Najpierw nowe adresy z formularzy Meta (dostają link do demo od razu), potem zaległe maile serii — błąd jednego nie zatrzymuje drugiego.
            await StepAsync("Pobieranie adresów z formularzy Meta", sp => sp.GetRequiredService<Social.AdsService>().ImportLeadsAsync(ct));
            await StepAsync("Seria maili z narzędzi", sp => sp.GetRequiredService<LeadService>().SendDueAsync(ct));
            await Task.Delay(TimeSpan.FromMinutes(20), ct);
        }
    }

    private async Task StepAsync(string name, Func<IServiceProvider, Task> run)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await run(scope.ServiceProvider);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "{Name}: przebieg nie przeszedł.", name); }
    }
}
