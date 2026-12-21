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
