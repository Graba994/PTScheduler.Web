using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Promocje abonamentu dla trenerów: kody, limit miejsc, rezerwacje z listy oczekujących, ceny promocyjne
/// na stronie i w kreatorze, przypisanie do trenera przy zapisie i statystyki do Marketingu.
/// Miejsce zajmuje konto z promocją (bez anulowanych przed startem) albo rezerwacja z listy, z której nikt jeszcze nie skorzystał.
/// </summary>
public partial class PromotionService(
    IDbContextFactory<PortalDbContext> dbFactory,
    FunnelService funnel,
    ILogger<PromotionService> logger)
{
    /// <summary>Ciasteczko z kodem z linku /promo/KOD — tylko do naliczenia rabatu w kreatorze (nie śledzi).</summary>
    public const string CookieName = "hantly_promo";
    public const int CookieDays = 30;

    private static readonly CultureInfo Pl = new("pl-PL");

    [GeneratedRegex("^[A-Z0-9][A-Z0-9-]{2,39}$")]
    private static partial Regex CodeRegex();

    public static string? NormalizeCode(string? code)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        return CodeRegex().IsMatch(c) ? c : null;
    }

    /// <summary>Kod promocji odwiedzającego: z adresu (?promo=) albo z ciasteczka po linku /promo/KOD.</summary>
    public static string? CodeFrom(HttpContext? ctx) =>
        ctx is null ? null : NormalizeCode(ctx.Request.Query["promo"].ToString()) ?? NormalizeCode(ctx.Request.Cookies[CookieName]);

    // ── Stan ─────────────────────────────────────────────────────────

    public enum State { Active, Scheduled, Ended, SoldOut, Off }

    public sealed record Info(PricePromotion Promotion, State State, int Used, int Reserved)
    {
        /// <summary>Wolne miejsca; null = bez limitu.</summary>
        public int? SeatsLeft => Promotion.MaxSeats > 0 ? Math.Max(0, Promotion.MaxSeats - Used - Reserved) : null;
        public bool Open => State == State.Active;
    }

    /// <summary>Stan promocji w chwili <paramref name="utcNow"/> (czysta funkcja — testowalna).</summary>
    public static State StateOf(PricePromotion p, int taken, DateTime utcNow) =>
        !p.IsActive ? State.Off
        : p.StartsAt is { } s && utcNow < s ? State.Scheduled
        : p.EndsAt is { } e && utcNow >= e ? State.Ended
        : p.MaxSeats > 0 && taken >= p.MaxSeats ? State.SoldOut
        : State.Active;

    public async Task<List<Info>> ListAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var all = await db.PricePromotions.AsNoTracking().OrderByDescending(p => p.IsActive).ThenByDescending(p => p.Id).ToListAsync();
        var result = new List<Info>();
        foreach (var p in all) result.Add(await InfoAsync(db, p));
        return result;
    }

    public async Task<Info?> GetAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.PricePromotions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return p is null ? null : await InfoAsync(db, p);
    }

    /// <summary>Promocja po kodzie (bez względu na stan).</summary>
    public async Task<Info?> FindAsync(string? code)
    {
        if (NormalizeCode(code) is not { } c) return null;
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.PricePromotions.AsNoTracking().FirstOrDefaultAsync(x => x.Code == c);
        return p is null ? null : await InfoAsync(db, p);
    }

    /// <summary>Promocja z paskiem na stronie — tylko gdy trwa.</summary>
    public async Task<Info?> BannerAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.PricePromotions.AsNoTracking().FirstOrDefaultAsync(x => x.Banner && x.IsActive);
        if (p is null) return null;
        var info = await InfoAsync(db, p);
        return info.Open ? info : null;
    }

    /// <summary>Promocja do pokazania na stronie: z kodu (link z reklamy), a bez kodu — ta z paska.</summary>
    public async Task<Info?> ForVisitorAsync(string? code) =>
        (await FindAsync(code) is { Open: true } fromCode ? fromCode : null) ?? await BannerAsync();

    private static async Task<Info> InfoAsync(PortalDbContext db, PricePromotion p)
    {
        var used = await db.Tenants.CountAsync(t => t.PromotionId == p.Id && t.Status != TenantStatus.Destroyed);
        var reserved = await UnusedReservationsQuery(db, p.Id).CountAsync();
        return new Info(p, StateOf(p, used + reserved, DateTime.UtcNow), used, reserved);
    }

    /// <summary>Rezerwacje z listy, z których nikt jeszcze nie założył konta z promocją.</summary>
    private static IQueryable<LaunchSignup> UnusedReservationsQuery(PortalDbContext db, int promotionId) =>
        db.LaunchSignups.Where(s => s.PromotionId == promotionId
            && !db.Tenants.Any(t => t.PromotionId == promotionId && t.OwnerEmail == s.Email));

    // ── Ceny ─────────────────────────────────────────────────────────

    /// <summary>Cena po rabacie (zaokrąglona do pełnych złotych dla czytelności na stronie — Stripe liczy dokładnie).</summary>
    public static decimal Discounted(decimal price, int percent) => Math.Round(price * (100 - percent) / 100m, 2);

    /// <summary>Cena miesięczna w promocji albo null, gdy promocja nie zmienia ceny tego planu.</summary>
    public static decimal? MonthlyPrice(PricePromotion? p, Plan plan) =>
        p is { IsPercent: true } && p.AppliesTo(plan) ? Discounted(plan.MonthlyPrice, p.Percent) : null;

    /// <summary>Cena roczna w promocji — tylko „na zawsze” (rabat na kilka miesięcy dotyczy rozliczenia miesięcznego).</summary>
    public static decimal? YearlyPrice(PricePromotion? p, Plan plan) =>
        p is { Kind: PromotionKind.PercentForever } && p.AppliesTo(plan) && plan.YearlyPrice is > 0 ? Discounted(plan.YearlyPrice.Value, p.Percent) : null;

    public static string Money(decimal value) => value == Math.Round(value) ? value.ToString("N0", Pl) : value.ToString("N2", Pl);

    /// <summary>Tekst paska: własny albo z warunków.</summary>
    public static string BannerText(Info info)
    {
        var p = info.Promotion;
        if (!string.IsNullOrWhiteSpace(p.BannerText)) return p.BannerText.Trim();
        var who = info.Promotion.MaxSeats > 0 ? $" dla pierwszych {p.MaxSeats} trenerów" : "";
        return $"{p.Name}: {p.Label}{who}";
    }

    /// <summary>„zostało 7 miejsc” / „ostatnie miejsce”.</summary>
    public static string? SeatsText(Info info) => info.SeatsLeft switch
    {
        null => null,
        0 => "brak miejsc",
        1 => "zostało ostatnie miejsce",
        int n => $"{(Few(n) ? "zostały" : "zostało")} {n} {SeatsWord(n)}",
    };

    /// <summary>2–4, 22–24… (ale nie 12–14) — „miejsca”, „zostały”.</summary>
    public static bool Few(int n) => n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14);

    public static string SeatsWord(int n) => n == 1 ? "miejsce" : Few(n) ? "miejsca" : "miejsc";

    /// <summary>„do 31 grudnia, 23:59”.</summary>
    public static string? UntilText(PricePromotion p) =>
        p.EndsAt is { } e ? "do " + EndLocal(e).ToString("d MMMM, HH:mm", Pl) : null;

    /// <summary>Koniec w czasie polskim do pokazania: „do 1.01, 00:00” to w praktyce „do 31.12, 23:59”.</summary>
    public static DateTime EndLocal(DateTime endsAtUtc)
    {
        var local = RegistrationLockService.ToPoland(endsAtUtc);
        return local.TimeOfDay == TimeSpan.Zero ? local.AddMinutes(-1) : local;
    }

    // ── Przypisanie do trenera ───────────────────────────────────────

    /// <summary>
    /// Promocja dla nowego konta: z kodu (gdy trwa i są miejsca) albo z rezerwacji na liście (ważnej, póki adres jest na liście).
    /// </summary>
    public async Task<PricePromotion?> ResolveAsync(string? code, string? email, Plan? plan)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var mail = (email ?? "").Trim().ToLowerInvariant();
        if (mail.Length > 0)
        {
            var reserved = await db.LaunchSignups.AsNoTracking().Where(s => s.Email == mail && s.PromotionId != null)
                .Select(s => s.PromotionId).FirstOrDefaultAsync();
            if (reserved is { } rid && await db.PricePromotions.AsNoTracking().FirstOrDefaultAsync(p => p.Id == rid && p.IsActive) is { } r
                && (plan is null || r.Kind == PromotionKind.Trial || r.AppliesTo(plan)))
                return r;
        }
        if (NormalizeCode(code) is not { } c) return null;
        var p = await db.PricePromotions.AsNoTracking().FirstOrDefaultAsync(x => x.Code == c);
        if (p is null || (await InfoAsync(db, p)).State != State.Active) return null;
        return plan is null || p.Kind == PromotionKind.Trial || p.AppliesTo(plan) ? p : null;
    }

    /// <summary>Kopia warunków na koncie trenera (rabat nie zmienia się, gdy promocja zostanie później edytowana).</summary>
    public static void Apply(Tenant t, PricePromotion p)
    {
        t.PromotionId = p.Id;
        t.PromotionName = $"{p.Name} ({p.Code})";
        t.PromotionKind = p.Kind;
        t.PromotionPercent = p.IsPercent ? p.Percent : 0;
        t.PromotionMonths = p.Kind == PromotionKind.PercentMonths ? p.Months : 0;
        t.PromotionTrialDays = p.Kind == PromotionKind.Trial ? p.TrialDays : 0;
        t.PromotionAppliedAt = DateTime.UtcNow;
        t.PromotionEndedAt = null;
    }

    public static int ExtraTrialDays(PricePromotion? p) => p is { Kind: PromotionKind.Trial } ? Math.Max(0, p.TrialDays) : 0;

    /// <summary>Rabat procentowy trenera, który obowiązuje (null — brak albo zakończony rezygnacją).</summary>
    public static int? ActivePercent(Tenant t) =>
        t.PromotionId is not null && t.PromotionEndedAt is null && t.PromotionPercent > 0 ? t.PromotionPercent : null;

    /// <summary>„−40% na zawsze”, „−50% przez 3 miesiące”, „+30 dni próby”.</summary>
    public static string? TenantLabel(Tenant t) => t.PromotionId is null ? null : t.PromotionKind switch
    {
        PromotionKind.PercentForever => $"−{t.PromotionPercent}% na zawsze",
        PromotionKind.PercentMonths => $"−{t.PromotionPercent}% przez {t.PromotionMonths} {PricePromotion.MonthsWord(t.PromotionMonths)}",
        _ => "dłuższy okres próbny",
    };

    /// <summary>Rezygnacja z abonamentu kończy promocję.</summary>
    public static void EndOnCancel(Tenant t)
    {
        if (t.PromotionId is not null && t.PromotionEndedAt is null) t.PromotionEndedAt = DateTime.UtcNow;
    }

    // ── Lista oczekujących ───────────────────────────────────────────

    /// <summary>Promocja, w której zapis na listę rezerwuje miejsce (trwa, ma wolne miejsca).</summary>
    public async Task<Info?> WaitlistOfferAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var candidates = await db.PricePromotions.AsNoTracking().Where(p => p.IsActive && p.ReserveFromWaitlist)
            .OrderByDescending(p => p.Banner).ThenBy(p => p.Id).ToListAsync();
        foreach (var p in candidates)
            if (await InfoAsync(db, p) is { Open: true } info) return info;
        return null;
    }

    /// <summary>Rezerwacja przy zapisie na listę (gdy jest wolne miejsce). Zwraca promocję albo null.</summary>
    public async Task<PricePromotion?> ReserveAsync(string email)
    {
        var mail = email.Trim().ToLowerInvariant();
        if (await WaitlistOfferAsync() is not { } offer) return null;
        await using var db = await dbFactory.CreateDbContextAsync();
        var signup = await db.LaunchSignups.FirstOrDefaultAsync(s => s.Email == mail);
        if (signup is null || signup.PromotionId is not null) return null;
        signup.PromotionId = offer.Promotion.Id;
        await db.SaveChangesAsync();
        logger.LogInformation("Promocja {Code}: rezerwacja z listy oczekujących.", offer.Promotion.Code);
        return offer.Promotion;
    }

    public async Task<PricePromotion?> ReservationOfAsync(string email)
    {
        var mail = email.Trim().ToLowerInvariant();
        await using var db = await dbFactory.CreateDbContextAsync();
        var id = await db.LaunchSignups.AsNoTracking().Where(s => s.Email == mail).Select(s => s.PromotionId).FirstOrDefaultAsync();
        return id is { } pid ? await db.PricePromotions.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid) : null;
    }

    // ── Edycja ───────────────────────────────────────────────────────

    public sealed class Form
    {
        public string Name { get; set; } = "";
        public string Code { get; set; } = "";
        public string Kind { get; set; } = PromotionKind.PercentForever;
        public int Percent { get; set; } = 40;
        public int Months { get; set; } = 3;
        public int TrialDays { get; set; } = 30;
        public List<string> PlanIds { get; set; } = [];
        public DateTime? StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public int MaxSeats { get; set; }
        public bool ReserveFromWaitlist { get; set; } = true;
        public bool IsActive { get; set; } = true;
        public string? BannerText { get; set; }
    }

    public static string? Validate(Form f)
    {
        if (string.IsNullOrWhiteSpace(f.Name)) return "Wpisz nazwę promocji, np. „Cena założycielska”.";
        if (NormalizeCode(f.Code) is null) return "Kod: 3–40 znaków — wielkie litery, cyfry i myślnik (np. ZALOZYCIEL).";
        if (f.Kind is not (PromotionKind.PercentForever or PromotionKind.PercentMonths or PromotionKind.Trial)) return "Wybierz rodzaj rabatu.";
        if (f.Kind != PromotionKind.Trial && f.Percent is < 1 or > 90) return "Rabat: od 1 do 90%.";
        if (f.Kind == PromotionKind.PercentMonths && f.Months is < 1 or > 24) return "Liczba miesięcy: od 1 do 24.";
        if (f.Kind == PromotionKind.Trial && f.TrialDays is < 1 or > 365) return "Dodatkowe dni: od 1 do 365.";
        if (f.MaxSeats is < 0 or > 100000) return "Limit miejsc: 0 (bez limitu) albo liczba.";
        if (f.StartsAt is { } s && f.EndsAt is { } e && e <= s) return "Koniec promocji musi być po jej początku.";
        return null;
    }

    public async Task<(bool Ok, string Message, int Id)> SaveAsync(int? id, Form f)
    {
        if (Validate(f) is { } error) return (false, error, 0);
        var code = NormalizeCode(f.Code)!;
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.PricePromotions.AnyAsync(p => p.Code == code && p.Id != (id ?? 0)))
            return (false, $"Kod {code} ma już inna promocja.", 0);
        var p = id is { } existing ? await db.PricePromotions.FirstOrDefaultAsync(x => x.Id == existing) : null;
        if (id is not null && p is null) return (false, "Nie ma takiej promocji.", 0);
        if (p is null) { p = new PricePromotion(); db.PricePromotions.Add(p); }
        var termsChanged = p.Id != 0 && (p.Kind != f.Kind || p.Percent != f.Percent || p.Months != f.Months);
        p.Name = f.Name.Trim();
        p.Code = code;
        p.Kind = f.Kind;
        p.Percent = f.Kind == PromotionKind.Trial ? 0 : f.Percent;
        p.Months = f.Kind == PromotionKind.PercentMonths ? f.Months : 0;
        p.TrialDays = f.Kind == PromotionKind.Trial ? f.TrialDays : 0;
        p.PlanIds = string.Join(',', f.PlanIds.Distinct());
        p.StartsAt = f.StartsAt;
        p.EndsAt = f.EndsAt;
        p.MaxSeats = f.MaxSeats;
        p.ReserveFromWaitlist = f.ReserveFromWaitlist;
        p.IsActive = f.IsActive;
        p.BannerText = string.IsNullOrWhiteSpace(f.BannerText) ? null : f.BannerText.Trim();
        if (termsChanged) p.StripeCouponsJson = null; // nowe warunki = nowe kupony; zapisani trenerzy zostają przy swoich
        p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (true, termsChanged ? "Zapisano. Nowe warunki dotyczą tylko nowych osób — zapisani zostają przy swoich." : "Zapisano promocję.", p.Id);
    }

    /// <summary>Pasek na stronie: najwyżej jedna promocja.</summary>
    public async Task SetBannerAsync(int? id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        foreach (var p in await db.PricePromotions.Where(p => p.Banner || p.Id == id).ToListAsync())
            p.Banner = p.Id == id;
        await db.SaveChangesAsync();
    }

    public async Task<(bool Ok, string Message)> DeleteAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.PricePromotions.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return (false, "Nie ma takiej promocji.");
        if (await db.Tenants.AnyAsync(t => t.PromotionId == id))
            return (false, "Z tej promocji korzystają trenerzy — wyłącz ją zamiast usuwać (ich rabat zostaje).");
        foreach (var s in await db.LaunchSignups.Where(s => s.PromotionId == id).ToListAsync()) s.PromotionId = null;
        db.PricePromotions.Remove(p);
        await db.SaveChangesAsync();
        return (true, "Usunięto promocję.");
    }

    // ── Statystyki ───────────────────────────────────────────────────

    public static string VisitKind(int id) => $"promo:{id}";

    public Task TrackVisitAsync(int id) => funnel.TrackAsync(VisitKind(id));

    public sealed record Stats(int Visits, int Reservations, int Accounts, int Trialing, int Paying, int Ended);

    public async Task<Stats> StatsAsync(int id, int days = 90)
    {
        var since = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-(days - 1)));
        var kind = VisitKind(id);
        await using var db = await dbFactory.CreateDbContextAsync();
        var visits = await db.FunnelCounters.Where(c => c.Kind == kind && c.Day >= since).SumAsync(c => (int?)c.Count) ?? 0;
        var reservations = await db.LaunchSignups.CountAsync(s => s.PromotionId == id);
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.PromotionId == id && t.Status != TenantStatus.Destroyed)
            .Select(t => new { t.FirstPaidAt, t.BillingStatus, t.PromotionEndedAt }).ToListAsync();
        return new Stats(visits, reservations, tenants.Count,
            tenants.Count(t => t.FirstPaidAt is null && t.PromotionEndedAt is null),
            tenants.Count(t => t.FirstPaidAt is not null && t.PromotionEndedAt is null),
            tenants.Count(t => t.PromotionEndedAt is not null));
    }
}
