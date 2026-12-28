import React from "react";
import { AbsoluteFill, Easing, interpolate, spring, staticFile } from "remotion";
import { body, display } from "../fonts";
import { nbspPl } from "../ad/AdShort";
import { BEAT, Tone } from "./types";

/** Wspólne klocki spotów: kolory, ruch w rytm muzyki, hasło, znak, telefon, stuknięcie. */

export const W = 1080, PAD = 64;
export const INK = "#140B2E", VIOLET = "#6D28D9", MINT = "#06D6A0", PAPER = "#F3EFFF";
export const clamp = { extrapolateLeft: "clamp", extrapolateRight: "clamp" } as const;
export const EXPO = Easing.bezier(0.16, 1, 0.3, 1);
export const prog = (f: number, a: number, d: number, e = EXPO) => interpolate(f, [a, a + d], [0, 1], { ...clamp, easing: e });
export const pop = (f: number, at: number, damping = 13, stiffness = 210) => spring({ frame: f - at, fps: 30, config: { damping, stiffness } });
/** Gasnące drgnięcie po uderzeniu (1 → 0 z odbiciem). */
export const thud = (f: number, at: number) => (f < at ? 0 : Math.exp(-(f - at) / 4.2) * Math.cos((f - at) * 0.72));
/** Uderzenie muzyki: 1 na bicie, szybko gaśnie. */
export const beat = (f: number) => Math.exp(-((f % BEAT) / 4));

export const TONES: Record<Tone, { bg: string; ring: string; text: string; hiBg: string; hiText: string; tagBg: string; tagText: string }> = {
  ink: { bg: INK, ring: "#2A1A57", text: "#fff", hiBg: MINT, hiText: INK, tagBg: "rgba(255,255,255,.13)", tagText: "#fff" },
  violet: { bg: VIOLET, ring: "#7F3FE6", text: "#fff", hiBg: MINT, hiText: INK, tagBg: "rgba(20,11,46,.32)", tagText: "#fff" },
  mint: { bg: MINT, ring: "#3DE3B8", text: INK, hiBg: INK, hiText: MINT, tagBg: INK, tagText: "#fff" },
  paper: { bg: PAPER, ring: "#E2D9FF", text: INK, hiBg: VIOLET, hiText: "#fff", tagBg: VIOLET, tagText: "#fff" },
};
export const ui = (name: string) => staticFile(`spots/ui/${name}.webp`);

export type Box = { top: number; H: number; talk: (frame: number) => number };

/** Tło: jednolity kolor i ogromny talerz od sztangi (współśrodkowe koła), który drga z rytmem. */
export const Plate: React.FC<{ bg: string; ring: string; f: number; cx?: number; cy?: number; H: number }> = ({ bg, ring, f, cx = 860, cy, H }) => (
  <AbsoluteFill style={{ background: bg }}>
    <svg width={W} height={H} style={{ position: "absolute" }}>
      <g transform={`translate(${cx} ${cy ?? H * 0.62}) scale(${1 + beat(f) * 0.02})`} fill="none" stroke={ring}>
        {[190, 330, 520, 760, 1040].map((r, i) => <circle key={r} r={r} strokeWidth={[44, 6, 60, 6, 74][i]} opacity={0.75} />)}
        {[0, 1, 2].map((k) => <circle key={k} cx={Math.cos((k * 2 * Math.PI) / 3 + f / 160) * 425} cy={Math.sin((k * 2 * Math.PI) / 3 + f / 160) * 425} r={46} fill={ring} stroke="none" opacity={0.75} />)}
      </g>
    </svg>
  </AbsoluteFill>
);

export const Mark: React.FC<{ size: number }> = ({ size }) => (
  <svg width={size} height={size} viewBox="0 0 64 64">
    <defs><linearGradient id="spot-mark" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stopColor="#9F67FF" /><stop offset="1" stopColor="#6D28D9" /></linearGradient></defs>
    <rect width="64" height="64" rx="18" fill="url(#spot-mark)" stroke="#fff" strokeOpacity=".35" strokeWidth="1.5" />
    <rect x="27" y="28" width="10" height="8" rx="2" fill={MINT} />
    <rect x="10" y="13" width="10" height="38" rx="5" fill="#fff" /><rect x="22" y="21" width="6" height="22" rx="3" fill="#fff" />
    <rect x="44" y="13" width="10" height="38" rx="5" fill="#fff" /><rect x="36" y="21" width="6" height="22" rx="3" fill="#fff" />
  </svg>
);

/** Znak + dla kogo to jest. Stoi w tym samym miejscu przez cały film, więc od pierwszej sekundy wiadomo, czyja to reklama. */
export const Lockup: React.FC<{ audience: string; tone: Tone; top: number }> = ({ audience, tone, top }) => {
  const c = TONES[tone];
  return (
    <div style={{ position: "absolute", left: PAD, right: PAD, top, display: "flex", alignItems: "center", gap: 16 }}>
      <Mark size={64} />
      <span style={{ fontFamily: display, fontWeight: 800, fontSize: 50, letterSpacing: "-0.04em", color: c.text }}>hantly</span>
      <span style={{ marginLeft: 6, fontFamily: body, fontWeight: 700, fontSize: 33, color: c.tagText, background: c.tagBg, borderRadius: 999, padding: "11px 24px 13px", whiteSpace: "nowrap" }}>{nbspPl(audience)}</span>
    </div>
  );
};

export const split = (text: string) => {
  let on = false;
  return nbspPl(text).split(" ").filter(Boolean).map((w) => {
    if (w.startsWith("*")) on = true;
    const hi = on;
    if (/\*[.,!?]*$/.test(w)) on = false;
    return { w: w.replace(/\*/g, ""), hi };
  });
};

export const lines = (text: string) => {
  const w = split(text);
  return { plain: w.filter((x) => !x.hi), hi: w.filter((x) => x.hi) };
};
/** Rozmiar pisma, przy którym dłuższa z dwóch linii hasła mieści się w kadrze. */
export const fit = (text: string) => {
  const { plain, hi } = lines(text);
  const longest = Math.max(plain.map((x) => x.w).join(" ").length, hi.map((x) => x.w).join(" ").length * 1.06, 1);
  return Math.round(Math.min(132, (W - 2 * PAD - 30) / (longest * 0.53)));
};

/** Hasło: zwykła część wyskakuje spod linii, wyróżniona dostaje blok koloru, który „uderza” na bicie. */
export const Headline: React.FC<{ text: string; f: number; tone: Tone; top: number; size?: number; still?: boolean; at?: number }> = ({ text, f, tone, top, size, still, at = 0 }) => {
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

/** Stuknięcie palcem w miejsce (x, y) w pikselach rodzica. */
export const Tap: React.FC<{ f: number; at: number; x: number; y: number; color?: string }> = ({ f, at, x, y, color = VIOLET }) => {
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

/** Telefon z ekranem aplikacji: prosty kształt, żeby liczyła się treść. */
export const Phone: React.FC<{ width: number; children: React.ReactNode; height?: number }> = ({ width, children, height }) => (
  <div style={{ width, height: height ?? width * 2.13, boxSizing: "border-box", borderRadius: width * 0.135, background: "#0A0618", padding: width * 0.026, boxShadow: "0 50px 100px rgba(20,11,46,.45), 0 0 0 3px rgba(255,255,255,.14) inset" }}>
    <div style={{ position: "relative", width: "100%", height: "100%", borderRadius: width * 0.112, overflow: "hidden", background: "#fff" }}>{children}</div>
  </div>
);

export const Check: React.FC<{ size: number; dark?: boolean }> = ({ size, dark }) => (
  <svg width={size} height={size} viewBox="0 0 48 48"><circle cx="24" cy="24" r="24" fill={dark ? INK : MINT} /><path d="M13 25l8 8 15-17" fill="none" stroke={dark ? MINT : INK} strokeWidth="6" strokeLinecap="round" strokeLinejoin="round" /></svg>
);

