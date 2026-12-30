using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Mówi instancji demo, czy zapisy już ruszyły: do otwarcia baner w demo zaprasza na listę, po nim — do zbudowania aplikacji.
/// Wysyłamy przy starcie Portalu i co 10 minut (świeża liczba miejsc w promocji, instancja po aktualizacji) oraz od razu po zmianie w Panelu.
/// O samej godzinie otwarcia baner przełącza się sam, bo zna datę.
/// </summary>
public class DemoLaunchSync(
    PublicDemoService demo,
    RegistrationLockService registrationLock,
    PromotionService promotions,
    IDbContextFactory<PortalDbContext> dbFactory,
    IConfiguration config,
    ILogger<DemoLaunchSync> logger)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public sealed record Payload(bool Closed, DateTime? OpensAtUtc, bool Waitlist, string? Offer);

    public static Payload PayloadOf(RegistrationLockService.LockState s, PromotionService.Info? offer) =>
        new(s.Closed, s.Closed ? s.OpensAt : null, s.Waitlist, offer is null ? null : OfferText(offer, s.Closed));

    /// <summary>„−50% przez 3 miesiące dla pierwszych 50 osób z listy, zostało 37 miejsc”.</summary>
    public static string OfferText(PromotionService.Info offer, bool fromList)
    {
        var seats = offer.Promotion.MaxSeats;
        var who = (fromList, seats > 0) switch
        {
            (true, true) => $" dla pierwszych {seats} osób z listy",
            (true, false) => " dla osób z listy",
            (false, true) => $" dla pierwszych {seats} osób",
            _ => "",
        };
        return $"{offer.Promotion.Label}{who}{(PromotionService.SeatsText(offer) is { } left ? ", " + left : "")}";
    }

    /// <summary>Wysyła stan, gdy demo jest włączone. Błąd nie przeszkadza w niczym — następna próba za 10 minut.</summary>
    public async Task<bool> SendAsync(CancellationToken ct = default)
    {
        try
        {
            var cfg = await demo.GetConfigAsync();
            if (!cfg.Enabled || cfg.TenantId is not { } id) return false;
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.Status == TenantStatus.Active, ct);
            if (tenant is null) return false;
            var secret = TenantSecrets.For(tenant, config);
            if (string.IsNullOrEmpty(secret) || await TenantEndpoint.BaseUrlAsync(config, tenant, ct) is not { } baseUrl) return false;

            var state = await registrationLock.GetAsync();
            var offer = !state.Closed ? await promotions.BannerAsync() : state.Waitlist ? await promotions.WaitlistOfferAsync() : null;
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/internal/demo/launch") { Content = JsonContent.Create(PayloadOf(state, offer)) };
            req.Headers.Add("X-Internal-Secret", secret);
            using var resp = await Http.SendAsync(req, ct);
            // Starsza wersja aplikacji nie zna tego adresu (404 albo 400) — baner zostaje w niej po staremu.
            if (!resp.IsSuccessStatusCode) logger.LogInformation("Baner demo: instancja {Slug} odpowiedziała {Status}.", tenant.Slug, (int)resp.StatusCode);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogInformation(ex, "Baner demo: instancja nie odpowiada.");
            return false;
        }
    }
}
