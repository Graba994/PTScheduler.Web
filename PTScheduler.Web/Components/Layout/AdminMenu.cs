using Microsoft.AspNetCore.Components.Authorization;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Constants;

namespace PTScheduler.Web.Components.Layout;

/// <summary>Pozycja ustawień trenera: menu boczne i kafelek na stronie „Ustawienia”.</summary>
public sealed record AdminMenuItem(
    string Href,
    string Icon,
    string Title,
    /// <summary>Jedno zdanie pod tytułem kafelka.</summary>
    string Description,
    /// <summary>Dłuższe wyjaśnienie pod ikoną (i): co to jest i kiedy się przydaje.</summary>
    string Info,
    string? Permission = null,
    string? PlanFlag = null,
    string? PlanName = null,
    /// <summary>Tylko właściciel studia (administrator albo trener), nie asystent.</summary>
    bool OwnerOnly = false,
    /// <summary>Ukryte w instancji zarządzanej przez Portal (tam robi to platforma).</summary>
    bool HideWhenManaged = false,
    /// <summary>Klucz stanu wyliczanego na stronie „Ustawienia” (np. liczba typów treningów).</summary>
    string? StatusKey = null,
    /// <summary>Tylko konto techniczne (Root) — funkcje, którymi administrator studia nie musi się zajmować.</summary>
    bool RootOnly = false,
    /// <summary>Uprawnienie, bez którego pozycji w ogóle nie ma — także jako zajawki (np. SMS bez bramki na platformie).</summary>
    string? HideUnless = null,
    /// <summary>Kilka stron pod jedną pozycją (np. „Oferta i ceny”: rodzaje treningów i pakiety) — zakładki nad stroną.</summary>
    IReadOnlyList<AdminMenuTab>? Tabs = null);

/// <summary>Zakładka pozycji ustawień złożonej z kilku stron.</summary>
public sealed record AdminMenuTab(string Href, string Title, string Icon, string? Permission = null);

/// <summary>Jak często trener wraca do ustawienia — od tego zależy miejsce na stronie „Ustawienia”.</summary>
public enum SettingTier
{
    /// <summary>Zmienia się co tydzień (godziny pracy, oferta i ceny) — na samej górze.</summary>
    Often,
    /// <summary>Od czasu do czasu (promocje, nowe karnety).</summary>
    Sometimes,
    /// <summary>Ustawiasz raz i zapominasz — zwinięte.</summary>
    Once,
    /// <summary>Konto, zespół i dane — na samym dole.</summary>
    Account
}

public sealed record AdminMenuGroup(string Title, string Icon, string Tone, IReadOnlyList<AdminMenuItem> Items, SettingTier Tier = SettingTier.Sometimes);

/// <summary>Kto co widzi w ustawieniach (rola i uprawnienia nadane w „Uprawnieniach”).</summary>
public sealed class AdminAccess
{
    public bool IsAdmin { get; init; }
    /// <summary>Konto techniczne operatora (root@admin.local).</summary>
    public bool IsRoot { get; init; }
    public bool IsTrainer { get; init; }
    public HashSet<string> Granted { get; init; } = [];

    public bool IsOwner => IsAdmin || IsTrainer;
    public bool Can(string? permission) => permission is null || IsAdmin || Granted.Contains(permission);

    public bool Sees(AdminMenuItem item) =>
        // Pozycja z zakładkami jest widoczna, gdy ta osoba może otworzyć choć jedną z nich.
        (item.Tabs is { Count: > 0 } tabs ? tabs.Any(Sees) : SeesPage(item.Href, item.Permission))
        && (!item.OwnerOnly || IsOwner)
        && (!item.RootOnly || IsRoot)
        && (!item.HideWhenManaged || !PTScheduler.Infrastructure.Services.PlatformConnection.IsManaged);

    public bool Sees(AdminMenuTab tab) => SeesPage(tab.Href, tab.Permission);

    /// <summary>Adres pozycji: pierwsza zakładka, którą ta osoba może otworzyć.</summary>
    public string Link(AdminMenuItem item) =>
        "/" + (item.Tabs?.FirstOrDefault(Sees)?.Href ?? item.Href);

    private bool SeesPage(string href, string? permission) =>
        Can(permission)
        // Strony dostępne tylko dla wybranych ról — bez tego kafelek prowadził do „Brak dostępu”.
        && (IsAdmin || !AdminMenu.AdminOnly.Contains(href))
        && (IsOwner || !AdminMenu.AdminOrTrainer.Contains(href));

    public static async Task<AdminAccess> LoadAsync(AuthenticationStateProvider authState, IPermissionService permissions)
    {
        var auth = await authState.GetAuthenticationStateAsync();
        if (auth.User.IsInRole(Roles.Admin))
            return new AdminAccess { IsAdmin = true, IsRoot = auth.User.IsInRole(Roles.Root) };

        var role = auth.User.IsInRole(Roles.Trainer) ? Roles.Trainer
                 : auth.User.IsInRole(Roles.Subordinate) ? Roles.Subordinate
                 : string.Empty;
        var granted = new HashSet<string>();
        if (role.Length > 0)
            foreach (var p in Permissions.All)
                if (await permissions.HasPermissionAsync(role, p.Key))
                    granted.Add(p.Key);
        return new AdminAccess { IsTrainer = role == Roles.Trainer, Granted = granted };
    }
}

/// <summary>
/// Jedna lista ustawień dla menu bocznego i strony „Ustawienia” — nazwy i opisy językiem trenera,
/// pogrupowane według tego, czym trener się zajmuje (oferta, sprzedaż, klienci, marka…).
/// </summary>
public static class AdminMenu
{
    /// <summary>Strony z atrybutem Authorize(Roles = "Admin").</summary>
    public static readonly HashSet<string> AdminOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin/session-types", "admin/modules", "admin/email", "admin/email-templates", "admin/push", "admin/surveys",
        "admin/branding", "admin/site", "admin/users", "admin/permissions", "admin/audit-logs", "admin/regulamin"
    };

    /// <summary>Strony z atrybutem Authorize(Roles = "Admin,Trainer") — bez asystenta.</summary>
    public static readonly HashSet<string> AdminOrTrainer = new(StringComparer.OrdinalIgnoreCase)
    {
        "trainer/asystent", "admin/coupons", "admin/sklep", "admin/sms", "admin/google-meet", "admin/video", "admin/export", "trainer/intro-config", "admin/automations", "admin/documents"
    };

    /// <summary>Pozycja istnieje w tym studiu (np. SMS tylko, gdy platforma ma bramkę SMS).</summary>
    public static bool Offered(AdminMenuItem item, PTScheduler.Web.Services.EntitlementService entitlements) =>
        (item.HideUnless is null || entitlements.IsAllowed(item.HideUnless))
        // Funkcja spoza planu ustawiona w panelu planów jako „ukryta” — bez zajawki.
        && (item.PlanFlag is null || !entitlements.HiddenWhenLocked(item.PlanFlag));

    /// <summary>
    /// Ustawienia według tego, jak często trener do nich wraca: na górze to, co zmienia się co tydzień,
    /// na dole to, co ustawia się raz. Strona „Ustawienia” i wyszukiwarka idą w tej kolejności.
    /// </summary>
    public static readonly IReadOnlyList<AdminMenuGroup> Groups =
    [
        new("Najczęściej zmieniasz", "bi-lightning-charge", "blue",
        [
            new("trainer/availability", "bi-clock-fill", "Godziny pracy",
                "Kiedy klienci mogą się zapisać",
                "Ustaw dni i godziny, w których przyjmujesz klientów. Klienci widzą w aplikacji tylko wolne terminy z tych godzin — nie musisz niczego potwierdzać ręcznie.",
                StatusKey: "availability"),
            new("admin/session-types", "bi-lightning-charge-fill", "Oferta i ceny",
                "Rodzaje treningów i pakiety w jednym miejscu",
                "Rodzaje treningów to nazwa, czas trwania i cena zajęć — np. „Trening personalny 60 min — 150 zł”; klient wybiera rodzaj przy rezerwacji, a aplikacja sama dopasuje długość terminu. Pakiety to kilka treningów w lepszej cenie: klient kupuje je online (albo dopisujesz je ręcznie), a aplikacja odlicza wykorzystane treningi i przypomina, gdy pakiet się kończy.",
                StatusKey: "offer",
                Tabs: [new("admin/session-types", "Rodzaje treningów", "bi-lightning-charge", Permissions.ManageSessionTypes),
                       new("admin/package-offers", "Pakiety", "bi-box-seam", Permissions.ManagePackages)])
        ], SettingTier.Often),
        new("Sprzedaż", "bi-bag", "green",
        [
            new("admin/memberships", "bi-arrow-repeat", "Karnety miesięczne",
                "Stała liczba treningów co miesiąc",
                "Karnet odnawia się co miesiąc — np. 8 treningów za 640 zł. Dobre dla stałych klientów: płacą z góry, a Ty masz przewidywalny przychód.",
                Permissions.ManagePackages, "SalesTools", "Pro", StatusKey: "memberships"),
            new("trainer/intro-config", "bi-person-lines-fill", "Pierwsza wizyta",
                "Trening próbny dla nowych osób ze strony",
                "Ustal, jak nowa osoba może umówić pierwszy trening prosto z Twojej strony — rodzaj zajęć, cena i kilka pytań na start. Najprostsza droga od „ciekawe” do pierwszej wizyty."),
            new("admin/coupons", "bi-tag-fill", "Kupony rabatowe",
                "Kody zniżkowe na pakiety",
                "Np. kod WIOSNA20 na 20% zniżki. Ustawiasz limit użyć i datę ważności — dobre na promocje i dla nowych klientów.",
                Permissions.ManagePayments, "Coupons", "Pro", StatusKey: "coupons"),
            new("admin/vouchers", "bi-ticket-perforated-fill", "Bony podarunkowe",
                "Prezent na kwotę albo pakiet",
                "Bon w PDF do wręczenia — na święta, urodziny, Dzień Matki. Obdarowana osoba realizuje go przy zakupie.",
                Permissions.ManagePayments, "SalesTools", "Pro"),
            new("admin/referrals", "bi-gift-fill", "Program poleceń",
                "Nagroda za poleconego klienta",
                "Każdy klient dostaje swój link. Gdy polecona osoba odbędzie pierwszy trening, aplikacja sama przyzna nagrodę (np. darmową sesję).",
                Permissions.ManagePayments, "ReferralProgram", "Pro")
        ], SettingTier.Sometimes),
        new("Kontakt z klientami", "bi-chat-heart", "violet",
        [
            new("trainer/asystent", "bi-stars", "Asystent i AI",
                "Styl wiadomości, pomysły, poranny brief",
                "Jak asystent pisze szkice wiadomości w Twoim imieniu, które pomysły może proponować (wolne okienka, przerwy klientów, rekordy…), poranny brief i co dzieje się z danymi. Asystent tylko podpowiada — decyzja zawsze należy do Ciebie.",
                OwnerOnly: true),
            new("admin/reviews", "bi-star-half", "Opinie klientów",
                "Zbieraj opinie na swoją stronę",
                "Aplikacja poprosi klienta o opinię po kilku treningach i podsunie link do opinii w Google. Wybrane opinie pokażesz na swojej stronie.",
                Permissions.ManageBranding)
        ], SettingTier.Sometimes),
        new("Płatności, marka i dokumenty", "bi-palette", "pink",
        [
            new("admin/payments", "bi-credit-card-fill", "Płatności online",
                "BLIK, karta i przelew na Twoje konto",
                "Podłączasz swoje konto PayU albo Przelewy24 — pieniądze za pakiety i karnety trafiają prosto do Ciebie. Platforma nie pobiera prowizji od Twoich płatności.",
                Permissions.ManagePayments, "PaymentsEnabled", "Starter", StatusKey: "payments"),
            new("admin/branding", "bi-palette-fill", "Wygląd",
                "Logo, kolory i nazwa aplikacji",
                "Klienci widzą aplikację z Twoim logo i w Twoich kolorach — także ikonę na ekranie telefonu po instalacji.",
                Permissions.ManageBranding, StatusKey: "branding"),
            new("admin/site", "bi-globe", "Twoja strona",
                "Oferta, opinie i „Umów trening”",
                "Publiczna strona pod Twoim adresem: kim jesteś, oferta, opinie i przycisk do umówienia pierwszego treningu. Link wrzucasz na Instagram i do wizytówki Google.",
                Permissions.ManageBranding),
            new("admin/regulamin", "bi-file-earmark-check-fill", "Regulamin i prywatność",
                "Twoje dane w dokumentach dla klientów",
                "Regulamin, polityka prywatności i cookies, które klienci akceptują przy rejestracji. Wpisujesz tylko swoje dane (imię i nazwisko albo firmę, adres, NIP, jeśli masz) — resztę, np. zasady odwołań i płatności, dokumenty biorą z ustawień aplikacji.",
                OwnerOnly: true),
            new("admin/documents", "bi-file-earmark-check", "Dokumenty i zgody",
                "Regulamin, wizerunek, oświadczenie zdrowotne",
                "Klient akceptuje regulamin i zgody w aplikacji przy logowaniu — Ty widzisz, kto i kiedy to zrobił. Zmienisz treść? Możesz poprosić wszystkich o ponowną akceptację.",
                Permissions.ManageClients, "Documents", "Pro"),
            new("admin/surveys", "bi-clipboard2-pulse", "Ankiety",
                "Wywiad zdrowotny i ocena treningu",
                "Ankieta zdrowotna przed pierwszym treningiem (ze zgodą RODO) i krótka ocena po treningu. Odpowiedzi widzisz w profilu klienta.",
                Permissions.ManageBranding, "Surveys", "Pro"),
            new("admin/modules", "bi-toggles", "Funkcje aplikacji",
                "Włącz albo ukryj moduły",
                "Ukryj to, z czego nie korzystasz (np. kursy albo plany treningowe) — klienci zobaczą prostszą aplikację. Możesz to zmienić w każdej chwili.",
                Permissions.ManageBranding)
        ], SettingTier.Once),
        new("Wiadomości i integracje", "bi-plug", "teal",
        [
            new("admin/automations", "bi-magic", "Automatyzacje",
                "Powitanie, powroty, urodziny",
                "Wiadomości, które aplikacja wysyła sama: seria powitalna dla nowych klientów, zaproszenie do powrotu po przerwie albo po końcu pakietu (z kuponem) i życzenia urodzinowe. Widzisz, kto dostał wiadomość i kto wrócił.",
                Permissions.ManageClients, "Automations", "Pro"),
            new("admin/sms", "bi-chat-dots-fill", "Przypomnienia SMS",
                "SMS dzień przed treningiem",
                "Klient dostaje SMS-a dzień przed treningiem — mniej nieobecności. SMS-y idą z miesięcznego limitu planu i dodatków; jednorazowe doładowania czekają w odwodzie.",
                Permissions.ManageSms, "SmsReminders", "Pro", HideUnless: "SmsAvailable"),
            new("admin/email", "bi-envelope-fill", "E-maile",
                "Nadawca i wysyłka wiadomości",
                "Potwierdzenia rezerwacji, przypomnienia i faktury wychodzą e-mailem. Tu ustawiasz, od kogo przychodzą i sprawdzasz, czy wysyłka działa.",
                Permissions.ManageEmail),
            new("admin/email-templates", "bi-file-earmark-richtext-fill", "Treść wiadomości",
                "Własne teksty e-maili",
                "Zmień treść e-maili do klientów (np. powitanie, przypomnienie) na swoją — z imieniem klienta i szczegółami treningu wstawianymi automatycznie.",
                Permissions.ManageEmail, "CustomEmailTemplates", "Pro"),
            new("admin/push", "bi-bell-fill", "Powiadomienia push",
                "Powiadomienia na telefonie klienta",
                "Klient, który zainstalował aplikację na telefonie, dostaje powiadomienia jak z każdej innej aplikacji — o treningu, wiadomości czy płatności.",
                Permissions.ManageEmail, "PushNotifications", "Pro"),
            new("admin/google-calendar", "bi-calendar2-week-fill", "Kalendarz Google",
                "Wizyty w Twoim kalendarzu",
                "Treningi trafiają do Twojego Kalendarza Google, a prywatne wydarzenia z kalendarza blokują te godziny w grafiku — nikt nie zapisze się na Twój dentystę.",
                PlanFlag: "IntegrationGoogleMeet", PlanName: "Pro"),
            new("admin/google-meet", "bi-camera-video-fill", "Google Meet",
                "Linki do treningów online",
                "Do treningów online aplikacja sama dołącza link do spotkania Google Meet.",
                Permissions.ManageBranding, "IntegrationGoogleMeet", "Pro", HideWhenManaged: true),
            new("admin/courses", "bi-mortarboard-fill", "Kursy online",
                "Programy i kursy do sprzedaży",
                "Sprzedawaj kursy wideo i programy treningowe online — klient kupuje dostęp i ogląda lekcje w aplikacji.",
                Permissions.ManageCourses, "CoursesEnabled", "Pro", StatusKey: "courses"),
            new("admin/video", "bi-camera-reels-fill", "Wideo",
                "Miejsce na filmy do kursów",
                "Twoje filmy (lekcje, instruktaże ćwiczeń) — ile miejsca i transferu zostało w Twoim planie. Więcej dokupisz w Sklepie usług.",
                Permissions.ManageCourses, "CoursesEnabled", "Pro", OwnerOnly: true, HideUnless: "VideoHosting")
        ], SettingTier.Once),
        new("Konto i zespół", "bi-people", "slate",
        [
            new("admin/sklep", "bi-shop", "Sklep usług",
                "Dodatki do abonamentu i pomoc",
                "Dodatki do Twojego abonamentu (np. więcej SMS-ów) i pomoc przy konfiguracji. Płacisz tylko za to, czego potrzebujesz, i rezygnujesz jednym kliknięciem.",
                OwnerOnly: true),
            new("admin/users", "bi-people-fill", "Użytkownicy",
                "Trenerzy, asystenci i konta klientów",
                "Dodawaj trenerów i asystentów do swojego studia, resetuj hasła klientów, blokuj konta.",
                Permissions.ManageUsers, StatusKey: "users"),
            new("admin/permissions", "bi-shield-lock-fill", "Uprawnienia",
                "Co może asystent, a co trener",
                "Decydujesz, co widzą i mogą zmieniać asystenci i inni trenerzy — np. grafik tak, finanse nie.",
                Permissions.ManageUsers, "RoleBasedAccess", "Business"),
            new("admin/export", "bi-download", "Eksport danych",
                "Klienci, wizyty i płatności do Excela",
                "Pobierz dane do arkusza — np. dla księgowej albo do własnych analiz.",
                Permissions.DataExport, "DataExport", "Pro"),
            new("admin/audit-logs", "bi-journal-text", "Historia zmian",
                "Kto i co zmienił",
                "Lista ważnych zdarzeń: logowania, zmiany ustawień, usunięte wizyty — przydaje się, gdy pracujesz z zespołem.",
                Permissions.ViewAuditLogs, "AuditLog", "Business"),
            new("admin/backup", "bi-archive-fill", "Kopie zapasowe",
                "Kopia danych na wszelki wypadek",
                "Kopie Twoich danych robią się automatycznie. Tu możesz zrobić dodatkową kopię albo pobrać ją na dysk.",
                Permissions.ManageBackup, RootOnly: true),
            new("admin/settings", "bi-database-fill", "Baza danych",
                "Połączenie z bazą (instalacja własna)",
                "Ustawienia bazy danych dla instalacji na własnym serwerze.",
                Permissions.ManageBackup, HideWhenManaged: true, RootOnly: true)
        ], SettingTier.Account)
    ];

    /// <summary>Miejsca spoza listy ustawień, które też warto znaleźć wyszukiwarką.</summary>
    public static readonly IReadOnlyList<AdminMenuItem> Extra =
    [
        new("zajecia", "bi-people", "Zajęcia grupowe", "Stałe grupy, zajęcia z zapisami, lista rezerwowa", "", StatusKey: null),
        new("trainer/pairs", "bi-people-fill", "Treningi w parach", "Pary podopiecznych i pakiety dla pary", "", StatusKey: null),
        new("trainer/series", "bi-repeat", "Serie wizyt", "Stałe, powtarzalne terminy", "", PlanFlag: "RecurringSessions"),
        new("admin/upgrade", "bi-rocket-takeoff-fill", "Ulepsz plan", "Więcej funkcji, SMS-y, zespół", "", OwnerOnly: true),
        new("admin/feedback", "bi-chat-heart", "Oceń aplikację", "Napisz, czego brakuje", ""),
        new("Account/Manage", "bi-person-gear", "Moje konto", "Hasło, e-mail, logowanie kluczem dostępu", ""),
    ];

    /// <summary>Słowa, po których ludzie szukają ustawienia, choć nie ma ich w nazwie ani opisie.</summary>
    public static readonly IReadOnlyDictionary<string, string> SearchWords = new Dictionary<string, string>
    {
        ["trainer/availability"] = "grafik dostępność urlop wolne sloty terminy kalendarz",
        ["admin/documents"] = "dokumenty regulamin zgoda wizerunek rodo oświadczenie zdrowotne akceptacja podpis",
        ["admin/automations"] = "automatyczne wiadomości powitanie urodziny życzenia powrót odzyskiwanie kupon marketing",
        ["admin/session-types"] = "usługi cennik cena czas trwania rodzaje treningów pakiety karnet wejścia oferta",
        ["admin/package-offers"] = "cennik oferta karnet wejścia",
        ["admin/memberships"] = "abonament subskrypcja miesięczny",
        ["admin/modules"] = "moduły włącz wyłącz ćwiczenia aktywność dieta",
        ["admin/payments"] = "przelewy24 stripe blik karta zapłata faktura",
        ["admin/coupons"] = "promocja zniżka kod rabat",
        ["admin/vouchers"] = "prezent karta podarunkowa",
        ["admin/sms"] = "wiadomości tekstowe przypomnienie",
        ["admin/email"] = "poczta smtp mail",
        ["admin/email-templates"] = "szablony maili treść powiadomień",
        ["admin/push"] = "notyfikacje telefon",
        ["admin/branding"] = "logo kolory motyw nazwa studia favicon",
        ["admin/site"] = "strona główna witryna landing www szablon widgety wizytówka",
        ["admin/google-calendar"] = "synchronizacja kalendarz google",
        ["admin/users"] = "konta trenerzy asystenci pracownicy zespół",
        ["admin/permissions"] = "role dostęp asystent",
        ["admin/backup"] = "backup przywracanie",
        ["admin/export"] = "csv excel pobierz rodo",
        ["admin/audit-logs"] = "logi dziennik zdarzeń",
        ["Account/Manage"] = "hasło e-mail profil dwuetapowe 2fa",
    };

    /// <summary>Tekst do wyszukiwania bez polskich znaków i wielkości liter („Wygląd” = „wyglad”).</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = text.ToLowerInvariant().Replace('ł', 'l').Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return sb.ToString();
    }

    /// <summary>Pozycja i grupa dla bieżącej ścieżki (np. „admin/branding/…”).</summary>
    public static (AdminMenuGroup Group, AdminMenuItem Item)? Find(string path)
    {
        path = path.Trim('/');
        static bool Under(string path, string href) =>
            path.Equals(href, StringComparison.OrdinalIgnoreCase) || path.StartsWith(href + "/", StringComparison.OrdinalIgnoreCase);
        foreach (var g in Groups)
            foreach (var i in g.Items)
                if (Under(path, i.Href) || (i.Tabs?.Any(t => Under(path, t.Href)) ?? false))
                    return (g, i);
        return null;
    }
}
