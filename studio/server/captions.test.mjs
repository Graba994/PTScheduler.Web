import test from "node:test";
import assert from "node:assert/strict";
import { captionWords, withCaptions, written } from "./captions.mjs";

const spoken = (s, step = 300) => s.split(" ").map((text, i) => ({ text, startMs: 100 + i * step, endMs: 100 + i * step + step - 50 }));
const texts = (w) => w.map((x) => x.text);

test("znacznik emocji przeczytany albo oddany przez model nie wchodzi do napisów", () => {
  const w = captionWords("Masz pusty termin w środę?", spoken("confident Masz pusty termin playful w środę"));
  assert.deepEqual(texts(w), ["Masz", "pusty", "termin", "w", "środę"]);
  assert.equal(w[0].startMs, 400, "czas bierzemy ze słowa, nie ze znacznika");
  assert.deepEqual(texts(captionWords("[confident] Masz termin.", spoken("Masz termin"))), ["Masz", "termin"]);
});

test("napis pokazuje zapis, lektor mówi po swojemu", () => {
  const w = captionWords("O 18:00 zarabiasz 7 250 zł na hantly.pl!", spoken("o osiemnastej zarabiasz siedem tysięcy dwieście pięćdziesiąt złotych na hantly kropka pe el"));
  assert.deepEqual(texts(w), ["O", "18:00", "zarabiasz", "7", "250", "zł", "na", "hantly.pl"]);
  assert.equal(w[1].startMs, 400);
  assert.equal(w[3].startMs, 1000);
  assert.equal(w[5].endMs, 100 + 7 * 300 + 250, "kwota trwa tyle, ile ją słychać");
  assert.equal(w.at(-1).endMs, 100 + 12 * 300 + 250);
  for (let i = 1; i < w.length; i++) assert.ok(w[i].startMs >= w[i - 1].startMs && w[i].endMs >= w[i].startMs);
});

test("słowo pominięte przez lektora i tak jest w napisie", () => {
  const w = captionWords("Klient sam wybiera termin", spoken("Klient wybiera termin"));
  assert.deepEqual(texts(w), ["Klient", "sam", "wybiera", "termin"]);
  assert.ok(w[1].startMs >= w[0].endMs && w[1].endMs <= w[2].startMs);
});

test("interpunkcja, wyróżnienia i brak danych", () => {
  assert.deepEqual(written("„Ile *mam wejść*?” – pyta. 70–80% e-mail…"), ["Ile", "mam", "wejść", "pyta", "70–80%", "e-mail"]);
  const raw = spoken("Hej");
  assert.equal(captionWords("", raw), raw);
  assert.deepEqual(captionWords("Hej", []), []);
  assert.deepEqual(texts(withCaptions([{ file: "scene-0.mp3", words: spoken("confident hej") }], [{ text: "Hej!" }])[0].words), ["Hej"]);
});
