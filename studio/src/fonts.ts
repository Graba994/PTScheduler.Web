import { continueRender, delayRender, staticFile } from "remotion";

/**
 * Fonty marki Hantly z plików w public/fonts (bez pobierania z Google w trakcie renderu — render nie zależy od sieci).
 * Sora — nagłówki i liczby, Plus Jakarta Sans — napisy i treść (te same co na stronie i w grafikach).
 * Pliki są zmienne (jeden plik = wszystkie grubości), osobno zakres łaciński i łaciński rozszerzony (polskie znaki).
 */
const LATIN = "U+0000-00FF, U+0131, U+0152-0153, U+02BB-02BC, U+02C6, U+02DA, U+02DC, U+0304, U+0308, U+0329, U+2000-206F, U+20AC, U+2122, U+2191, U+2193, U+2212, U+2215, U+FEFF, U+FFFD";
const LATIN_EXT = "U+0100-02BA, U+02BD-02C5, U+02C7-02CC, U+02CE-02D7, U+02DD-02FF, U+0304, U+0308, U+0329, U+1D00-1DBF, U+1E00-1E9F, U+1EF2-1EFF, U+2020, U+20A0-20AB, U+20AD-20C0, U+2113, U+2C60-2C7F, U+A720-A7FF";

const load = (family: string, file: string, weight: string) => {
  if (typeof document === "undefined" || typeof FontFace === "undefined") return;
  const handle = delayRender(`Font ${family}`);
  Promise.all(
    [["latin", LATIN], ["latin-ext", LATIN_EXT]].map(async ([subset, range]) => {
      const face = new FontFace(family, `url(${staticFile(`fonts/${file}-${subset}.woff2`)}) format("woff2")`, { weight, unicodeRange: range, display: "block" });
      document.fonts.add(await face.load());
    }),
  ).then(() => continueRender(handle), (e) => { console.error(e); continueRender(handle); });
};

load("Hantly Sora", "Sora", "100 800");
load("Hantly Jakarta", "PlusJakartaSans", "200 800");

const FALLBACK = `system-ui, -apple-system, "Segoe UI", Roboto, sans-serif`;
/** Nagłówki, liczby, CTA. */
export const display = `"Hantly Sora", ${FALLBACK}`;
/** Napisy, dymki, treść. */
export const body = `"Hantly Jakarta", ${FALLBACK}`;
