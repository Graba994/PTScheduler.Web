# Hantly — konfiguracja Meta (Facebook) dla panelu mediów społecznościowych

Instrukcja dla asystenta z dostępem do przeglądarki (np. Claude w Chrome) i dla właściciela Hantly.
Nie zawiera żadnych haseł, tokenów ani sekretów.

---

## Prompt do wklejenia w nowym czacie

> Pomóż mi skonfigurować aplikację Meta dla mojego produktu Hantly według instrukcji z załączonego pliku
> `meta-konfiguracja-hantly.md`. Klikaj za mnie w przeglądarce na developers.facebook.com, ale:
> logowanie, hasła i kody 2FA wpisuję sam; tokenów i App Secret nie przepisuj do czatu
> ani nigdzie poza pole w moim panelu Hantly. Zatrzymaj się i zapytaj mnie, zanim cokolwiek opublikujesz,
> usuniesz albo zaakceptujesz w moim imieniu. Zaczynamy od etapu 1 (tylko Facebook).

---

## Kontekst

- **Hantly** to aplikacja SaaS dla trenerów personalnych (zapisy, plany treningowe, płatności), strona: https://hantly.pl
- **Panel administratora Hantly** (Portal): https://hantly.pl/panel → **Media społecznościowe** → zakładka **Kanały**
  (adres bezpośredni: https://hantly.pl/panel/social?t=polaczenie). Tam wkleja się App ID, App Secret i token.
- Panel publikuje posty na **Stronie Hantly na Facebooku** przez Graph API (wersja v24.0), pobiera komentarze,
  wiadomości (Messenger) i statystyki. Instagram i Threads dołączymy później.
- Właściciel ma **nowe konto Facebook** (osobiste, na imię i nazwisko), z którego zarządza **Stroną „Hantly”**.
- **Portfolio biznesowego (Business Manager) nie zakładamy** — wcześniej blokował je komunikat „Payment is disabled”.
  Połączenie idzie przez token użytkownika z Graph API Explorer, bez portfolio.

## Zasady bezpieczeństwa

1. Logowanie, hasła i kody 2FA wpisuje wyłącznie właściciel.
2. App Secret i tokeny (`EAA…`) trafiają tylko do pól w panelu Hantly — nie do czatu, notatek ani plików.
3. Nie łączymy portfolio biznesowego, nie dodajemy metod płatności, nie uruchamiamy reklam.
4. Przed publikacją czegokolwiek, zmianą trybu aplikacji albo akceptacją warunków — pytamy właściciela.

---

## Etap 1 — tylko Facebook (teraz)

### 1. Konto dewelopera
- Wejdź na https://developers.facebook.com i zaloguj się kontem, które zarządza Stroną Hantly.
- Jeśli pojawi się „Zacznij” / „Zarejestruj się jako deweloper” — przejdź rejestrację (akceptacja zasad, potwierdzenie telefonu SMS-em).

### 2. Nowa aplikacja
**Moje aplikacje → Utwórz aplikację**:
1. Nazwa: `Hantly Panel`, e-mail kontaktowy: firmowy e-mail właściciela.
2. Przypadek użycia: **„Zarządzaj wszystkim na swojej stronie”** (*Manage everything on your Page*).
   Jeśli nie widać — filtr „Wszystkie” albo „Zarządzanie treścią”.
3. Portfolio biznesowe: **„Nie chcę teraz łączyć portfolio biznesowego”**.
4. Dalej → **Utwórz aplikację** (Facebook może poprosić właściciela o hasło).

(Jeśli istnieje już stara aplikacja „hantly” z innego konta — tworzymy nową na nowym koncie; starą zostawiamy.)

### 3. Uprawnienia w przypadku użycia
W panelu aplikacji: **Przypadki użycia → „Zarządzaj wszystkim na swojej stronie” → Dostosuj / Uprawnienia**.
Upewnij się, że są dodane (poziom „Dostęp standardowy” wystarczy — publikujemy tylko na własnej Stronie):

```
pages_show_list
pages_read_engagement
pages_manage_posts
pages_manage_engagement
pages_read_user_content
read_insights
pages_messaging
```

### 4. Ustawienia podstawowe (potrzebne do trybu Live)
**Ustawienia aplikacji → Podstawowe**:
- **Adres URL polityki prywatności:** `https://hantly.pl/polityka-prywatnosci`
- **Instrukcje usuwania danych użytkownika (URL):** `https://hantly.pl/polityka-prywatnosci`
- **Ikona aplikacji (1024×1024):** właściciel wgrywa plik `https://hantly.pl/brand/social/hantly-profilowe.png` (Panel → Media społecznościowe → Biblioteka → Marka)
  (albo inne logo Hantly).
- **Kategoria:** Biznes i strony (albo „Biznes”).
- **Zapisz zmiany.**
- Odczytaj **Identyfikator aplikacji (App ID)** — można go podać w czacie (nie jest tajny).
- **Klucz tajny aplikacji (App Secret)** → „Pokaż” — **właściciel sam** kopiuje go do panelu Hantly (krok 7). Nie przepisywać do czatu.

### 5. Tryb aplikacji: Live
Na górze panelu przełącz **Tryb aplikacji: Programowanie → Live (Opublikowana)**.
W trybie programowania posty z aplikacji może widzieć tylko osoba z rolą w aplikacji.
Jeśli Meta prosi o coś jeszcze (np. weryfikację firmy, App Review) — **zatrzymaj się i opisz właścicielowi, co dokładnie chce Meta**.
Dla uprawnień na poziomie „Dostęp standardowy” i własnej Strony zwykle nie jest potrzebny App Review.

### 6. Token w Graph API Explorer
https://developers.facebook.com/tools/explorer
1. Po prawej: **Aplikacja Meta** = `Hantly Panel`; **Użytkownik lub strona** = **Token użytkownika**.
2. **Permissions** — dodaj wszystkie 7 uprawnień z kroku 3.
3. **Generate Access Token** → w okienku Facebooka wybierz **Stronę Hantly** i zatwierdź uprawnienia (klika właściciel).
4. Token (`EAA…`) **właściciel kopiuje sam** do panelu Hantly — nie wklejać go do czatu.

### 7. Połączenie w panelu Hantly
https://hantly.pl/panel/social?t=polaczenie → karta **„Facebook (i Instagram przez stronę)”**:
1. **App ID** — z kroku 4.
2. **App secret** — właściciel wkleja z kroku 4 (panel zapisuje go zaszyfrowany).
3. Pole **„EAA…”** — właściciel wkleja token z kroku 6.
4. **Pokaż moje strony** → przy „Hantly” kliknij **„Tylko Facebook”**.
5. Na liście kanałów powinno pojawić się **„Facebook · Hantly”**.

Dzięki App ID i App Secret panel wymienia krótki token na długi, a token Strony **nie wygasa**.

### 8. Test
Panel Hantly → **Plan i posty → Nowy post** → opis np. „Hantly startuje na Facebooku! {link}” →
w „Gdzie publikować” **odznacz Instagram**, zostaw **Facebook** → **Opublikuj teraz**.
Oczekiwany wynik: „Facebook: opublikowano” i link „zobacz” do posta na Stronie.

**Najczęstsze błędy:**
- „Token nie widzi żadnej strony” → przy generowaniu tokenu nie zaznaczono Strony Hantly albo brakuje `pages_show_list`.
- Post nie jest widoczny dla innych → aplikacja jest jeszcze w trybie programowania (krok 5).
- „(#200) Permissions error” → brak `pages_manage_posts` w tokenie; wygeneruj token ponownie z kompletem uprawnień.

---

## Etap 2 — później (nie teraz)

**Instagram przez Stronę** (gdy konto Instagram Hantly będzie kontem Firma i połączone ze Stroną:
Strona → Ustawienia → Połączone konta → Instagram). Dodatkowe uprawnienia do tokenu:
```
instagram_basic, instagram_content_publish, instagram_manage_comments, instagram_manage_insights,
instagram_manage_messages, business_management
```
Potem w panelu: nowy token → „Pokaż moje strony” → **„Facebook + Instagram”**.
Na Instagramie włącz też: Ustawienia → Wiadomości → Narzędzia do wiadomości → „Zezwalaj na dostęp do wiadomości”.

**Reklamy (zakładka Promocje)** — dopiero gdy konto reklamowe ma działające płatności:
```
ads_management, ads_read
```

**Threads** — przypadek użycia „Uzyskaj dostęp do API Threads”, uprawnienia:
```
threads_basic, threads_content_publish, threads_read_replies, threads_manage_replies, threads_manage_insights
```
Konto Threads dodaj w Role aplikacji → Testerzy Threads, token z „User Token Generator” wklej w panelu (karta Threads).
