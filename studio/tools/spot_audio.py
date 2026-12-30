#!/usr/bin/env python3
"""Muzyka i efekty do spotów (src/spot/spots/*.json) -> public/spots/audio/<id>.mp3

Wszystko jest liczone tutaj (synteza), bez sampli i bibliotek z cudzymi prawami — utwór można użyć w reklamie.
Uderzenia, stuknięcia i przejścia pochodzą z tego samego pliku co obraz, więc zgadzają się co do klatki.

  python3 -m venv .venv && .venv/bin/pip install numpy scipy
  .venv/bin/python tools/spot_audio.py            # wszystkie
  .venv/bin/python tools/spot_audio.py glowny     # jeden
Potrzebny ffmpeg.
"""
import json, os, re, subprocess, sys, tempfile
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, fftconvolve, sosfilt

SR, FPS, BEAT = 48000, 30, 15           # 120 BPM: uderzenie = 15 klatek
HERE = os.path.dirname(os.path.abspath(__file__))
SPOTS, OUT = os.path.join(HERE, "../src/spot/spots"), os.path.join(HERE, "../public/spots/audio")
rng = np.random.default_rng(7)

n = lambda sec: int(round(sec * SR))
t_ = lambda sec: np.arange(n(sec)) / SR
note = lambda m: 440.0 * 2 ** ((m - 69) / 12)
decay = lambda sec, tau: np.exp(-t_(sec) / tau)


def band(x, lo=None, hi=None, order=2):
    if lo and hi: sos = butter(order, [lo, hi], "bandpass", fs=SR, output="sos")
    elif lo: sos = butter(order, lo, "highpass", fs=SR, output="sos")
    else: sos = butter(order, hi, "lowpass", fs=SR, output="sos")
    return sosfilt(sos, x)


def saw(f, sec, detune=0.0):
    ph = (np.arange(n(sec)) * f * (1 + detune) / SR + rng.random()) % 1.0
    return 2 * ph - 1


def fade(x, a=0.002, r=0.006):
    x = x.copy(); k, m = max(1, n(a)), max(1, n(r))
    x[:k] *= np.linspace(0, 1, k); x[-m:] *= np.linspace(1, 0, m)
    return x


class Mix:
    def __init__(self, sec):
        self.dry = np.zeros((n(sec), 2)); self.wet = np.zeros((n(sec), 2))

    def add(self, x, at, gain=1.0, pan=0.0, send=0.0):
        """at — sekundy; pan −1..1; send — ile idzie na pogłos."""
        i = n(at)
        if i < 0: x, i = x[-i:], 0
        if i >= len(self.dry) or not len(x): return
        x = x[: len(self.dry) - i]
        lr = np.stack([x * np.cos((pan + 1) * np.pi / 4), x * np.sin((pan + 1) * np.pi / 4)], 1) * gain * 1.414
        self.dry[i:i + len(x)] += lr; self.wet[i:i + len(x)] += lr * send


# ---------- instrumenty ----------
def kick():
    t = t_(0.34); f = 47 + 150 * np.exp(-t / 0.028)
    x = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / 0.13)
    click = band(rng.standard_normal(len(t)), 2500) * np.exp(-t / 0.004) * 0.35
    return fade(np.tanh((x + click) * 1.7))

def clap():
    x = np.zeros(n(0.24)); w = band(rng.standard_normal(n(0.24)), 900, 5200)
    for d, g in [(0, .7), (.011, .6), (.022, 1)]:
        k = n(d); x[k:] += w[: len(x) - k] * np.exp(-np.arange(len(x) - k) / SR / (0.008 if d < .02 else 0.075)) * g
    return fade(x)

def hat(open_=False):
    s = 0.2 if open_ else 0.05
    return fade(band(rng.standard_normal(n(s)), 7800) * decay(s, 0.065 if open_ else 0.013))

def bass(m, sec):
    f = note(m); t = t_(sec)
    x = np.sin(2 * np.pi * f * t) * 0.9 + band(saw(f, sec) + saw(f, sec, .006), None, 620) * 0.42
    return fade(np.tanh(x * 1.3) * np.exp(-t / (sec * 1.4)), 0.004, 0.02)

def pluck(m, sec=0.34, bright=3200):
    f = note(m); x = saw(f, sec, .004) + saw(f, sec, -.005) + 0.5 * saw(2 * f, sec)
    e = decay(sec, 0.085)
    return fade(band(x, 180, bright) * e * 0.4 + band(x, 180, 900) * decay(sec, 0.16) * 0.25)

def stab(ms, sec=0.42):
    x = sum(saw(note(m), sec, d) for m in ms for d in (-.007, .0, .008))
    return fade(band(x, 220, 4200) * decay(sec, 0.15) * 0.13)

def pad(ms, sec):
    x = sum(saw(note(m), sec, d) for m in ms for d in (-.006, .007))
    env = np.minimum(1, t_(sec) / 0.08) * np.minimum(1, (sec - t_(sec)) / 0.08)
    return band(x, 250, 1500) * env * 0.05

# ---------- efekty ----------
def plate(k, weight=1.0):
    """Talerz ląduje na sztandze: głuche uderzenie i metaliczny brzęk (coraz niższy, bo coraz ciężej)."""
    t = t_(0.9); base = 610 * 0.93 ** k
    clang = sum(g * np.sin(2 * np.pi * base * r * t + p) * np.exp(-t / d) for r, g, d, p in
                [(1, .6, .22, 0), (1.51, .5, .3, 1), (2.33, .42, .2, 2), (2.98, .3, .16, 3), (4.21, .22, .1, 4), (5.43, .16, .07, 5)])
    f = 58 + 90 * np.exp(-t / .03)
    boom = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / 0.17)
    grit = band(rng.standard_normal(len(t)), 300, 2600) * np.exp(-t / 0.022)
    return fade(np.tanh(boom * 1.25 * weight + clang * 0.32 + grit * 0.55), 0.001, 0.05)

def sweep(sec, f0, f1, q=0.5, shape=1.0):
    """Szum z filtrem jadącym z f0 do f1 (świst, narastanie)."""
    N = n(sec); x = rng.standard_normal(N + 2048); y = np.zeros(N); B = 1024
    for i in range(0, N, B):
        u = (i / N) ** shape; f = f0 * (f1 / f0) ** u
        seg = band(x[max(0, i - 1024): i + B], max(60, f * (1 - q)), min(20000, f * (1 + q)))
        y[i:i + B] = seg[-B:][: len(y[i:i + B])] if i >= 1024 else seg[: B][: len(y[i:i + B])]
    return y

def whoosh():
    x = sweep(0.34, 500, 5200); e = np.sin(np.linspace(0, np.pi, len(x))) ** 1.6
    return fade(x * e * 0.7)

def riser(sec):
    t = t_(sec); u = t / sec
    x = sweep(sec, 300, 7500, .4) * u ** 2 * 0.55
    f = 180 * 2 ** (u * 2); x += np.sin(2 * np.pi * np.cumsum(f) / SR) * u ** 2 * 0.16
    return fade(x, 0.02, 0.004)

def tap():
    t = t_(0.09); return fade(np.sin(2 * np.pi * (1500 - 7000 * t) * t) * np.exp(-t / .012) * .7 + band(rng.standard_normal(len(t)), 2000) * np.exp(-t / .003) * .4)

def pop(m):
    t = t_(0.13); f = note(m) * (1 + 0.5 * np.exp(-t / .012))
    return fade(np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / .035))

def bell(m, sec=0.7):
    t = t_(sec); f = note(m)
    return fade((np.sin(2 * np.pi * f * t) + .45 * np.sin(2 * np.pi * 2.01 * f * t) * np.exp(-t / .12) + .2 * np.sin(2 * np.pi * 3.9 * f * t) * np.exp(-t / .05)) * np.exp(-t / .2))

def crash(sec=1.6):
    return fade(band(rng.standard_normal(n(sec)), 4200) * decay(sec, .42), .001, .1)

def impact():
    t = t_(1.0); f = 38 + 95 * np.exp(-t / .05)
    return fade(np.tanh(np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / .3) * 1.8), .001, .1)


def master_eq(y):
    """Większość osób słucha reklam z głośnika telefonu: mniej dołu, więcej środka i góry, nic poniżej 35 Hz."""
    f = np.fft.rfftfreq(len(y), 1 / SR)
    db = np.interp(np.log10(np.maximum(f, 1)), np.log10([1, 28, 45, 110, 220, 600, 1500, 3500, 9000, 16000, 24000]), [-60, -30, -6, -5, -1, 1, 2.5, 3.5, 3.5, 2, -3])
    return np.stack([np.fft.irfft(np.fft.rfft(y[:, c]) * 10 ** (db / 20), len(y)) for c in range(y.shape[1])], 1)


# ---------- aranżacja ----------
AM, F, C, G = (57, 60, 64), (57, 60, 65), (55, 60, 64), (55, 59, 62)
PROG = [(AM, 33), (F, 29), (C, 36), (G, 31)]
ARP = [0, 2, 1, 2, 0, 1, 2, 1]
KICK, CLAP, HAT, OHAT = kick(), clap(), hat(), hat(True)


def build(spot):
    scenes = spot["scenes"]; starts, c = [], 0
    for s in scenes: starts.append(c); c += s["frames"]
    total, sec = c, c / FPS
    fr = lambda f: f / FPS
    m, drums = Mix(sec + 0.01), Mix(sec + 0.01)   # stopa osobno: reszta pod nią przygasa
    # muzyka „wchodzi” z drugą sceną, a w filmie o stronie — z pierwszą zmianą stylu
    drop, last = scenes[0]["styles"][1]["at"] if scenes[0]["kind"] == "site" else starts[1], starts[-1]
    beat = BEAT / FPS

    # — przed dropem: napięcie, tykanie, pusty bas —
    for b in range(drop // BEAT):
        at = b * beat
        m.add(HAT, at, .10, .2); m.add(HAT, at + beat / 2, .06, -.2)
        m.add(bass(33, beat * .8), at, .26)
        if b % 2: m.add(pluck(57 + (0 if b % 4 == 1 else 3), .4, 1400), at + beat / 2, .16, -.3, .5)
    m.add(riser(beat * 3), fr(drop) - beat * 3, .55, 0, .2)

    # — część główna —
    end = total - 2 * BEAT                       # dwa ostatnie uderzenia: wybrzmienie
    for b in range((end - drop) // BEAT):
        at = fr(drop) + b * beat; chord, root = PROG[(b // 4) % 4]
        pre = 0 < (last - drop) // BEAT - b <= 2   # oddech przed finałem
        if not pre: drums.add(KICK, at, .95)
        if b % 2: drums.add(CLAP, at, .5, 0, .16)
        m.add(OHAT, at + beat / 2, .17, .15)
        for q in range(4): m.add(HAT, at + q * beat / 4, .085 if q % 2 else .05, -.3 if q % 2 else .3)
        m.add(bass(root, beat * .42), at + beat / 2, .55); m.add(bass(root + (12 if b % 4 == 3 else 0), beat * .2), at + beat * .75, .42)
        if b % 4 == 0: m.add(pad([x + 12 for x in chord], beat * 4), at, 1.3, 0, .25)
        if b % 4 in (0, 3): m.add(stab([x + 12 for x in chord]), at + (0 if b % 4 == 0 else beat / 2), 1.0, .1, .24)
        for q in range(4):
            k = (b * 4 + q) % 8; x = chord[ARP[k]] + 12 + (12 if k in (3, 7) else 0)
            m.add(pluck(x), at + q * beat / 4, .42, -.45 if q % 2 else .45, .28)
    m.add(riser(beat * 2), fr(last) - beat * 2, .5, 0, .2); m.add(crash(), fr(last), .2, -.1, .2)
    m.add(impact(), fr(drop), .8); m.add(crash(), fr(drop), .22, .1, .2)
    m.add(impact(), fr(end), .8); m.add(crash(1.0), fr(end), .2)
    for x in (45, 57, 60, 64, 69, 72): m.add(stab([x], .95), fr(end), 1.0, (x - 60) / 30, .5)
    # przytłumienie wszystkiego pod stopą (pompowanie)
    duck = np.ones(len(m.dry))
    for b in range((end - drop) // BEAT):
        i = n(fr(drop) + b * beat); L = n(.17); seg = duck[i:i + L]; seg[:] = np.minimum(seg, (.45 + .55 * np.linspace(0, 1, L) ** .7)[: len(seg)])

    # — efekty z obrazu —
    fx = Mix(sec + 0.01)
    for i, (s, st) in enumerate(zip(scenes, starts)):
        a = fr(st)
        if i > 0: fx.add(whoosh(), a - .13, .36, .4 if i % 2 else -.4, .15)
        if s["kind"] in ("lift", "problem"):
            for k, h in enumerate(s["hits"]): fx.add(plate(k, 1 + k * .12), a + fr(h), .5 + .05 * k, (-.2, .2)[k % 2], .22)
        if s["kind"] == "lift": fx.add(whoosh(), a + fr(s["launch"]) - .05, .8, 0, .3)
        if s["kind"] == "reveal":
            for k in range(len(s["chips"])): fx.add(pop(72 + [0, 3, 7, 10, 12][k % 5]), a + fr(15 + k * 7.5), .3, (-.4, .4)[k % 2], .2)
        if s["kind"] == "feature":
            if s.get("ask"):
                for k, x in enumerate((76, 81)): fx.add(bell(x, .4), a + fr(15 + k * 2), .16, .3, .3)
            if s["ui"] == "push":
                for k, x in enumerate((79, 84)): fx.add(bell(x), a + fr(8 + k * 4), .3, 0, .35)
            for k, h in enumerate(s["taps"]):
                fx.add(tap(), a + fr(h), .55)
                fx.add(pop({"pack": 76 - 4 * k, "work": 72 + 4 * k}.get(s["ui"], 76)), a + fr(h) + .03, .34, 0, .15)
        if s["kind"] == "brand":
            for k in range(4): fx.add(stab([69 + [0, 3, 7, 12][k], 76 + [0, 3, 7, 12][k]], .5), a + k * beat, .9, (-.4, .4)[k % 2], .4); fx.add(tap(), a + k * beat, .4)
        if s["kind"] == "site":
            for k, st in enumerate(s["styles"]):
                at = st["at"]
                fx.add(plate(k, 1.15 if k == 0 else .8), a + fr(at + (9 if k == 0 else 15)), .62 if k == 0 else .3, -.2, .25)   # sprzęt ląduje
                if at: fx.add(whoosh(), a + fr(at) - .1, .5, .3, .2); fx.add(stab([69 + [0, 3, 7, 12][k], 76 + [0, 3, 7, 12][k]], .5), a + fr(at), .8, .2, .4)
            for st in s["steps"][1:]: fx.add(whoosh(), a + fr(st["at"]) - .12, .42, -.3, .2)
            for k, o in enumerate(s["offers"]): fx.add(pop(72 + 4 * k), a + fr(o["at"]) + .02, .4, -.2, .2)
            for h in s["taps"]: fx.add(tap(), a + fr(h), .5, .1)
            for k, x in enumerate((76, 81, 84, 88)): fx.add(bell(x), a + fr(s["visit"][-1] + 2 + k * 3), .2, .1, .4)   # zarezerwowane
        if s["kind"] == "cta":
            fx.add(pop(81), a + fr(22), .34, 0, .2)
            for k, x in enumerate((76, 81, 84)): fx.add(bell(x), a + fr(24 + k * 3), .15, .2, .4)

    ir_t = t_(1.3); ir = np.stack([band(rng.standard_normal(len(ir_t)), 350, 7000) * np.exp(-ir_t / .26) for _ in (0, 1)], 1) * .045
    rev = lambda w: np.stack([fftconvolve(w[:, c], ir[:, c])[: len(w)] for c in (0, 1)], 1)
    y = (m.dry + rev(m.wet)) * duck[:, None] * .62 + (drums.dry + rev(drums.wet)) * .62 + (fx.dry + rev(fx.wet)) * .85
    y = np.tanh(master_eq(y) * .95)
    tail = n(.25); y[-tail:] *= np.linspace(1, 0, tail)[:, None] ** 1.5
    return y[: n(sec)]


def save(id_, y):
    os.makedirs(OUT, exist_ok=True); out = os.path.join(OUT, f"{id_}.mp3")
    with tempfile.TemporaryDirectory() as d:
        w = os.path.join(d, "x.wav"); wavfile.write(w, SR, (np.clip(y / max(1e-9, np.abs(y).max()) * .97, -1, 1) * 32767).astype(np.int16))
        # głośność jak na Instagramie/Facebooku: ok. −14 LUFS, szczyt najwyżej −1 dB
        log = subprocess.run(["ffmpeg", "-hide_banner", "-i", w, "-af", "ebur128=peak=true", "-f", "null", "-"], capture_output=True, text=True).stderr
        lufs = float(re.findall(r"I:\s+(-?[\d.]+) LUFS", log)[-1])
        subprocess.run(["ffmpeg", "-y", "-hide_banner", "-loglevel", "error", "-i", w, "-af", f"volume={-14 - lufs:.2f}dB,alimiter=limit=0.87:level=false:attack=3:release=60", "-ar", "48000", "-b:a", "192k", out], check=True)
    print(f"{id_}: {len(y) / SR:.2f} s, przed wyrównaniem {lufs:.1f} LUFS")


if __name__ == "__main__":
    ids = sys.argv[1:] or sorted(f[:-5] for f in os.listdir(SPOTS) if f.endswith(".json"))
    for i in ids: save(i, build(json.load(open(os.path.join(SPOTS, f"{i}.json"), encoding="utf-8"))))
