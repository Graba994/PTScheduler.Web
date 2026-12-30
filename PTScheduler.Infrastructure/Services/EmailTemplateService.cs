using Microsoft.EntityFrameworkCore;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Entities;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

public class EmailTemplateService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    IBrandingService brandingService,
    IWebRootPathProvider webRoot,
    IEmailBadgeSource? badgeSource = null) : IEmailTemplateService
{
    public async Task<List<EmailTemplateDto>> GetAllAsync()
    {
        await using var db = dbFactory.CreateDbContext();
        var customized = await db.EmailTemplates.ToListAsync();
        var customMap = customized.ToDictionary(t => t.Key);

        return Defaults.Select(d =>
        {
            var dto = CloneDefault(d.Value);
            if (customMap.TryGetValue(d.Key, out var custom))
                ApplyCustom(dto, custom);
            return dto;
        }).ToList();
    }

    public async Task<EmailTemplateDto> GetAsync(string key)
    {
        if (!Defaults.TryGetValue(key, out var def))
            throw new ArgumentException($"Unknown template key: {key}");

        var dto = CloneDefault(def);
        await using var db = dbFactory.CreateDbContext();
        var custom = await db.EmailTemplates.FirstOrDefaultAsync(t => t.Key == key);
        if (custom is not null) ApplyCustom(dto, custom);
        return dto;
    }

    public async Task SaveAsync(string key, EmailTemplateDto dto)
    {
        if (!Defaults.ContainsKey(key))
            throw new ArgumentException($"Unknown template key: {key}");

        await using var db = dbFactory.CreateDbContext();
        var entity = await db.EmailTemplates.FirstOrDefaultAsync(t => t.Key == key);
        if (entity is null)
        {
            entity = new EmailTemplate { Key = key };
            db.EmailTemplates.Add(entity);
        }
        entity.Subject = dto.Subject;
        entity.HeaderTitle = dto.HeaderTitle;
        entity.HtmlBody = dto.HtmlBody;
        entity.AccentColor = dto.AccentColor;
        entity.FooterText = dto.FooterText;
        entity.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task ResetAsync(string key)
    {
        await using var db = dbFactory.CreateDbContext();
        var entity = await db.EmailTemplates.FirstOrDefaultAsync(t => t.Key == key);
        if (entity is not null)
        {
            db.EmailTemplates.Remove(entity);
            await db.SaveChangesAsync();
        }
    }

    public async Task<(string Subject, string Html)> RenderAsync(string key, Dictionary<string, string> variables)
    {
        var template = await GetAsync(key);
        var branding = await brandingService.GetAsync();
        var companyName = branding.CompanyName ?? "Hantly";
        var accentColor = template.AccentColor;

        variables["CompanyName"] = companyName;
        variables["AccentColor"] = accentColor;

        // Logo jako obrazek w samej wiadomości (SmtpEmailService dołącza je do maila) — bez SVG i bez
        // adresów względnych, które w skrzynce kończyły się pustą ikonką. Bez logo: sama nazwa studia.
        var safeName = System.Net.WebUtility.HtmlEncode(companyName);
        if (!string.IsNullOrEmpty(branding.LogoPath)) variables["Logo"] = AbsoluteUrl(branding.LogoPath);
        var logoHtml = EmailLogo.Png(webRoot.WebRootPath, branding.LogoPath) is { } png
            ? $"<img src=\"{EmailLogo.Src}\" alt=\"{safeName}\" height=\"{LogoHeight(png)}\" style=\"max-height:48px;max-width:180px;height:auto;display:block;margin:0 auto 12px;border:0\" />"
            : $"<div style=\"color:rgba(255,255,255,.85);font-size:13px;font-weight:bold;letter-spacing:.04em;margin:0 0 6px\">{safeName}</div>";

        var subject = ReplacePlaceholders(template.Subject, variables);
        var headerTitle = ReplacePlaceholders(template.HeaderTitle, variables);
        var body = ReplacePlaceholders(template.HtmlBody, variables);
        var footer = ReplacePlaceholders(template.FooterText, variables);
        var html = WrapInLayout(headerTitle, body, footer, accentColor, logoHtml, badgeSource?.Badge);
        return (subject, html);
    }

    /// <summary>Pełny adres pliku aplikacji (TENANT_DOMAIN) — zmienna {{Logo}} we własnych szablonach.</summary>
    private static string AbsoluteUrl(string path)
    {
        var domain = Environment.GetEnvironmentVariable("TENANT_DOMAIN")?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(domain)) return path;
        var host = domain.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? domain : "https://" + domain;
        return host + "/" + path.TrimStart('/');
    }

    /// <summary>Wysokość logo w px (najwyżej 48) z proporcji PNG — część skrzynek ignoruje max-height.</summary>
    private static int LogoHeight(byte[] png)
    {
        if (png.Length < 24) return 48;
        var w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        var h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        if (w <= 0 || h <= 0) return 48;
        return (int)Math.Round(Math.Min(48.0, 180.0 * h / w));
    }

    private static string ReplacePlaceholders(string text, Dictionary<string, string> vars)
    {
        foreach (var (k, v) in vars)
            text = text.Replace($"{{{{{k}}}}}", v);
        return text;
    }

    /// <summary>Znaczek platformy pod wiadomością (mały, szary) — adres i tekst z Portalu, kodowane do HTML.</summary>
    public static string BadgeHtml((string Text, string Url)? badge) => badge is { } b && Uri.TryCreate(b.Url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http"
        ? $"""<p style="color:#9ca3af;font-size:11px;text-align:center;margin:12px 0 0"><a href="{System.Net.WebUtility.HtmlEncode(b.Url)}" style="color:#9ca3af;text-decoration:underline">{System.Net.WebUtility.HtmlEncode(b.Text)}</a></p>"""
        : "";

    private static string WrapInLayout(string headerTitle, string body, string footer, string accent, string? logoHtml = null, (string Text, string Url)? badge = null) => $"""
        <div style="font-family:Arial,sans-serif;max-width:560px;margin:0 auto;padding:32px 24px">
          <div style="background:{accent};border-radius:8px 8px 0 0;padding:24px;text-align:center">
            {(logoHtml is not null ? logoHtml : "")}
            <h2 style="color:white;margin:0;font-size:20px">{headerTitle}</h2>
          </div>
          <div style="border:1px solid #e5e7eb;border-top:none;border-radius:0 0 8px 8px;padding:24px">
            {body}
            <p style="color:#9ca3af;font-size:12px;margin-top:24px;padding-top:16px;border-top:1px solid #f3f4f6;text-align:center">
              {footer}
            </p>
          </div>
          {BadgeHtml(badge)}
        </div>
        """;

    private static EmailTemplateDto CloneDefault(DefaultTemplate d) => new()
    {
        Key = d.Key,
        DisplayName = d.DisplayName,
        Icon = d.Icon,
        Subject = d.Subject,
        HeaderTitle = d.HeaderTitle,
        HtmlBody = d.HtmlBody,
        AccentColor = d.AccentColor,
        FooterText = d.FooterText,
        AvailableVariables = d.Variables,
        IsCustomized = false
    };

    private static void ApplyCustom(EmailTemplateDto dto, EmailTemplate entity)
    {
        dto.Subject = entity.Subject;
        dto.HeaderTitle = entity.HeaderTitle;
        dto.HtmlBody = entity.HtmlBody;
        dto.AccentColor = entity.AccentColor;
        dto.FooterText = entity.FooterText;
        dto.IsCustomized = true;
    }

    // ────────────────────────────────────────────────────────────
    //  DEFAULT TEMPLATES
    // ────────────────────────────────────────────────────────────

    private sealed record DefaultTemplate(
        string Key, string DisplayName, string Icon,
        string Subject, string HeaderTitle, string HtmlBody,
        string AccentColor, string FooterText, List<string> Variables);

    private static readonly Dictionary<string, DefaultTemplate> Defaults = new()
    {
        ["automation"] = new(
            "automation", "Automatyczne wiadomości (powitanie, powrót, urodziny)", "bi-magic",
            "{{Subject}}",
            "{{Subject}}",
            """
            {{Body}}
            <div style="text-align:center;margin:24px 0">
              <a href="{{Link}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">{{ButtonText}}</a>
            </div>
            """,
            "#4F46E5",
            "Te wiadomości wyłączysz w ustawieniach konta → Powiadomienia → „Wiadomości od trenera”.",
            ["Subject", "ClientName", "Body", "ButtonText", "Link", "CompanyName", "AccentColor"]),

        ["new-device-login"] = new(
            "new-device-login", "Nowe logowanie na koncie (bezpieczeństwo)", "bi-shield-exclamation",
            "Nowe logowanie na Twoim koncie",
            "Nowe logowanie na Twoim koncie 🔐",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{Name}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Właśnie nastąpiło logowanie na Twoje konto z urządzenia, z którego wcześniej nikt się na nie nie logował:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Urządzenie</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{Device}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Kiedy</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{When}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Adres IP</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{Ip}}</td></tr>
            </table>
            <p style="color:#374151;font-size:15px">Jeśli to Ty — wszystko w porządku, nic nie musisz robić.</p>
            <div style="text-align:center;margin:24px 0">
              <a href="{{SecureLink}}" style="background:#DC2626;color:white;text-decoration:none;padding:12px 28px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">To nie ja — zabezpiecz konto</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Po kliknięciu zmienisz hasło i wylogujesz wszystkie inne urządzenia.</p>
            """,
            "#DC2626",
            "Wiadomość bezpieczeństwa — wysyłamy ją zawsze przy logowaniu z nowego urządzenia.",
            ["Name", "Device", "When", "Ip", "SecureLink", "CompanyName"]),

        ["session-booked"] = new(
            "session-booked", "Potwierdzenie rezerwacji", "bi-calendar-check",
            "Potwierdzenie rezerwacji wizyty",
            "Potwierdzenie rezerwacji ✅",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Twoja wizyta została zarezerwowana. Szczegóły:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Typ wizyty</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionType}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Data i godzina</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionDate}} o {{SessionTime}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Czas trwania</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{Duration}} minut</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Trener</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TrainerName}}</td></tr>
            </table>
            """,
            "#0284C7",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "TrainerName", "SessionType", "SessionDate", "SessionTime", "Duration"]),

        ["session-cancelled"] = new(
            "session-cancelled", "Anulowanie wizyty", "bi-calendar-x",
            "Anulowanie wizyty",
            "Wizyta anulowana ❌",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Twoja wizyta została anulowana. Szczegóły:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Typ wizyty</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionType}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Data i godzina</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionDate}} o {{SessionTime}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Trener</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TrainerName}}</td></tr>
              {{ReasonRow}}
            </table>
            """,
            "#DC2626",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "TrainerName", "SessionType", "SessionDate", "SessionTime", "Reason", "ReasonRow"]),

        ["session-cancelled-by-client"] = new(
            "session-cancelled-by-client", "Klient anulował wizytę", "bi-person-x",
            "Klient anulował wizytę — {{SessionDate}} {{SessionTime}}",
            "Klient anulował wizytę 📋",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{TrainerName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Klient <strong>{{ClientName}}</strong> anulował wizytę:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Typ wizyty</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionType}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Data i godzina</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionDate}} o {{SessionTime}}</td></tr>
              {{ReasonRow}}
            </table>
            """,
            "#9333EA",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "TrainerName", "SessionType", "SessionDate", "SessionTime", "Reason", "ReasonRow"]),

        ["session-rescheduled"] = new(
            "session-rescheduled", "Zmiana terminu", "bi-arrow-repeat",
            "Zmiana terminu wizyty",
            "Zmiana terminu wizyty 🔄",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Twój trener <strong>{{TrainerName}}</strong> zmienił termin wizyty:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Typ wizyty</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionType}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Stary termin</td><td style="padding:8px 0;font-size:14px;text-decoration:line-through;color:#9ca3af">{{OldDate}} {{OldTime}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Nowy termin</td><td style="padding:8px 0;font-size:14px;font-weight:600;color:#16A34A">{{NewDate}} o {{NewTime}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Trener</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TrainerName}}</td></tr>
            </table>
            """,
            "#0284C7",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "TrainerName", "SessionType", "OldDate", "OldTime", "NewDate", "NewTime"]),

        ["session-reminder"] = new(
            "session-reminder", "Przypomnienie o treningu", "bi-bell",
            "Przypomnienie — jutro masz trening",
            "Przypomnienie — jutro trening 💪",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Przypominamy o jutrzejszym treningu. Do zobaczenia!</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;margin:20px 0">
              <p style="margin:6px 0"><strong>📅 Data:</strong> {{SessionDate}}</p>
              <p style="margin:6px 0"><strong>🕒 Godzina:</strong> {{SessionTime}}</p>
              <p style="margin:6px 0"><strong>⏱️ Czas trwania:</strong> {{Duration}} min</p>
              <p style="margin:6px 0"><strong>💪 Trener:</strong> {{TrainerName}}</p>
              <p style="margin:6px 0"><strong>🏋️ Typ:</strong> {{SessionType}}</p>
            </div>
            <p style="color:#6b7280;font-size:13px">Jeśli nie możesz dotrzeć — <strong>daj znać trenerowi</strong> lub anuluj sesję w aplikacji.</p>
            """,
            "#0284C7",
            "Wiadomość automatyczna. Możesz wyłączyć przypomnienia w ustawieniach konta.",
            ["ClientName", "TrainerName", "SessionType", "SessionDate", "SessionTime", "Duration"]),

        ["package-assigned"] = new(
            "package-assigned", "Nowy pakiet", "bi-box-seam",
            "Nowy pakiet — {{PackageName}}",
            "Nowy pakiet sesji 🎁",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Masz nowy pakiet treningowy:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Nazwa pakietu</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{PackageName}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Typ sesji</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionType}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Liczba sesji</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TotalSessions}}</td></tr>
              {{ExpiresRow}}
            </table>
            """,
            "#16A34A",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "PackageName", "SessionType", "TotalSessions", "ExpiresAt", "ExpiresRow"]),

        ["client-welcome"] = new(
            "client-welcome", "Powitanie klienta", "bi-person-plus",
            "Twoja sesja wstępna jest umówiona",
            "Twoja sesja wstępna jest umówiona ✅",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Dziękujemy za rezerwację. Czekamy na Ciebie:</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;margin:20px 0">
              <p style="margin:6px 0"><strong>📅 Termin:</strong> {{SessionDate}}</p>
              <p style="margin:6px 0"><strong>⏱️ Czas trwania:</strong> {{Duration}} min</p>
              <p style="margin:6px 0"><strong>💪 Trener:</strong> {{TrainerName}}</p>
              <p style="margin:6px 0"><strong>💵 Koszt:</strong> {{Price}}</p>
            </div>
            <p style="color:#374151;font-size:15px"><strong>Aby zalogować się i zobaczyć grafik</strong>, ustaw hasło klikając poniższy przycisk:</p>
            <div style="text-align:center;margin:24px 0">
              <a href="{{SetPasswordLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">Ustaw hasło</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Po ustawieniu hasła zalogujesz się swoim adresem email.</p>
            """,
            "#0284C7",
            "Wiadomość automatyczna — w razie pytań odpisz na ten email.",
            ["ClientName", "TrainerName", "SessionDate", "Duration", "Price", "SetPasswordLink", "AccentColor"]),

        ["client-class-welcome"] = new(
            "client-class-welcome", "Zapis na zajęcia ze strony", "bi-people",
            "Zapis na zajęcia: {{ClassName}}",
            "{{ClassName}}",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">{{StatusLine}}</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;margin:20px 0">
              <p style="margin:6px 0"><strong>Zajęcia:</strong> {{ClassName}}</p>
              <p style="margin:6px 0"><strong>Termin:</strong> {{SessionDate}}</p>
              {{DetailRows}}
            </div>
            <p style="color:#374151;font-size:15px"><strong>Ustaw hasło</strong>, żeby widzieć swoje zajęcia, wypisać się w razie zmiany planów i zapisywać na kolejne terminy:</p>
            <div style="text-align:center;margin:24px 0">
              <a href="{{SetPasswordLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">Ustaw hasło</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Po ustawieniu hasła zalogujesz się swoim adresem e-mail.</p>
            """,
            "#0284C7",
            "Wiadomość automatyczna. W razie pytań odpisz na ten e-mail.",
            ["ClientName", "ClassName", "StatusLine", "SessionDate", "DetailRows", "SetPasswordLink", "AccentColor"]),

        ["package-low-credits"] = new(
            "package-low-credits", "Kończący się pakiet", "bi-hourglass-split",
            "Zostały Ci {{Remaining}} — czas na kolejny pakiet",
            "Zostały Ci {{Remaining}} 💪",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">W pakiecie <strong>{{PackageName}}</strong> zostały Ci <strong>{{Remaining}}</strong>. Żeby nie wypaść z rytmu, zadbaj o kolejny pakiet już teraz.</p>
            <div style="text-align:center;margin:24px 0">
              <a href="{{ShopLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">{{ShopButton}}</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Trener: {{TrainerName}}</p>
            """,
            "#0284C7",
            "Przypomnienia o pakietach wyłączysz w ustawieniach konta → Powiadomienia.",
            ["ClientName", "PackageName", "Remaining", "ShopLink", "ShopButton", "TrainerName", "CompanyName", "AccentColor"]),

        ["package-rebuy"] = new(
            "package-rebuy", "Pakiet wykorzystany — kup ponownie", "bi-arrow-repeat",
            "Pakiet {{PackageName}} wykorzystany — kontynuujemy?",
            "Brawo, pakiet za Tobą! 🎉",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Właśnie wykorzystano ostatni trening z pakietu <strong>{{PackageName}}</strong>. Jeśli chcesz trenować dalej w tym samym rytmie, ten sam pakiet kupisz jednym kliknięciem.</p>
            <div style="text-align:center;margin:24px 0">
              <a href="{{ShopLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">{{ShopButton}}</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Trener: {{TrainerName}}</p>
            """,
            "#16A34A",
            "Przypomnienia o pakietach wyłączysz w ustawieniach konta → Powiadomienia.",
            ["ClientName", "PackageName", "ShopLink", "ShopButton", "TrainerName", "CompanyName", "AccentColor"]),

        ["slot-freed"] = new(
            "slot-freed", "Zwolnił się termin", "bi-calendar-check",
            "Zwolnił się termin: {{SessionDate}}",
            "Zwolnił się termin 🎯",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Ktoś odwołał wizytę i zwolnił się termin w godzinach, które Cię interesują:</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;margin:20px 0">
              <p style="margin:6px 0"><strong>📅 Termin:</strong> {{SessionDate}}</p>
              <p style="margin:6px 0"><strong>💪 Trening:</strong> {{SessionType}}</p>
            </div>
            <div style="text-align:center;margin:24px 0">
              <a href="{{BookLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">Zarezerwuj</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Kto pierwszy, ten lepszy — termin może szybko zniknąć.</p>
            """,
            "#0284C7",
            "Te powiadomienia wyłączysz w aplikacji: „Mój grafik” → „Daj znać, gdy zwolni się termin”.",
            ["ClientName", "SessionDate", "SessionType", "BookLink", "CompanyName", "AccentColor"]),

        ["accountant-pack"] = new(
            "accountant-pack", "Paczka dla księgowej", "bi-calculator",
            "Zestawienie za {{Month}} — {{Seller}}",
            "Zestawienie za {{Month}}",
            """
            <p style="color:#374151;font-size:15px">Dzień dobry,</p>
            <p style="color:#374151;font-size:15px">pod linkiem poniżej jest zestawienie wpływów za <strong>{{Month}}</strong> ({{Seller}}): plik CSV do Excela i PDF.</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;margin:20px 0">
              <p style="margin:6px 0"><strong>Płatności online:</strong> {{OnlineTotal}}</p>
              <p style="margin:6px 0"><strong>Opłacone u trenera:</strong> {{AtTrainerTotal}}</p>
              <p style="margin:6px 0"><strong>Wpływy razem:</strong> {{ReceivedTotal}}</p>
              <p style="margin:6px 0"><strong>Wystawione faktury:</strong> {{InvoiceCount}}</p>
            </div>
            <div style="text-align:center;margin:24px 0">
              <a href="{{DownloadLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">Pobierz zestawienie (ZIP)</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Link działa {{ValidDays}} dni i nie wymaga logowania — prosimy go nie przekazywać dalej.</p>
            """,
            "#0F766E",
            "Wiadomość wysłana na prośbę {{Seller}}.",
            ["Month", "Seller", "OnlineTotal", "AtTrainerTotal", "ReceivedTotal", "InvoiceCount", "DownloadLink", "ValidDays", "CompanyName", "AccentColor"]),

        ["package-expiring"] = new(
            "package-expiring", "Wygasający pakiet", "bi-calendar-x",
            "Twój pakiet wygasa {{ExpiresAt}}",
            "Pakiet wkrótce wygaśnie ⏳",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Pakiet <strong>{{PackageName}}</strong> wygasa <strong>{{ExpiresAt}}</strong>, a zostały w nim jeszcze <strong>{{Remaining}}</strong>. Umów je, zanim przepadną — albo przedłuż współpracę kolejnym pakietem.</p>
            <div style="text-align:center;margin:24px 0">
              <a href="{{ShopLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">{{ShopButton}}</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Trener: {{TrainerName}}</p>
            """,
            "#D97706",
            "Przypomnienia o pakietach wyłączysz w ustawieniach konta → Powiadomienia.",
            ["ClientName", "PackageName", "Remaining", "ExpiresAt", "ShopLink", "ShopButton", "TrainerName", "CompanyName", "AccentColor"]),

        ["client-invite"] = new(
            "client-invite", "Zaproszenie klienta", "bi-envelope-heart",
            "Zaproszenie do {{CompanyName}}",
            "Twoje konto jest gotowe 👋",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">{{TrainerName}} zaprasza Cię do aplikacji <strong>{{CompanyName}}</strong>. Znajdziesz w niej swój grafik treningów, pakiety i postępy.</p>
            <div style="text-align:center;margin:24px 0">
              <a href="{{InviteLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">Ustaw hasło i zaloguj się</a>
            </div>
            <p style="color:#374151;font-size:14px">Twój login: <strong>{{ClientEmail}}</strong></p>
            <p style="color:#6b7280;font-size:13px">Link jest ważny {{ValidDays}} dni i działa jednorazowo. Jeśli wygaśnie, poproś trenera o nowe zaproszenie.</p>
            <p style="color:#6b7280;font-size:13px">📱 Wskazówka: po zalogowaniu na telefonie dodaj aplikację do ekranu głównego — będzie działać jak zwykła aplikacja.</p>
            """,
            "#0284C7",
            "Wiadomość automatyczna — jeśli to zaproszenie nie było dla Ciebie, zignoruj je.",
            ["ClientName", "TrainerName", "ClientEmail", "InviteLink", "ValidDays", "CompanyName", "AccentColor"]),

        ["trainer-new-booking"] = new(
            "trainer-new-booking", "Nowy zapis klienta", "bi-person-fill-add",
            "Nowy zapis: {{ClientName}}",
            "Nowy klient ze strony rezerwacji 🎉",
            """
            <p style="color:#374151;font-size:15px">Cześć {{TrainerName}}, masz nowy zapis:</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;margin:20px 0">
              <p style="margin:6px 0"><strong>👤 Imię i nazwisko:</strong> {{ClientName}}</p>
              <p style="margin:6px 0"><strong>📧 Email:</strong> {{ClientEmail}}</p>
              {{PhoneRow}}
              <p style="margin:6px 0"><strong>📅 Termin:</strong> {{SessionDate}} ({{Duration}} min)</p>
              {{GoalRow}}
            </div>
            <p style="color:#6b7280;font-size:14px">Klient ma status <strong>Oczekuje</strong>. Zatwierdź go w panelu <em>Klienci</em>, żeby uzyskał pełny dostęp do aplikacji.</p>
            """,
            "#16A34A",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["TrainerName", "ClientName", "ClientEmail", "ClientPhone", "PhoneRow", "SessionDate", "Duration", "TrainingGoal", "GoalRow"]),

        ["trainer-new-lead"] = new(
            "trainer-new-lead", "Kontakt ze strony", "bi-chat-left-text",
            "Nowy kontakt ze strony: {{LeadName}}",
            "Ktoś zostawił kontakt na Twojej stronie",
            """
            <p style="color:#374151;font-size:15px">Cześć{{TrainerName}}, na Twojej stronie ktoś poprosił o kontakt:</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;margin:20px 0">
              <p style="margin:6px 0"><strong>Imię:</strong> {{LeadName}}</p>
              {{ContactRow}}
              {{DetailRows}}
            </div>
            <p style="color:#374151;font-size:15px">Im szybciej odpowiesz, tym większa szansa na pierwszy trening.</p>
            <p style="text-align:center;margin:24px 0"><a href="{{AppLink}}" style="background:{{AccentColor}};color:#ffffff;text-decoration:none;padding:12px 24px;border-radius:8px;font-weight:bold;display:inline-block">Otwórz „Dziś”</a></p>
            """,
            "#16A34A",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["TrainerName", "LeadName", "ContactRow", "DetailRows", "AppLink"]),

        ["password-reset"] = new(
            "password-reset", "Reset hasła", "bi-key",
            "Reset hasła",
            "Reset hasła 🔑",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{UserName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Otrzymaliśmy prośbę o reset hasła. Kliknij poniższy przycisk — link jest ważny przez 24 godziny.</p>
            <div style="text-align:center;margin:28px 0">
              <a href="{{ResetLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">Zresetuj hasło</a>
            </div>
            <p style="color:#6b7280;font-size:13px">Jeśli to nie Ty prosisz o reset hasła, zignoruj tę wiadomość.</p>
            """,
            "#0284C7",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["UserName", "ResetLink", "AccentColor"]),

        ["password-reset-code"] = new(
            "password-reset-code", "Kod resetu hasła", "bi-123",
            "Kod resetu hasła",
            "Kod resetu hasła 🔐",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{UserName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Twój kod resetowania hasła:</p>
            <div style="background:#f3f4f6;border-radius:8px;padding:16px;text-align:center;font-size:28px;font-weight:bold;letter-spacing:6px;color:#111827;margin:20px 0">
              {{ResetCode}}
            </div>
            <p style="color:#6b7280;font-size:13px">Kod jest ważny przez 24 godziny.</p>
            """,
            "#0284C7",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["UserName", "ResetCode"]),

        ["email-confirmation"] = new(
            "email-confirmation", "Potwierdzenie email", "bi-envelope-check",
            "Potwierdź swój adres email",
            "Potwierdź swój adres email ✉️",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{UserName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Kliknij poniższy przycisk, aby potwierdzić swój adres email i aktywować konto.</p>
            <div style="text-align:center;margin:28px 0">
              <a href="{{ConfirmLink}}" style="background:{{AccentColor}};color:white;text-decoration:none;padding:12px 32px;border-radius:6px;font-weight:600;font-size:15px;display:inline-block">Potwierdź email</a>
            </div>
            """,
            "#0284C7",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["UserName", "ConfirmLink", "AccentColor"]),

        ["payment-reminder"] = new(
            "payment-reminder", "Przypomnienie o płatności", "bi-credit-card",
            "Przypomnienie o płatności za pakiet",
            "Przypomnienie o płatności 💳",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Przypominamy o oczekującej płatności za pakiet treningowy:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Pakiet</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{PackageName}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Kwota</td><td style="padding:8px 0;font-size:14px;font-weight:600;color:#DC2626">{{Amount}} zł</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Trener</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TrainerName}}</td></tr>
            </table>
            <p style="color:#6b7280;font-size:13px">Prosimy o uregulowanie płatności. W razie pytań skontaktuj się z trenerem.</p>
            """,
            "#D97706",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "PackageName", "Amount", "TrainerName"]),

        ["package-expiring"] = new(
            "package-expiring", "Wygasający pakiet", "bi-hourglass-split",
            "Twój pakiet wkrótce wygasa",
            "Pakiet wygasa ⏰",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px">Twój pakiet treningowy wkrótce wygasa:</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Pakiet</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{PackageName}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Wygasa</td><td style="padding:8px 0;font-size:14px;font-weight:600;color:#DC2626">{{ExpiresAt}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Pozostało sesji</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{RemainingCredits}}</td></tr>
            </table>
            <p style="color:#6b7280;font-size:13px">Skontaktuj się z trenerem <strong>{{TrainerName}}</strong>, aby przedłużyć pakiet lub zakupić nowy.</p>
            """,
            "#D97706",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "PackageName", "ExpiresAt", "RemainingCredits", "TrainerName"]),

        ["pair-partner-cancelled"] = new(
            "pair-partner-cancelled", "Trening w parze: partner odwołał", "bi-people",
            "{{PartnerName}} nie będzie na treningu {{SessionDate}}",
            "Zmiana w treningu w parze 👥",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px"><strong>{{PartnerName}}</strong> odwołuje swój udział we wspólnym treningu. <strong>Twój trening zostaje</strong> — trenujesz tego dnia z trenerem bez pary.</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Typ wizyty</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionType}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Data i godzina</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{SessionDate}} o {{SessionTime}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Trener</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TrainerName}}</td></tr>
            </table>
            <p style="color:#6b7280;font-size:13px">Jeśli też nie możesz przyjść, odwołaj wizytę w aplikacji w zakładce Grafik.</p>
            """,
            "#7C3AED",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "PartnerName", "TrainerName", "SessionType", "SessionDate", "SessionTime"]),

        ["pair-package-shared"] = new(
            "pair-package-shared", "Pakiet dla pary: partner kupił", "bi-people-fill",
            "{{BuyerName}} kupuje pakiet {{PackageName}} — trenujecie razem",
            "Macie wspólny pakiet 🎉",
            """
            <p style="color:#374151;font-size:15px">Cześć <strong>{{ClientName}}</strong>!</p>
            <p style="color:#374151;font-size:15px"><strong>{{BuyerName}}</strong> kupuje pakiet <strong>{{PackageName}}</strong> dla Was obojga. Pakiet jest już przypisany także do Ciebie.</p>
            <table style="width:100%;border-collapse:collapse;margin:16px 0">
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px;width:40%">Wspólnych treningów</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TotalSessions}}</td></tr>
              <tr><td style="padding:8px 0;color:#6b7280;font-size:14px">Trener</td><td style="padding:8px 0;font-size:14px;font-weight:600">{{TrainerName}}</td></tr>
              {{ExpiresRow}}
            </table>
            <p style="color:#374151;font-size:14px">Jak to działa: za każdy wspólny trening z pakietu schodzi 1. Gdy jedna osoba odwoła, druga może przyjść sama — wtedy też schodzi 1.</p>
            {{ActionButton}}
            """,
            "#7C3AED",
            "Wiadomość automatyczna — nie odpowiadaj na ten email.",
            ["ClientName", "BuyerName", "PackageName", "TotalSessions", "TrainerName", "ExpiresAt", "ExpiresRow", "ActionLink", "ActionButton"]),
    };
}
