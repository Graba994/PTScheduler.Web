import { test } from "node:test";
import assert from "node:assert/strict";
import { DUCK, FITS, GAP, MAX_RATE, TAIL, musicGain, placeVoice } from "../src/spot/voice.mjs";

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

// Główna reklama (24 s) z prawdziwym, spokojniejszym głosem: spóźnienia zbierały się i linia 8 „nie mieściła się” o 0,0 s.
const AT = [0.15, 4, 7.4, 9.3, 11.6, 14.3, 16.4, 18.2, 20.2].map((s) => Math.round(s * 30));
const slow = (k) => [3.6, 3.4, 1.9, 1.6, 2.7, 2.0, 1.8, 2.1, 3.1].map((s) => take(s * 1000 * k));

test("drobny brak miejsca nie zatrzymuje filmu — ustępują też wcześniejsze linie", () => {
  for (const k of [0.8, 1, 1.05, 1.1, 1.15]) {
    const p = placeVoice(AT.map((at, i) => line(at, `linia ${i + 1}`)), slow(k), 720);
    p.forEach((x, i) => {
      assert.ok(x.from >= AT[i], "nigdy przed swoją sceną");
      assert.ok(x.rate <= FITS.at(-1).rate + 0.001, `tempo ${x.rate}`);
      assert.ok(x.from + x.frames + (i + 1 < p.length ? GAP : TAIL) <= (p[i + 1]?.from ?? 720), `linia ${i + 1} nie nachodzi na następną (tempo głosu ×${k})`);
    });
  }
  assert.ok(placeVoice(AT.map((at) => line(at)), slow(0.8), 720).every((x) => x.rate === 1), "gdy jest miejsce, głos nie przyspiesza");
});

test("naprawdę za długi tekst wskazuje linię do skrócenia i niezerowy czas", () => {
  const takes = slow(1);
  takes[7] = take(5200);
  assert.throws(() => placeVoice(AT.map((at, i) => line(at, `linia ${i + 1}`)), takes, 720), (e) => /linia 8 /.test(e.message) && !/ 0,0 s/.test(e.message) && e.status === 409);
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
