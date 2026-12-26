/**
 * Lektor w gotowej reklamie. Montaż i muzyka mają stałą długość, więc to głos dopasowuje się do obrazu:
 * linia zaczyna się o swoim czasie (`at`) albo zaraz po poprzedniej, może wejść najwyżej SLACK klatek w następną,
 * a gdy brakuje trochę miejsca — jest odtwarzana do 15% szybciej (bez zmiany wysokości głosu).
 * Wspólne dla serwera (sprawdza przed renderem) i kompozycji Spot.
 */
export const FPS = 30;
export const GAP = 4, SLACK = 21, MAX_RATE = 1.15, TAIL = 9;

/** Pierwsze i ostatnie słowo nagrania — cisza na brzegach się nie liczy. */
const speechOf = (take) => {
  const w = take.words ?? [];
  const start = w.length ? w[0].startMs : 0, end = w.length ? w[w.length - 1].endMs : take.durationMs;
  return { start, ms: Math.max(1, Math.min(end, take.durationMs) - start) };
};

/**
 * lines: [{at (klatka), text}], takes: [{durationMs, words}], total: długość filmu w klatkach.
 * Zwraca [{from, frames, rate, skip}] — skip: ile klatek nagrania pominąć na początku. Gdy linia się nie mieści, rzuca błąd z numerem linii.
 */
export function placeVoice(lines, takes, total) {
  if (lines.length !== takes.length) throw Object.assign(new Error("Głos nie pasuje do tekstu lektora – najpierw wygeneruj głos."), { status: 409 });
  let free = 0; // pierwsza wolna klatka po poprzedniej linii
  return lines.map((line, i) => {
    const { start, ms } = speechOf(takes[i]);
    const from = Math.max(line.at, free);
    const end = i + 1 < lines.length ? lines[i + 1].at + SLACK : total - TAIL;
    const room = end - from, need = (ms / 1000) * FPS;
    const rate = Math.max(1, need / Math.max(1, room));
    if (rate > MAX_RATE) {
      const over = need / MAX_RATE - room;
      throw Object.assign(new Error(`Lektor: linia ${i + 1} („${line.text}”) jest za długa o ok. ${(over / FPS).toFixed(1).replace(".", ",")} s. Skróć ją o ${Math.max(1, Math.ceil((over / FPS) * 2.4))} sł. i nagraj ponownie.`), { status: 409 });
    }
    const frames = Math.ceil(need / rate);
    free = from + frames + GAP;
    return { from, frames, rate: Math.round(rate * 1000) / 1000, skip: Math.max(0, Math.floor((start / 1000) * FPS) - 1) };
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
