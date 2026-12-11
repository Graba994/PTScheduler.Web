namespace PTScheduler.Portal.Services.Seo;

/// <summary>
/// Strony pod wyszukiwarkę (SeoPage.razor): frazy, których trenerzy szukają w Google, i uczciwe porównania.
/// Jedna strona = jeden wpis; adres musi mieć też dyrektywę @page w SeoPage.razor (pilnuje tego test). Trafiają do sitemap.xml.
/// Funkcje z płatnych planów opisujemy jako „w wybranych planach” — bez obietnic, których plan klienta nie spełni.
/// </summary>
public static class SeoPages
{
    public enum Mark { Yes, Partly, No }
    public sealed record Feature(string Icon, string Title, string Text);
    public sealed record Row(string Topic, string Us, Mark Them, string ThemText, Mark UsMark = Mark.Yes);
    public sealed record Step(string Title, string Text);
    public sealed record Faq(string Q, string A);
    public sealed record Box(string Title, string Text);
    public sealed record Page(string Title, string Description, string Eyebrow, string H1, string Lead, string Other,
        string FeaturesTitle, Feature[] Features, string TableTitle, Row[] Rows, string StepsTitle, Step[] Steps,
        Box? Honest, Faq[] Faq, string? Note);

    public static readonly Feature[] CoreFeatures =
    [
        new("bi-calendar2-check", "Zapisy 24/7", "Klient sam wybiera wolny termin z Twoich godzin pracy — bez wymiany wiadomości."),
        new("bi-credit-card", "Płatności online", "BLIK, karta albo przelew przy zapisie. Pakiety treningów odliczają się same."),
        new("bi-bell", "Przypomnienia", "E-mail albo powiadomienie na telefonie przed treningiem — mniej nieobecności."),
        new("bi-clipboard2-pulse", "Plany i postępy", "Plany treningowe, pomiary i zdjęcia sylwetki w aplikacji klienta."),
        new("bi-phone", "Twoja aplikacja", "Twoja nazwa, logo i kolor. Klient dodaje ją do ekranu telefonu jednym kliknięciem."),
        new("bi-window", "Strona internetowa", "Gotowe szablony dla różnych specjalizacji i własna domena w wyższych planach.")
    ];

    public static readonly Dictionary<string, Page> All = new()
    {
        ["/aplikacja-dla-trenera-personalnego"] = new(
            "Aplikacja dla trenera personalnego — zapisy, płatności i plany | Hantly",
            "Własna aplikacja i strona trenera personalnego: klienci sami zapisują się na treningi, płacą BLIK-iem i dostają przypomnienia. Zbudujesz ją w minutę, okres próbny za darmo.",
            "Aplikacja dla trenera personalnego",
            "Aplikacja dla trenera personalnego, która wygląda jak Twoja",
            "Zapisy, płatności, przypomnienia i plany treningowe w jednym miejscu — pod Twoją nazwą, logo i kolorem. Klienci mają ją na telefonie, a Ty przestajesz gonić ich o terminy i przelewy.",
            "",
            "Co dostajesz", CoreFeatures,
            "", [],
            "Jak to działa",
            [
                new("Budujesz w kreatorze", "Nazwa, specjalizacja, kolor i oferta — podgląd aplikacji i strony składa się na żywo."),
                new("Publikujesz", "Potwierdzasz e-mail, a aplikacja startuje zwykle w około minutę. Dane z kreatora są już na miejscu."),
                new("Wysyłasz link klientom", "Klienci zapisują się i płacą sami. Ty ustawiasz tylko godziny pracy.")
            ],
            null,
            [
                new("Czy klienci muszą pobierać aplikację ze sklepu?", "Nie. Aplikację otwiera się z linku i dodaje do ekranu telefonu jednym kliknięciem — działa jak zwykła aplikacja, z Twoją ikoną i powiadomieniami."),
                new("Ile to kosztuje?", "Jest plan darmowy dla kilku klientów i płatne plany z okresem próbnym. Abonament możesz rozliczać miesięcznie albo rocznie (taniej) i zrezygnować w każdej chwili."),
                new("Czy mogę mieć własną domenę, np. mojestudio.pl?", "Tak, w wyższych planach. Aplikacja działa od razu pod adresem w naszej domenie, a własną domenę podłączasz w dowolnym momencie."),
                new("Kto jest właścicielem danych klientów?", "Ty. Jesteś administratorem danych swoich klientów, a my przetwarzamy je wyłącznie na Twoje zlecenie, żeby aplikacja działała."),
                new("Czy nadaje się dla małego studia z kilkoma trenerami?", "Tak. Wyższe plany pozwalają dodać więcej trenerów, a każdy ma swój grafik i klientów.")
            ],
            null),

        ["/porownanie/excel-i-whatsapp"] = new(
            "Excel i WhatsApp czy aplikacja dla trenera? Porównanie | Hantly",
            "Grafik w Excelu i zapisy przez WhatsApp działają — do czasu. Porównanie z aplikacją dla trenera: zapisy, przypomnienia, płatności, pakiety i plany treningowe.",
            "Excel i WhatsApp czy aplikacja",
            "Excel i WhatsApp czy aplikacja dla trenera?",
            "Na start wystarczy arkusz i czat. Kłopot zaczyna się przy kilkunastu klientach: przesuwanie terminów w wiadomościach, sprawdzanie przelewów i liczenie wejść z pakietów zabiera godziny w tygodniu.",
            "Excel + WhatsApp",
            "", [],
            "Porównanie na co dzień",
            [
                new("Zapisy na treningi", "Klient sam wybiera wolny termin, o każdej porze", Mark.No, "Wymiana wiadomości i ręczne wpisywanie do arkusza"),
                new("Przypomnienia", "Automatycznie: e-mail albo powiadomienie", Mark.No, "Ręcznie albo wcale"),
                new("Płatności", "BLIK lub karta przy zapisie, potwierdzenie od razu", Mark.Partly, "Przelewy do sprawdzania na koncie"),
                new("Pakiety treningów", "Wejścia odliczają się same, klient widzi, ile zostało", Mark.Partly, "Liczenie w arkuszu, łatwo o pomyłkę"),
                new("Odwołania", "Twoje zasady odwołań pilnowane automatycznie", Mark.No, "Negocjacje na czacie"),
                new("Plany treningowe", "W aplikacji klienta, z postępami i historią", Mark.Partly, "PDF-y i zdjęcia gubiące się w czacie"),
                new("Wizerunek", "Twoja aplikacja i strona z logo", Mark.No, "Prywatny numer telefonu"),
                new("Koszt", "Plan darmowy na start, potem abonament", Mark.Yes, "Za darmo — płacisz swoim czasem")
            ],
            "Jak przejść bez rewolucji",
            [
                new("Zacznij od nowych klientów", "Nowym osobom od razu wysyłaj link do zapisów — stali klienci mogą dołączać stopniowo."),
                new("Przenieś stałe terminy", "Stałych klientów dodasz ręcznie, a powtarzające się treningi zaplanujesz raz."),
                new("Wyłącz arkusz po miesiącu", "Gdy wszyscy zapisują się w aplikacji, arkusz przestaje być potrzebny.")
            ],
            new("Kiedy Excel naprawdę wystarczy", "Jeśli masz kilku stałych klientów w stałych godzinach i rozliczasz się gotówką, arkusz i czat w zupełności wystarczą. Aplikacja zaczyna się opłacać, gdy terminy się zmieniają, klientów przybywa albo chcesz sprzedawać pakiety."),
            [
                new("Czy klienci będą chcieli zapisywać się przez aplikację?", "Zwykle tak — zapis zajmuje kilka sekund, a przypomnienie przychodzi samo. Tym, którzy wolą pisać, nadal możesz wpisać trening ręcznie."),
                new("Czy mogę dalej rozmawiać z klientami na czacie?", "Tak. W aplikacji jest też czat z klientem, więc wiadomości o treningach są w jednym miejscu, oddzielone od prywatnych."),
                new("Ile czasu zajmuje przejście?", "Aplikację zbudujesz w kilka minut. Godziny pracy i oferta to kolejne kilkanaście minut — potem wysyłasz link."),
                new("Co jeśli klient nie ma smartfona?", "Wpiszesz jego treningi ręcznie, a przypomnienia pójdą e-mailem.")
            ],
            null),

        ["/porownanie/systemy-rezerwacji"] = new(
            "Aplikacja trenera czy system rezerwacji (np. Booksy)? | Hantly",
            "Czym różni się aplikacja dla trenera personalnego od ogólnego systemu rezerwacji wizyt, np. Booksy: marka, plany treningowe, pakiety, pomiary i to, skąd przychodzą klienci.",
            "Aplikacja trenera czy system rezerwacji",
            "Aplikacja trenera czy system rezerwacji wizyt?",
            "Ogólne systemy rezerwacji, np. Booksy, świetnie sprawdzają się w salonach i gabinetach. Trener potrzebuje czegoś więcej niż kalendarza: planów treningowych, pakietów, postępów klientów — i własnej marki.",
            "System rezerwacji wizyt",
            "", [],
            "Co jest inne",
            [
                new("Pod czyją marką", "Twoja aplikacja, ikona i strona — klient widzi tylko Ciebie", Mark.Partly, "Zwykle marka i aplikacja dostawcy, a w katalogu obok inne firmy"),
                new("Nowi klienci z katalogu", "Nie — nowych klientów zdobywasz we własnym zakresie, np. ze strony i social mediów", Mark.Yes, "Tak — to duża zaleta katalogów z ruchem", Mark.No),
                new("Plany treningowe i postępy", "Plany, ćwiczenia z wideo, historia treningów", Mark.No, "Zwykle brak — to narzędzia do umawiania wizyt"),
                new("Pakiety i karnety", "Pakiety treningów i karnety odliczają się same", Mark.Partly, "Zależy od dostawcy i planu"),
                new("Treningi w parach i grupach", "Wspólny trening dla dwojga i małe grupy z limitem miejsc", Mark.Partly, "Zależy od dostawcy"),
                new("Ankiety, pomiary, zdjęcia sylwetki", "Wywiad zdrowotny, pomiary i zdjęcia postępów", Mark.No, "Zwykle brak"),
                new("Strona internetowa", "Gotowe szablony dla trenerów, własna domena w wyższych planach", Mark.Partly, "Zwykle profil w katalogu dostawcy")
            ],
            "", [],
            new("Kiedy wybrać katalog, a kiedy własną aplikację", "Jeśli większość nowych klientów ma przychodzić z wyszukiwarki dostawcy, katalog ma sens. Jeśli klienci przychodzą z polecenia, Instagrama albo z Twojej strony i zostają na miesiące, liczy się prowadzenie ich treningów i Twoja marka — wtedy lepiej sprawdza się aplikacja dla trenera. Oba rozwiązania można też łączyć."),
            [
                new("Czy mogę mieć profil w katalogu i własną aplikację jednocześnie?", "Tak. Wielu trenerów zdobywa część nowych klientów z katalogów, a stałych prowadzi we własnej aplikacji — z planami, pakietami i postępami."),
                new("Czy klient musi zakładać konto u Was?", "Klient zakłada konto w Twojej aplikacji — pod Twoją nazwą i adresem. Nie widzi w niej innych trenerów."),
                new("Czy pobieracie prowizję od rezerwacji?", "Nie. Płacisz stały abonament za plan, a płatności klientów trafiają przez Twoją bramkę płatności na Twoje konto."),
                new("Czy przeniosę klientów z innego systemu?", "Klientów dodasz ręcznie, a przy większej liczbie napisz do nas — pomożemy z przeniesieniem.")
            ],
            "Nazwy innych firm służą wyłącznie do opisu rodzaju rozwiązania. Funkcje i ceny u innych dostawców się zmieniają — przed decyzją sprawdź ich aktualną ofertę."),

        ["/program-do-zapisow-na-treningi"] = new(
            "Program do zapisów na treningi personalne online | Hantly",
            "Program do zapisów na treningi: klient sam wybiera wolny termin, płaci BLIK-iem i dostaje przypomnienie. Bez wymiany wiadomości i dopisywania do arkusza.",
            "Program do zapisów na treningi",
            "Program do zapisów na treningi, z którego klienci naprawdę korzystają",
            "Klient otwiera Twoją aplikację, widzi wolne godziny i zapisuje się w kilka sekund — o 23:00 też. Ty nie odpisujesz na „a jutro o 18 da radę?”, tylko widzisz gotowy grafik.",
            "",
            "Co robi za Ciebie",
            [
                new("bi-calendar2-check", "Wolne terminy z Twoich godzin", "Ustawiasz godziny pracy i długość treningu — klient widzi tylko to, co naprawdę jest wolne."),
                new("bi-shield-check", "Zasady odwołań", "Do kiedy można odwołać bez utraty wejścia — aplikacja pilnuje tego sama."),
                new("bi-bell", "Przypomnienie dzień wcześniej", "E-mail albo powiadomienie na telefonie (SMS w wybranych planach)."),
                new("bi-hourglass-split", "Powiadom o wolnym terminie", "Klient zaznacza, kiedy mu pasuje, i dostaje wiadomość, gdy ktoś zwolni miejsce."),
                new("bi-repeat", "Stałe terminy", "Klient trenuje we wtorki i czwartki o 7:00? Ustawiasz serię raz na cały miesiąc."),
                new("bi-people", "Pary i małe grupy", "Wspólny trening dla dwojga albo grupa z limitem miejsc.")
            ],
            "", [],
            "Jak zacząć",
            [
                new("Ustaw godziny pracy", "Dni, godziny i przerwy — także różne w różne tygodnie."),
                new("Dodaj ofertę", "Rodzaje treningów, czas trwania i ceny albo pakiety."),
                new("Wyślij link klientom", "Link do zapisów wklejasz w bio na Instagramie, w WhatsAppie i na stronie.")
            ],
            null,
            [
                new("Czy klient musi zakładać konto?", "Tak, raz — imię, e-mail i hasło. Dzięki temu widzi swoje treningi, pakiety i plany, a Ty wiesz, kto się zapisał."),
                new("Czy mogę zatwierdzać zapisy ręcznie?", "Możesz w każdej chwili przełożyć albo odwołać trening i wpisać trening ręcznie. Klient dostaje wtedy informację o zmianie."),
                new("Czy zapisy działają razem z moim Kalendarzem Google?", "Tak, w planach z integracją Google: wizyty trafiają do Twojego kalendarza, a zajęte godziny z kalendarza blokują zapisy."),
                new("Ile kosztuje program do zapisów?", "Jest plan darmowy dla kilku klientów i płatne plany z okresem próbnym — bez prowizji od rezerwacji.")
            ],
            null),

        ["/grafik-trenera-personalnego"] = new(
            "Grafik trenera personalnego — kalendarz treningów online | Hantly",
            "Grafik trenera personalnego w telefonie: dzień, tydzień, stałe terminy klientów, przekładanie jednym ruchem i plan dnia od asystenta każdego ranka.",
            "Grafik trenera personalnego",
            "Grafik trenera personalnego, który układa się sam",
            "Zapisy klientów, stałe terminy, przełożenia i odwołania lądują w jednym kalendarzu. Rano wiesz, kto przychodzi, kto ma ostatnie wejście w pakiecie i kto jeszcze nie zapłacił.",
            "",
            "Co jest w grafiku",
            [
                new("bi-calendar-week", "Dzień i tydzień", "Widok na telefonie i komputerze, z wolnymi okienkami między treningami."),
                new("bi-repeat", "Serie i szablon tygodnia", "Stałych klientów ustawiasz raz, a dobry tydzień kopiujesz na kolejne — z podglądem kolizji."),
                new("bi-arrow-left-right", "Przełóż albo odwołaj", "Klient dostaje informację od razu, a zwolniony termin wraca do zapisów."),
                new("bi-sunrise", "Poranny plan dnia", "Asystent podpowiada: pierwsza wizyta, 10. trening, płatność na miejscu, ostatnie wejście w pakiecie."),
                new("bi-google", "Kalendarz Google", "Wizyty w Twoim Kalendarzu Google, a prywatne spotkania blokują grafik (w wybranych planach)."),
                new("bi-camera-video", "Treningi online", "Link do spotkania Google Meet dołącza się do wizyty sam (w wybranych planach).")
            ],
            "", [],
            "", [],
            null,
            [
                new("Czy grafik działa na telefonie?", "Tak. Aplikację trenera dodajesz do ekranu telefonu i masz grafik zawsze pod ręką."),
                new("Czy kilku trenerów może mieć osobne grafiki?", "Tak, w planach dla zespołu każdy trener ma swój grafik i klientów, a właściciel widzi całość."),
                new("Czy mogę zablokować urlop?", "Tak — blokujesz dni albo godziny, a klienci nie zobaczą ich w zapisach."),
                new("Co z treningami w plenerze albo u klienta?", "Rodzaj treningu i miejsce opisujesz w ofercie — klient widzi je przy zapisie.")
            ],
            null),

        ["/platnosci-online-dla-trenera"] = new(
            "Płatności online dla trenera personalnego — BLIK i karta | Hantly",
            "Jak pobierać płatności od klientów trenera: BLIK i karta przy zapisie, pakiety opłacane z góry, przypomnienia o zaległościach i gotówka zapisana w jednym miejscu.",
            "Płatności online dla trenera",
            "Jak pobierać płatności od klientów — bez sprawdzania przelewów",
            "Klient płaci przy zapisie albo kupuje pakiet z góry. Pieniądze trafiają przez Twoją bramkę płatności na Twoje konto, a Ty widzisz, kto zapłacił, kto zalega i ile zostało w pakiecie.",
            "",
            "Jak to działa",
            [
                new("bi-credit-card", "BLIK i karta", "Bramka PayU albo Przelewy24 podłączona do Twojego konta — bez naszej prowizji od płatności."),
                new("bi-box-seam", "Pakiety z góry", "Klient kupuje np. 10 treningów, a wejścia odliczają się same."),
                new("bi-cash-coin", "Płatność na miejscu", "Gotówkę albo przelew zapisujesz jednym kliknięciem — wszystko w jednym rejestrze."),
                new("bi-exclamation-circle", "Zaległości", "Lista osób, które nie zapłaciły, z przypomnieniem do wysłania."),
                new("bi-clock-history", "Porzucone płatności", "Termin opłacany online, którego nikt nie opłacił w 15 minut, wraca do grafiku."),
                new("bi-file-earmark-zip", "Paczka dla księgowej", "Zestawienie miesiąca w CSV i PDF, a faktury dla firm także do KSeF (w wybranych planach).")
            ],
            "", [],
            "Od czego zacząć",
            [
                new("Załóż konto w bramce płatności", "PayU albo Przelewy24 — jako firma. Weryfikacja trwa zwykle kilka dni."),
                new("Wklej klucze w ustawieniach", "Aplikacja sprawdzi połączenie testową płatnością."),
                new("Włącz płatność przy zapisie albo pakiety", "Możesz też zostawić płatność na miejscu dla stałych klientów.")
            ],
            new("Czy zawsze płatność z góry?", "Nie musisz. Wielu trenerów wymaga płatności przy pierwszym treningu i przy pakietach, a stałym klientom zostawia gotówkę. Płatność z góry wyraźnie zmniejsza liczbę nieobecności, bo odwołanie w ostatniej chwili kosztuje wejście."),
            [
                new("Czy pobieracie prowizję od płatności?", "Nie. Płacisz stały abonament, a prowizję pobiera tylko operator płatności według swojego cennika."),
                new("Czy potrzebuję firmy?", "Do bramki płatności online — tak. Bez firmy możesz zapisywać płatności gotówką i przelewem ręcznie."),
                new("Czy klient dostaje potwierdzenie?", "Tak — potwierdzenie płatności i aktualny stan pakietu widzi w aplikacji."),
                new("Czy płatności online są w darmowym planie?", "Płatności online są w płatnych planach. Szczegóły w cenniku.")
            ],
            null),

        ["/karnety-na-treningi-personalne"] = new(
            "Karnety i pakiety treningów personalnych w aplikacji | Hantly",
            "Karnety na treningi personalne bez liczenia w zeszycie: pakiety wejść, karnety odnawiane co miesiąc, vouchery na prezent i przypomnienie, gdy kończą się treningi.",
            "Karnety na treningi personalne",
            "Karnety i pakiety treningów, które liczą się same",
            "Sprzedajesz pakiet 8 albo 12 treningów, a aplikacja odlicza wejścia, pilnuje ważności i przypomina klientowi, kiedy czas na kolejny. Koniec z „to ile mi jeszcze zostało?”.",
            "",
            "Co możesz sprzedawać",
            [
                new("bi-box-seam", "Pakiety wejść", "Np. 4, 8 lub 12 treningów z datą ważności — wejścia odliczają się przy każdym treningu."),
                new("bi-arrow-repeat", "Karnety co miesiąc", "Stała opłata co miesiąc i nowy pakiet wejść — przypomnienia o płatności idą same."),
                new("bi-gift", "Vouchery na prezent", "Bon na trening albo pakiet do kupienia dla kogoś bliskiego."),
                new("bi-tag", "Kody rabatowe", "Promocja na start, na święta albo dla poleconych."),
                new("bi-bell", "Kończący się pakiet", "Klient dostaje wiadomość, gdy zostały 1–2 treningi albo pakiet wygasa za tydzień."),
                new("bi-person-check", "Klient widzi stan", "W aplikacji widać, ile wejść zostało i do kiedy.")
            ],
            "", [],
            "Jak ustawić pierwszy pakiet",
            [
                new("Dodaj pakiet w ofercie", "Liczba treningów, cena i ważność, np. 8 treningów na 6 tygodni."),
                new("Zdecyduj o płatności", "Online przy zakupie albo zapisana ręcznie po płatności gotówką."),
                new("Wyślij link do sklepu", "Klient kupuje pakiet w aplikacji i od razu zapisuje się na treningi.")
            ],
            null,
            [
                new("Czy mogę dać klientowi pakiet ręcznie?", "Tak — np. po płatności gotówką dodajesz pakiet w profilu klienta."),
                new("Co z treningiem odwołanym w ostatniej chwili?", "Decydują Twoje zasady odwołań: wejście przepada albo wraca do pakietu."),
                new("Czy karnety odnawiane i vouchery są w każdym planie?", "Pakiety wejść są dostępne od początku, a karnety odnawiane co miesiąc, vouchery i kody rabatowe są w wybranych planach."),
                new("Czy pakiet może obejmować treningi w parze?", "Tak — trening w parze to osobny rodzaj treningu z własną ceną i pakietami.")
            ],
            null),

        ["/aplikacja-do-planow-treningowych"] = new(
            "Aplikacja do planów treningowych dla klientów trenera | Hantly",
            "Plany treningowe w telefonie klienta: ćwiczenia z wideo i mapą mięśni, ciężary z poprzedniego treningu, postępy, pomiary i plan wysłany na zegarek Garmin.",
            "Aplikacja do planów treningowych",
            "Plany treningowe, które klient ma w telefonie — nie w PDF-ie",
            "Układasz plan raz, a klient ćwiczy z nim w aplikacji: widzi ćwiczenie z wideo, ciężar z ostatniego razu i odhacza serie. Ty widzisz, co zrobił, ile podniósł i czy robi postępy.",
            "",
            "Co dostaje klient i Ty",
            [
                new("bi-clipboard-pulse", "Trening na żywo", "Serie, powtórzenia i ciężary wpisywane w trakcie — z podpowiedzią z poprzedniego treningu."),
                new("bi-play-btn", "Ćwiczenia z wideo", "Gotowy katalog ćwiczeń i Twoje własne filmy."),
                new("bi-person-arms-up", "Mapa mięśni", "Postać z pracującymi mięśniami przy każdym ćwiczeniu."),
                new("bi-graph-up-arrow", "Postępy i rekordy", "Historia ciężarów, rekordy i podsumowanie po treningu."),
                new("bi-rulers", "Pomiary i zdjęcia", "Waga, obwody i zdjęcia sylwetki w jednym miejscu."),
                new("bi-smartwatch", "Zegarki Garmin", "Gotowość klienta przed treningiem i plan wysłany na zegarek (w wybranych planach).")
            ],
            "", [],
            "Jak to wygląda w praktyce",
            [
                new("Tworzysz plan", "Z katalogu ćwiczeń albo z propozycji asystenta na podstawie historii klienta — Ty decydujesz, co zostaje."),
                new("Klient ćwiczy z telefonem", "Także sam, bez Ciebie — wpisuje ciężary i powtórzenia."),
                new("Widzisz efekty", "Postępy, regularność i samopoczucie z krótkich ankiet po treningu.")
            ],
            null,
            [
                new("Czy klient musi pobierać aplikację ze sklepu?", "Nie. Aplikację otwiera się z linku i dodaje do ekranu telefonu — z Twoją ikoną."),
                new("Czy asystent AI układa plany sam?", "Asystent tylko proponuje plan na podstawie historii klienta. Ty go poprawiasz i zatwierdzasz. Do AI nie trafiają imiona ani dane kontaktowe klientów."),
                new("Czy mogę dodać własne ćwiczenia z filmem?", "Tak. Filmy mogą być z YouTube albo — w wyższych planach — z naszego odtwarzacza bez reklam."),
                new("Czy plany są w darmowym planie?", "Plany treningowe są w płatnych planach. Szczegóły w cenniku.")
            ],
            null),

        ["/treningi-online"] = new(
            "Jak zacząć prowadzić treningi online — poradnik dla trenera | Hantly",
            "Treningi online krok po kroku: rozmowy wideo, plany w aplikacji klienta, kursy wideo do sprzedaży i płatności z góry. Co jest potrzebne na start.",
            "Treningi online",
            "Jak zacząć prowadzić treningi online",
            "Treningi online to nie tylko rozmowa wideo. Klient potrzebuje planu w telefonie, kontaktu z Tobą i poczucia, że ktoś widzi jego postępy. Ty — zapisów, płatności z góry i porządku.",
            "",
            "Trzy modele treningów online",
            [
                new("bi-camera-video", "Trening na żywo przez wideo", "Umówiona godzina, link Google Meet dołącza się do wizyty sam (w wybranych planach)."),
                new("bi-clipboard-pulse", "Prowadzenie z planem", "Klient ćwiczy sam z planem w aplikacji, a Ty sprawdzasz wyniki i poprawiasz plan."),
                new("bi-mortarboard", "Kursy wideo", "Program nagrany raz i sprzedawany wielu osobom — zarabiasz bez prowadzenia treningu.")
            ],
            "", [],
            "Od czego zacząć",
            [
                new("Wybierz model", "Na start najprościej: prowadzenie z planem + krótka rozmowa wideo co tydzień albo dwa."),
                new("Ustaw ofertę i płatność z góry", "Pakiet miesięczny albo karnet odnawiany co miesiąc — online łatwiej o płatność z góry niż o gotówkę."),
                new("Przygotuj wywiad na start", "Ankieta zdrowotna i cele klienta przed pierwszym planem."),
                new("Pokaż efekty", "Pomiary, zdjęcia i podsumowanie miesiąca — to najlepiej zatrzymuje klientów online.")
            ],
            new("Kiedy online się nie sprawdzi", "Osoby po kontuzji albo zupełnie początkujące często potrzebują najpierw kilku treningów na żywo, żeby nauczyć się techniki. Dobrze działa model mieszany: kilka spotkań stacjonarnie, potem prowadzenie online."),
            [
                new("Czy potrzebuję osobnej platformy do wideo?", "Nie. Wystarczy konto Google — link do spotkania Meet tworzy się przy wizycie."),
                new("Jak kontrolować technikę klienta online?", "Klient może nagrać ćwiczenie i wysłać je na czacie, a Ty odpowiadasz uwagami."),
                new("Ile brać za prowadzenie online?", "Zwykle mniej niż za trening na żywo za godzinę, ale więcej za miesiąc opieki. Policz, ile czasu tygodniowo poświęcasz jednej osobie."),
                new("Czy mogę sprzedawać kursy wideo bez prowadzenia klientów?", "Tak, w planach z kursami wideo — klient kupuje dostęp i ogląda lekcje w Twojej aplikacji.")
            ],
            null),

        ["/cennik-trenera-personalnego"] = new(
            "Ile kosztuje trener personalny? Jak ustalić swój cennik | Hantly",
            "Jak trener personalny może ustalić cenę treningu: koszty, czas poza treningiem, pakiety, trening w parze i online. Prosty sposób liczenia krok po kroku.",
            "Jak ustalić cennik trenera",
            "Ile brać za trening personalny? Policz to, zamiast zgadywać",
            "Ceny treningów bardzo się różnią między miastami i specjalizacjami, dlatego lepiej policzyć własną stawkę niż kopiować cudzą. Liczy się nie tylko godzina na sali, ale też dojazdy, plany, wiadomości i wolne okienka.",
            "",
            "", [],
            "", [],
            "Jak policzyć stawkę",
            [
                new("Ustal miesięczny cel", "Ile chcesz zarobić na rękę + składki, podatek, sala, sprzęt, aplikacje, kursy i dojazdy."),
                new("Policz realne godziny", "Ile treningów prowadzisz w miesiącu, gdy uwzględnisz odwołania, urlop i wolne okienka — zwykle mniej, niż się wydaje."),
                new("Podziel cel przez godziny", "To Twoja minimalna cena treningu. Poniżej niej dopłacasz do pracy."),
                new("Dodaj czas poza treningiem", "Plany, wiadomości i analizowanie postępów to też praca — wlicz je w cenę albo w pakiet."),
                new("Sprawdź rynek w swojej okolicy", "Porównaj się z trenerami o podobnym doświadczeniu i specjalizacji, nie z najtańszą ofertą w mieście.")
            ],
            new("Pakiety zamiast pojedynczych treningów", "Pakiet 8–12 treningów z lekką zniżką daje Ci stały przychód, a klientowi powód, żeby trenować regularnie. Pojedynczy trening może być droższy — to normalne. Dobrze sprawdza się też trening w parze: niższa cena dla osoby, wyższa za godzinę dla Ciebie."),
            [
                new("Czy podawać ceny na stronie?", "Zwykle tak — klient, który zna cenę, szybciej się zapisuje, a Ty nie tracisz czasu na pytania „ile kosztuje?”."),
                new("Jak podnieść ceny stałym klientom?", "Uprzedź z wyprzedzeniem (np. miesiąc), wyjaśnij krótko powód i daj możliwość kupienia pakietu po starej cenie przed zmianą."),
                new("Ile brać za trening online?", "Prowadzenie online częściej wycenia się za miesiąc opieki niż za godzinę — policz czas, który poświęcasz jednej osobie w tygodniu."),
                new("Czy aplikacja pomaga w sprzedaży pakietów?", "Tak. Klient kupuje pakiet w aplikacji, wejścia odliczają się same, a przed końcem pakietu dostaje przypomnienie.")
            ],
            "To poradnik ogólny — nie jest poradą podatkową. W sprawach podatków i składek zapytaj księgową."),

        ["/nieobecnosci-klientow"] = new(
            "Jak ograniczyć nieobecności klientów na treningach | Hantly",
            "Klienci odwołują treningi w ostatniej chwili? Przypomnienia dzień wcześniej, jasne zasady odwołań, płatność z góry i szybkie zapełnianie zwolnionych terminów.",
            "Mniej nieobecności klientów",
            "Jak ograniczyć nieobecności i odwołania w ostatniej chwili",
            "Każdy pusty termin to stracony zarobek. Większość nieobecności nie wynika ze złej woli, tylko z zapominania i braku konsekwencji — oba problemy da się rozwiązać automatycznie.",
            "",
            "Co działa",
            [
                new("bi-bell", "Przypomnienie dzień wcześniej", "E-mail lub powiadomienie na telefonie, a SMS dla osób bez aplikacji (w wybranych planach)."),
                new("bi-shield-check", "Jasne zasady odwołań", "Np. bezpłatnie do 12 godzin przed treningiem — aplikacja pilnuje ich sama, bez negocjacji."),
                new("bi-box-seam", "Płatność z góry", "Pakiet albo płatność przy zapisie — odwołanie w ostatniej chwili kosztuje wejście."),
                new("bi-hourglass-split", "Zwolniony termin wraca", "Osoby czekające na termin dostają wiadomość, gdy miejsce się zwolni."),
                new("bi-person-exclamation", "Sygnały ostrzegawcze", "Asystent podpowiada, kto trenuje rzadziej niż zwykle i może odejść.")
            ],
            "", [],
            "Wprowadź to w tydzień",
            [
                new("Spisz zasady odwołań", "Krótko i konkretnie — i pokaż je klientom przy zapisie."),
                new("Włącz przypomnienia", "Dla wszystkich klientów, z możliwością wyłączenia przez klienta."),
                new("Przejdź na pakiety", "Zacznij od nowych klientów, stałym zaproponuj pakiet przy najbliższej płatności.")
            ],
            null,
            [
                new("Czy klienci nie zniechęcą się zasadami odwołań?", "Jasne zasady zwykle odbierane są jako profesjonalizm. Ważne, żeby były znane z góry, a nie ogłaszane po fakcie."),
                new("Co z wyjątkowymi sytuacjami, np. chorobą?", "Zawsze możesz ręcznie przywrócić wejście do pakietu — aplikacja nie odbiera Ci decyzji."),
                new("Czy przypomnienia są darmowe?", "Przypomnienia e-mail i powiadomienia na telefonie są w cenie planu. SMS-y mają limit w abonamencie, a dodatkowe kupisz w sklepie.")
            ],
            null),

        ["/aplikacja-dla-studia-treningowego"] = new(
            "Aplikacja dla studia treningowego i zespołu trenerów | Hantly",
            "Aplikacja dla studia personalnego: kilku trenerów z własnymi grafikami, recepcja z ograniczonym dostępem, wspólna oferta, płatności i statystyki studia.",
            "Aplikacja dla studia treningowego",
            "Aplikacja dla studia treningowego z kilkoma trenerami",
            "Jedna aplikacja studia pod Twoją marką, a w środku osobne grafiki trenerów. Klient wybiera trenera i termin, recepcja widzi tylko to, co powinna, a Ty — wyniki całego studia.",
            "",
            "Dla zespołu",
            [
                new("bi-person-plus", "Trenerzy w zespole", "Każdy z własnym grafikiem, klientami i ofertą."),
                new("bi-person-badge", "Recepcja i asystenci", "Ograniczony dostęp, np. tylko grafik i płatności."),
                new("bi-people", "Role i uprawnienia", "Decydujesz, kto widzi finanse, a kto tylko swoich klientów."),
                new("bi-bar-chart-line", "Statystyki studia", "Kto trenuje regularnie, kto odpuszcza i co się sprzedaje."),
                new("bi-journal-text", "Historia zmian", "Wiesz, kto i kiedy przełożył trening albo zmienił cenę."),
                new("bi-globe2", "Własna domena", "Aplikacja i strona pod adresem studia, np. twojestudio.pl.")
            ],
            "", [],
            "", [],
            null,
            [
                new("Ilu trenerów mogę dodać?", "To zależy od planu — limity znajdziesz w cenniku. W każdej chwili możesz przejść na wyższy plan."),
                new("Czy klient może trenować u dwóch trenerów?", "Tak — ma jedno konto w aplikacji studia i zapisuje się do wybranego trenera."),
                new("Czy trenerzy widzą nawzajem swoich klientów?", "Tylko jeśli im na to pozwolisz w rolach i uprawnieniach."),
                new("Czy pomagacie we wdrożeniu?", "Tak — w wyższych planach jest priorytetowe wsparcie z rozmową wdrożeniową.")
            ],
            null),

        ["/strona-internetowa-dla-trenera"] = new(
            "Strona internetowa dla trenera personalnego | Hantly",
            "Strona internetowa trenera personalnego z zapisami online: szablony dla specjalizacji, oferta, cennik, opinie i przycisk „Zapisz się” prowadzący prosto do grafiku.",
            "Strona internetowa dla trenera",
            "Strona internetowa trenera, z której od razu można się zapisać",
            "Ładna strona to połowa sukcesu — druga połowa to przycisk, który prowadzi prosto do wolnych terminów. Strona i aplikacja korzystają z tych samych danych, więc nic nie przepisujesz dwa razy.",
            "",
            "Co jest na stronie",
            [
                new("bi-window", "Szablony dla specjalizacji", "Trening siłowy, odchudzanie, rehabilitacja ruchowa, joga i inne — z gotowymi tekstami do poprawienia."),
                new("bi-calendar2-check", "Zapisy ze strony", "Przycisk „Zapisz się” otwiera wolne terminy w Twojej aplikacji."),
                new("bi-tag", "Oferta i cennik", "Rodzaje treningów i pakiety pobierane z aplikacji — zmieniasz w jednym miejscu."),
                new("bi-chat-quote", "Opinie klientów", "Opinie pojawiają się na stronie po Twojej akceptacji."),
                new("bi-globe2", "Własna domena", "Adres w naszej domenie od razu, własna domena w wyższych planach."),
                new("bi-phone", "Dobra na telefonie", "Większość klientów wejdzie z Instagrama na telefonie — strona jest do tego przygotowana.")
            ],
            "", [],
            "", [],
            null,
            [
                new("Czy muszę znać się na stronach internetowych?", "Nie. Wybierasz szablon, poprawiasz teksty i zdjęcia — strona działa od razu."),
                new("Czy strona będzie widoczna w Google?", "Tak, strona jest gotowa dla wyszukiwarek. Na pozycję wpływają też treści, opinie i linki z innych stron."),
                new("Czy mogę mieć tylko stronę bez aplikacji?", "Strona i aplikacja działają razem — najwięcej daje właśnie to, że ze strony od razu można się zapisać."),
                new("Czy mogę podpiąć własną domenę później?", "Tak, w dowolnym momencie w wyższych planach.")
            ],
            null),

        ["/jak-zdobyc-klientow-trener-personalny"] = new(
            "Jak zdobyć i zatrzymać klientów jako trener personalny | Hantly",
            "Skąd trener personalny bierze klientów i jak ich zatrzymuje: polecenia z nagrodą, link w bio, vouchery, promocje na start i kontakt z osobami, które przestały przychodzić.",
            "Jak zdobywać klientów",
            "Jak zdobywać i zatrzymywać klientów — bez wydawania fortuny na reklamy",
            "Najtańszy klient to ten, który już u Ciebie trenuje, i ten, którego on poleci. Reklamy pomagają, ale stały grafik buduje się głównie z poleceń, dobrego pierwszego wrażenia i regularnego kontaktu.",
            "",
            "Co pomaga",
            [
                new("bi-gift", "Program poleceń", "Klient przyprowadza znajomego, a aplikacja sama przyznaje nagrodę po jego pierwszym treningu (w wybranych planach)."),
                new("bi-link-45deg", "Link do zapisów w bio", "Osoba z Instagrama zapisuje się od razu, zamiast pisać i czekać na odpowiedź."),
                new("bi-ticket-perforated", "Vouchery na prezent", "Klienci kupują treningi dla bliskich — szczególnie przed świętami."),
                new("bi-tag", "Promocja na start", "Kod rabatowy na pierwszy pakiet dla nowych osób."),
                new("bi-magic", "„Dawno Cię nie było”", "Automatyczna wiadomość do osób, które przestały się zapisywać."),
                new("bi-file-earmark-pdf", "Podsumowanie postępów", "Miesięczne podsumowanie z Twoim logo — klient widzi efekty i zostaje dłużej.")
            ],
            "", [],
            "Prosty plan na miesiąc",
            [
                new("Uporządkuj pierwsze wrażenie", "Strona z ofertą, opinie i zapis w kilka sekund."),
                new("Poproś stałych klientów o polecenie", "Z konkretną nagrodą — np. trening gratis po pierwszej wizycie znajomego."),
                new("Odezwij się do osób, które odpuściły", "Krótka, osobista wiadomość często wystarczy, żeby wróciły."),
                new("Pokazuj efekty klientów", "Za ich zgodą — przemiany i historie sprzedają lepiej niż reklama.")
            ],
            null,
            [
                new("Czy aplikacja sama znajdzie mi klientów?", "Nie — to nie jest katalog z ruchem. Pomaga zamienić zainteresowanie w zapis i zatrzymać klientów na dłużej."),
                new("Ile powinna wynosić nagroda za polecenie?", "Zwykle jeden trening gratis albo zniżka na kolejny pakiet — coś, co nie boli, a cieszy."),
                new("Jak często pisać do klientów?", "Rzadko i konkretnie: przypomnienia, gratulacje rekordów, informacja o promocji. Zbyt częste wiadomości zniechęcają.")
            ],
            null),

        ["/rozliczenia-trenera-personalnego"] = new(
            "Rozliczenia trenera personalnego i paczka dla księgowej | Hantly",
            "Przychody, zaległości i płatności klientów trenera w jednym miejscu. Miesięczna paczka dla księgowej w CSV i PDF, a faktury dla firm wysyłane do KSeF.",
            "Rozliczenia trenera",
            "Rozliczenia bez Excela: przychody, zaległości i paczka dla księgowej",
            "Płatności online, gotówka i przelewy trafiają do jednego rejestru. Na koniec miesiąca wysyłasz księgowej gotowe zestawienie, zamiast przepisywać przelewy z banku.",
            "",
            "Co masz pod ręką",
            [
                new("bi-graph-up-arrow", "Przychody", "Ile wpłynęło w miesiącu — z podziałem na pakiety, pojedyncze treningi i karnety."),
                new("bi-exclamation-circle", "Zaległości", "Kto nie zapłacił i za co, z przypomnieniem do wysłania jednym kliknięciem."),
                new("bi-file-earmark-zip", "Paczka dla księgowej", "Zestawienie miesiąca w CSV i PDF — do pobrania albo jako link e-mailem."),
                new("bi-cloud-upload", "KSeF", "Faktury dla firm wysyłane do Krajowego Systemu e-Faktur (w wybranych planach)."),
                new("bi-download", "Eksport danych", "Wszystkie dane w CSV albo JSON jednym kliknięciem.")
            ],
            "", [],
            "", [],
            null,
            [
                new("Czy aplikacja zastąpi księgową?", "Nie — porządkuje dane, które księgowa i tak potrzebuje, żeby nie trzeba było ich zbierać ręcznie."),
                new("Czy muszę wystawiać faktury przez aplikację?", "Nie musisz. Integracja z KSeF jest opcjonalna i włączasz ją w ustawieniach."),
                new("Czy finanse są w darmowym planie?", "Raporty finansowe i paczka dla księgowej są w płatnych planach. Szczegóły w cenniku.")
            ],
            "To opis funkcji aplikacji, a nie porada podatkowa. W sprawach podatków zapytaj księgową."),

        ["/porownanie/kalendarz-google"] = new(
            "Kalendarz Google czy aplikacja dla trenera? Porównanie | Hantly",
            "Kalendarz Google jest świetny do planowania dnia, ale nie przyjmie zapisów z płatnością ani nie policzy pakietów. Porównanie i jak połączyć oba narzędzia.",
            "Kalendarz Google czy aplikacja",
            "Kalendarz Google czy aplikacja dla trenera?",
            "Wielu trenerów prowadzi grafik w Kalendarzu Google — i słusznie, to dobre narzędzie. Brakuje w nim jednak tego, co zabiera najwięcej czasu: zapisów klientów, płatności i pakietów.",
            "Kalendarz Google",
            "", [],
            "Porównanie",
            [
                new("Twój plan dnia", "Grafik w aplikacji i — po połączeniu — w Twoim Kalendarzu Google", Mark.Yes, "Tak, to jego główna zaleta"),
                new("Zapisy klientów", "Klient sam wybiera wolny termin w Twojej aplikacji", Mark.Partly, "Strony rezerwacji w niektórych planach Google, bez płatności i pakietów"),
                new("Płatności i pakiety", "BLIK, karta, pakiety wejść odliczane same", Mark.No, "Brak"),
                new("Przypomnienia dla klientów", "Automatycznie, z Twoją marką", Mark.Partly, "Tylko dla osób zaproszonych do wydarzenia"),
                new("Plany treningowe i postępy", "W aplikacji klienta", Mark.No, "Brak"),
                new("Wideo spotkania", "Link Google Meet dodaje się do wizyty sam", Mark.Yes, "Tak, Google Meet")
            ],
            "Najlepiej razem",
            [
                new("Połącz kalendarz", "Wizyty z aplikacji trafiają do Kalendarza Google."),
                new("Prywatne sprawy blokują grafik", "Dentysta o 15:00 w Kalendarzu Google? Ta godzina znika z zapisów klientów."),
                new("Klienci zapisują się w aplikacji", "Z płatnością, pakietem i przypomnieniem.")
            ],
            null,
            [
                new("Czy muszę rezygnować z Kalendarza Google?", "Nie. Integracja działa w obie strony: wizyty trafiają do kalendarza, a zajęte godziny blokują zapisy (w wybranych planach)."),
                new("Czy klient widzi mój prywatny kalendarz?", "Nie. Klient widzi tylko wolne terminy — bez nazw i szczegółów Twoich wydarzeń."),
                new("Czy połączenie z Google jest bezpieczne?", "Łączysz się przez oficjalne logowanie Google i możesz odłączyć kalendarz w każdej chwili.")
            ],
            "Google i Google Meet są znakami towarowymi Google LLC. Opis funkcji innych usług może się zmieniać — sprawdź ich aktualną ofertę.")
    };
}

