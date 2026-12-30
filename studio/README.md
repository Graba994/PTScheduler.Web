# Renderer Studia reklam (hantly-renderer)

Node 22 + Remotion 4 + Chromium. Robi dla Portalu (Panel → Studio reklam):

- **filmy 9:16** – kompozycja `Ad` (`src/ad/AdShort.tsx`): ujęcia `ad-hook`, `ad-mascot`, `ad-screen`, `ad-assistant`,
  `ad-compare`, `ad-benefits`, `ad-rebrand` (zmiana brandingu i kolorów na żywo), `ad-scene` (pełnoekranowa ilustracja AI
  `art-*.png` z katalogu odcinka, najazd z paralaksą; bez pliku — Hantelek), `ad-kinetic` (typografia na pełen ekran),
  `ad-notify` (ekran blokady z powiadomieniami Hantly), `ad-cta`; napisy karaoke, muzyka i efekty z biblioteki (`/data/library`).
  Montaż w wersji 2: każde ujęcie ma własny „świat” (kolor, światło), tło przechodzi płynnie, ziarno i winieta;
  kamera z rozmyciem ruchu, najazdem i „ręką”, przejścia w kolorach marki; typografia kinetyczna;
  w telefonie kamera prowadzi po punktach (powiększenie, światło, dotyk, opis); muzyka ścisza się pod lektora.
  Strefa bezpieczna Reels/TikToka: treść i napisy między ~220 a ~1420 px (`SAFE` w `AdShort.tsx`), pierwsza klatka = miniatura.
- **fonty** – Sora (nagłówki) i Plus Jakarta Sans (napisy, treść) z `public/fonts` (`src/fonts.ts`) — bez Google w trakcie renderu,
- **grafiki postów 4:5** – still `Post` (`src/ad/PromoPost.tsx`),
- **głos** – Azure Speech albo ElevenLabs z czasami słów (`server/tts.mjs`): modele `eleven_v4`, `eleven_v4_turbo`, `eleven_v3`
  (emocje tagami `[excited]`, `[whispers]` — nie trafiają do napisów), `eleven_multilingual_v2`; gdy model nie oddaje czasów słów —
  ElevenLabs Forced Alignment. Słownik wymowy z Portalu (`AI = ej-aj`) podmienia słowa w napisach z powrotem na zapis.
  Klucze przychodzą w każdym żądaniu z Portalu,
- **zrzuty aplikacji** – robot na koncie demo przez jednorazowe linki SSO z Portalu (`server/screens.mjs`).

Hantelek (`src/ad/Hantelek.tsx`) to animowana kopia `PTScheduler.Portal/Services/MascotArt.cs` –
test `HantelekMatchesMascotArtTests` pilnuje, żeby kształty i kolory się zgadzały.

Jakość renderu: klatki JPEG 95, H.264 CRF 16, preset `slow` (zmienna `RENDER_PRESET=medium` na słabszym komputerze), AAC 320 kb/s.

## Na serwerze

Kontener `hantly-renderer` w sieci Portalu (`ptscheduler`), **bez portu na zewnątrz**, dane w `/data`
= miejsce na filmy Portalu (`/mnt/user/hantly-studio`, w Portalu `/opt/ptscheduler/studio`).
Buduje i podmienia go Guardian: **Portal → Aktualizacje → Renderer filmów** (pierwszy raz sam go zakłada).
Ręcznie: `REPO_DIR=/mnt/user/appdata/hantly-repo bash deploy/update-renderer.sh`.

API (opis w nagłówku `server/server.mjs`): `/health`, `/tts`, `/preview-voice`, `/render`, `/stills`, `/post`, `/screens`, `/files/...`.

## Lokalnie

```
cd studio
npm install
npm run studio        # podgląd w przeglądarce (public/episodes/ad-demo – cisza i przykładowe napisy)
npm run typecheck
npx remotion render src/index.ts Ad out/demo.mp4 --crf=18 --color-space=bt709
BROWSER=/ścieżka/do/chrome node stills-preview.mjs out/klatki 0.15,0.7   # po klatce z każdej sceny (szybki podgląd)
```

Demo (`public/episodes/ad-demo`) ma ciszę zamiast lektora; zrzut `public/sources/hantly/screens/dzis.png` to przykładowy
ekran z fikcyjnymi danymi (tylko do podglądu).

## Ilustracje (ujęcie `ad-scene`)

Obrazki nowych filmów maluje Grafik z ekipy AI, zanim scenariusz trafi do akceptacji (`Services/Studio/StudioArtist.cs`, samo malowanie: `StudioArt.cs`):
plan jednego stylu i jednej postaci na film → najwyżej 3 obrazki, następne na wzór pierwszego → ocena reżysera (model, który widzi obrazy) → najwyżej jedna poprawka każdego.
Koszt wlicza się w limit narady. Prawdziwych ekranów aplikacji Grafik nie rusza, a nagłówki bierze z tekstu po korekcie.
Plik `art-{scena}-{skrót}.png` zależy od opisu, więc ten sam opis nie jest malowany drugi raz; brakujące obrazki dorabia zadanie `render`.
Na stronie filmu: „Inny obrazek” (z uwagą) i „Wróć do poprzedniego”. Wyłącznik: Studio → Ustawienia → Ekipa filmowa AI.

## Napisy w filmie

Napis pokazuje zatwierdzony tekst sceny (`text` w `episode.json`), a z nagrania bierze tylko czasy słów (`server/captions.mjs`).
Lektor mówi „osiemnasta”, widz czyta „18:00”; znaczniki emocji dla ElevenLabs (`[confident]`) nie mogą trafić na ekran, nawet gdy model głosu je odda albo przeczyta.
Film sprzed tej zmiany poprawia sam ponowny render.

## Gotowe reklamy (spoty)

Krótkie filmy zmontowane w rytm muzyki (120 BPM, uderzenie = 15 klatek), na prawdziwych ekranach konta demo. Z lektorem albo z samą muzyką.
W Portalu: **Marketing → Utwórz → Gotowa reklama** (katalog z opisami, tekstem posta i odbiorcami: `Services/Studio/Spots.cs`).

| Co | Gdzie |
|---|---|
| Treść (sceny, wiadomości, uderzenia) | `src/spot/spots/*.json`, lista w `src/spot/spots.ts` |
| Wygląd i animacja | `src/spot/Spot.tsx`, wspólne klocki `kit.tsx`, film o stronie `Site.tsx` (kompozycja `Spot`, props `{ spot, aspect: "9x16" \| "4x5" }`) |
| Ekrany aplikacji (tylko dane demo) | `public/spots/ui/*.webp` |
| Sprzęt 3D (kettlebell, rękawice, hantle, mata) | `public/spots/props/<przedmiot>/*.webp`, modele i render: `tools/objects/anim.py` (Blender) |
| Muzyka i efekty | `public/spots/audio/<id>.mp3`, liczone przez `tools/spot_audio.py` z tego samego JSON-a |

- **Zmiana scen lub czasów** wymaga nowego dźwięku: `python3 -m venv .venv && .venv/bin/pip install numpy scipy`, potem `.venv/bin/python tools/spot_audio.py <id>`.
  Utwór jest syntezowany od zera, bez sampli — nie ma praw osób trzecich.
- **Strefa bezpieczna:** wszystko do przeczytania leży w pasie 965 px od `top`, więc 9:16 działa w Rolkach, Relacjach i po przycięciu do 4:5 w aktualnościach.
- **Zakończenia:** każdy spot ma wersję `<id>-start` („Zacznij za darmo” zamiast „Zobacz demo”) i `<id>-dm` („Napisz DEMO” — na rolkę bez reklamy; na komentarz odpowiada reguła DEMO w Portalu).
- **Film o stronie** (`strona`): hasło stoi, a stuknięcie w kolor zmienia tło, sprzęt i stronę. Strony to prawdziwe szablony z kreatora; sprzęt lata obok, bo szablon nie ma takiego efektu.
  `taps` w JSON-ie to wszystkie stuknięcia (style, pakiety, rezerwacja) — pilnuje tego test `Site_film_shows_real_templates`.
- **Podgląd:** `npm run studio` → kompozycja `Spot`. **Render:** `npx remotion render src/index.ts Spot out.mp4 --props='{"spot":"glowny","aspect":"9x16"}'`.
- **Lektor:** linie z sekundą startu są w `Services/Studio/Spots.cs` (`Spot.Voice`). Obraz się nie zmienia, więc nagrania układa `src/spot/voice.mjs`:
  liczy cały film naraz, linia może się lekko opóźnić i przyspieszyć (zwykle do 15%, w ostateczności do 30%); gdy mimo to się nie mieści, render zatrzymuje się z podaną linią do skrócenia. Muzyka ścisza się pod głos, a Hantelek rusza ustami.
- **Tekst od ekipy AI:** w Portalu scenarzysta, reżyser, trener z sali, krytyk i reżyser głosu (każdy na własnym modelu z OpenRouter) piszą lektora podczas narady
  (`Services/Studio/StudioCrew.cs`, zasady w `CrewRules.cs`). Długość, cyfry i zakończenie sprawdza kod; za długa linia wraca do sprawdzonego tekstu. Tekst zatwierdza człowiek.
- Obietnice w filmie muszą być prawdziwe: treść powiadomienia jest porównywana z `SlotWatchNotifier.cs` (test `SpotsTests`).

## Film na stronę

`src/tour/Tour.tsx` to 30-sekundowy film ze strony głównej (`PTScheduler.Portal/wwwroot/img/lp/film-hantly.*`): prawdziwe ekrany
aplikacji z konta demonstracyjnego, bez dźwięku i bez napisów. Podpisy rozdziałów są w `Components/Home/HomeFilm.razor`;
ich sekundy muszą się zgadzać z `CHAPTERS` (pilnuje tego test). Ekrany (780×1688) leżą w `public/tour` i `public/spots/ui`.

```bash
npx remotion render src/index.ts Tour tour.mp4 --concurrency=3 --crf=16
L=../PTScheduler.Portal/wwwroot/img/lp
ffmpeg -i tour.mp4 -an -c:v libx264 -preset slow -tune animation -crf 27 -pix_fmt yuv420p -movflags +faststart $L/film-hantly.mp4
ffmpeg -i tour.mp4 -an -c:v libvpx-vp9 -b:v 0 -crf 40 -row-mt 1 -cpu-used 3 -g 150 $L/film-hantly.webm
ffmpeg -ss 0.3 -i tour.mp4 -frames:v 1 -c:v libwebp -quality 80 $L/film-hantly.webp
```
