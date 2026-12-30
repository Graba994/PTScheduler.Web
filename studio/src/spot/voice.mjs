/**
 * Lektor w gotowej reklamie. Montaż i muzyka mają stałą długość, więc to głos dopasowuje się do obrazu:
 * linia zaczyna się o swoim czasie (`at`) albo zaraz po poprzedniej, może wejść najwyżej `slack` klatek w następną,
 * a gdy brakuje miejsca — jest odtwarzana trochę szybciej (bez zmiany wysokości głosu).
 * Liczy się cały film naraz: wcześniejsza linia ustępuje, gdy przez nią nie zmieściłaby się późniejsza.
 * Wspólne dla serwera (sprawdza przed renderem) i kompozycji Spot.
 */
export const FPS = 30;
export const GAP = 4, SLACK = 21, MAX_RATE = 1.15, TAIL = 9;
/** Od najwygodniejszego: dopiero gdy się nie mieści, głos przyspiesza bardziej i mocniej zachodzi na następną scenę. */
export const FITS = [{ rate: MAX_RATE, slack: SLACK }, { rate: 1.2, slack: 27 }, { rate: 1.25, slack: 33 }, { rate: 1.3, slack: 39 }];

/** Pierwsze i ostatnie słowo nagrania — cisza na brzegach się nie liczy. */
const speechOf = (take) => {
  const w = take.words ?? [];
  const start = w.length ? w[0].startMs : 0, end = w.length ? w[w.length - 1].endMs : take.durationMs;
  return { start, ms: Math.max(1, Math.min(end, take.durationMs) - start) };
};

/**
 * Od końca: do której klatki linia musi się skończyć, żeby zmieściły się wszystkie następne. Zwraca te granice albo linię, od której się nie mieści.
 */
function limits(lines, need, total, { rate, slack }) {
  const ends = [];
  let start = Infinity; // najpóźniejszy początek następnej linii
  for (let i = lines.length - 1; i >= 0; i--) {
    ends[i] = i === lines.length - 1 ? total - TAIL : Math.min(lines[i + 1].at + slack, start - GAP);
    start = Math.floor(ends[i] - need[i] / rate);
    if (start < lines[i].at) return { stuck: i, over: lines[i].at - start };
  }
  return { ends };
}

/** Którą linię skrócić: w miejscu, gdzie zabrakło czasu, tę najbardziej przegadaną względem swojej sceny (sama albo sąsiednia). */
function wordiest(lines, need, total, from) {
  const slot = (i) => (i + 1 < lines.length ? lines[i + 1].at : total - TAIL) - lines[i].at;
  let worst = from;
  for (let i = from; i < lines.length && need[i] > slot(i) - GAP; i++) if (need[i] / slot(i) > need[worst] / slot(worst)) worst = i;
  return worst;
}

/**
 * lines: [{at (klatka), text}], takes: [{durationMs, words}], total: długość filmu w klatkach.
 * Zwraca [{from, frames, rate, skip}] — skip: ile klatek nagrania pominąć na początku. Gdy tekst naprawdę się nie mieści, rzuca błąd z numerem linii.
 */
export function placeVoice(lines, takes, total) {
  if (lines.length !== takes.length) throw Object.assign(new Error("Głos nie pasuje do tekstu lektora – najpierw wygeneruj głos."), { status: 409 });
  const speech = takes.map(speechOf), need = speech.map(({ ms }) => (ms / 1000) * FPS);
  let plan;
  for (const fit of FITS) if ((plan = limits(lines, need, total, fit)).ends) break;
  if (!plan.ends) {
    const i = wordiest(lines, need, total, plan.stuck), seconds = Math.max(0.1, plan.over / FPS);
    throw Object.assign(new Error(`Lektor: linia ${i + 1} („${lines[i].text}”) jest za długa o ok. ${seconds.toFixed(1).replace(".", ",")} s. Skróć ją o ${Math.max(1, Math.ceil(seconds * 2.4))} sł. i nagraj ponownie.`), { status: 409 });
  }
  let free = 0; // pierwsza wolna klatka po poprzedniej linii
  return lines.map((line, i) => {
    const from = Math.max(line.at, free);
    const rate = Math.max(1, need[i] / (plan.ends[i] - from)), frames = Math.ceil(need[i] / rate);
    free = from + frames + GAP;
    return { from, frames, rate: Math.round(rate * 1000) / 1000, skip: Math.max(0, Math.floor((speech[i].start / 1000) * FPS) - 1) };
  });
}

/** Głośność muzyki w klatce: pełna, pod lektorem ściszona; szybkie zejście, łagodny powrót. */
export const DUCK = 0.3;
export function musicGain(f, placed) {
  let g = 1;
  for (const p of placed) {
    const a = Math.min(1, Math.max(0, (f - (p.from - 5)) / 5)), r = Math.min(1, Math.max(0, (f - (p.from + p.frames)) / 12));
    g = Math.min(g, 1 - (1 - DUCK) * a * (1 - r));
  }
  return g;
}
