using System.Text.Json;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Menu panelu i wyszukiwarka ustawień w jednym miejscu: <see cref="Sections"/> rysuje pasek boczny (AdminLayout),
/// a <see cref="SearchEntries"/> — to samo plus pojedyncze ustawienia ze stron (kotwice #… i zakładki ?tab=) —
/// zasila wyszukiwarkę jak w ustawieniach Androida (panel-search.js szuka po tytule, ścieżce i słowach kluczowych).
/// </summary>
public static class PanelNav
{
    /// <param name="Badge">Klucz licznika z AdminLayout (kropka przy pozycji), np. „mail”.</param>
    /// <param name="Exact">Podświetlenie tylko przy dokładnym adresie (Pulpit).</param>
    public sealed record Item(string Title, string Href, string Icon, string? Badge = null, bool Exact = false, bool External = false, string Keywords = "");

    /// <param name="Key">Klucz do zapamiętania zwinięcia grupy (localStorage); pusty — grupa bez nagłówka.</param>
    public sealed record Section(string Key, string? Title, Item[] Items);

    public static readonly Section[] Sections =
    [
        new("", null,
        [
            new("Pulpit", "/panel", "bi-speedometer2", Exact: true, Keywords: "start dashboard podsumowanie"),
            new("Poczta", "/panel/poczta", "bi-envelope", Badge: "mail", Keywords: "skrzynka maile wiadomości odpowiedzi"),
        ]),
        new("trenerzy", "Trenerzy",
        [
            new("Trenerzy", "/panel/tenants", "bi-people", Keywords: "klienci platformy instancje konta studia lista"),
            new("Zbuduj dla trenera", "/panel/build", "bi-magic", Keywords: "nowe konto załóż kreator dodaj trenera"),
            new("Zagrożeni odejściem", "/panel/ryzyko", "bi-heart-pulse", Keywords: "churn ryzyko odejścia retencja"),
            new("Zgłoszenia", "/panel/orders", "bi-bag-check", Badge: "todo", Keywords: "zamówienia sklep usługi do zrobienia"),
            new("Zgłoszenia błędów", "/panel/bledy", "bi-bug", Badge: "bugs", Keywords: "bugi błędy problemy raporty"),
            new("Oceny aplikacji", "/panel/feedback", "bi-star-half", Keywords: "opinie gwiazdki recenzje feedback"),
        ]),
        new("marketing", "Marketing",
        [
            new("Marketing", "/panel/marketing", "bi-megaphone", Badge: "ig", Keywords: "media społecznościowe instagram facebook tiktok youtube threads posty social reklamy kampanie grupy"),
            new("Promocje", "/panel/promocje", "bi-tag", Keywords: "rabat zniżka kod promocyjny cena założycielska pasek kupon"),
            new("Strona i zapisy", "/panel/homepage", "bi-window-sidebar", Keywords: "strona główna hantly.pl rejestracja demo teksty edycja strony"),
            new("Leo — analiza", "/panel/leo", "bi-graph-up-arrow", Keywords: "analityka wnioski raport ai"),
            new("Kody zaproszeń", "/panel/invites", "bi-ticket-perforated", Keywords: "zaproszenia kody rabat dłuższy okres próbny"),
            new("Spotkania", "/panel/spotkania", "bi-cup-hot", Keywords: "rozmowy sprzedażowe prezentacja trenerzy"),
            new("Testerzy", "/panel/testerzy", "bi-clipboard2-pulse", Keywords: "beta testy"),
            new("Ankieta", "/panel/ankieta", "bi-ui-checks", Keywords: "badanie wyniki ankiety trenerów"),
        ]),
        new("pieniadze", "Pieniądze",
        [
            new("Finanse", "/panel/finances", "bi-cash-stack", Keywords: "przychody mrr subskrypcje wpłaty"),
            new("Rachunki", "/panel/billing", "bi-receipt", Keywords: "faktury rachunki trenerów płatności"),
            new("Księgowość", "/panel/ksiegowosc", "bi-journal-check", Badge: "books", Keywords: "ewidencja koszty dokumenty sprzedaży podatki"),
        ]),
        new("system", "System",
        [
            new("Aktualizacje", "/panel/updates", "bi-cloud-arrow-down", Badge: "update", Keywords: "wersja guardian wdrożenie update renderer"),
            new("Dostępność", "/panel/dostepnosc", "bi-activity", Badge: "down", Keywords: "uptime monitoring status strony awaria"),
            new("Serwer i zasoby", "/panel/resources", "bi-cpu", Keywords: "pamięć ram procesor dysk miejsce"),
            new("Kopie zapasowe", "/panel/backups", "bi-hdd-stack", Keywords: "backup kopia odtwarzanie"),
            new("Logi", "/panel/logs", "bi-journal-text", Keywords: "dziennik błędy kontenery"),
            new("Alarmy", "/panel/alerts", "bi-bell", Keywords: "powiadomienia alerty fala błędów"),
            new("Administratorzy", "/panel/administratorzy", "bi-person-gear", Keywords: "admini konta zespół dostęp"),
        ]),
    ];

    public static readonly Item[] Footer =
    [
        new("Konfiguracja platformy", "/panel/setup", "bi-gear", Keywords: "ustawienia instalacja checklista"),
        new("Konto", "/panel/change-password", "bi-person-circle", Keywords: "hasło profil"),
        new("Bezpieczeństwo", "/panel/bezpieczenstwo", "bi-shield-check", Keywords: "2fa weryfikacja dwuetapowa kod"),
        new("Strona publiczna", "/", "bi-box-arrow-up-right", External: true, Keywords: "hantly.pl podgląd"),
    ];

    /// <summary>Wynik wyszukiwarki: tytuł, ścieżka („Strona › Sekcja”), adres, ikona i słowa, po których też znajdziesz.</summary>
    public sealed record Entry(string Title, string Path, string Href, string Icon, string Keywords = "");

    /// <summary>Pojedyncze ustawienia i zakładki z wnętrza stron (to, czego nie ma w menu).</summary>
    private static readonly Entry[] Settings =
    [
        // Strona i zapisy
        new("Zamknij zapisy / odliczanie do startu", "Strona i zapisy › Zapisy dla trenerów", "/panel/homepage#zapisy", "bi-door-closed", "rejestracja wyłącz zamknij start odliczanie countdown kampania otwarcie data"),
        new("Lista „powiadom mnie”", "Strona i zapisy › Zapisy dla trenerów", "/panel/homepage#zapisy", "bi-bell", "waitlist lista oczekujących e-maile csv start powiadomienie o starcie"),
        new("Publiczne demo (konto testowe)", "Strona i zapisy › Publiczne demo", "/panel/homepage#demo", "bi-play-btn", "demo konto testowe wypróbuj reset noc scenariusz"),
        new("Tryb rejestracji i limity dzienne", "Strona i zapisy › Rejestracja trenerów", "/panel/homepage#rejestracja", "bi-rocket-takeoff", "akceptacja kolejka limit dzienny plan darmowy bramka płatności kwota weryfikacji e-maile powitalne"),
        new("Szablon strony głównej", "Strona i zapisy › Szablon", "/panel/homepage#szablon", "bi-layout-text-window-reverse", "wygląd strony nowa klasyczna"),
        new("Nagłówek strony (hero)", "Strona i zapisy › Sekcja Hero", "/panel/homepage#hero", "bi-stars", "tytuł podtytuł przycisk badge teksty"),
        new("Dolne wezwanie (CTA)", "Strona i zapisy › Sekcja CTA", "/panel/homepage#cta", "bi-megaphone", "przycisk dół strony teksty"),

        // Marketing — zakładki
        new("Nowa kampania (kreator)", "Marketing › Reklamy", "/panel/marketing/kampania", "bi-plus-circle", "reklama kampania meta google tiktok linkedin pinterest budżet start"),
        new("Kampania Start 2027 (plan krok po kroku)", "Marketing › Reklamy", "/panel/marketing/start", "bi-signpost-split", "plan kampania start scenariusze etapy analityk ai co teraz"),
        new("Kampanie i szablony startu", "Marketing › Reklamy", "/panel/marketing?t=kampanie", "bi-megaphone", "reklamy kampanie paczka limit miesięczny wstrzymaj wszystko odliczanie demo styczeń"),
        new("Promowanie postów (Meta)", "Marketing › Reklamy", "/panel/marketing?t=promocje", "bi-meta", "reklamy facebook ads podbij post budżet"),
        new("Czeka na Ciebie (Dziś)", "Marketing › Dziś", "/panel/marketing", "bi-inbox", "akceptacja posty filmy komentarze do zrobienia kolejka zatwierdź"),
        new("Filmy ze Studia", "Marketing › Treści", "/panel/marketing?t=filmy", "bi-film", "rolki reklamy poradniki wideo seria"),
        new("Głos i filmy (ElevenLabs, renderer)", "Marketing › Ustawienia", "/panel/marketing?t=studio", "bi-mic", "głos lektor wymowa renderer zrzuty elevenlabs"),
        new("Plan i posty", "Marketing › Treści", "/panel/marketing?t=plan", "bi-calendar-week", "posty publikacja akceptacja szkice"),
        new("Kalendarz publikacji", "Marketing › Treści", "/panel/marketing?t=kalendarz", "bi-calendar3", "tydzień najlepsze godziny"),
        new("Pomysły na posty", "Marketing › Treści", "/panel/marketing?t=pomysly", "bi-lightbulb", "ai propozycje bank pomysłów"),
        new("Automat (agent startu i autopilot postów)", "Marketing › Ustawienia", "/panel/marketing?t=automat", "bi-stars", "automatyczne posty filmy poradniki agent startu autopilot serie cykle ai tryb szkice"),
        new("Biblioteka treści", "Marketing › Treści", "/panel/marketing?t=biblioteka", "bi-collection", "zdjęcia grafiki pliki zrzuty filmy"),
        new("Marka i grafiki", "Marketing › Ustawienia", "/panel/marketing?t=marka", "bi-palette", "logo hantelek tło kreator obraz ai grafiki święta czapka mikołaja promocja pobierz"),
        new("Studio filmów reklamowych", "Marketing › Treści", "/panel/studio", "bi-film", "filmy reklamy wideo remotion lektor"),
        new("Komentarze", "Marketing › Rozmowy", "/panel/marketing?t=komentarze", "bi-chat-dots", "odpowiedzi instagram facebook"),
        new("Wiadomości (DM)", "Marketing › Rozmowy", "/panel/marketing?t=wiadomosci", "bi-envelope", "messenger direct reguły komentarz dm"),
        new("Grupy i społeczności", "Marketing › Rozmowy", "/panel/marketing?t=grupy", "bi-people", "grupy facebook trenerzy autopromocja posty admin"),
        new("Obserwacja konkurencji", "Marketing › Rozmowy", "/panel/marketing?t=obserwacja", "bi-binoculars", "hasztagi konta inspiracje"),
        new("Linki śledzące i link w bio", "Marketing › Wyniki", "/panel/marketing?t=linki", "bi-link-45deg", "utm src rejestracje kliknięcia bio raport tygodniowy"),
        new("Statystyki social", "Marketing › Wyniki", "/panel/marketing?t=statystyki", "bi-graph-up", "zasięg obserwujący zaangażowanie"),
        new("Kanały i połączenia", "Marketing › Ustawienia", "/panel/marketing?t=polaczenie", "bi-broadcast-pin", "facebook instagram threads tiktok youtube token meta app konto reklamowe"),
        new("Prezentacja dla trenerów", "Marketing › Spotkania", "/panel/spotkania/prezentacja", "bi-easel", "slajdy pokaz sprzedaż"),

        // Usługi i serwer
        new("E-mail (SMTP)", "Konfiguracja › Usługi dla trenerów", "/panel/email", "bi-envelope-at", "poczta smtp nadawca serwer pocztowy wysyłka"),
        new("SMS (SMSAPI)", "Konfiguracja › Usługi dla trenerów", "/panel/setup/services#sms", "bi-chat-dots", "sms smsapi pakiety"),
        new("Wideo (Bunny)", "Konfiguracja › Usługi dla trenerów", "/panel/setup/services#video", "bi-camera-video", "bunny stream biblioteka filmy"),
        new("Google Calendar i Meet", "Konfiguracja › Usługi dla trenerów", "/panel/setup/services#google", "bi-google", "oauth kalendarz meet"),
        new("Domena główna", "Konfiguracja › Serwer i domeny", "/panel/domain", "bi-globe", "adres subdomeny dns"),
        new("Reverse proxy i certyfikaty (NPM)", "Konfiguracja › Serwer i domeny", "/panel/npm", "bi-diagram-3", "ssl https certyfikat nginx proxy manager"),
        new("GitHub", "Konfiguracja › Serwer i domeny", "/panel/github", "bi-github", "token repozytorium aktualizacje"),
        new("Kopia poza serwerem", "System › Kopie zapasowe", "/panel/backups", "bi-cloud-arrow-up", "sftp google drive offsite szyfrowanie"),
        new("Nowa instancja (ręcznie)", "Trenerzy", "/panel/provision", "bi-plus-square", "utwórz kontener instancja ręcznie"),
        new("Import kontenerów Docker", "System", "/panel/import", "bi-box-arrow-in-down", "docker import istniejące kontenery"),
        new("Docker i system", "System", "/panel/system", "bi-hdd-network", "docker kontenery obrazy"),
        new("Izolacja trenerów", "Konfiguracja › Bezpieczeństwo", "/panel/setup/isolation", "bi-shield-lock", "sekrety limity zasobów poczta izolacja"),

        // Oferta, AI, płatności, księgowość
        new("Plany cenowe", "Konfiguracja › Oferta i treści", "/panel/plans", "bi-tags", "cennik pakiety limity funkcje okres próbny trial"),
        new("Katalog usług (Sklep)", "Konfiguracja › Oferta i treści", "/panel/services", "bi-shop", "dodatki usługi sklep pakiety sms wideo"),
        new("Dokumenty prawne", "Konfiguracja › Oferta i treści", "/panel/dokumenty", "bi-file-earmark-text", "regulamin polityka prywatności rodo umowa powierzenia"),
        new("Asystent — wygląd maskotki", "Konfiguracja › Asystent, Leo i AI", "/panel/asystent?tab=look", "bi-emoji-smile", "hantelek maskotka animacja ikony nastroje"),
        new("Asystent — zachowanie", "Konfiguracja › Asystent, Leo i AI", "/panel/asystent?tab=behavior", "bi-chat-heart", "podpowiedzi dymek raport leo godzina"),
        new("Klucz AI i model (OpenRouter)", "Konfiguracja › Asystent, Leo i AI", "/panel/asystent?tab=ai", "bi-stars", "openrouter klucz api model llm ai włącz"),
        new("Budżet i koszty AI", "Konfiguracja › Asystent, Leo i AI", "/panel/asystent?tab=ai", "bi-coin", "koszty limit miesięczny dolary zużycie"),
        new("Garmin (zegarki klientów)", "Konfiguracja › Oferta i treści", "/panel/garmin", "bi-smartwatch", "zegarki sen regeneracja aktywności"),
        new("Abonamenty trenerów (Stripe)", "Konfiguracja › Płatności", "/panel/stripe", "bi-credit-card-2-front", "stripe karta subskrypcje webhook"),
        new("Bramki płatności sklepu", "Konfiguracja › Płatności", "/panel/payment-gateways", "bi-wallet2", "payu przelewy24 autopay blik"),
        new("Forma działalności i dane sprzedawcy", "Pieniądze › Księgowość", "/panel/ksiegowosc?tab=ustawienia", "bi-building", "firma nip działalność nierejestrowana faktury rachunki ryczałt"),
        new("Ewidencja sprzedaży", "Pieniądze › Księgowość", "/panel/ksiegowosc?tab=ewidencja", "bi-journal-check", "ewidencja przychodów limit działalności"),
        new("Koszty", "Pieniądze › Księgowość", "/panel/ksiegowosc?tab=koszty", "bi-receipt-cutoff", "wydatki koszty faktury zakupowe"),

        // Powiadomienia i bezpieczeństwo
        new("E-mail administratora (powiadomienia)", "Trenerzy › Zgłoszenia", "/panel/orders", "bi-at", "adres admina powiadomienia alarmy raporty"),
        new("Alarm przy fali błędów", "System › Alarmy", "/panel/alerts", "bi-activity", "błędy alert e-mail"),
        new("Hasło do Portalu", "Konto", "/panel/change-password", "bi-key", "zmień hasło logowanie"),
        new("Weryfikacja dwuetapowa (2FA)", "Bezpieczeństwo", "/panel/bezpieczenstwo", "bi-shield-check", "2fa kod aplikacja authenticator"),
        new("Wymagaj 2FA od administratorów", "System › Administratorzy", "/panel/administratorzy", "bi-shield-lock", "2fa wymagane admini"),
        new("Historia logowań", "Konfiguracja › Bezpieczeństwo", "/panel/login-logs", "bi-clock-history", "logowania kto skąd ip"),
    ];

    /// <summary>Wszystko, co znajdzie wyszukiwarka: strony z menu (ścieżka = grupa) i ustawienia ze środka stron.</summary>
    public static IEnumerable<Entry> SearchEntries()
    {
        foreach (var s in Sections)
            foreach (var i in s.Items)
                yield return new(i.Title, s.Title ?? "Panel", i.Href, i.Icon, i.Keywords);
        foreach (var i in Footer.Where(f => !f.External))
            yield return new(i.Title, "Panel", i.Href, i.Icon, i.Keywords);
        foreach (var e in Settings) yield return e;
    }

    /// <summary>Indeks dla panel-search.js (JSON w stronie; znaki „&lt;” są zakodowane, więc nie zamkną znacznika script).</summary>
    public static string SearchJson() =>
        JsonSerializer.Serialize(SearchEntries().Select(e => new { t = e.Title, p = e.Path, h = e.Href, i = e.Icon, k = e.Keywords }));
}
