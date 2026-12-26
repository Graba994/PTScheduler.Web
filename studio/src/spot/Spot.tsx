import React, { useMemo } from "react";
import { AbsoluteFill, Audio, Easing, Img, Sequence, interpolate, spring, staticFile, useCurrentFrame, useVideoConfig } from "remotion";
import { body, display } from "../fonts";
import { Hantelek, HantelekMood, MOODS } from "../ad/Hantelek";
import { nbspPl } from "../ad/AdShort";
import { Aspect, BEAT, Msg, SpotDef, SpotScene, Tone, Ui, spotFrames } from "./types";
import { SPOTS } from "./spots";
import { Placed, VoiceWord, musicGain } from "./voice.mjs";

/**
 * Spot Hantly: płaskie, mocne kolory marki, wielka typografia i prawdziwe elementy aplikacji w dużym powiększeniu.
 * Wszystko, co trzeba przeczytać, leży w pasie 965 px od `top` — jeden plik 9:16 działa więc wszędzie:
 * w Rolkach i Relacjach (Meta zasłania 14% góry i 35% dołu) oraz w aktualnościach (przycinane do 4:5).
 */

const W = 1080, PAD = 64;
const INK = "#140B2E", VIOLET = "#6D28D9", MINT = "#06D6A0", PAPER = "#F3EFFF";
const clamp = { extrapolateLeft: "clamp", extrapolateRight: "clamp" } as const;
const EXPO = Easing.bezier(0.16, 1, 0.3, 1);
const prog = (f: number, a: number, d: number, e = EXPO) => interpolate(f, [a, a + d], [0, 1], { ...clamp, easing: e });
const pop = (f: number, at: number, damping = 13, stiffness = 210) => spring({ frame: f - at, fps: 30, config: { damping, stiffness } });
/** Gasnące drgnięcie po uderzeniu (1 → 0 z odbiciem). */
const thud = (f: number, at: number) => (f < at ? 0 : Math.exp(-(f - at) / 4.2) * Math.cos((f - at) * 0.72));
/** Uderzenie muzyki: 1 na bicie, szybko gaśnie. */
const beat = (f: number) => Math.exp(-((f % BEAT) / 4));

const TONES: Record<Tone, { bg: string; ring: string; text: string; hiBg: string; hiText: string; tagBg: string; tagText: string }> = {
  ink: { bg: INK, ring: "#2A1A57", text: "#fff", hiBg: MINT, hiText: INK, tagBg: "rgba(255,255,255,.13)", tagText: "#fff" },
  violet: { bg: VIOLET, ring: "#7F3FE6", text: "#fff", hiBg: MINT, hiText: INK, tagBg: "rgba(20,11,46,.32)", tagText: "#fff" },
  mint: { bg: MINT, ring: "#3DE3B8", text: INK, hiBg: INK, hiText: MINT, tagBg: INK, tagText: "#fff" },
  paper: { bg: PAPER, ring: "#E2D9FF", text: INK, hiBg: VIOLET, hiText: "#fff", tagBg: VIOLET, tagText: "#fff" },
};
/** Studia z pokazu „Twoje kolory” — te same, co w generatorze kont demo (DemoShowcase.cs). */
const BRANDS = [
  { theme: "indigo", bg: "#4F46E5", ring: "#6B63EE", name: "Forma Studio", mono: "F" },
  { theme: "sunset", bg: "#EA580C", ring: "#F47A3A", name: "Rekord Training", mono: "R" },
  { theme: "teal", bg: "#0D9488", ring: "#2FB0A5", name: "Studio Spokój", mono: "S" },
  { theme: "crimson", bg: "#DC2626", ring: "#EC5050", name: "Ring Gym", mono: "R" },
];
const ui = (name: string) => staticFile(`spots/ui/${name}.webp`);
const mood = (m: string | undefined, d: HantelekMood) => (MOODS.includes(m as HantelekMood) ? (m as HantelekMood) : d);

type Box = { top: number; H: number; talk: (frame: number) => number };
type SceneProps<K extends SpotScene["kind"]> = { s: Extract<SpotScene, { kind: K }>; f: number; box: Box };

/* ---------------- klocki ---------------- */

/** Tło: jednolity kolor i ogromny talerz od sztangi (współśrodkowe koła), który drga z rytmem. */
const Plate: React.FC<{ bg: string; ring: string; f: number; cx?: number; cy?: number; H: number }> = ({ bg, ring, f, cx = 860, cy, H }) => (
  <AbsoluteFill style={{ background: bg }}>
    <svg width={W} height={H} style={{ position: "absolute" }}>
      <g transform={`translate(${cx} ${cy ?? H * 0.62}) scale(${1 + beat(f) * 0.02})`} fill="none" stroke={ring}>
        {[190, 330, 520, 760, 1040].map((r, i) => <circle key={r} r={r} strokeWidth={[44, 6, 60, 6, 74][i]} opacity={0.75} />)}
        {[0, 1, 2].map((k) => <circle key={k} cx={Math.cos((k * 2 * Math.PI) / 3 + f / 160) * 425} cy={Math.sin((k * 2 * Math.PI) / 3 + f / 160) * 425} r={46} fill={ring} stroke="none" opacity={0.75} />)}
      </g>
    </svg>
  </AbsoluteFill>
);

const Mark: React.FC<{ size: number }> = ({ size }) => (
  <svg width={size} height={size} viewBox="0 0 64 64">
    <defs><linearGradient id="spot-mark" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stopColor="#9F67FF" /><stop offset="1" stopColor="#6D28D9" /></linearGradient></defs>
    <rect width="64" height="64" rx="18" fill="url(#spot-mark)" stroke="#fff" strokeOpacity=".35" strokeWidth="1.5" />
    <rect x="27" y="28" width="10" height="8" rx="2" fill={MINT} />
    <rect x="10" y="13" width="10" height="38" rx="5" fill="#fff" /><rect x="22" y="21" width="6" height="22" rx="3" fill="#fff" />
    <rect x="44" y="13" width="10" height="38" rx="5" fill="#fff" /><rect x="36" y="21" width="6" height="22" rx="3" fill="#fff" />
  </svg>
);

/** Znak + dla kogo to jest. Stoi w tym samym miejscu przez cały film, więc od pierwszej sekundy wiadomo, czyja to reklama. */
const Lockup: React.FC<{ audience: string; tone: Tone; top: number }> = ({ audience, tone, top }) => {
  const c = TONES[tone];
  return (
    <div style={{ position: "absolute", left: PAD, right: PAD, top, display: "flex", alignItems: "center", gap: 16 }}>
      <Mark size={64} />
      <span style={{ fontFamily: display, fontWeight: 800, fontSize: 50, letterSpacing: "-0.04em", color: c.text }}>hantly</span>
      <span style={{ marginLeft: 6, fontFamily: body, fontWeight: 700, fontSize: 33, color: c.tagText, background: c.tagBg, borderRadius: 999, padding: "11px 24px 13px", whiteSpace: "nowrap" }}>{nbspPl(audience)}</span>
    </div>
  );
};

const split = (text: string) => {
  let on = false;
  return nbspPl(text).split(" ").filter(Boolean).map((w) => {
    if (w.startsWith("*")) on = true;
    const hi = on;
    if (/\*[.,!?]*$/.test(w)) on = false;
    return { w: w.replace(/\*/g, ""), hi };
  });
};

const lines = (text: string) => {
  const w = split(text);
  return { plain: w.filter((x) => !x.hi), hi: w.filter((x) => x.hi) };
};
/** Rozmiar pisma, przy którym dłuższa z dwóch linii hasła mieści się w kadrze. */
const fit = (text: string) => {
  const { plain, hi } = lines(text);
  const longest = Math.max(plain.map((x) => x.w).join(" ").length, hi.map((x) => x.w).join(" ").length * 1.06, 1);
  return Math.round(Math.min(132, (W - 2 * PAD - 30) / (longest * 0.53)));
};

/** Hasło: zwykła część wyskakuje spod linii, wyróżniona dostaje blok koloru, który „uderza” na bicie. */
const Headline: React.FC<{ text: string; f: number; tone: Tone; top: number; size?: number; still?: boolean; at?: number }> = ({ text, f, tone, top, size, still, at = 0 }) => {
  const c = TONES[tone];
  const { plain, hi } = lines(text);
  const fs = size ?? fit(text);
  const g = still ? f + 40 : f - at;
  const block = still ? 1 : pop(g, 6, 14, 260);
  return (
    <div style={{ position: "absolute", left: PAD, right: PAD, top, fontFamily: display, fontWeight: 800, fontSize: fs, lineHeight: 1.12, letterSpacing: "-0.045em", wordSpacing: "0.09em", color: c.text }}>
      <div style={{ whiteSpace: "nowrap" }}>
        {plain.map(({ w }, i) => {
          const p = prog(g, i * 1.6, 11);
          return (
            <span key={i} style={{ display: "inline-block", overflow: "hidden", padding: "0.04em 0 0.16em", margin: "0 0.23em -0.12em 0", verticalAlign: "top" }}>
              <span style={{ display: "inline-block", transform: `translateY(${(1 - p) * 110}%)` }}>{w}</span>
            </span>
          );
        })}
      </div>
      {hi.length > 0 && (
        <div style={{ display: "inline-block", whiteSpace: "nowrap", marginLeft: "-0.12em", marginTop: "0.09em", padding: "0.03em 0.2em 0.13em", background: c.hiBg, color: c.hiText, borderRadius: "0.16em", transform: `scale(${0.7 + 0.3 * block}) rotate(${(1 - block) * -5 - 1.2}deg)`, transformOrigin: "0 60%", opacity: Math.min(1, block * 3) }}>
          {hi.map((x) => x.w).join(" ")}
        </div>
      )}
    </div>
  );
};

const AVATARS = ["#F59E0B", "#38BDF8", "#F472B6", "#A78BFA", "#34D399", "#FB7185"];

/** Ten sam klient ma zawsze ten sam kolor. */
const who = (all: Msg[], m: Msg) => all.findIndex((x) => x.name === m.name);

/** Wiadomość od klienta (neutralny dymek, nie podróbka żadnego komunikatora). */
const Bubble: React.FC<{ m: Msg; i: number; width?: number; scale?: number }> = ({ m, i, width = 760, scale = 1 }) => (
  <div style={{ width, height: 104 * scale, boxSizing: "border-box", background: "#fff", borderRadius: 30 * scale, display: "flex", alignItems: "center", gap: 20 * scale, padding: `0 ${26 * scale}px 0 ${18 * scale}px`, boxShadow: "0 14px 30px rgba(10,4,30,.34)" }}>
    <div style={{ width: 70 * scale, height: 70 * scale, borderRadius: 999, background: AVATARS[i % AVATARS.length], color: INK, fontFamily: display, fontWeight: 800, fontSize: 32 * scale, display: "flex", alignItems: "center", justifyContent: "center", flexShrink: 0 }}>{m.name[0]}</div>
    <div style={{ flex: 1, minWidth: 0 }}>
      <div style={{ display: "flex", justifyContent: "space-between", fontFamily: body, fontWeight: 700, fontSize: 25 * scale, lineHeight: 1.15, color: "#7A7391" }}><span>{m.name}</span><span>{m.time}</span></div>
      <div style={{ fontFamily: body, fontWeight: 800, fontSize: 39 * scale, lineHeight: 1.2, letterSpacing: "-0.02em", wordSpacing: "0.08em", color: INK, whiteSpace: "nowrap" }}>{nbspPl(m.text)}</div>
    </div>
  </div>
);

/** Stuknięcie palcem w miejsce (x, y) w pikselach rodzica. */
const Tap: React.FC<{ f: number; at: number; x: number; y: number; color?: string }> = ({ f, at, x, y, color = VIOLET }) => {
  if (f < at - 9 || f > at + 14) return null;
  const come = prog(f, at - 9, 9), ring = prog(f, at, 13), out = interpolate(f, [at + 7, at + 14], [1, 0], clamp);
  const press = f >= at && f < at + 4 ? 0.8 : 1;
  return (
    <>
      <div style={{ position: "absolute", left: x - 70, top: y - 70, width: 140, height: 140, borderRadius: 999, border: `9px solid ${color}`, transform: `scale(${0.3 + ring * 1.15})`, opacity: f < at ? 0 : 1 - ring }} />
      <div style={{ position: "absolute", left: x - 37, top: y - 37, width: 74, height: 74, borderRadius: 999, background: "rgba(20,11,46,.34)", border: "5px solid #fff", boxShadow: "0 12px 26px rgba(0,0,0,.35)", transform: `translate(${(1 - come) * 90}px, ${(1 - come) * 130}px) scale(${press})`, opacity: come * out }} />
    </>
  );
};

/** Wycinek prawdziwego ekranu aplikacji jako duża karta; kolejne stany podmieniają się na stuknięcia. */
const Shot: React.FC<{ names: string[]; f: number; taps: number[]; width: number; ratio: number; bg?: string; radius?: number; children?: React.ReactNode }> = ({ names, f, taps, width, ratio, bg = "#fff", radius = 44, children }) => {
  const step = taps.filter((t) => f >= t + 1).length;
  const last = taps.filter((t) => f >= t).at(-1);
  const kick = last === undefined ? 0 : thud(f, last) * 0.022;
  return (
    <div style={{ position: "relative", width, height: width * ratio, borderRadius: radius, overflow: "hidden", background: bg, boxShadow: "0 40px 80px rgba(20,11,46,.34), 0 10px 24px rgba(20,11,46,.18)", transform: `scale(${1 - kick})` }}>
      {names.map((n, i) => <Img key={n} src={ui(n)} style={{ position: "absolute", left: 0, top: 0, width, opacity: i === Math.min(step, names.length - 1) ? 1 : 0 }} />)}
      {children}
    </div>
  );
};

/** Telefon z ekranem aplikacji: prosty kształt, żeby liczyła się treść. */
const Phone: React.FC<{ width: number; children: React.ReactNode; height?: number }> = ({ width, children, height }) => (
  <div style={{ width, height: height ?? width * 2.13, boxSizing: "border-box", borderRadius: width * 0.135, background: "#0A0618", padding: width * 0.026, boxShadow: "0 50px 100px rgba(20,11,46,.45), 0 0 0 3px rgba(255,255,255,.14) inset" }}>
    <div style={{ position: "relative", width: "100%", height: "100%", borderRadius: width * 0.112, overflow: "hidden", background: "#fff" }}>{children}</div>
  </div>
);

/* ---------------- sceny ---------------- */

/** Wiadomości lądują Hantelkowi na głowie jak talerze na sztandze; ugina się coraz bardziej, aż wszystko wyrzuca w górę. */
const Lift: React.FC<SceneProps<"lift">> = ({ s, f, box }) => {
  const { top } = box;
  const size = 440, floor = top + 1172;
  const landed = s.hits.filter((h) => f >= h);
  const weight = landed.length;
  const hit = s.hits.reduce((a, h) => a + (h > 0 ? thud(f, h) : 0), 0);
  // coraz niżej z każdą wiadomością; przed wyrzutem głęboki przysiad
  const crouch = interpolate(f, [s.launch - 12, s.launch - 2], [0, 1], { ...clamp, easing: Easing.inOut(Easing.quad) });
  const fly = f >= s.launch ? f - s.launch : -1;
  const sq = fly >= 0 ? 1.16 - 0.16 * prog(f, s.launch, 9) : 1 - weight * 0.03 - Math.max(-0.6, Math.min(1.1, hit)) * 0.13 - crouch * 0.16;
  const shiver = weight >= 4 && fly < 0 ? Math.sin(f * 2.4) * (weight - 3) * 1.6 : 0;
  const lift = fly >= 0 ? Math.sin(Math.min(1, fly / 12) * Math.PI) * 120 : 0;
  // górna krawędź głowy: w rysunku y=38/120, podłoga y=102/120
  const head = floor - (size * (102 - 40)) / 120 * sq - lift;
  const face: HantelekMood = fly >= 0 ? "happy" : weight >= 3 ? "think" : weight >= 2 ? "remind" : "happy";
  const cam = s.hits.reduce((a, h) => a + (h > 0 ? thud(f, h) : 0), 0);
  return (
    <AbsoluteFill style={{ transform: `translateY(${cam * 9}px)` }}>
      <Headline text={s.headline} f={f} tone={s.tone} top={top + 104} still />
      {/* cień na podłodze */}
      <div style={{ position: "absolute", left: W / 2 - 240, top: floor - 20, width: 480, height: 40, borderRadius: "50%", background: "#000", opacity: 0.3 }} />
      <div style={{ position: "absolute", left: W / 2 - size / 2 + shiver, top: floor - (size * 102) / 120 - lift, transform: `scale(${1 + (1 - sq) * 0.55}, ${sq})`, transformOrigin: `50% ${(102 / 120) * 100}%` }}>
        <Hantelek mood={face} frame={f} talk={fly < 0 ? box.talk(f) : 0} size={size} id="spot-lift" grounded={false} />
      </div>
      {/* krople potu, gdy robi się ciężko */}
      {weight >= 3 && fly < 0 && [0, 1, 2].map((k) => {
        const t = ((f + k * 7) % 20) / 20, side = k % 2 ? 1 : -1;
        return <div key={k} style={{ position: "absolute", left: W / 2 + side * (165 + t * 90) - 9, top: floor - 250 * sq - Math.sin(t * Math.PI) * 60 + t * 50, width: 18, height: 26, borderRadius: "50% 50% 50% 50% / 65% 65% 38% 38%", background: "#7DD3FC", opacity: 1 - t }} />;
      })}
      {s.messages.map((m, i) => {
        const h = s.hits[i] ?? 0;
        if (f < h - 8) return null;
        const drop = h === 0 ? 1 : interpolate(f, [h - 8, h], [0, 1], { ...clamp, easing: Easing.in(Easing.quad) });
        const step = Math.min(106, 600 / s.messages.length);
        const rest = head - 104 - step * i;
        const jig = s.hits.slice(i + 1).reduce((a, x) => a + thud(f, x), 0) * (6 + i);
        const sway = Math.sin(f / 9 + i * 0.9) * (weight >= 3 ? i * 3.2 : i * 1.2) + shiver;
        const tilt = [-1.6, 1.8, -1.2, 2.2, -2, 3.4][i % 6] + Math.sin(f / 9 + i) * (weight >= 4 ? 0.9 : 0.3);
        const x = [-14, 20, -26, 16, -8, 30][i % 6] + sway;
        const y = interpolate(drop, [0, 1], [-260, rest]) + jig;
        const e = fly < 0 ? 0 : fly;
        const dir = i % 2 ? 1 : -1;
        return (
          <div key={i} style={{ position: "absolute", left: W / 2 - 380 + x + dir * e * (26 + i * 9), top: y - e * (70 + i * 26) + e * e * 1.4, transform: `rotate(${tilt + dir * e * 7}deg)` }}>
            <Bubble m={m} i={who(s.messages, m)} />
          </div>
        );
      })}
    </AbsoluteFill>
  );
};

const Reveal: React.FC<SceneProps<"reveal">> = ({ s, f, box }) => {
  const { top } = box;
  const up = pop(f, 2, 15, 130);
  const width = 560, x = W / 2 - width / 2, y = top + 420;
  const scroll = interpolate(f, [8, s.frames], [0, 420], { ...clamp, easing: Easing.inOut(Easing.quad) });
  // słowa wokół telefonu, na zmianę z lewej i prawej
  const spots = [[-28, 40], [700, 130], [-46, 250], [690, 350], [-20, 470]];
  return (
    <AbsoluteFill>
      <Headline text={s.headline} f={f} tone={s.tone} top={top + 104} />
      <div style={{ position: "absolute", left: x, top: y + (1 - up) * 1100, transform: `rotate(${(1 - up) * 14 - 2}deg)` }}>
        <Phone width={width}><Img src={ui("calendar")} style={{ position: "absolute", left: 0, top: 26 - scroll * 0.9, width: "100%" }} /></Phone>
      </div>
      {s.chips.map((c, i) => {
        const p = pop(f, 15 + i * 7.5, 11, 240);
        const [cx, cy] = spots[i % spots.length];
        return (
          <div key={c} style={{ position: "absolute", ...(cx < 200 ? { left: PAD + cx + 20 } : { left: W - PAD - 330 + (cx - 690) }), top: y + cy, fontFamily: display, fontWeight: 800, fontSize: 58, letterSpacing: "-0.03em", background: i % 2 ? VIOLET : INK, color: "#fff", borderRadius: 26, padding: "10px 32px 16px", transform: `scale(${p}) rotate(${(i % 2 ? 1 : -1) * (3 + (1 - p) * 20)}deg)`, boxShadow: "0 18px 34px rgba(20,11,46,.3)" }}>{c}</div>
        );
      })}
    </AbsoluteFill>
  );
};

/** Powiadomienie systemowe klienta. Treść jak w SlotWatchNotifier.cs; ikona i nazwa to aplikacja studia, nie Hantly. */
const PushCard: React.FC<{ title: string; body: string; action?: string; f: number; at: number; tap?: number }> = ({ title, body: text, action, f, at, tap }) => {
  const p = pop(f, at, 14, 170);
  const pressed = tap !== undefined && f >= tap;
  return (
    <div style={{ position: "relative", width: 900, background: "rgba(255,255,255,.97)", borderRadius: 52, padding: "34px 38px 36px", boxSizing: "border-box", boxShadow: "0 40px 90px rgba(0,0,0,.45)", transform: `translateY(${(1 - p) * 420}px) scale(${0.9 + 0.1 * p})`, opacity: Math.min(1, p * 3) }}>
      <div style={{ display: "flex", alignItems: "center", gap: 18, fontFamily: body, fontWeight: 700, fontSize: 31, color: "#6B6585" }}>
        <div style={{ width: 62, height: 62, borderRadius: 17, background: "#4F46E5", color: "#fff", fontFamily: display, fontWeight: 800, fontSize: 36, display: "flex", alignItems: "center", justifyContent: "center" }}>F</div>
        <span style={{ flex: 1 }}>Forma Studio</span><span style={{ fontWeight: 600 }}>teraz</span>
      </div>
      <div style={{ fontFamily: body, fontWeight: 800, fontSize: 52, letterSpacing: "-0.025em", color: INK, marginTop: 18, lineHeight: 1.12 }}>{nbspPl(title)}</div>
      <div style={{ fontFamily: body, fontWeight: 600, fontSize: 38, lineHeight: 1.32, color: "#3B3556", marginTop: 10, textWrap: "pretty" as any }}>{nbspPl(text)}</div>
      {action && (
        <div style={{ marginTop: 26, height: 96, borderRadius: 28, background: pressed ? MINT : "#ECE8FB", color: pressed ? INK : "#4F46E5", fontFamily: body, fontWeight: 800, fontSize: 42, display: "flex", alignItems: "center", justifyContent: "center", transform: `scale(${1 - (tap === undefined ? 0 : thud(f, tap) * 0.04)})` }}>{action}</div>
      )}
    </div>
  );
};

const UiShot: React.FC<{ kind: Ui; f: number; taps: number[]; push?: { title: string; body: string; action?: string } }> = ({ kind, f, taps, push }) => {
  const width = 930;
  switch (kind) {
    case "book":
      return <Shot names={["book-1", "book-2"]} f={f} taps={taps} width={width} ratio={874 / 1200}><Tap f={f} at={taps[0] ?? 30} x={width * 0.79} y={width * 0.225} /></Shot>;
    case "pack": {
      return (
        <div style={{ position: "relative" }}>
          <Shot names={["pack-6", "pack-5", "pack-4"]} f={f} taps={taps} width={width} ratio={(516 / 1200)} />
          {taps.map((t, i) => {
            const p = pop(f, t, 11, 240);
            return f < t ? null : (
              <div key={t} style={{ position: "absolute", left: 6 + i * 462, top: width * 0.43 + 34, transform: `scale(${p}) rotate(${(i % 2 ? 1 : -1) * 2}deg)`, background: INK, color: "#fff", borderRadius: 28, padding: "18px 28px 21px", fontFamily: body, fontWeight: 800, fontSize: 40, wordSpacing: "0.1em", whiteSpace: "nowrap", display: "flex", gap: 14, alignItems: "center", boxShadow: "0 20px 40px rgba(20,11,46,.35)" }}>
                <Check size={46} />Trening {i === 0 ? "w pn." : "w śr."}<span style={{ color: MINT }}>−1</span>
              </div>
            );
          })}
        </div>
      );
    }
    case "work":
      return (
        <Shot names={["work-0", "work-1", "work-2"]} f={f} taps={taps} width={width} ratio={0.92}>
          {taps.map((t, i) => <Tap key={t} f={f} at={t} x={width * 0.907} y={width * (0.566 + i * 0.189)} color="#15803D" />)}
        </Shot>
      );
    case "debt":
      return <Shot names={["debt"]} f={f} taps={[]} width={width} ratio={737 / 1200}><Ring f={f} at={taps[0] ?? 30} x={width * 0.5} y={width * 0.071} w={width * 0.96} h={width * 0.095} /></Shot>;
    case "push":
      return push ? (
        <div style={{ position: "relative" }}>
          <PushCard {...push} f={f} at={8} tap={taps[0]} />
          {taps.map((t) => <Tap key={t} f={f} at={t} x={640} y={400} color={MINT} />)}
        </div>
      ) : null;
    case "group":
      return <Shot names={["group-1", "group-2"]} f={f} taps={taps} width={width} ratio={955 / 1200}><Tap f={f} at={taps[0] ?? 30} x={width * 0.2} y={width * 0.505} /></Shot>;
    case "wait":
      return <Shot names={["wait-1", "wait-2"]} f={f} taps={taps} width={width} ratio={955 / 1200}><Ring f={f} at={(taps[0] ?? 30) + 3} x={width * 0.36} y={width * 0.598} w={width * 0.36} h={width * 0.06} /></Shot>;
    case "act":
      return <Shot names={["act"]} f={f} taps={[]} width={width} ratio={0.84} bg="#F8F8FC"><Ring f={f} at={taps[0] ?? 30} x={width * 0.5} y={width * 0.432} w={width * 0.9} h={width * 0.062} /></Shot>;
  }
};

const Check: React.FC<{ size: number; dark?: boolean }> = ({ size, dark }) => (
  <svg width={size} height={size} viewBox="0 0 48 48"><circle cx="24" cy="24" r="24" fill={dark ? INK : MINT} /><path d="M13 25l8 8 15-17" fill="none" stroke={dark ? MINT : INK} strokeWidth="6" strokeLinecap="round" strokeLinejoin="round" /></svg>
);

/** Odręczne zakreślenie (rysuje się od lewej). */
const Ring: React.FC<{ f: number; at: number; x: number; y: number; w: number; h: number }> = ({ f, at, x, y, w, h }) => {
  const p = prog(f, at, 12);
  const len = 2 * (w + h);
  return (
    <svg style={{ position: "absolute", left: x - w / 2 - 20, top: y - h / 2 - 20, overflow: "visible" }} width={w + 40} height={h + 40}>
      <rect x={14} y={14} width={w + 12} height={h + 12} rx={(h + 12) / 2.4} fill="none" stroke="#F43F5E" strokeWidth={11} strokeLinecap="round" strokeDasharray={len} strokeDashoffset={len * (1 - p)} />
    </svg>
  );
};

/** Wysokości kart (px) — z nich wynika, czy pod spodem zmieści się Hantelek. */
const UI_HEIGHT: Record<Ui, number> = { book: 678, pack: 530, push: 520, work: 856, debt: 572, group: 740, wait: 740, act: 780 };

const Feature: React.FC<SceneProps<"feature"> & { index: number }> = ({ s, f, box, index }) => {
  const { top, H } = box;
  const inn = pop(f, 3, 15, 150);
  const stamp = pop(f, 15, 10, 300);
  const head = top + (s.ask ? 200 : 104);
  const y = head + fit(s.headline) * 2.55 + 26;
  const dir = index % 2 ? 1 : -1;
  // Hantelek cieszy się pod kartą, jeśli jest na niego miejsce (w 9:16 prawie zawsze)
  const under = y + UI_HEIGHT[s.ui] + 6;
  const peek = pop(f, 18, 12, 160);
  return (
    <AbsoluteFill>
      {s.ask && (
        <div style={{ position: "absolute", left: PAD, top: top + 98, display: "flex", alignItems: "center", gap: 20 }}>
          <div style={{ position: "relative", background: "#fff", borderRadius: "30px 30px 30px 8px", padding: "16px 28px 20px", fontFamily: body, fontWeight: 700, fontSize: 37, letterSpacing: "-0.02em", color: "#5B5474", wordSpacing: "0.1em", boxShadow: "0 12px 26px rgba(20,11,46,.2)", whiteSpace: "nowrap" }}>
            „{nbspPl(s.ask)}”
            <div style={{ position: "absolute", left: 24, right: 24, top: "54%", height: 5, borderRadius: 3, background: s.tone === "mint" ? VIOLET : MINT, transform: `scaleX(${prog(f, 13, 8)})`, transformOrigin: "0 50%" }} />
          </div>
          <div style={{ transform: `scale(${stamp}) rotate(${(1 - stamp) * 60}deg)`, borderRadius: 99, boxShadow: `0 0 0 6px ${TONES[s.tone].bg}` }}><Check size={70} dark={s.tone === "mint"} /></div>
        </div>
      )}
      <Headline text={s.headline} f={f} tone={s.tone} top={head} />
      {H - under > 300 && (
        <div style={{ position: "absolute", left: index % 2 ? W - PAD - 330 : PAD - 10, top: under + (1 - peek) * 420 }}>
          <Hantelek mood={index % 3 === 0 ? "celebrate" : "happy"} frame={f} talk={box.talk(f)} size={330} jump={interpolate(f, [30, 52], [0, 1], clamp)} id={`spot-f${index}`} />
        </div>
      )}
      <div style={{ position: "absolute", left: (W - (s.ui === "push" ? 900 : 930)) / 2, top: y + (1 - inn) * 900, transform: `rotate(${dir * (1 - inn) * 9 + dir * 0.8}deg) scale(${1 + interpolate(f, [0, s.frames], [0, 0.025])})` }}>
        <UiShot kind={s.ui} f={f} taps={s.taps} push={s.push} />
      </div>
    </AbsoluteFill>
  );
};

const Brand: React.FC<SceneProps<"brand">> = ({ s, f, box }) => {
  const { top, H } = box;
  const k = Math.min(BRANDS.length - 1, Math.floor(f / BEAT));
  const b = BRANDS[k];
  const lf = f - k * BEAT;
  const kick = thud(lf, 0);
  const width = 600, y = top + 520;
  const up = pop(f, -4, 16, 170);
  return (
    <AbsoluteFill>
      <Plate bg={b.bg} ring={b.ring} f={f} H={H} />
      <div style={{ position: "absolute", left: PAD, top: top + 104, fontFamily: display, fontWeight: 800, fontSize: 112, lineHeight: 1.12, letterSpacing: "-0.045em", color: "#fff" }}>
        {split(s.headline).filter((x) => !x.hi).map((x) => x.w).join(" ")}<br />
        <span style={{ display: "inline-block", background: "#fff", color: b.bg, borderRadius: 18, padding: "0 24px 14px", marginLeft: -14, marginTop: 12, transform: `rotate(-1.2deg) scale(${1 + kick * 0.04})`, transformOrigin: "0 50%" }}>{split(s.headline).filter((x) => x.hi).map((x) => x.w).join(" ")}</span>
      </div>
      <div style={{ position: "absolute", left: W / 2 - width / 2, top: y + (1 - up) * 700, transform: `rotate(${(k % 2 ? 1 : -1) * 2.5 + kick * 2}deg) scale(${1 + kick * 0.025})` }}>
        <Phone width={width}><Img src={ui(`theme-${b.theme}`)} style={{ position: "absolute", left: 0, top: 0, width: "100%" }} /></Phone>
      </div>
      {/* znak studia */}
      <div style={{ position: "absolute", left: 0, right: 0, top: y - 74, display: "flex", justifyContent: "center" }}>
        <div style={{ display: "flex", alignItems: "center", gap: 20, background: "#fff", borderRadius: 32, padding: "16px 34px 16px 18px", boxShadow: "0 24px 48px rgba(20,11,46,.34)", transform: `scale(${1 + kick * 0.08}) rotate(${kick * -3}deg)` }}>
          <div style={{ width: 84, height: 84, borderRadius: 24, background: b.bg, color: "#fff", fontFamily: display, fontWeight: 800, fontSize: 50, display: "flex", alignItems: "center", justifyContent: "center" }}>{b.mono}</div>
          <span style={{ fontFamily: display, fontWeight: 800, fontSize: 52, letterSpacing: "-0.035em", color: INK }}>{b.name}</span>
        </div>
      </div>
      {s.note && <div style={{ position: "absolute", left: PAD, right: PAD, top: top + 392, fontFamily: body, fontWeight: 700, fontSize: 29, color: "rgba(255,255,255,.88)" }}>{nbspPl(s.note)}</div>}
    </AbsoluteFill>
  );
};

/** Problem w krótkim spocie: wielka godzina albo sypiące się wiadomości. */
const Problem: React.FC<SceneProps<"problem">> = ({ s, f, box }) => {
  const { top, H } = box;
  const y0 = top + 434, first = s.big ? y0 + 330 : top + 430;
  const end = first + s.messages.length * 118 + 6;
  const jolt = s.hits.reduce((a, h) => a + (h > 0 ? thud(f, h) : 0), 0);
  return (
    <AbsoluteFill>
      {/* Hantelek pod wiadomościami; w 4:5 wystaje zza dolnej krawędzi */}
      <div style={{ position: "absolute", right: 40, top: Math.min(end, H - 235), transform: `translateY(${jolt * 16}px) scale(1, ${1 - jolt * 0.08})`, transformOrigin: "50% 85%" }}>
        <Hantelek mood={mood(s.mood, "remind")} frame={f} talk={box.talk(f)} size={340} id="spot-prob" />
      </div>
      {s.big && <div style={{ position: "absolute", left: PAD - 14, top: top + 84, fontFamily: display, fontWeight: 800, fontSize: 330, lineHeight: 1, letterSpacing: "-0.07em", color: "#fff", transform: `scale(${1 + beat(f) * 0.012})`, transformOrigin: "0 100%" }}>{s.big}</div>}
      <Headline text={s.headline} f={f} tone={s.tone} top={s.big ? y0 : top + 104} still />
      {s.messages.map((m, i) => {
        const h = s.hits[i] ?? 0;
        if (f < h - 6) return null;
        const p = h === 0 ? 1 : pop(f, h - 5, 14, 230);
        const push = s.hits.slice(i + 1).reduce((a, x) => a + thud(f, x), 0) * 5;
        return (
          <div key={i} style={{ position: "absolute", left: PAD + 40 + (i % 2) * 70, top: first + i * 118 + push, transform: `translateX(${(1 - p) * (i % 2 ? 900 : -900)}px) rotate(${[-1.4, 1.2, -0.8, 1.6, -1.2][i % 5]}deg)` }}>
            <Bubble m={m} i={who(s.messages, m)} width={840} scale={1.06} />
          </div>
        );
      })}
    </AbsoluteFill>
  );
};

const Cta: React.FC<SceneProps<"cta">> = ({ s, f, box }) => {
  const { top } = box;
  const c = TONES[s.tone];
  const sub = pop(f, 12), btn = pop(f, 22, 11, 200), url = prog(f, 32, 14);
  const pulse = f > 45 ? beat(f) * 0.035 : 0;
  const jump = interpolate(f, [4, 30], [0, 1], clamp);
  return (
    <AbsoluteFill>
      <Headline text={s.headline} f={f} tone={s.tone} top={top + 104} />
      <div style={{ position: "absolute", left: PAD, top: top + 104 + fit(s.headline) * 2.5 + 22, fontFamily: body, fontWeight: 700, fontSize: 54, letterSpacing: "-0.02em", wordSpacing: "0.1em", color: c.text, opacity: Math.min(1, sub * 1.5), transform: `translateX(${(1 - sub) * -80}px)` }}>{nbspPl(s.sub)}</div>
      <div style={{ position: "absolute", left: PAD, top: top + 548, height: 156, padding: "0 60px", borderRadius: 44, background: c.hiBg, color: c.hiText, fontFamily: display, fontWeight: 800, fontSize: 68, letterSpacing: "-0.035em", display: "flex", alignItems: "center", gap: 26, transform: `scale(${btn * (1 + pulse)})`, transformOrigin: "30% 50%", boxShadow: "0 30px 60px rgba(20,11,46,.4)" }}>
        {s.button}
        <svg width="62" height="62" viewBox="0 0 24 24" style={{ transform: `translateX(${f > 45 ? beat(f) * 12 : 0}px)` }}><path d="M4 12h15M13 5l7 7-7 7" fill="none" stroke="currentColor" strokeWidth="3.4" strokeLinecap="round" strokeLinejoin="round" /></svg>
      </div>
      <div style={{ position: "absolute", left: PAD, top: top + 750, opacity: url }}>
        <div style={{ fontFamily: display, fontWeight: 800, fontSize: 108, lineHeight: 1.1, letterSpacing: "-0.05em", color: c.text }}>{s.url}</div>
        {s.note && <div style={{ fontFamily: body, fontWeight: 600, fontSize: 28, color: c.text, opacity: 0.8, marginTop: 16 }}>{nbspPl(s.note)}</div>}
      </div>
      <div style={{ position: "absolute", right: 16, top: top + 660 }}>
        <Hantelek mood="celebrate" frame={f} talk={box.talk(f)} size={500} jump={jump} id="spot-cta" />
      </div>
    </AbsoluteFill>
  );
};

/* ---------------- montaż ---------------- */

/** Wejście sceny na cięciu: na zmianę talerz rosnący z punktu i mocne pchnięcie od dołu. Poprzednia scena zostaje pod spodem. */
const IN = 9;
const enterStyle = (f: number, i: number, H: number): React.CSSProperties => {
  if (i === 0 || f >= IN) return {};
  const p = prog(f, 0, IN, Easing.inOut(Easing.cubic));
  if (i % 2) return { clipPath: `circle(${40 + p * 2300}px at ${W / 2}px ${H * 0.6}px)` };
  return { transform: `translateY(${(1 - p) * H}px)` };
};

const toneOf = (s: SpotScene): Tone => (s.kind === "brand" ? "violet" : s.tone);

const Shell: React.FC<{ s: SpotScene; i: number; box: Box; audience: string }> = ({ s, i, box, audience }) => {
  const f = useCurrentFrame();
  const c = TONES[toneOf(s)];
  return (
    <AbsoluteFill style={{ overflow: "hidden", ...enterStyle(f, i, box.H) }}>
      {s.kind !== "brand" && <Plate bg={c.bg} ring={c.ring} f={f} H={box.H} cx={i % 2 ? 860 : 220} cy={box.top + 700} />}
      {s.kind === "lift" && <Lift s={s} f={f} box={box} />}
      {s.kind === "reveal" && <Reveal s={s} f={f} box={box} />}
      {s.kind === "feature" && <Feature s={s} f={f} box={box} index={i} />}
      {s.kind === "brand" && <Brand s={s} f={f} box={box} />}
      {s.kind === "problem" && <Problem s={s} f={f} box={box} />}
      {s.kind === "cta" && <Cta s={s} f={f} box={box} />}
      <Lockup audience={audience} tone={s.kind === "brand" ? "ink" : s.tone} top={box.top} />
    </AbsoluteFill>
  );
};

/** Linia lektora: nagranie z adresu `file`, ustawione przez placeVoice (serwer liczy to przed renderem). */
export type SpotVoice = Placed & { file: string; words: VoiceWord[] };
export type SpotProps = { spot: string; aspect: Aspect; silent?: boolean; voice?: SpotVoice[] };

/** Usta Hantelka: otwarte w trakcie słów (klatka filmu → 0..1). */
const mouth = (voice: SpotVoice[]) => (f: number) => {
  for (const v of voice) {
    if (f < v.from || f > v.from + v.frames) continue;
    const ms = (((f - v.from) * v.rate + v.skip + 1) / 30) * 1000;
    if (v.words.some((w) => ms >= w.startMs - 20 && ms <= w.endMs)) return 0.35 + 0.5 * Math.abs(Math.sin(f * 1.05));
  }
  return 0;
};
export const spotOf = (id: string): SpotDef => {
  const s = SPOTS.find((x) => x.id === id);
  if (!s) throw new Error(`Nie ma spotu „${id}”.`);
  return s;
};
export const spotSize = (aspect: Aspect) => ({ width: W, height: aspect === "4x5" ? 1350 : 1920 });

const NO_VOICE: SpotVoice[] = [];
export const Spot: React.FC<SpotProps> = ({ spot, aspect, silent, voice = NO_VOICE }) => {
  const def = spotOf(spot);
  const { height } = useVideoConfig();
  const top = aspect === "4x5" ? 66 : 290;
  const talk = useMemo(() => mouth(voice), [voice]);
  let from = 0;
  return (
    <AbsoluteFill style={{ background: INK }}>
      {!silent && <Audio src={staticFile(`spots/audio/${def.audio ?? def.id}.mp3`)} volume={(f) => musicGain(f, voice)} />}
      {voice.map((v, i) => (
        <Sequence key={i} from={v.from} durationInFrames={v.frames + 4} layout="none" name={`lektor ${i + 1}`}>
          <Audio src={v.file} trimBefore={v.skip} playbackRate={v.rate} />
        </Sequence>
      ))}
      {def.scenes.map((s, i) => {
        const start = from;
        from += s.frames;
        const last = i === def.scenes.length - 1;
        return (
          <Sequence key={i} from={start} durationInFrames={s.frames + (last ? 0 : IN)} name={`${i} ${s.kind}`}>
            <Shell s={s} i={i} box={{ H: height, top, talk: (f) => talk(f + start) }} audience={def.audience} />
          </Sequence>
        );
      })}
    </AbsoluteFill>
  );
};
export { spotFrames };
