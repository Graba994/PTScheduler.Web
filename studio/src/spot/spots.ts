import type { SpotDef } from "./types";
import glowny from "./spots/glowny.json";
import grupowe from "./spots/grupowe.json";
import online from "./spots/online.json";
import odwolanie from "./spots/odwolanie.json";
import pakiet from "./spots/pakiet.json";
import grafik from "./spots/grafik.json";

const files = [glowny, grupowe, online, odwolanie, pakiet, grafik] as unknown as SpotDef[];

/** To samo z zakończeniem „załóż konto” zamiast „zobacz demo” (gdy zapisy są otwarte). Montaż bez zmian, więc dźwięk wspólny. */
const signup = (d: SpotDef): SpotDef => ({
  ...d, id: `${d.id}-start`, audio: d.id,
  scenes: d.scenes.map((s) => (s.kind === "cta" ? { ...s, headline: "Zacznij *za darmo.*", sub: "Plan Start za 0 zł", button: "Załóż konto" } : s)),
});

/** Wszystkie spoty. Nowy: dopisz plik JSON w ./spots, dodaj go tutaj i wygeneruj dźwięk (tools/spot_audio.py). */
export const SPOTS: SpotDef[] = [...files, ...files.map(signup)];
