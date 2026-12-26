import { test } from "node:test";
import assert from "node:assert/strict";
import { DUCK, GAP, MAX_RATE, musicGain, placeVoice } from "../src/spot/voice.mjs";

const take = (ms, lead = 0) => ({ durationMs: ms + lead + 200, words: [{ text: "a", startMs: lead, endMs: lead + 100 }, { text: "b", startMs: lead + ms - 100, endMs: lead + ms }] });
const line = (at, text = "Pakiet liczy się sam.") => ({ at, text });

test("linie zaczynają się o swoim czasie, cisza na początku nagrania jest pomijana", () => {
  const p = placeVoice([line(6), line(120)], [take(2000, 300), take(1500)], 240);
  assert.deepEqual(p.map((x) => [x.from, x.rate]), [[6, 1], [120, 1]]);
  assert.equal(p[0].skip, 8);
  assert.equal(p[0].frames, 60);
});

test("spóźniona linia przesuwa następną, bez nakładania głosów", () => {
  const p = placeVoice([line(0), line(60), line(200)], [take(2500), take(2000), take(1000)], 300);
  assert.equal(p[1].from, 75 + GAP);
  for (let i = 1; i < p.length; i++) assert.ok(p[i].from >= p[i - 1].from + p[i - 1].frames);
});

test("trochę za długa linia przyspiesza, dużo za długa daje jasny błąd", () => {
  const [a] = placeVoice([line(0), line(60)], [take(3000), take(500)], 200);
  assert.ok(a.rate > 1 && a.rate <= MAX_RATE);
  assert.throws(() => placeVoice([line(0, "Bardzo długie zdanie"), line(60)], [take(5000), take(500)], 200), /linia 1 .*Bardzo długie zdanie.*za długa/);
  assert.throws(() => placeVoice([line(0)], [], 200), /wygeneruj głos/);
});

test("ostatnia linia kończy się przed końcem filmu", () => {
  const [p] = placeVoice([line(150)], [take(1600)], 210);
  assert.ok(p.from + p.frames <= 210);
});

test("muzyka cichnie pod głosem i wraca po nim", () => {
  const p = [{ from: 30, frames: 30, rate: 1, skip: 0 }];
  assert.equal(musicGain(10, p), 1);
  assert.ok(Math.abs(musicGain(45, p) - DUCK) < 1e-9);
  assert.equal(musicGain(90, p), 1);
  assert.equal(musicGain(45, []), 1);
});
