/**
 * Spoty reklamowe Hantly: krótkie filmy bez lektora, montowane w rytm muzyki (120 BPM → 1 uderzenie = 15 klatek).
 * Treść spotu to plik JSON w studio/src/spot/spots/. Z tego samego pliku studio/tools/spot_audio.py układa muzykę i efekty,
 * więc obraz i dźwięk zawsze się zgadzają. Po zmianie JSON-a trzeba wygenerować dźwięk od nowa (README, „Spoty”).
 */
export const BEAT = 15;

export type Tone = "ink" | "violet" | "mint" | "paper";
export type Msg = { name: string; time: string; text: string };

export type SpotScene =
  /** Otwarcie: wiadomości spadają Hantelkowi na głowę (hits), a na końcu wszystko wylatuje w górę (launch). */
  | { kind: "lift"; frames: number; tone: Tone; headline: string; messages: Msg[]; hits: number[]; launch: number }
  /** Co to jest: hasło, telefon z grafikiem i słowa wpadające na uderzenia. */
  | { kind: "reveal"; frames: number; tone: Tone; headline: string; chips: string[] }
  /** Jedna korzyść: wiadomość klienta z pieczątką „załatwione”, hasło i prawdziwy element aplikacji. */
  | { kind: "feature"; frames: number; tone: Tone; ask?: string; headline: string; ui: Ui; taps: number[]; push?: Push }
  /** Ten sam ekran w kolorach różnych studiów. */
  | { kind: "brand"; frames: number; headline: string; note?: string }
  /** Scena problemu w krótkich spotach. */
  | { kind: "problem"; frames: number; tone: Tone; headline: string; big?: string; messages: Msg[]; hits: number[]; mood?: string }
  /**
   * Strona trenera na komputerze i telefonie. Hasło stoi przez cały czas, a stuknięcie w kolor zmienia wszystko naraz:
   * tło, przedmiot 3D i prawdziwą stronę z danego szablonu. Potem dwa kolejne kroki: oferta i rezerwacja klienta.
   * `taps` to wszystkie stuknięcia po kolei (style, pakiety, rezerwacja) — z nich powstają też dźwięki.
   */
  | { kind: "site"; frames: number; headline: string; styles: SiteStyle[]; steps: { label: string; at: number }[]; offers: { name: string; price: string; at: number }[]; visit: number[]; taps: number[]; card: SiteCard }
  /** `comment` — zamiast przycisku pole komentarza, w którym wpisuje się `button` (rolka: „Napisz DEMO”). */
  | { kind: "cta"; frames: number; tone: Tone; headline: string; sub: string; button: string; url: string; note?: string; comment?: boolean };

export type SiteStyle = { key: "sport" | "mindful" | "combat" | "personal"; word: string; at: number };
export type SiteCard = { title: string; sub: string };

export type Ui = "book" | "pack" | "push" | "work" | "debt" | "group" | "wait" | "act";
export type Push = { title: string; body: string; action?: string };

export type SpotDef = {
  id: string;
  title: string;
  /** Do kogo mówimy — widać to od pierwszej klatki do końca, obok logo. */
  audience: string;
  scenes: SpotScene[];
  /** Dźwięk z innego spotu o tym samym montażu (wersja z innym zakończeniem). */
  audio?: string;
};
export type Aspect = "9x16" | "4x5";

export const spotFrames = (s: SpotDef) => s.scenes.reduce((a, x) => a + x.frames, 0);
