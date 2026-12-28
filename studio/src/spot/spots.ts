import type { SiteCard, SpotDef } from "./types";
import glowny from "./spots/glowny.json";
import grupowe from "./spots/grupowe.json";
import online from "./spots/online.json";
import odwolanie from "./spots/odwolanie.json";
import pakiet from "./spots/pakiet.json";
import grafik from "./spots/grafik.json";
import strona from "./spots/strona.json";

const files = [glowny, grupowe, online, odwolanie, pakiet, grafik, strona] as unknown as SpotDef[];

/** To samo z innym zakończeniem. Montaż bez zmian, więc dźwięk wspólny. */
const ending = (suffix: string, cta: { headline: string; sub: string; button: string; comment?: boolean }, card: SiteCard) => (d: SpotDef): SpotDef => ({
  ...d, id: `${d.id}-${suffix}`, audio: d.id,
  scenes: d.scenes.map((s) => (s.kind === "cta" ? { ...s, ...cta } : s.kind === "site" ? { ...s, card } : s)),
});
/** „Załóż konto” zamiast „Zobacz demo” (gdy zapisy są otwarte). */
const signup = ending("start", { headline: "Zacznij *za darmo.*", sub: "Plan Start za 0 zł", button: "Załóż konto" }, { title: "Zacznij za 0 zł", sub: "hantly.pl" });
/** Rolka bez reklamy: komentarz „DEMO”, na który Portal sam odsyła link (DemoCta.cs). */
const comment = ending("dm", { headline: "Napisz *DEMO*", sub: "w komentarzu — wyślę Ci link", button: "DEMO", comment: true }, { title: "Napisz DEMO", sub: "wyślę Ci link" });

/** Wszystkie spoty. Nowy: dopisz plik JSON w ./spots, dodaj go tutaj i wygeneruj dźwięk (tools/spot_audio.py). */
export const SPOTS: SpotDef[] = [...files, ...files.map(signup), ...files.map(comment)];
