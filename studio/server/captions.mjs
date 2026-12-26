// Napisy w filmie = zatwierdzony tekst sceny; z nagrania bierzemy tylko czasy.
// Lektor mówi „osiemnasta” i dostaje znaczniki emocji ([confident]) — widz ma przeczytać „18:00” i nic poza tekstem.
import { stripTags } from "./tts.mjs";

const key = (s) => String(s).toLocaleLowerCase("pl").replace(/[^\p{L}\p{N}]/gu, "");

/** Słowa do pokazania: bez interpunkcji na brzegach (znak % i # zostaje), bez samotnych kresek. */
export const written = (text) =>
  stripTags(String(text ?? "").replace(/\*/g, ""))
    .split(/\s+/)
    .map((w) => w.replace(/^[^\p{L}\p{N}#+]+|[^\p{L}\p{N}%+]+$/gu, ""))
    .filter((w) => key(w).length > 0);

/** Najdłuższy wspólny ciąg słów: pary [indeks w tekście, indeks w nagraniu]. */
function anchors(a, b) {
  const n = a.length, m = b.length;
  const dp = Array.from({ length: n + 1 }, () => new Uint16Array(m + 1));
  for (let i = n - 1; i >= 0; i--) for (let j = m - 1; j >= 0; j--) dp[i][j] = a[i] === b[j] ? dp[i + 1][j + 1] + 1 : Math.max(dp[i + 1][j], dp[i][j + 1]);
  const pairs = [];
  for (let i = 0, j = 0; i < n && j < m; ) {
    if (a[i] === b[j]) pairs.push([i++, j++]);
    else if (dp[i + 1][j] >= dp[i][j + 1]) i++;
    else j++;
  }
  return pairs;
}

/**
 * text: tekst sceny (to, co zatwierdził człowiek), words: [{text,startMs,endMs}] z nagrania.
 * Słowa wspólne dostają swój czas; to, co lektor wymawia inaczej (liczby, skróty, adresy), dzieli czas swojego fragmentu;
 * słowa, których nie ma w tekście (np. przeczytany znacznik), znikają. Bez tekstu albo czasów — zostaje to, co było.
 */
export function captionWords(text, words) {
  const show = written(text);
  if (show.length === 0 || !Array.isArray(words) || words.length === 0) return words ?? [];
  const pairs = [...anchors(show.map(key), words.map((w) => key(w.text))), [show.length, words.length]];
  const out = [];
  let i = 0, j = 0;
  for (const [pi, pj] of pairs) {
    const run = show.slice(i, pi), spoken = words.slice(j, pj);
    if (run.length > 0) {
      const before = out.at(-1)?.endMs ?? spoken[0]?.startMs ?? words[0].startMs;
      const from = spoken.length ? spoken[0].startMs : before;
      const to = Math.max(from, spoken.length ? spoken.at(-1).endMs : (words[pj]?.startMs ?? from));
      const size = run.reduce((s, w) => s + w.length, 0);
      let at = from;
      for (const w of run) {
        const end = at + ((to - from) * w.length) / size;
        out.push({ text: w, startMs: Math.round(at), endMs: Math.round(end) });
        at = end;
      }
    }
    if (pi < show.length) out.push({ text: show[pi], startMs: words[pj].startMs, endMs: words[pj].endMs });
    i = pi + 1; j = pj + 1;
  }
  return out;
}

/** Nagrania filmu z napisami z tekstu scen (render i klatki kontrolne muszą widzieć to samo). */
export const withCaptions = (audio, scenes) => audio.map((a, i) => ({ ...a, words: captionWords(scenes?.[i]?.text, a.words) }));
