import test from "node:test";
import assert from "node:assert/strict";
import { expressiveModel, stripTags, wordsFromAlignment, wordsFromForcedAlignment, voiceSettingsFor } from "./tts.mjs";

const chars = (text, step = 0.1) => {
  const c = [...text];
  return { characters: c, character_start_times_seconds: c.map((_, i) => i * step), character_end_times_seconds: c.map((_, i) => i * step + step) };
};

test("tagi emocji nie trafiają do napisów", () => {
  const words = wordsFromAlignment(chars("[excited] Mam to! [whispers] serio."));
  assert.deepEqual(words.map((w) => w.text), ["Mam", "to", "serio"]);
  assert.ok(words[0].startMs >= 1000);
});

test("model z tagami i bez", () => {
  assert.equal(expressiveModel("eleven_v4"), true);
  assert.equal(expressiveModel("eleven_v4_turbo"), true);
  assert.equal(expressiveModel("eleven_v3"), true);
  assert.equal(expressiveModel("eleven_multilingual_v2"), false);
  assert.equal(stripTags("[laughs] Cześć, [excited] trenerze!"), "Cześć, trenerze!");
});

test("forced alignment na milisekundy, bez interpunkcji", () => {
  const w = wordsFromForcedAlignment({ words: [{ text: "Cześć,", start: 0.12, end: 0.5 }, { text: " ", start: 0.5, end: 0.55 }, { text: "trenerze!", start: 0.55, end: 1.2 }] });
  assert.deepEqual(w, [{ text: "Cześć", startMs: 120, endMs: 500 }, { text: "trenerze", startMs: 550, endMs: 1200 }]);
});

test("v3 dostaje tylko dozwoloną stabilność", () => {
  assert.deepEqual(voiceSettingsFor("eleven_v3", { stability: 0.4, style: 0.3 }, "1.05"), { stability: 0.5, speed: 1.05 });
  assert.equal(voiceSettingsFor("eleven_multilingual_v2", { stability: 0.4 }).similarity_boost, 0.75);
});

test("słownik wymowy: napis wraca do zapisu", async () => {
  const { displayWords } = await import("./tts.mjs");
  const w = displayWords([{ text: "Ej-aj", startMs: 0, endMs: 300 }, { text: "pomoże", startMs: 300, endMs: 700 }], { "ej-aj": "AI" });
  assert.deepEqual(w.map((x) => x.text), ["AI", "pomoże"]);
  assert.equal(displayWords(w, null), w);
});
