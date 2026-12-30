using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Application;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Infrastructure;
using PTScheduler.Infrastructure.Data;
using PTScheduler.Web;
using PTScheduler.Web.Components;
using PTScheduler.Web.Components.Account;
using PTScheduler.Web.Services;

// ─── Konwencja czasu ─────────────────────────────────────────────────────────
// Pełny opis: PTScheduler.Application/Interfaces/IAppClock.cs
//
// W aplikacji współistnieją dwie kategorie czasu i NIE WOLNO ich porównywać:
//
//   1. INSTANT — moment w czasie. Znaczniki: CreatedAt, PaidAt, Timestamp
//      w audycie. Kolumna timestamptz, Kind=Utc, źródło: IAppClock.UtcNow.
//
//   2. ZEGAR ŚCIENNY — godzina widziana przez człowieka. Session.StartTime,
//      terminy ważności. Kind=Unspecified, źródło: IAppClock.LocalNow.
//      Session.StartTime ma już kolumnę timestamp without time zone.
//
// Nigdy nie używaj DateTime.Now w warstwach Infrastructure/Application —
// zwraca czas maszyny, który w kontenerze jest UTC i nie ma związku ze
// strefą studia. Właściwe jest wstrzyknięcie IAppClock.
//
// Przełącznik poniżej jest ŚWIADOMYM DŁUGIEM. Pozostałe pola zegara ściennego
// (Coupon.ValidFrom/ValidUntil, IntroSessionConfig.PromoValidUntil,
// SessionPackage.ExpiresAt, CourseEnrollment.StartsAt/ExpiresAt) nadal mają
// kolumny timestamptz, a przychodzą z date-pickerów jako Kind=Unspecified.
// Bez tego przełącznika Npgsql odrzuciłby ich zapis.
// Usunąć dopiero po przeniesieniu ich na timestamp without time zone.
// Musi być ustawiony PRZED zbudowaniem data source — stąd sam początek pliku.
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

// Polska kultura dla całej aplikacji: nazwy miesięcy i dni w UI i mailach
// („28 wrz”, „czwartek, 1 października”), przecinek dziesiętny w kwotach.
// Kontener nie ma LANG, więc bez tego wszystko formatowało się po angielsku
// (np. „28 SEP” u klienta, „Thursday, 01 October” w przypomnieniach).
// Uwaga: wartości wstawiane do CSS/JS formatuj niezależnie od kultury
// (FormattableString.Invariant), inaczej „12,5px” zepsuje styl.
var plCulture = System.Globalization.CultureInfo.GetCultureInfo("pl-PL");
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = plCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = plCulture;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile("connections.json", optional: true, reloadOnChange: true);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Raise the Blazor Server circuit's SignalR receive limit so file uploads
// (logo, favicon, course covers) aren't truncated — the 32 KB default cut
// larger images in half.
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(options =>
{
    options.MaximumReceiveMessageSize = 10 * 1024 * 1024; // 10 MB
});

// Surface real error details on the circuit so failures show a message
// instead of a silent "circuit terminated" during diagnosis.
builder.Services.Configure<Microsoft.AspNetCore.Components.Server.CircuitOptions>(options =>
{
    // Szczegóły wyjątków w przeglądarce tylko w trybie deweloperskim — na produkcji
    // ujawniały nazwy tabel, ścieżki i treść zapytań.
    options.DetailedErrors = builder.Environment.IsDevelopment();
    // Aplikacja działa głównie jako PWA: telefon usypia kartę/aplikację, a
    // przeglądarka zamraża schowane zakładki. Dłuższe podtrzymanie rozłączonego
    // obwodu pozwala po powrocie wznowić stan bez przeładowania strony
    // (domyślnie 3 minuty). Po tym czasie stan i tak da się wznowić (Blazor.resumeCircuit).
    options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(30);
});

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();

// ─── Sesja logowania: trwała i odizolowana per tenant ───────────────────────
// Portal i tenanci mogą działać pod tym samym hostem na różnych portach
// (np. 192.168.0.220:8081 i :9001). Przeglądarka NIE rozróżnia ciasteczek po
// porcie, więc przy domyślnej nazwie `.AspNetCore.Identity.Application`
// aplikacje nadpisywały sobie nawzajem ciasteczko logowania i wylogowywały
// użytkownika przy przełączaniu zakładek. Nazwy zawierają więc slug tenanta.
var cookieScope = System.Text.RegularExpressions.Regex.Replace(
    Environment.GetEnvironmentVariable("TENANT_SLUG") ?? "", "[^A-Za-z0-9_-]", "");
if (cookieScope.Length == 0) cookieScope = "app";

// Klucze szyfrujące ciasteczka trzymamy w bazie tenanta (tabela
// DataProtectionKeys), a nie w systemie plików kontenera — inaczej każde
// odtworzenie kontenera przy aktualizacji wylogowywało wszystkich.
builder.Services.AddDataProtection()
    .SetApplicationName($"PTScheduler.Web.{cookieScope}")
    .PersistKeysToDbContext<ApplicationDbContext>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = $".PTS.{cookieScope}.Auth";
    // PWA ma nie wylogowywać: 30 dni, odnawiane przy każdym użyciu.
    options.ExpireTimeSpan = TimeSpan.FromDays(30);
    options.SlidingExpiration = true;
});
builder.Services.AddAntiforgery(options => options.Cookie.Name = $".PTS.{cookieScope}.AF");
// Odświeżanie ciasteczka (znacznik bezpieczeństwa) buduje tożsamość od nowa — znacznik
// „przełączono z konta X” trzeba przenieść, inaczej po chwili zniknąłby przycisk powrotu.
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    // „Wyloguj ze wszystkich innych urządzeń” (Moje konto) działa najpóźniej po 5 minutach.
    options.ValidationInterval = TimeSpan.FromMinutes(5);
    options.OnRefreshingPrincipal = ctx =>
    {
        var from = ctx.CurrentPrincipal?.FindFirst(PTScheduler.Web.Services.AccountSwitchService.OriginalUserClaim);
        if (from is not null && ctx.NewPrincipal?.Identity is System.Security.Claims.ClaimsIdentity id)
            id.AddClaim(new System.Security.Claims.Claim(from.Type, from.Value));
        return Task.CompletedTask;
    };
});
builder.Services.AddScoped<PTScheduler.Web.Services.AccountSwitchService>();
builder.Services.AddScoped<PTScheduler.Web.Services.AdminDashboardService>();
builder.Services.AddScoped<PTScheduler.Web.Services.LinkPreviewService>();
builder.Services.AddScoped<PTScheduler.Web.Services.StudioLegalService>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<PTScheduler.Web.Services.UpsellService>();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = true;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireDigit = true;
        options.Password.RequiredLength = 8;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddClaimsPrincipalFactory<PTScheduler.Web.Services.AppClaimsPrincipalFactory>()
    .AddErrorDescriber<PolishIdentityErrorDescriber>()
    .AddPasswordValidator<PTScheduler.Web.Security.WeakPasswordValidator>()
    .AddDefaultTokenProviders()
    .AddTokenProvider<PTScheduler.Web.Components.Account.ClientInviteTokenProvider<ApplicationUser>>(
        PTScheduler.Application.Interfaces.ClientInvite.TokenProvider);

builder.Services.AddScoped<IEmailSender<ApplicationUser>, PTScheduler.Web.Components.Account.IdentityEmailSender>();
builder.Services.AddSingleton<PTScheduler.Web.Security.NewDeviceLoginNotifier>();
builder.Services.AddHttpClient(PTScheduler.Web.Security.WeakPasswordValidator.HttpClientName, c =>
{
    c.DefaultRequestHeaders.Add("Add-Padding", "true"); // odpowiedź tej samej długości — nie zdradza, czy było trafienie
    c.DefaultRequestHeaders.UserAgent.ParseAdd("PTScheduler-password-check");
});
builder.Services.AddSingleton<IWebRootPathProvider, WebRootPathProvider>();
builder.Services.AddScoped<PTScheduler.Web.Services.HintStateService>();
builder.Services.AddScoped<PTScheduler.Web.Services.ToastService>();
builder.Services.AddScoped<PTScheduler.Web.Services.ClientNav>();
builder.Services.AddScoped<PTScheduler.Web.Services.TrainerNav>();
builder.Services.AddSingleton<PTScheduler.Web.Services.EntitlementService>();
builder.Services.AddSingleton<PTScheduler.Web.Services.PlatformInfoService>();
builder.Services.AddSingleton<PTScheduler.Application.Interfaces.IEmailBadgeSource, PTScheduler.Web.Services.EmailBadgeSource>();
builder.Services.AddSingleton<PTScheduler.Web.Services.PlanCatalogSyncService>();
builder.Services.AddScoped<PTScheduler.Web.Services.PlanTrialService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PTScheduler.Web.Services.PlanCatalogSyncService>());
builder.Services.AddSingleton<PTScheduler.Web.Services.PlatformHelpService>();
builder.Services.AddScoped<PTScheduler.Web.Services.WearableService>();
builder.Services.AddScoped<PTScheduler.Web.Services.ExerciseMediaService>();
builder.Services.AddScoped<PTScheduler.Web.Services.WearableInsightsService>();
builder.Services.AddScoped<PTScheduler.Web.Services.WearableWorkoutService>();
builder.Services.AddSingleton<PTScheduler.Web.Services.PlatformLegalService>();
builder.Services.AddSingleton<PTScheduler.Web.Services.PlatformAssistantService>();
builder.Services.AddScoped<PTScheduler.Web.Services.AssistantTipsService>();
builder.Services.AddScoped<PTScheduler.Web.Services.SlotInviteService>();
builder.Services.AddScoped<PTScheduler.Web.Services.TrainerProposalsService>();
builder.Services.AddScoped<PTScheduler.Web.Services.MorningBriefService>();
builder.Services.AddScoped<PTScheduler.Web.Services.PreSessionBriefService>();
builder.Services.AddScoped<PTScheduler.Web.Services.WorkoutNoteDraftService>();
builder.Services.AddScoped<PTScheduler.Infrastructure.Services.DebtService>();
builder.Services.AddScoped<PTScheduler.Web.Services.AttentionService>();
builder.Services.AddScoped<PTScheduler.Web.Services.WeekTemplateService>();
builder.Services.AddScoped<PTScheduler.Web.Services.SlotWatchService>();
builder.Services.AddScoped<PTScheduler.Web.Services.AccountantPackService>();
builder.Services.AddScoped<PTScheduler.Web.Services.PlanGeneratorService>();
builder.Services.AddScoped<PTScheduler.Web.Services.CommunityExerciseClient>();
builder.Services.AddScoped<PTScheduler.Web.Services.DemoScenarioService>();
builder.Services.AddScoped<PTScheduler.Web.Services.ShowcaseService>();
// Publiczne demo (włącza Portal): tryb pokazowy instancji i nakładki, które wtedy wstrzymują e-mail, SMS, push, płatności i KSeF.
builder.Services.AddSingleton<PTScheduler.Web.Services.PublicDemoService>();
builder.Services.AddSingleton<PTScheduler.Web.Services.BugReportService>();
builder.Services.AddDemoGuards();
builder.Services.AddScoped<PTScheduler.Web.Services.RetentionService>();
builder.Services.AddScoped<PTScheduler.Web.Services.MessageDraftService>();
builder.Services.AddScoped<PTScheduler.Web.Services.WorkoutCompanionService>();
builder.Services.AddScoped<PTScheduler.Web.Services.MedalService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.MedalBackgroundService>();
builder.Services.AddScoped<PTScheduler.Web.Services.ClientRecapService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.ClientRecapBackgroundService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.WearableWeeklyReportBackgroundService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.BeforeSessionPushService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.MorningBriefBackgroundService>();
builder.Services.AddScoped<PTScheduler.Web.Services.SetupGuide>();
builder.Services.AddHostedService<SessionReminderService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.EntitlementSyncService>();
builder.Services.AddSingleton<PTScheduler.Web.Services.TesterFeedbackService>();
builder.Services.AddScoped<PTScheduler.Web.Services.MuscleMapPrefs>();
builder.Services.AddHostedService<PTScheduler.Web.Services.TesterReminderBackgroundService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.PackageReminderService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.SlotWatchNotifier>();
builder.Services.AddScoped<PTScheduler.Application.Interfaces.IGroupNotifier, PTScheduler.Web.Services.GroupNotifier>();
builder.Services.AddHostedService<PTScheduler.Web.Services.GroupClassBackgroundService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.AccountantPackSender>();
builder.Services.AddHostedService<PTScheduler.Web.Services.AutomationBackgroundService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.SiteLeadCleanupService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.SiteStatsFlushService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.KsefStatusService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.OffPackageHoldService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.SessionAutoCompleteService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.MembershipBillingService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.ReferralRewardService>();
builder.Services.AddHostedService<PTScheduler.Web.Services.CalendarSyncService>();
builder.Services.AddSingleton<PTScheduler.Web.Services.ExerciseCatalogSync>();
builder.Services.AddHostedService<PTScheduler.Web.Services.WgerCatalogRefreshService>();

// Tracks whether DB is reachable. Mutated at startup and via /db-error/retry.
builder.Services.AddSingleton<StartupHealth>();

// Aplikacja stoi za reverse proxy (Nginx Proxy Manager). Bez tego RemoteIpAddress
// to adres proxy — limit logowań obejmował całe studio naraz — a Scheme to http,
// co psuło adresy zwrotne (OAuth). Ufamy wyłącznie proxy z sieci prywatnych.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                       | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
                       | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    foreach (var net in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "::1/128", "fc00::/7" })
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        if (ctx.Request.Method != "POST") return RateLimitPartition.GetNoLimiter("unlimited");
        var path = ctx.Request.Path.Value ?? "";
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        // E-maile na żądanie (reset hasła, ponowne potwierdzenie): mało prób, długie okno —
        // nikt nie zasypie cudzej skrzynki ani nie wyśle nam rachunku za SMTP.
        if (AuthRateLimits.IsEmailTrigger(path))
            return RateLimitPartition.GetFixedWindowLimiter($"mail:{ip}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = AuthRateLimits.EmailPermit,
                Window = AuthRateLimits.EmailWindow
            });

        // Logowanie, kod weryfikacji dwuetapowej, kod zapasowy, rejestracja, zaproszenie, nowe hasło:
        // zgadywanie 6-cyfrowego kodu czy hasła z jednego adresu kończy się po kilku próbach na minutę.
        if (AuthRateLimits.IsCredentialAttempt(path))
            return RateLimitPartition.GetFixedWindowLimiter($"auth:{ip}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = AuthRateLimits.AuthPermit,
                Window = AuthRateLimits.AuthWindow
            });

        return RateLimitPartition.GetNoLimiter("unlimited");
    });
    options.OnRejected = async (ctx, token) =>
    {
        ctx.HttpContext.Response.ContentType = "text/html; charset=utf-8";
        await ctx.HttpContext.Response.WriteAsync(
            "<!doctype html><meta charset=utf-8><meta name=viewport content='width=device-width'>" +
            "<div style='font-family:system-ui;max-width:420px;margin:15vh auto;padding:0 16px;text-align:center'>" +
            "<h2>Za dużo prób</h2><p>Odczekaj chwilę i spróbuj ponownie.</p><p><a href='javascript:history.back()'>Wróć</a></p></div>", token);
    };
});

var app = builder.Build();

StudioClock.Use(app.Services.GetRequiredService<IAppClock>());

app.UseForwardedHeaders();

// Nagłówki bezpieczeństwa: strona nie da się osadzić w ramce na cudzej domenie (clickjacking),
// przeglądarka nie zgaduje typów plików, adres nie wycieka do obcych stron, a funkcje urządzenia
// są ograniczone do tego, czego aplikacja używa (aparat do zdjęć, mikrofon tylko dla nas).
app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() =>
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "SAMEORIGIN";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["Permissions-Policy"] = "camera=(self), microphone=(self), geolocation=(), payment=(), usb=(), interest-cohort=()";
        if (!h.ContainsKey("Content-Security-Policy"))
            h["Content-Security-Policy"] = "frame-ancestors 'self'; base-uri 'self'; object-src 'none'";
        return Task.CompletedTask;
    });
    await next();
});

// Wyszukiwarki: do Google trafia tylko publiczna strona trenera i dokumenty prawne (SearchIndexRules) — logowanie,
// rejestracja i wnętrze aplikacji dostają „noindex”, a instancja publicznego demo w całości.
app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() =>
    {
        var type = ctx.Response.ContentType ?? "";
        if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
            && PTScheduler.Web.Services.SearchIndexRules.RobotsHeader(ctx.Request.Path.Value,
                ctx.RequestServices.GetRequiredService<PTScheduler.Web.Services.PublicDemoService>().IsOn) is { } tag)
            ctx.Response.Headers["X-Robots-Tag"] = tag;
        return Task.CompletedTask;
    });
    await next();
});

// Run migrations + seed. On failure: log and flag the app as DB-degraded — DO NOT crash.
var startupHealth = app.Services.GetRequiredService<StartupHealth>();
var startupLogger = app.Services.GetRequiredService<ILogger<Program>>();
await TryInitializeDatabaseAsync(app.Services, startupHealth, startupLogger, isStartup: true);

// First-line middleware: when DB is unreachable, redirect every request to /db-error
// (except the error page itself and static assets). This must come BEFORE auth, because
// Identity reads users from the DB and would otherwise blow up before our page is reached.
app.Use(async (ctx, next) =>
{
    if (!startupHealth.DatabaseAvailable)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (!IsAllowedWhenDbDown(path))
        {
            ctx.Response.Redirect("/db-error");
            return;
        }
    }
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
// Wywołania Portalu (/internal/…) dostają gołe kody. Inaczej 404 dla POST przechodzi na stronę /not-found,
// tam brak tokenu antiforgery daje 400 i Portal nie odróżni starszej wersji od złego żądania.
app.Use((ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/internal")
        && ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>() is { } pages)
        pages.Enabled = false;
    return next();
});

// Skip HTTPS redirect inside Docker container — handle TLS at reverse proxy level
if (Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") != "true")
    app.UseHttpsRedirection();

app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture(plCulture),
    SupportedCultures = [plCulture],
    SupportedUICultures = [plCulture],
});
app.UseRateLimiter();
app.UseAntiforgery();

// Publiczne demo: zablokowane ścieżki (konto, sklep, płatności, poczta, nowe konta…) nie przyjmują żądań wprost.
// Strony aplikacji (GET /admin…, /Account/Manage…) pokazują zamiast treści informację z MainLayout;
// wysłane formularze i strony logowania (rejestracja, reset hasła) kończą się przekierowaniem.
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    if (PTScheduler.Domain.Rules.PublicDemoRules.IsBlockedPath(path)
        && ctx.RequestServices.GetRequiredService<PTScheduler.Web.Services.PublicDemoService>().IsOn)
    {
        var inApp = path.StartsWith("/admin", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/Account/Manage", StringComparison.OrdinalIgnoreCase);
        if (!HttpMethods.IsGet(ctx.Request.Method) || !inApp)
        {
            ctx.Response.Redirect(inApp ? "/dzis" : "/Account/Login");
            return;
        }
    }
    await next();
});

// Wymuszona zmiana hasła tylko dla konta administratora (hasło startowe z instalacji albo
// Portalu daje pełną kontrolę nad aplikacją). Klienci i trenerzy dostają przypomnienie na
// pulpicie i w powiadomieniach — bez blokowania, np. ankiety zdrowotnej po pierwszym logowaniu.
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true
        && ctx.User.IsInRole(PTScheduler.Domain.Constants.Roles.Admin)
        && ctx.User.HasClaim(PTScheduler.Web.Services.AppClaimsPrincipalFactory.MustChangePasswordClaim, "1")
        && !PTScheduler.Web.Services.AccountSwitchService.IsSwitched(ctx.User)
        // Wejście z Portalu: operator nie zna hasła tego konta i nie powinien go zmieniać za trenera.
        && !ctx.User.HasClaim(c => c.Type == PTScheduler.Web.Services.AccountSwitchService.PortalAdminClaim)
        // Publiczne demo: goście wchodzą na konto pokazowe, a zmiana hasła jest tam zablokowana — bez tego
        // wejście kończyło się na „Tego nie pokażemy w demo” i nie dało się nic kliknąć.
        && !ctx.RequestServices.GetRequiredService<PTScheduler.Web.Services.PublicDemoService>().IsOn
        && HttpMethods.IsGet(ctx.Request.Method))
    {
        var path = ctx.Request.Path;
        var allowed = path.StartsWithSegments("/Account/Manage/ChangePassword")
            || path.StartsWithSegments("/Account/Logout")
            || path.StartsWithSegments("/Account/Login")
            || path.StartsWithSegments("/_blazor") || path.StartsWithSegments("/_framework")
            || path.StartsWithSegments("/_content") || path.StartsWithSegments("/internal")
            || path.StartsWithSegments("/health") || Path.HasExtension(path.Value);
        if (!allowed)
        {
            ctx.Response.Redirect("/Account/Manage/ChangePassword?forced=1");
            return;
        }
    }
    await next();
});

// DB-error landing page — pure HTML, no Blazor / Identity / DB dependencies, so it
// works even when half the stack is broken.
app.MapGet("/robots.txt", (HttpContext ctx, PTScheduler.Web.Services.PublicDemoService demo) =>
    Results.Text(PTScheduler.Web.Services.SearchIndexRules.RobotsTxt($"{ctx.Request.Scheme}://{ctx.Request.Host}", demo.IsOn), "text/plain; charset=utf-8"));
app.MapGet("/sitemap.xml", (HttpContext ctx, PTScheduler.Web.Services.PublicDemoService demo) =>
    demo.IsOn ? Results.NotFound()
        : Results.Content(PTScheduler.Web.Services.SearchIndexRules.SitemapXml($"{ctx.Request.Scheme}://{ctx.Request.Host}"), "application/xml; charset=utf-8"));

// Obrazek do podglądu linku (WhatsApp, Messenger, Facebook). Adres ma wersję (?v=), więc może długo leżeć w pamięci.
app.MapGet(PTScheduler.Web.Services.LinkPreviewService.ImagePath, async (HttpContext ctx, PTScheduler.Web.Services.LinkPreviewService previews) =>
{
    if (await previews.ImageAsync() is not { } jpeg) return Results.Redirect("/icons/icon-512.png");
    ctx.Response.Headers.CacheControl = ctx.Request.Query.ContainsKey("v") ? "public, max-age=604800" : "public, max-age=600";
    return Results.File(jpeg, "image/jpeg");
});

// „Zostaw kontakt” ze strony trenera. Anonimowy formularz: bez tokenu antiforgery (nie działa w imieniu zalogowanej osoby),
// za to z polem-pułapką i limitami. Z JavaScriptem odpowiada JSON-em, bez niego wraca na stronę z podziękowaniem.
app.MapPost("/api/kontakt", async (HttpContext ctx, PTScheduler.Application.Interfaces.ISiteLeadService leads,
    PTScheduler.Application.Interfaces.ISiteContentService site, PTScheduler.Web.Services.PublicDemoService demo,
    PTScheduler.Application.Interfaces.ISiteStatsService stats) =>
{
    var json = ctx.Request.Headers.Accept.ToString().Contains("application/json");
    IResult Answer(bool ok, string? message) => json
        ? Results.Json(new { ok, message }, statusCode: ok ? 200 : 400)
        : Results.Redirect($"/?kontakt={(ok ? "ok" : "blad")}#{PTScheduler.Application.Site.SiteLinks.LeadAnchor}");

    if (!ctx.Request.HasFormContentType || ctx.Request.ContentLength is > 16_384
        || ctx.Request.Headers["Sec-Fetch-Site"].ToString() == "cross-site") return Answer(false, "Nie udało się wysłać formularza.");
    var page = await site.GetAsync();
    if (!page.LeadForm) return Answer(false, "Ten formularz jest wyłączony.");
    // Demo oglądają obce osoby — nie zapisujemy tam niczyich danych.
    if (demo.IsOn) return Answer(true, "To wersja demo, więc nic nie zapisujemy. W Twojej aplikacji kontakt trafi prosto do „Dziś”.");

    var form = await ctx.Request.ReadFormAsync();
    var (planGoal, plan) = PTScheduler.Application.Site.GoalPlan.Read(page, form["plan"]);
    var result = await leads.SubmitAsync(new()
    {
        Name = form["imie"], Contact = form["kontakt"], Goal = form["cel"], Website = form["www"],
        Message = plan is null ? null : "Z pytania o cel: " + plan,
        PackageOfferId = int.TryParse(form["pakiet"], out var offer) ? offer : null,
        ClientIp = ctx.Connection.RemoteIpAddress?.ToString(),
        AppUrl = PTScheduler.Web.Services.AppUrls.PublicBase() ?? $"{ctx.Request.Scheme}://{ctx.Request.Host}"
    });
    if (result.Counted && planGoal is not null) stats.Count(PTScheduler.Application.Site.SiteStatKinds.Goal, planGoal);
    if (result.Counted)
        stats.Count(PTScheduler.Application.Site.SiteStatKinds.Contact,
            PTScheduler.Application.Site.SiteVisits.FromTag(form[PTScheduler.Application.Site.SiteVisits.Tag]) ?? PTScheduler.Application.Site.SiteVisits.Direct);
    return Answer(result.Ok, result.Error);
}).DisableAntiforgery();

app.MapGet("/db-error", (StartupHealth h, IHostEnvironment env) =>
    Results.Content(RenderDbErrorPage(h, env.IsDevelopment()), "text/html; charset=utf-8"));

// Manual retry — re-runs migrations + seed. On success flips the flag and redirects to /.
app.MapGet("/db-error/retry", async (StartupHealth h, IServiceProvider sp, ILogger<Program> log) =>
{
    // Ponowna inicjalizacja (migracje + seed) tylko, gdy baza faktycznie jest
    // niedostępna — wcześniej każdy mógł ją odpalać w kółko.
    if (h.DatabaseAvailable) return Results.Redirect("/");
    await TryInitializeDatabaseAsync(sp, h, log, isStartup: false);
    return h.DatabaseAvailable ? Results.Redirect("/") : Results.Redirect("/db-error");
});

// Backup download endpoint (konto techniczne — jak strona /admin/backup)
app.MapGet("/admin/backup/download", async (
    PTScheduler.Application.Interfaces.IBackupService backupService,
    HttpContext ctx) =>
{
    if (!ctx.User.IsInRole(PTScheduler.Domain.Constants.Roles.Root))
        return Results.Forbid();

    var data = await backupService.ExportAsync();
    return Results.File(data, "application/octet-stream",
        $"ptscheduler_backup_{StudioClock.Now:yyyyMMdd_HHmmss}.sql");
}).RequireAuthorization();

// Monthly client report (PDF) — Admin / Trainer / Subordinate
app.MapGet("/reports/client/{clientId:int}/monthly", async (
    int clientId,
    int year,
    int month,
    PTScheduler.Application.Interfaces.IClientReportService reportService,
    PTScheduler.Web.Services.EntitlementService entitlements,
    IDbContextFactory<ApplicationDbContext> dbFactory,
    HttpContext ctx) =>
{
    var u = ctx.User;
    if (!(u.IsInRole(PTScheduler.Domain.Constants.Roles.Admin)
       || u.IsInRole(PTScheduler.Domain.Constants.Roles.Trainer)
       || u.IsInRole(PTScheduler.Domain.Constants.Roles.Subordinate)))
        return Results.Forbid();

    if (!entitlements.IsAllowed("ClientReports"))
        return Results.StatusCode(403);

    if (year < 2000 || year > 2100 || month < 1 || month > 12)
        return Results.BadRequest("Nieprawidłowy rok lub miesiąc.");

    // Trener widzi raporty tylko swoich klientów (admin — wszystkich).
    if (!u.IsInRole(PTScheduler.Domain.Constants.Roles.Admin))
    {
        var userId = u.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier);
        await using var db = await dbFactory.CreateDbContextAsync();
        var owns = await db.Clients.AnyAsync(c => c.Id == clientId && c.TrainerUserId == userId);
        if (!owns) return Results.NotFound();
    }

    try
    {
        var (bytes, fileName) = await reportService.GenerateMonthlyReportAsync(clientId, year, month);
        return Results.File(bytes, "application/pdf", fileName);
    }
    catch (InvalidOperationException ex)
    {
        return Results.NotFound(ex.Message);
    }
}).RequireAuthorization();

// Plan treningowy w PDF (logo i kolory studia) — trener swoich planów, klient swoich, admin wszystkich.
// Przyciski w powiadomieniach push (service worker): podpisany token ważny 3 dni, tylko dla odbiorcy.
app.MapPost("/api/push/act", async (
    PushActRequest body,
    HttpContext ctx,
    PTScheduler.Application.Interfaces.IPushActionTokens tokens,
    PTScheduler.Application.Interfaces.IOffPackageService offPackage,
    PTScheduler.Application.Interfaces.IChatService chat,
    IDbContextFactory<ApplicationDbContext> dbFactory) =>
{
    var userId = ctx.User.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier);
    var t = string.IsNullOrEmpty(body?.Token) ? null : tokens.Read(body.Token);
    if (t is null || userId is null || t.UserId != userId)
        return Results.Json(new { ok = false, message = "Ten przycisk wygasł — otwórz aplikację.", url = "/dzis" });
    var isAdmin = ctx.User.IsInRole(PTScheduler.Domain.Constants.Roles.Admin);
    try
    {
        switch (t.Kind)
        {
            case "approve":
            {
                await using var db = await dbFactory.CreateDbContextAsync();
                var owner = await db.Sessions.Where(s => s.Id == t.TargetId).Select(s => s.TrainerUserId).FirstOrDefaultAsync();
                if (owner is null || (!isAdmin && owner != userId)) return Results.Json(new { ok = false, message = "Nie znaleziono wizyty.", url = "/sessions" });
                await offPackage.ApproveAsync(t.TargetId, userId);
                return Results.Json(new { ok = true, message = "Termin zaakceptowany — klient dostał potwierdzenie.", url = "/sessions" });
            }
            case "reply" when !string.IsNullOrWhiteSpace(t.Arg):
            {
                if (!await chat.CanAccessAsync(t.TargetId, userId, isAdmin)) return Results.Json(new { ok = false, message = "Brak dostępu do tej rozmowy.", url = "/chat" });
                var r = await chat.SendAsync(t.TargetId, userId, fromStaff: true, t.Arg);
                return Results.Json(new { ok = r.Ok, message = r.Ok ? $"Wysłano: „{t.Arg}”" : r.Error, url = $"/chat?client={t.TargetId}" });
            }
        }
    }
    catch (InvalidOperationException ex) { return Results.Json(new { ok = false, message = ex.Message, url = "/sessions" }); }
    return Results.Json(new { ok = false, message = "Nieznana akcja.", url = "/app" });
}).RequireAuthorization();

app.MapGet("/plans/{planId:int}/pdf", async (
    int planId,
    PTScheduler.Application.Interfaces.ITrainingPlanPdfService planPdf,
    PTScheduler.Web.Services.EntitlementService entitlements,
    IDbContextFactory<ApplicationDbContext> dbFactory,
    HttpContext ctx) =>
{
    if (!entitlements.IsAllowed("TrainingPlansEnabled")) return Results.StatusCode(403);
    var u = ctx.User;
    if (!u.IsInRole(PTScheduler.Domain.Constants.Roles.Admin))
    {
        var userId = u.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier);
        await using var db = await dbFactory.CreateDbContextAsync();
        var plan = await db.TrainingPlans.AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => new { p.TrainerUserId, p.ClientId, ClientTrainer = p.Client != null ? p.Client.TrainerUserId : null, ClientUser = p.Client != null ? p.Client.ApplicationUserId : null })
            .FirstOrDefaultAsync();
        var allowed = plan is not null && (
            ((u.IsInRole(PTScheduler.Domain.Constants.Roles.Trainer) || u.IsInRole(PTScheduler.Domain.Constants.Roles.Subordinate))
                && (plan.TrainerUserId == userId || plan.ClientTrainer == userId))
            || (u.IsInRole(PTScheduler.Domain.Constants.Roles.Client) && plan.ClientId is not null && plan.ClientUser == userId));
        if (!allowed) return Results.NotFound();
    }
    var pdf = await planPdf.GenerateAsync(planId);
    return pdf is { } f ? Results.File(f.Bytes, "application/pdf", f.FileName) : Results.NotFound();
}).RequireAuthorization();

// Zaproszenie od trenera dla obecnych klientów (/dolacz/{kod} — początek Id trenera): klient zakłada konto
// od razu u tego trenera i od razu aktywne (zaprosił go trener). Trener zapamiętany w ciasteczku na czas rejestracji.
app.MapGet("/dolacz/{code?}", async (string? code, UserManager<ApplicationUser> users, HttpContext ctx) =>
{
    var trainers = await users.GetUsersInRoleAsync(PTScheduler.Domain.Constants.Roles.Trainer);
    var c = (code ?? "").Trim();
    var match = c.Length >= 6 ? trainers.Where(t => t.Id.StartsWith(c, StringComparison.OrdinalIgnoreCase)).ToList()
        : trainers.Count == 1 ? trainers.ToList() : [];
    if (match.Count == 1)
        ctx.Response.Cookies.Append(PTScheduler.Web.Services.JoinLink.Cookie, match[0].Id, new CookieOptions
        {
            MaxAge = TimeSpan.FromDays(7), SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps, HttpOnly = true, IsEssential = true
        });
    return Results.Redirect("/Account/Register");
});

// Link polecający: zapamiętuje kod w ciasteczku na 30 dni i prowadzi na stronę trenera.
// Kod trafia do polecenia przy rejestracji albo rezerwacji pierwszej wizyty.
app.MapGet("/r/{code}", async (
    string code,
    PTScheduler.Application.Interfaces.IReferralService referrals,
    PTScheduler.Web.Services.EntitlementService entitlements,
    HttpContext ctx) =>
{
    if (entitlements.IsAllowed("ReferralProgram") && await referrals.IsValidCodeAsync(code))
    {
        ctx.Response.Cookies.Append("pt_ref", code.Trim().ToUpperInvariant(), new CookieOptions
        {
            MaxAge = TimeSpan.FromDays(30),
            SameSite = SameSiteMode.Lax,
            Secure = ctx.Request.IsHttps,
            HttpOnly = true,
            IsEssential = true
        });
    }
    return Results.Redirect($"/?{PTScheduler.Application.Site.SiteVisits.Tag}=polecenie");
});

// Bon podarunkowy w PDF: kupujący albo personel studia.
app.MapGet("/vouchers/{id:int}/pdf", async (
    int id,
    PTScheduler.Application.Interfaces.IGiftVoucherService vouchers,
    IDbContextFactory<ApplicationDbContext> dbFactory,
    HttpContext ctx) =>
{
    var u = ctx.User;
    var isStaff = u.IsInRole(PTScheduler.Domain.Constants.Roles.Admin) || u.IsInRole(PTScheduler.Domain.Constants.Roles.Trainer)
        || u.IsInRole(PTScheduler.Domain.Constants.Roles.Subordinate);
    if (!isStaff)
    {
        var userId = u.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier);
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await db.GiftVouchers.AnyAsync(v => v.Id == id && v.BuyerUserId == userId)) return Results.NotFound();
    }
    try
    {
        var (bytes, fileName) = await vouchers.GeneratePdfAsync(id);
        return Results.File(bytes, "application/pdf", fileName);
    }
    catch (InvalidOperationException) { return Results.NotFound(); }
}).RequireAuthorization();

// Zdjęcia sylwetki: pliki leżą w branding/_private (blokowanym dla plików statycznych),
// więc jedyna droga do nich to ten endpoint — tylko dla klienta, jego trenera i admina.
app.MapGet("/photos/{id:int}", async (
    int id,
    string? thumb,
    PTScheduler.Application.Interfaces.IProgressPhotoService photos,
    HttpContext ctx) =>
{
    var file = await photos.GetFileAsync(id, thumbnail: thumb is "1" or "true");
    if (file is null) return Results.NotFound();
    var userId = ctx.User.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? "";
    var isAdmin = ctx.User.IsInRole(PTScheduler.Domain.Constants.Roles.Admin);
    if (!await photos.CanAccessAsync(file.Value.ClientId, userId, isAdmin)) return Results.NotFound();

    ctx.Response.Headers.CacheControl = "private, max-age=86400";
    return Results.File(file.Value.Path, "image/webp");
}).RequireAuthorization();

// Subskrypcja kalendarza trenera (Google/Apple/Outlook): wszystkie wizyty w jednym pliku ICS.
// Bez logowania — kalendarze nie wysyłają ciasteczek — więc dostęp wyłącznie po sekretnym
// tokenie z TrainerConfig. Nowy token (Kalendarz → „W telefonie”) unieważnia stary link.
app.MapGet("/calendar/feed/{token}.ics", async (
    string token,
    ITrainerConfigService trainerConfig,
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IAppClock clock,
    IBrandingService branding) =>
{
    var trainerUserId = await trainerConfig.FindTrainerByCalendarFeedTokenAsync(token);
    if (trainerUserId is null) return Results.NotFound();

    await using var db = await dbFactory.CreateDbContextAsync();
    var from = clock.LocalNow.Date.AddDays(-60);
    var to = clock.LocalNow.Date.AddDays(366);
    var sessions = await db.Sessions.AsNoTracking()
        .Where(s => s.TrainerUserId == trainerUserId && s.StartTime >= from && s.StartTime < to)
        .Select(s => new
        {
            s.Id, s.StartTime, s.Status, s.MeetingUrl,
            TypeName = s.SessionType.Name, s.SessionType.DurationMinutes,
            s.Client.FirstName, s.Client.LastName, s.Client.Phone
        })
        .ToListAsync();

    string company;
    try { company = (await branding.GetAsync()).CompanyName ?? "Hantly"; }
    catch { company = "Hantly"; }

    var events = sessions.Select(s =>
    {
        var start = DateTime.SpecifyKind(clock.ToUtc(s.StartTime), DateTimeKind.Utc);
        var client = $"{s.FirstName} {s.LastName}".Trim();
        var cancelled = s.Status is PTScheduler.Domain.Enums.SessionStatus.Cancelled;
        var description = string.Join("\n", new[]
        {
            $"Klient: {client}",
            string.IsNullOrWhiteSpace(s.Phone) ? null : $"Telefon: {s.Phone}",
            string.IsNullOrWhiteSpace(s.MeetingUrl) ? null : $"Spotkanie online: {s.MeetingUrl}",
            s.Status == PTScheduler.Domain.Enums.SessionStatus.AwaitingPackage ? "Czeka na pakiet" : null
        }.Where(l => l is not null));
        return new CalendarLinks.FeedEvent(
            Uid: $"session-{s.Id}@{company.Replace(" ", "")}.ptscheduler",
            StartUtc: start,
            EndUtc: start.AddMinutes(s.DurationMinutes > 0 ? s.DurationMinutes : 60),
            Title: cancelled ? $"[Odwołana] {s.TypeName} — {client}" : $"{s.TypeName} — {client}",
            Description: description,
            Location: null,
            Url: s.MeetingUrl,
            Cancelled: cancelled);
    });

    var ics = CalendarLinks.BuildFeed($"{company} — wizyty", events);
    return Results.File(ics, "text/calendar; charset=utf-8");
});

// Kalendarz klienta (Moje konto → „Moje treningi w kalendarzu”): wizyty klienta w pliku ICS.
// Kalendarze nie wysyłają ciasteczek — dostęp po sekretnym tokenie; „Nowy link” unieważnia stary.
app.MapGet("/calendar/my/{token}.ics", async (
    string token,
    PTScheduler.Application.Interfaces.IAccountService accounts,
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IAppClock clock,
    IBrandingService branding) =>
{
    var userId = await accounts.FindUserByCalendarTokenAsync(token);
    if (userId is null) return Results.NotFound();

    await using var db = await dbFactory.CreateDbContextAsync();
    var from = clock.LocalNow.Date.AddDays(-60);
    var to = clock.LocalNow.Date.AddDays(366);
    var sessions = await db.Sessions.AsNoTracking()
        .Where(s => s.Client.ApplicationUserId == userId && s.StartTime >= from && s.StartTime < to)
        .Select(s => new { s.Id, s.StartTime, s.Status, s.MeetingUrl, s.TrainerUserId, TypeName = s.SessionType.Name, s.SessionType.DurationMinutes })
        .ToListAsync();
    var trainerIds = sessions.Select(s => s.TrainerUserId).Distinct().ToList();
    var trainers = await db.Users.AsNoTracking().Where(u => trainerIds.Contains(u.Id))
        .ToDictionaryAsync(u => u.Id, u => (u.FirstName + " " + u.LastName).Trim());

    string company;
    try { company = (await branding.GetAsync()).CompanyName ?? "Hantly"; }
    catch { company = "Hantly"; }

    var events = sessions.Select(s =>
    {
        var start = DateTime.SpecifyKind(clock.ToUtc(s.StartTime), DateTimeKind.Utc);
        var cancelled = s.Status is PTScheduler.Domain.Enums.SessionStatus.Cancelled;
        var trainer = trainers.GetValueOrDefault(s.TrainerUserId);
        var description = string.Join("\n", new[]
        {
            string.IsNullOrWhiteSpace(trainer) ? null : $"Trener: {trainer}",
            string.IsNullOrWhiteSpace(s.MeetingUrl) ? null : $"Spotkanie online: {s.MeetingUrl}",
            s.Status == PTScheduler.Domain.Enums.SessionStatus.AwaitingPackage ? "Czeka na opłacenie pakietu" : null
        }.Where(l => l is not null));
        return new CalendarLinks.FeedEvent(
            Uid: $"my-session-{s.Id}@{company.Replace(" ", "")}.ptscheduler",
            StartUtc: start,
            EndUtc: start.AddMinutes(s.DurationMinutes > 0 ? s.DurationMinutes : 60),
            Title: cancelled ? $"[Odwołany] {s.TypeName} — {company}" : $"{s.TypeName} — {company}",
            Description: description,
            Location: null,
            Url: s.MeetingUrl,
            Cancelled: cancelled);
    });

    var ics = CalendarLinks.BuildFeed($"{company} — moje treningi", events);
    return Results.File(ics, "text/calendar; charset=utf-8");
});

// Zdjęcia profilowe (prywatny katalog). Tylko dla zalogowanych — Id użytkownika to GUID.
app.MapGet("/avatars/{userId}.webp", (string userId, HttpContext ctx, PTScheduler.Application.Interfaces.IAccountService accounts) =>
{
    var path = accounts.AvatarFilePath(userId);
    if (path is null) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "private, max-age=604800"; // adres zmienia się (?v=) przy nowym zdjęciu
    return Results.File(path, "image/webp");
}).RequireAuthorization();

// Dynamic PWA manifest — reads branding from DB so name/theme follow admin settings.
// Served as application/manifest+json; browsers prefer .webmanifest over .json.
app.MapGet("/manifest.webmanifest", async (HttpContext ctx, IWebHostEnvironment env, PTScheduler.Application.Interfaces.IBrandingService branding) =>
{
    AppBrandingDto? b = null;
    try { b = await branding.GetAsync(); } catch { /* DB down — use safe defaults */ }

    var name      = b?.CompanyName ?? "Hantly";
    var short_    = string.IsNullOrWhiteSpace(b?.PwaShortName) ? name : b.PwaShortName;
    var customIcon = b?.PwaIconPath;

    // Custom icon goes first (browser picks the best-fit); fall back to built-in set.
    var defaultIcons = new object[]
    {
        new { src = "/icons/icon-72.png",  sizes = "72x72",   type = "image/png" },
        new { src = "/icons/icon-96.png",  sizes = "96x96",   type = "image/png" },
        new { src = "/icons/icon-128.png", sizes = "128x128", type = "image/png" },
        new { src = "/icons/icon-144.png", sizes = "144x144", type = "image/png" },
        new { src = "/icons/icon-152.png", sizes = "152x152", type = "image/png" },
        new { src = "/icons/icon-192.png", sizes = "192x192", type = "image/png" },
        new { src = "/icons/icon-384.png", sizes = "384x384", type = "image/png" },
        new { src = "/icons/icon-512.png", sizes = "512x512", type = "image/png" },
        new { src = "/icons/icon-512-maskable.png", sizes = "512x512", type = "image/png", purpose = "maskable" },
    };
    // Własna ikona: przy wgraniu przeskalowana do prawdziwych 512×512 i 192×192 (pwa-icon.png + pwa-icon-192.png),
    // więc deklarujemy dokładne rozmiary — inaczej Chrome potrafi uznać aplikację za nieinstalowalną.
    // SVG deklarujemy jako „any”, a rastrowe ikony zapasowe zostają dla wymogów instalacji.
    object[] icons;
    if (string.IsNullOrEmpty(customIcon))
        icons = defaultIcons;
    else if (customIcon.EndsWith("/pwa-icon.png", StringComparison.OrdinalIgnoreCase)
             && File.Exists(Path.Combine(env.WebRootPath, "branding", "pwa-icon-192.png")))
        icons =
        [
            new { src = "/branding/pwa-icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
            new { src = customIcon, sizes = "512x512", type = "image/png", purpose = "any" },
            new { src = "/icons/icon-512-maskable.png", sizes = "512x512", type = "image/png", purpose = "maskable" }
        ];
    else if (customIcon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        icons = [ new { src = customIcon, sizes = "any", type = "image/svg+xml", purpose = "any" }, ..defaultIcons ];
    else
        icons = defaultIcons; // stary plik w nieznanym rozmiarze — wgraj ikonę ponownie, żeby jej użyć

    var shortcutIcon = string.IsNullOrEmpty(customIcon) ? "/icons/icon-96.png" : customIcon;

    var manifest = new
    {
        id     = "/",
        name,
        short_name = short_,
        description = "System rezerwacji dla trenera personalnego",
        lang    = "pl",
        start_url = "/app",
        scope   = "/",
        display = "standalone",
        // Tło ekranu startowego i paski systemowe jasne jak aplikacja (w trybie ciemnym kolor ustawia strona przez meta theme-color).
        background_color = "#ffffff",
        theme_color = "#ffffff",
        orientation = "any",
        prefer_related_applications = false,
        // Pozwala stronie sprawdzić (getInstalledRelatedApps), że aplikacja jest już zainstalowana — wtedy nie namawiamy ponownie.
        related_applications = new[] { new { platform = "webapp", url = $"{ctx.Request.Scheme}://{ctx.Request.Host}/manifest.webmanifest" } },
        icons,
        shortcuts = new object[]
        {
            new { name = "Kalendarz", short_name = "Kalendarz", url = "/calendar",
                  icons = new[]{ new { src = shortcutIcon, sizes = "96x96" } } },
            new { name = "Wizyty",    short_name = "Wizyty",    url = "/sessions",
                  icons = new[]{ new { src = shortcutIcon, sizes = "96x96" } } },
            new { name = "Klienci",   short_name = "Klienci",   url = "/clients",
                  icons = new[]{ new { src = shortcutIcon, sizes = "96x96" } } },
        }
    };
    return Results.Json(manifest, contentType: "application/manifest+json");
});

// Pliki ustawień (JSON) i katalog prywatny leżą na wolumenie branding, ale nie mogą
// być serwowane statycznie — trzymały m.in. klucz Bunny i token Google.
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    if (path.StartsWith("/branding/", StringComparison.OrdinalIgnoreCase)
        && (path.Contains("/" + PTScheduler.Infrastructure.Services.PrivateStorage.DirectoryName, StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
    {
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});

// Licznik strony trenera (bez ciasteczek i bez adresów IP): wejścia gości na stronę główną i do rezerwacji.
app.Use(async (ctx, next) =>
{
    await next();
    PTScheduler.Web.Services.SiteVisitCounter.Record(ctx);
});

// MapStaticAssets handles build-time assets with fingerprinting/caching;
// UseStaticFiles is a fallback for runtime-uploaded files (branding logos, icons).
app.UseStaticFiles();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapAdditionalIdentityEndpoints();

app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
app.MapGet("/health", TrainerReady);
app.MapGet("/health/ready", TrainerReady);

static async Task<IResult> TrainerReady(StartupHealth h, IDbContextFactory<ApplicationDbContext> factory, CancellationToken ct)
{
    var ready = false;
    if (h.DatabaseAvailable)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await using var db = await factory.CreateDbContextAsync(timeout.Token);
            ready = await db.Database.CanConnectAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }
    return Results.Json(new
    {
        status = ready ? "healthy" : "degraded",
        database = ready,
        timestamp = DateTime.UtcNow
    }, statusCode: ready ? 200 : 503);
}

// Wejście prosto po publikacji aplikacji w Portalu: jednorazowy token (ważny 30 minut) loguje
// właściciela bez wpisywania hasła, które przed chwilą ustawił w kreatorze.
// „Zarządzaj subskrypcją” (Zarządzanie → Plan): Portal tworzy link do portalu klienta Stripe —
// karta, faktury, roczne rozliczenie, anulowanie. Tylko administrator studia.
app.MapGet("/admin/subscription", async (HttpContext ctx) =>
{
    var portalUrl = Environment.GetEnvironmentVariable("PORTAL_URL");
    var slug = Environment.GetEnvironmentVariable("TENANT_SLUG");
    var secret = Environment.GetEnvironmentVariable("TENANT_INTERNAL_SECRET");
    if (string.IsNullOrEmpty(portalUrl) || string.IsNullOrEmpty(slug) || string.IsNullOrEmpty(secret))
        return Results.Redirect("/admin/upgrade");
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{portalUrl.TrimEnd('/')}/api/internal/tenants/{Uri.EscapeDataString(slug)}/billing/portal")
        {
            Content = JsonContent.Create(new { returnUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}/admin/upgrade" })
        };
        req.Headers.Add("X-Internal-Secret", secret);
        using var resp = await http.SendAsync(req);
        var body = await resp.Content.ReadFromJsonAsync<Dictionary<string, string?>>();
        if (resp.IsSuccessStatusCode && body?.GetValueOrDefault("url") is { Length: > 0 } url) return Results.Redirect(url);
    }
    catch (Exception ex) { app.Logger.LogWarning(ex, "Nie udało się otworzyć portalu subskrypcji."); }
    return Results.Redirect("/admin/upgrade?subskrypcja=blad");
}).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Roles = PTScheduler.Domain.Constants.Roles.Admin });

app.MapGet("/account/welcome",
    async (string? token, ISetupService setup, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn) =>
{
    var ownerId = await setup.RedeemWelcomeTokenAsync(token);
    var owner = ownerId is null ? null : await users.FindByIdAsync(ownerId);
    if (owner is null) return Results.Redirect("/Account/Login?witaj=1");
    // Starsze instalacje z osobnym profilem trenera: od razu na ten profil (tam są godziny i zapisy),
    // „Wróć” prowadzi na konto administratora — tak samo jak przy ręcznym przełączeniu konta.
    var trainerId = await setup.GetTrainerProfileIdAsync();
    var trainer = trainerId is null || trainerId == owner.Id ? null : await users.FindByIdAsync(trainerId);
    // Jedno konto („pracuję sam”): właściciel jest też trenerem — zwykłe logowanie, bez paska przełączenia.
    if (trainer is not null)
        await signIn.SignInWithClaimsAsync(trainer, isPersistent: true,
            [new Claim(PTScheduler.Web.Services.AccountSwitchService.OriginalUserClaim, owner.Id)]);
    else
        await signIn.SignInAsync(owner, isPersistent: true);
    // Najpierw krótkie „Pierwsze ustawienia” (poczta do klientów, co jeszcze na start) — każdy krok można pominąć.
    return Results.Redirect("/witaj");
});

// Internal endpoint for the portal to push a new entitlements JSON without
// restarting the container. Protected by a shared secret env var
// TENANT_INTERNAL_SECRET — the portal sends it in the X-Internal-Secret header.
app.MapPost("/internal/entitlements/reload",
    async (HttpContext ctx, PTScheduler.Web.Services.EntitlementService svc, PTScheduler.Web.Services.PlanCatalogSyncService catalog) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();

    using var reader = new StreamReader(ctx.Request.Body);
    var json = await reader.ReadToEndAsync();
    svc.ReplaceFromJson(json);
    // Zmiana w panelu planów — cennik („Ulepsz plan”, kłódki) odświeżamy od razu, nie za 30 minut.
    _ = catalog.RefreshAsync();
    return Results.Ok(new { plan = svc.Current.Name });
});

// Garmin (przez Portal): potwierdzenie połączenia / odłączenia klienta i dane z zegarka (push z Garmina).
app.MapPost("/internal/garmin/link", async (HttpContext ctx, PTScheduler.Web.Services.WearableService wearables) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    using var doc = await System.Text.Json.JsonDocument.ParseAsync(ctx.Request.Body);
    var r = doc.RootElement;
    if (!r.TryGetProperty("clientId", out var cid) || !cid.TryGetInt32(out var clientId)) return Results.BadRequest();
    var connected = r.TryGetProperty("connected", out var c) && c.ValueKind == System.Text.Json.JsonValueKind.True;
    await wearables.SetLinkAsync(clientId, connected, r.TryGetProperty("deviceName", out var d) ? d.GetString() : null);
    return Results.Ok();
});
app.MapPost("/internal/garmin/data", async (HttpContext ctx, PTScheduler.Web.Services.WearableService wearables, PTScheduler.Web.Services.EntitlementService ent,
    PTScheduler.Web.Services.WearableInsightsService insights) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    // Plan bez „Zegarków klientów” (albo Garmin wyłączony w Portalu) — danych nie zapisujemy.
    if (!ent.IsAllowed("Wearables")) return Results.Ok(new { saved = 0 });
    using var doc = await System.Text.Json.JsonDocument.ParseAsync(ctx.Request.Body);
    var r = doc.RootElement;
    if (!r.TryGetProperty("clientId", out var cid) || !cid.TryGetInt32(out var clientId)
        || !r.TryGetProperty("kind", out var k) || !r.TryGetProperty("records", out var records)) return Results.BadRequest();
    var kind = k.GetString() ?? "";
    var saved = await wearables.IngestAsync(clientId, kind, records);
    // Trening dopięty do wizyty → klient dostaje podsumowanie (gdy studio to włączyło).
    if (kind == "activities" && saved > 0) await insights.NotifySessionSummariesAsync(clientId);
    return Results.Ok(new { saved });
});

// Dane testowe (scenariusze „kilka miesięcy pracy”) — tylko z Portalu, który pozwala na to wyłącznie kontom testowym.
// W aplikacji trenera nie ma do tego przycisku; bez sekretu instancji endpoint „nie istnieje” (404).
app.MapGet("/internal/demo", (HttpContext ctx, PTScheduler.Web.Services.DemoScenarioService demo, PTScheduler.Web.Services.EntitlementService ent,
    PTScheduler.Web.Services.PublicDemoService publicDemo) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    var s = demo.GetStatus();
    return Results.Json(new
    {
        loaded = s.Loaded, scenario = s.Scenario, scenarioName = s.ScenarioName, loadedAt = s.LoadedAt, counts = s.Counts, plan = ent.Current.Name,
        publicDemo = publicDemo.IsOn,
        scenarios = PTScheduler.Application.Demo.DemoScenarios.All.Select(x => new { key = x.Key, name = x.Name, description = x.Description, months = x.Months, clients = x.Clients })
    });
});
app.MapPost("/internal/demo/load", async (HttpContext ctx, PTScheduler.Web.Services.DemoScenarioService demo, string scenario, int? seed) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    var r = await demo.LoadAsync(scenario, seed, ctx.RequestAborted);
    return Results.Json(new { ok = r.Ok, message = r.Message, counts = r.Counts, skipped = r.Skipped, logins = r.Logins }, statusCode: r.Ok ? 200 : 409);
});
// Publiczne demo: Portal włącza tryb pokazowy (blokady wysyłki, płatności i części stron, baner) na koncie testowym.
app.MapPost("/internal/demo/mode", (HttpContext ctx, PTScheduler.Web.Services.PublicDemoService publicDemo,
    PTScheduler.Web.Services.DemoScenarioService demo, bool on, string? registerUrl) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    publicDemo.Set(on, registerUrl);
    var (trainer, client) = demo.GetDemoAccounts();
    return Results.Json(new { ok = true, on = publicDemo.IsOn, trainer = trainer is not null, client = client is not null });
});

// Stan zapisów na hantly.pl (zamknięte do kiedy, lista, promocja) — z niego baner demo wie, do czego zapraszać.
app.MapPost("/internal/demo/launch", async (HttpContext ctx, PTScheduler.Web.Services.PublicDemoService publicDemo) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    var launch = await ctx.Request.ReadFromJsonAsync<PTScheduler.Domain.Rules.DemoLaunch>();
    if (launch is null) return Results.BadRequest();
    publicDemo.SetLaunch(launch with { Offer = launch.Offer is { Length: > 160 } long_ ? long_[..160] : launch.Offer });
    return Results.Json(new { ok = true });
});

// Wejście gościa publicznego demo z hantly.pl: jednorazowy token od Portalu (jak /sso/portal, ale wyłącznie
// cele „demo-trainer” / „demo-client” i tylko w trybie demo). Gość trafia na konto trenera albo klienta ze scenariusza.
app.MapGet("/demo/start", async (HttpContext ctx, string? t, string? src,
    Microsoft.Extensions.Caching.Memory.IMemoryCache cache, PTScheduler.Web.Services.PublicDemoService publicDemo,
    PTScheduler.Web.Services.DemoScenarioService demo,
    UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, ILogger<Program> log) =>
{
    var secret = Environment.GetEnvironmentVariable("TENANT_INTERNAL_SECRET");
    var slug = Environment.GetEnvironmentVariable("TENANT_SLUG");
    if (!publicDemo.IsOn || string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(slug)) return Results.Redirect("/");

    var sso = PTScheduler.Application.Security.PortalSsoToken.Validate(t ?? "", secret, slug, DateTimeOffset.UtcNow);
    if (sso is null || !PTScheduler.Application.Security.PortalSsoToken.IsDemoTarget(sso.Target) || cache.TryGetValue("sso:" + sso.Nonce, out _))
    {
        // Stary albo już użyty link (np. z historii): po nowe wejście na hantly.pl, w tym samym widoku.
        log.LogInformation("Odrzucono wejście do demo (token nieważny, wygasły albo użyty).");
        var again = publicDemo.RegisterUrl.Replace("/register", "/demo");
        return Results.Redirect(PTScheduler.Domain.Rules.PublicDemoRules.WithSource(
            sso?.Target == PTScheduler.Application.Security.PortalSsoToken.DemoClient ? again + "?jako=klient" : again, src));
    }
    Microsoft.Extensions.Caching.Memory.CacheExtensions.Set(cache, "sso:" + sso.Nonce, true, TimeSpan.FromSeconds(PTScheduler.Application.Security.PortalSsoToken.MaxLifetimeSeconds * 2));

    var asClient = sso.Target == PTScheduler.Application.Security.PortalSsoToken.DemoClient;
    var (trainerId, clientId) = demo.GetDemoAccounts();
    var user = await userManager.FindByIdAsync((asClient ? clientId : trainerId) ?? "");
    // Starszy scenariusz bez zapisanych kont: pierwszy trener / pierwszy klient.
    user ??= (await userManager.GetUsersInRoleAsync(asClient ? PTScheduler.Domain.Constants.Roles.Client : PTScheduler.Domain.Constants.Roles.Trainer))
        .OrderBy(u => u.Email).FirstOrDefault();
    if (user is null) return Results.Redirect("/");

    await signInManager.SignOutAsync();
    await signInManager.SignInAsync(user, isPersistent: false);
    return Results.Redirect(PTScheduler.Domain.Rules.PublicDemoRules.WithSource(asClient ? "/app" : "/dzis", src));
}).AllowAnonymous();

// „Ustawienia fabryczne” konta testowego: wygląd pokazowy z Portalu (nazwa, kolory, logo, ikona, tło logowania, strona).
app.MapPost("/internal/demo/showcase", async (HttpContext ctx, PTScheduler.Web.Services.ShowcaseService showcase) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    var dto = await ctx.Request.ReadFromJsonAsync<PTScheduler.Application.Demo.ShowcaseDto>();
    if (dto is null) return Results.BadRequest();
    var (ok, message) = await showcase.ApplyAsync(dto);
    return Results.Json(new { ok, message }, statusCode: ok ? 200 : 400);
});

app.MapPost("/internal/demo/clear", async (HttpContext ctx, PTScheduler.Web.Services.DemoScenarioService demo) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    var r = await demo.ClearAsync();
    return Results.Json(new { ok = r.Ok, message = r.Message, counts = r.Counts }, statusCode: r.Ok ? 200 : 409);
});

// Dane z kreatora rejestracji w Portalu: konto właściciela (gotowy skrót hasła), kolor,
// strona główna z szablonu i oferta. Trener nie przechodzi już /setup drugi raz.
app.MapPost("/internal/setup/bootstrap",
    async (HttpContext ctx, ISetupService setup) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();
    var dto = await ctx.Request.ReadFromJsonAsync<SetupBootstrapDto>();
    if (dto is null) return Results.BadRequest();
    try
    {
        var result = await setup.BootstrapAsync(dto);
        return Results.Json(new { completed = result.Completed, message = result.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Json(new { completed = false, message = ex.Message }, statusCode: 409);
    }
});

// Wejście administratora Portalu (Hantly) jednym kliknięciem: Portal podpisuje krótki, jednorazowy
// token sekretem tej instancji. Logujemy konto techniczne (Root) albo — z przełączeniem — właściciela
// studia; dalej działa zwykłe przełączanie kont. Każde wejście trafia do historii zmian.
app.MapGet("/sso/portal", async (HttpContext ctx, string? t,
    Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
    UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager,
    IAuditLogService audit, ILogger<Program> log) =>
{
    var secret = Environment.GetEnvironmentVariable("TENANT_INTERNAL_SECRET");
    var slug = Environment.GetEnvironmentVariable("TENANT_SLUG");
    if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(slug)) return Results.NotFound();

    var sso = PTScheduler.Application.Security.PortalSsoToken.Validate(t ?? "", secret, slug, DateTimeOffset.UtcNow);
    // Każdy token tylko raz — ponowne otwarcie tego samego linku (historia, podgląd w komunikatorze) nic nie da.
    // Token gościa demo nie otwiera konta technicznego ani właściciela.
    if (sso is null || PTScheduler.Application.Security.PortalSsoToken.IsDemoTarget(sso.Target) || cache.TryGetValue("sso:" + sso.Nonce, out _))
    {
        log.LogWarning("Odrzucono wejście z Portalu (token nieważny, wygasły albo użyty) z {Ip}.", ctx.Connection.RemoteIpAddress);
        return Results.Redirect("/Account/Login?sso=expired");
    }
    Microsoft.Extensions.Caching.Memory.CacheExtensions.Set(cache, "sso:" + sso.Nonce, true, TimeSpan.FromSeconds(PTScheduler.Application.Security.PortalSsoToken.MaxLifetimeSeconds * 2));

    var roots = await userManager.GetUsersInRoleAsync(PTScheduler.Domain.Constants.Roles.Root);
    var root = roots.OrderBy(u => u.Email).FirstOrDefault();
    if (root is null) return Results.Redirect("/Account/Login?sso=noroot");

    var portalClaim = new Claim(AccountSwitchService.PortalAdminClaim, sso.AdminEmail);
    ApplicationUser target = root;
    if (sso.Target == "owner")
    {
        var owner = (await userManager.GetUsersInRoleAsync(PTScheduler.Domain.Constants.Roles.Admin))
            .Where(u => roots.All(r => r.Id != u.Id)).OrderBy(u => u.Email).FirstOrDefault();
        if (owner is not null) target = owner;
    }
    await signInManager.SignOutAsync();
    if (target.Id == root.Id)
        await signInManager.SignInWithClaimsAsync(root, isPersistent: false, [portalClaim]);
    else
        await signInManager.SignInWithClaimsAsync(target, isPersistent: false, [new Claim(AccountSwitchService.OriginalUserClaim, root.Id), portalClaim]);

    try
    {
        await audit.LogAsync(root.Id, root.Email ?? "", PTScheduler.Domain.Constants.Roles.Root, "PortalSso", "User", target.Id,
            $"Wejście z Portalu Hantly: {sso.AdminEmail}{(target.Id == root.Id ? "" : $" — jako {target.Email}")}", PTScheduler.Domain.Enums.AuditSeverity.Warning);
    }
    catch (Exception ex) { log.LogWarning(ex, "Nie udało się zapisać wejścia z Portalu w historii zmian."); }
    return Results.Redirect("/app"); // pulpit (strona główna „/” to publiczna strona trenera)
});

// Krótki link z SMS-a lub wiadomości (np. zaproszenie na wolne okienko): liczymy kliknięcie i przekierowujemy
// wyłącznie na ścieżkę w tej aplikacji. Wygasły albo nieznany — strona główna.
app.MapGet("/l/{code}", async (string code, IDbContextFactory<ApplicationDbContext> dbFactory) =>
{
    if (code.Length is < 4 or > 16) return Results.Redirect("/");
    await using var db = await dbFactory.CreateDbContextAsync();
    var link = await db.ShortLinks.FirstOrDefaultAsync(l => l.Code == code);
    if (link is null || (link.ExpiresAt is { } exp && exp < DateTime.UtcNow) || !PTScheduler.Application.Messaging.ShortLinks.IsSafeTarget(link.TargetPath))
        return Results.Redirect("/");
    link.Clicks++;
    link.LastClickAt = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return Results.Redirect(link.TargetPath);
}).AllowAnonymous();

// „Paczka dla księgowej”: link z e-maila (podpisany, ważny 14 dni) — ZIP z CSV i PDF bez logowania.
app.MapGet("/ksiegowa/{token}", async (string token, PTScheduler.Web.Services.AccountantPackService packs) =>
{
    if (token.Length > 2000 || !packs.TryReadLink(token, out var year, out var month, out var trainer))
        return Results.Content("<!doctype html><meta charset=utf-8><title>Link wygasł</title><p style='font-family:sans-serif;padding:2rem'>Ten link wygasł albo jest niepoprawny. Poproś o nowe zestawienie.</p>", "text/html; charset=utf-8", statusCode: 410);
    var pack = await packs.BuildAsync(year, month, trainer);
    return Results.File(packs.Zip(pack), "application/zip", $"{pack.FileStem}.zip");
}).AllowAnonymous();

app.MapGet("/internal/metrics",
    async (HttpContext ctx, IDbContextFactory<ApplicationDbContext> dbFactory,
        PTScheduler.Application.Interfaces.IEmailService email, PTScheduler.Application.Interfaces.IEmailSettingsService emailSettings,
        PTScheduler.Application.Interfaces.IAppClock clock) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();

    await using var db = dbFactory.CreateDbContext();
    var clientsCount = await db.Clients.CountAsync();
    var activeClients = await db.Clients.CountAsync(c => c.Status == PTScheduler.Domain.Enums.ClientStatus.Active);
    var sessionsTotal = await db.Sessions.CountAsync();
    var sessionsThisMonth = await db.Sessions.CountAsync(s =>
        s.StartTime >= new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1));
    var packagesActive = await db.SessionPackages.CountAsync(p =>
        p.Status == PTScheduler.Domain.Enums.PackageStatus.Active);
    var ordersTotal = await db.Orders.CountAsync();
    var revenue = await db.Orders
        .Where(o => o.Status == PTScheduler.Domain.Enums.OrderStatus.Paid)
        .SumAsync(o => (decimal?)o.Amount) ?? 0;
    var mailSettings = await emailSettings.GetAsync();

    // Aktywność do analiz Leo w Portalu — same sumy, żadnych danych klientów. Wizyty liczone w czasie lokalnym (jak w kalendarzu).
    var localNow = clock.LocalNow;
    var weekAgo = localNow.AddDays(-7);
    var monthAgo = localNow.AddDays(-30);
    var utcMonthAgo = DateTime.UtcNow.AddDays(-30);
    var lastWeek = await db.Sessions.Where(s => s.StartTime >= weekAgo && s.StartTime < localNow)
        .GroupBy(s => s.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
    int Week(PTScheduler.Domain.Enums.SessionStatus st) => lastWeek.FirstOrDefault(x => x.Key == st)?.Count ?? 0;
    var activeClients30 = await db.Sessions.Where(s => s.StartTime >= monthAgo && s.StartTime < localNow
            && s.Status == PTScheduler.Domain.Enums.SessionStatus.Completed)
        .Select(s => s.ClientId).Distinct().CountAsync();
    var upcoming7 = await db.Sessions.CountAsync(s => s.StartTime >= localNow && s.StartTime < localNow.AddDays(7)
        && (s.Status == PTScheduler.Domain.Enums.SessionStatus.Scheduled || s.Status == PTScheduler.Domain.Enums.SessionStatus.AwaitingPackage));
    var revenue30 = await db.Orders.Where(o => o.Status == PTScheduler.Domain.Enums.OrderStatus.Paid && (o.PaidAt ?? o.CreatedAt) >= utcMonthAgo)
        .SumAsync(o => (decimal?)o.Amount) ?? 0;
    var fromDay = DateOnly.FromDateTime(monthAgo);
    var workouts30 = await db.WorkoutLogs.Where(l => l.WorkoutDate >= fromDay).Select(l => new { l.ClientId, l.WorkoutDate }).Distinct().CountAsync();
    var messages30 = await db.ChatMessages.CountAsync(m => m.SentAt >= utcMonthAgo);
    var plans = await db.TrainingPlans.CountAsync(p => !p.IsArchived && !p.IsTemplate);

    return Results.Json(new
    {
        clients = clientsCount,
        activeClients,
        sessionsTotal,
        sessionsThisMonth,
        packagesActive,
        ordersTotal,
        revenue,
        // Poczta: „platform” (serwer platformy), „own” (własna skrzynka trenera), „none”; przy awarii własnej — od kiedy i co.
        mailMode = await email.GetDeliveryModeAsync(),
        mailOwnErrorAt = mailSettings.OwnFailing(DateTime.UtcNow) ? mailSettings.LastErrorAt : null,
        mailOwnError = mailSettings.OwnFailing(DateTime.UtcNow) ? mailSettings.LastError : null,
        mailFallbacks = mailSettings.FallbackCount,
        activeClients30,
        sessions7 = Week(PTScheduler.Domain.Enums.SessionStatus.Completed) + Week(PTScheduler.Domain.Enums.SessionStatus.Scheduled),
        cancelled7 = Week(PTScheduler.Domain.Enums.SessionStatus.Cancelled),
        noShow7 = Week(PTScheduler.Domain.Enums.SessionStatus.NoShow),
        upcoming7,
        revenue30,
        workouts30,
        messages30,
        plans,
        timestamp = DateTime.UtcNow.ToString("o")
    });
});

app.MapGet("/internal/admin-info",
    async (HttpContext ctx, UserManager<ApplicationUser> userManager) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();

    var admin = await FindManagedAdminAsync(userManager, ctx.Request.Query["account"]);
    if (admin is null) return Results.Json(new { found = false });

    return Results.Json(new
    {
        found = true,
        isRoot = await userManager.IsInRoleAsync(admin, PTScheduler.Domain.Constants.Roles.Root),
        email = admin.Email,
        firstName = admin.FirstName,
        lastName = admin.LastName,
        emailConfirmed = admin.EmailConfirmed,
        lockoutEnd = admin.LockoutEnd?.ToString("o")
    });
});

app.MapPost("/internal/admin-reset",
    async (HttpContext ctx, UserManager<ApplicationUser> userManager) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();

    using var reader = new StreamReader(ctx.Request.Body);
    var body = await reader.ReadToEndAsync();
    using var doc = System.Text.Json.JsonDocument.Parse(body);
    var root = doc.RootElement;

    var newPassword = root.TryGetProperty("password", out var p) ? p.GetString() : null;
    var newEmail = root.TryGetProperty("email", out var e) ? e.GetString() : null;
    var account = root.TryGetProperty("account", out var a) ? a.GetString() : null;

    var admin = await FindManagedAdminAsync(userManager, account);
    if (admin is null) return Results.Json(new { success = false, error = "Brak konta admin" });

    if (!string.IsNullOrWhiteSpace(newEmail) && newEmail != admin.Email)
    {
        admin.Email = newEmail;
        admin.NormalizedEmail = newEmail.ToUpperInvariant();
        admin.UserName = newEmail;
        admin.NormalizedUserName = newEmail.ToUpperInvariant();
        var emailResult = await userManager.UpdateAsync(admin);
        if (!emailResult.Succeeded)
            return Results.Json(new { success = false, error = string.Join(", ", emailResult.Errors.Select(x => x.Description)) });
    }

    if (!string.IsNullOrWhiteSpace(newPassword))
    {
        var token = await userManager.GeneratePasswordResetTokenAsync(admin);
        var passResult = await userManager.ResetPasswordAsync(admin, token, newPassword);
        if (!passResult.Succeeded)
            return Results.Json(new { success = false, error = string.Join(", ", passResult.Errors.Select(x => x.Description)) });
        // Hasło nadane z Portalu zna operator platformy — trener ustawi własne po zalogowaniu.
        admin.MustChangePassword = true;
        await userManager.UpdateAsync(admin);
    }

    if (admin.LockoutEnd is not null)
    {
        await userManager.SetLockoutEndDateAsync(admin, null);
        await userManager.ResetAccessFailedCountAsync(admin);
    }

    return Results.Json(new { success = true, email = admin.Email });
});

app.MapGet("/internal/last-activity",
    async (HttpContext ctx, IDbContextFactory<ApplicationDbContext> dbFactory) =>
{
    if (!InternalSecretMatches(ctx)) return Results.NotFound();

    await using var db = dbFactory.CreateDbContext();
    var lastSession = await db.Sessions
        .OrderByDescending(s => s.CreatedAt)
        .Select(s => s.CreatedAt)
        .FirstOrDefaultAsync();
    var lastClient = await db.Clients
        .OrderByDescending(c => c.CreatedAt)
        .Select(c => c.CreatedAt)
        .FirstOrDefaultAsync();
    var lastOrder = await db.Orders
        .OrderByDescending(o => o.CreatedAt)
        .Select(o => o.CreatedAt)
        .FirstOrDefaultAsync();

    var dates = new[] { lastSession, lastClient, lastOrder }
        .Where(d => d != default)
        .ToList();

    return Results.Json(new
    {
        lastActivity = dates.Count > 0 ? dates.Max().ToString("o") : null as string,
        lastSession = lastSession != default ? lastSession.ToString("o") : null,
        lastClient = lastClient != default ? lastClient.ToString("o") : null,
        lastOrder = lastOrder != default ? lastOrder.ToString("o") : null,
        timestamp = DateTime.UtcNow.ToString("o")
    });
});

// Google Meet OAuth callback — exchanges the authorization code for a refresh token.
// Wymaga zalogowanego admina/trenera i jednorazowego „state” wygenerowanego w panelu —
// bez tego każdy mógł podpiąć tu własne konto Google i przejąć linki do spotkań.
app.MapGet("/api/google-meet/callback", async (HttpContext ctx, PTScheduler.Application.Interfaces.IGoogleMeetService meet) =>
{
    var code = ctx.Request.Query["code"].ToString();
    var state = ctx.Request.Query["state"].ToString();
    if (string.IsNullOrEmpty(code))
        return Results.Redirect("/admin/google-meet?meet=error&msg=" + Uri.EscapeDataString("Google nie przekazał kodu autoryzacji."));

    var (ok, error) = await meet.ExchangeCodeAsync(code, state);
    return ok
        ? Results.Redirect("/admin/google-meet?meet=ok")
        : Results.Redirect("/admin/google-meet?meet=error&msg=" + Uri.EscapeDataString(error ?? "Nieznany błąd."));
}).RequireAuthorization(p => p.RequireRole(PTScheduler.Domain.Constants.Roles.Admin, PTScheduler.Domain.Constants.Roles.Trainer));

// Gateway notify (webhook): verifies the payment and fulfils the order.
// Route carries the provider key, e.g. /payments/payu/notify, /payments/p24/notify.
app.MapPost("/payments/{provider}/notify",
    async (string provider, HttpContext ctx, PTScheduler.Application.Interfaces.IPaymentService payments) =>
{
    using var reader = new StreamReader(ctx.Request.Body);
    var body = await reader.ReadToEndAsync();
    var headers = ctx.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
    var result = await payments.HandleNotifyAsync(provider, body, headers);
    // Autopay oczekuje HTTP 200 z XML (CONFIRMED / NOTCONFIRMED) także wtedy, gdy nie przyjmujemy powiadomienia.
    if (result.Body is not null) return Results.Content(result.Body, result.ContentType ?? "text/plain", System.Text.Encoding.UTF8);
    return result.Ok ? Results.Ok() : Results.BadRequest();
});

// Autopay: powrót klienta z bramki (adres ustawiany w panelu Autopay). Status płatności przychodzi osobno w ITN,
// więc tylko prowadzimy na stronę zamówienia, która pokazuje jego aktualny stan.
app.MapGet("/payments/autopay/return", (HttpContext ctx) =>
{
    var orderId = PTScheduler.Infrastructure.Services.Payments.AutopayProtocol.SafeOrderId(ctx.Request.Query["OrderID"].ToString());
    return Results.Redirect(orderId is null ? "/app" : $"/payment/success?order={orderId}");
});

app.Run();

// ---- helpers ----

// Portal zarządza kontem właściciela studia (domyślnie) albo kontem technicznym (account=root).
// Przed kreatorem /setup właściciela jeszcze nie ma — wtedy jedynym kontem jest root.
static async Task<ApplicationUser?> FindManagedAdminAsync(UserManager<ApplicationUser> userManager, string? account)
{
    if (string.Equals(account, "root", StringComparison.OrdinalIgnoreCase))
        return (await userManager.GetUsersInRoleAsync(PTScheduler.Domain.Constants.Roles.Root)).FirstOrDefault();
    return await DbInitializer.FindOwnerAdminAsync(userManager)
        ?? (await userManager.GetUsersInRoleAsync(PTScheduler.Domain.Constants.Roles.Admin)).FirstOrDefault();
}

// Wywołania Portal → tenant. Brak sekretu albo zły nagłówek = 404 (nie zdradzamy,
// że endpoint istnieje). Porównanie w stałym czasie.
static bool InternalSecretMatches(HttpContext ctx)
{
    var expected = Environment.GetEnvironmentVariable("TENANT_INTERNAL_SECRET");
    if (string.IsNullOrEmpty(expected)) return false;
    var provided = ctx.Request.Headers["X-Internal-Secret"].ToString();
    return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
        System.Text.Encoding.UTF8.GetBytes(provided), System.Text.Encoding.UTF8.GetBytes(expected));
}

// Własna ikona PWA może być JPG/WebP — zły typ w manifeście psuje wybór ikony w Chrome.
static string IconMimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
{
    ".jpg" or ".jpeg" => "image/jpeg",
    ".webp" => "image/webp",
    ".svg" => "image/svg+xml",
    _ => "image/png"
};

static bool IsAllowedWhenDbDown(string path) =>
       path.Equals("/health", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/health/", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/db-error", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/_content", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/css", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/js", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/lib", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/images", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/icons", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/branding", StringComparison.OrdinalIgnoreCase)
    || path.StartsWith("/favicon", StringComparison.OrdinalIgnoreCase)
    || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase)
    || path.Equals("/manifest.json", StringComparison.OrdinalIgnoreCase)
    || path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase);

static async Task TryInitializeDatabaseAsync(IServiceProvider services, StartupHealth health, ILogger logger, bool isStartup)
{
    try
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.MigrateAsync(db.Database);

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        await DbInitializer.SeedRolesAsync(roleManager);

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await DbInitializer.SeedAdminAsync(userManager);

        await DbInitializer.SeedSessionTypesAsync(db);
        await DbInitializer.SeedPermissionsAsync(db);
        await DbInitializer.SeedExerciseCatalogAsync(db);
        await DbInitializer.AssignOrphanClientsAsync(db);

        var wasDown = !health.DatabaseAvailable;
        health.DatabaseAvailable = true;
        health.DatabaseError = null;
        health.DatabaseErrorDetail = null;
        if (wasDown) logger.LogInformation("Database is reachable again — degraded mode lifted.");
    }
    catch (Exception ex)
    {
        health.DatabaseAvailable = false;
        health.DatabaseError = ex.GetBaseException().Message;
        health.DatabaseErrorDetail = ex.ToString();
        health.FailedAt = DateTime.Now;
        if (isStartup)
            logger.LogCritical(ex, "Database initialization failed at startup. App will start in degraded mode (only /db-error reachable).");
        else
            logger.LogError(ex, "Database retry failed.");
    }
}

static string RenderDbErrorPage(StartupHealth h, bool isDev)
{
    var msg = System.Net.WebUtility.HtmlEncode(h.DatabaseError ?? "Brak szczegółów błędu.");
    var stack = !string.IsNullOrEmpty(h.DatabaseErrorDetail)
        ? System.Net.WebUtility.HtmlEncode(h.DatabaseErrorDetail)
        : "";
    var stackBlock = isDev && !string.IsNullOrEmpty(stack)
        ? $@"<div class=""tech-row""><div class=""tech-label"">Stack trace</div><pre>{stack}</pre></div>"
        : "";
    var failedAt = h.FailedAt == default ? "—" : h.FailedAt.ToString("dd.MM.yyyy HH:mm:ss");

    // Szczegóły techniczne tylko w trybie deweloperskim — na produkcji treść
    // błędu bazy (host, użytkownik) nie może trafić do anonimowego odwiedzającego.
    var adminBlock = isDev ? $@"
        <details class=""admin"">
            <summary>Informacje dla administratora</summary>
            <div class=""tech"">
                <div class=""tech-row"">
                    <div class=""tech-label"">Komunikat błędu</div>
                    <div class=""tech-value"">{msg}</div>
                </div>
                <div class=""tech-row"">
                    <div class=""tech-label"">Czas wystąpienia</div>
                    <div class=""tech-value"">{failedAt}</div>
                </div>
                {stackBlock}
            </div>
        </details>" : "";

    return $@"<!doctype html>
<html lang=""pl"">
<head>
    <meta charset=""utf-8"" />
    <meta name=""viewport"" content=""width=device-width, initial-scale=1"" />
    <title>Chwilowy problem techniczny</title>
    <style>
        :root {{ color-scheme: light; }}
        * {{ box-sizing: border-box; }}
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif;
            background: linear-gradient(180deg, #fef9f6 0%, #fef3eb 100%);
            margin: 0; min-height: 100vh; display: flex; align-items: center; justify-content: center;
            padding: 1rem; color: #1f2937; line-height: 1.5; }}
        .card {{ background: #fff; max-width: 560px; width: 100%; border-radius: 16px;
            box-shadow: 0 10px 32px rgba(0,0,0,.06), 0 2px 6px rgba(0,0,0,.04);
            padding: 2.5rem 2rem; animation: fadeUp .35s ease-out; }}
        @keyframes fadeUp {{ from {{ opacity: 0; transform: translateY(8px); }} to {{ opacity: 1; transform: none; }} }}
        .badge {{ width: 72px; height: 72px; border-radius: 50%; margin: 0 auto 1.25rem;
            background: linear-gradient(135deg, #fde68a 0%, #fbbf24 100%);
            display: flex; align-items: center; justify-content: center;
            box-shadow: 0 4px 14px rgba(251, 191, 36, .35); font-size: 2rem; }}
        h1 {{ font-size: 1.5rem; margin: 0 0 .75rem; text-align: center; font-weight: 600; }}
        .lead {{ color: #4b5563; text-align: center; margin: 0 0 1.75rem; font-size: 1rem; }}
        .tips {{ background: #f9fafb; border-radius: 12px; padding: 1.1rem 1.25rem; margin-bottom: 1.5rem; }}
        .tips-title {{ font-weight: 600; color: #374151; font-size: .9rem; margin-bottom: .5rem; }}
        .tips ul {{ margin: 0; padding-left: 1.2rem; color: #4b5563; font-size: .9rem; }}
        .tips li {{ margin: .3rem 0; }}
        .actions {{ display: flex; gap: .6rem; justify-content: center; flex-wrap: wrap; margin-bottom: 1rem; }}
        .btn {{ background: #f59e0b; color: #fff; border: none; padding: .7rem 1.5rem; border-radius: 10px;
            font: inherit; font-weight: 500; cursor: pointer; text-decoration: none;
            transition: background-color .15s, transform .15s; }}
        .btn:hover {{ background: #d97706; }}
        .btn:active {{ transform: scale(0.97); }}
        .btn-ghost {{ background: transparent; color: #6b7280; border: 1px solid #e5e7eb; }}
        .btn-ghost:hover {{ background: #f9fafb; color: #111827; }}
        .admin {{ margin-top: 1.75rem; padding-top: 1rem; border-top: 1px solid #f3f4f6; }}
        .admin summary {{ cursor: pointer; color: #9ca3af; font-size: .8rem; user-select: none;
            list-style: none; display: inline-flex; align-items: center; gap: .35rem; transition: color .15s; }}
        .admin summary:hover {{ color: #6b7280; }}
        .admin summary::-webkit-details-marker {{ display: none; }}
        .admin summary::before {{ content: '▸'; transition: transform .15s; display: inline-block; font-size: .7rem; }}
        .admin[open] summary::before {{ transform: rotate(90deg); }}
        .admin[open] summary {{ color: #4b5563; margin-bottom: 1rem; }}
        .tech {{ background: #f9fafb; border-radius: 10px; padding: 1rem; font-size: .82rem; }}
        .tech-row {{ margin-bottom: .85rem; }}
        .tech-row:last-child {{ margin-bottom: 0; }}
        .tech-label {{ color: #6b7280; font-weight: 500; margin-bottom: .2rem; font-size: .75rem;
            text-transform: uppercase; letter-spacing: .04em; }}
        .tech-value {{ color: #111827; font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
            word-break: break-word; }}
        .tech pre {{ background: #fff; border: 1px solid #e5e7eb; padding: .75rem; border-radius: 6px;
            overflow-x: auto; font-size: .72rem; max-height: 260px; margin: 0;
            font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; line-height: 1.45; }}
    </style>
</head>
<body>
    <div class=""card"">
        <div class=""badge"">☕</div>
        <h1>Chwilowy problem techniczny</h1>
        <p class=""lead"">Aplikacja jest w tej chwili niedostępna. Już to naprawiamy — spróbuj za moment.</p>

        <div class=""tips"">
            <div class=""tips-title"">Co możesz zrobić:</div>
            <ul>
                <li>Odczekaj chwilę i kliknij <strong>Spróbuj ponownie</strong>.</li>
                <li>Jeśli problem się utrzymuje — skontaktuj się ze swoim trenerem.</li>
                <li>Twoje dane są bezpieczne, nic nie zostało utracone.</li>
            </ul>
        </div>

        <div class=""actions"">
            <a href=""/db-error/retry"" class=""btn"">Spróbuj ponownie</a>
            <a href=""/"" class=""btn btn-ghost"">Strona główna</a>
        </div>

        {adminBlock}
    </div>
</body>
</html>";
}


public sealed class StartupHealth
{
    public bool DatabaseAvailable { get; set; } = true;
    public string? DatabaseError { get; set; }
    public string? DatabaseErrorDetail { get; set; }
    public DateTime FailedAt { get; set; }
}

internal sealed record PushActRequest(string? Token);
