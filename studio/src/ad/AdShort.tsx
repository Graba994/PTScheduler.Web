import { Story, storyBeat } from "./Story";
import React, { useMemo } from "react";
import { AbsoluteFill, Audio, Easing, Img, Sequence, interpolate, interpolateColors, spring, staticFile, useCurrentFrame, useVideoConfig } from "remotion";
import { EMOJI, Music, body, display, sceneLayout, useMouth } from "../common";
import { FPS, Timeline, Word } from "../types";
import { Hantelek, HantelekMood, MOODS } from "./Hantelek";

/**
 * Reklama Hantly 9:16 (format "ad"), wersja 2 — montaż jak w spotach z Reels/TikToka:
 *  - każde ujęcie ma własny „świat” (kolor i światło), tło płynnie przechodzi między scenami, ziarno i winieta,
 *  - kamera: wejście z rozmyciem ruchu, powolny najazd, delikatna „ręka”; cięcia przykryte przejściami w kolorze marki,
 *  - typografia kinetyczna (Sora), napisy karaoke (Plus Jakarta Sans) w strefie bezpiecznej Reels/TikToka,
 *  - telefon z prawdziwym zrzutem: kamera prowadzi wzrok po punktach (powiększenie, światło, dotyk, opis),
 *  - muzyka ścisza się pod lektora.
 * Katalog ujęć (story.template): ad-hook | ad-mascot | ad-screen | ad-assistant | ad-compare | ad-benefits | ad-rebrand | ad-scene (ilustracja AI)
 *  | ad-kinetic (typografia) | ad-notify (powiadomienia) | ad-cta
 *  + poradniki: tip-intro | tip-step (zrzut kroku z konta demo i stuknięcie w przycisk) | tip-done
 * (opis dla scenarzysty: PTScheduler.Portal/Services/Studio/AdRules.cs).
 */

type P = Record<string, any>;
type Ctx = {
  p: P; f: number; frames: number; fps: number; accent: string; brand: string;
  words?: Word[]; talk: number; shot: (file?: string) => string | undefined; size: (file?: string) => { w: number; h: number };
  brandName: string; website: string;
  /** pliki z katalogu odcinka (kroki poradnika tip-N.png) — tylko te z listy timeline.tipShots */
  asset: (file?: string) => string | undefined; assetSize: (file?: string) => { w: number; h: number };
};

const W = 1080, H = 1920;
/** Strefa bezpieczna: Reels i TikTok zasłaniają górę (~200 px) i dół (~520 px) oraz prawą krawędź (przyciski). */
export const SAFE = { top: 220, captions: 1255, bottom: 1420 } as const;
const clamp = { extrapolateLeft: "clamp", extrapolateRight: "clamp" } as const;
const EXPO = Easing.bezier(0.16, 1, 0.3, 1);
const SOFT = Easing.bezier(0.45, 0, 0.55, 1);
const mood = (m: unknown, d: HantelekMood): HantelekMood => (MOODS.includes(m as HantelekMood) ? (m as HantelekMood) : d);
/** Polska typografia: jednoliterowe „a i o u w z” nie zostają na końcu linii (twarda spacja do następnego słowa). */
export const nbspPl = (t: string) => t.replace(/(?<=^|[\s(„"\u00A0*])([aiouwzAIOUWZ]) (?=\S)/g, "$1\u00A0");
const str = (v: unknown, max = 200) => (typeof v === "string" ? nbspPl(v.slice(0, max)) : "");
const arr = (v: unknown): any[] => (Array.isArray(v) ? v : []);
const prog = (f: number, start: number, dur: number, easing = EXPO) => interpolate(f, [start, start + dur], [0, 1], { ...clamp, easing });
const pop = (f: number, fps: number, delay = 0, damping = 12) => spring({ frame: f - delay, fps, config: { damping, stiffness: 170 } });
/** Wstrząs (np. przy „uderzeniu” liczby): krótki, gasnący. */
const shake = (f: number, at: number, power = 14, len = 9) => (f < at || f > at + len ? 0 : Math.sin((f - at) * 2.7) * power * (1 - (f - at) / len));

/* ---------------- „światy” ujęć: tło i światło ---------------- */

type Look = { bg: [string, string]; glow: [string, string] };
const LOOKS: Record<string, Look> = {
  "ad-hook": { bg: ["#070A1C", "#1B1446"], glow: ["#3B82F6", "#6D28D9"] },
  "ad-story": { bg: ["#120936", "#3B2698"], glow: ["#795AFF", "#0BCDA3"] },
  "ad-mascot": { bg: ["#140A33", "#5B21B6"], glow: ["#A78BFA", "#06D6A0"] },
  "ad-screen": { bg: ["#0F0A26", "#43188F"], glow: ["#7C3AED", "#06D6A0"] },
  "ad-assistant": { bg: ["#0B1022", "#3B1A86"], glow: ["#8B5CF6", "#38BDF8"] },
  "ad-compare": { bg: ["#150A1E", "#3A1680"], glow: ["#EF4444", "#06D6A0"] },
  "ad-benefits": { bg: ["#06141A", "#14532D"], glow: ["#06D6A0", "#7C3AED"] },
  "ad-cta": { bg: ["#1E0B4B", "#7C3AED"], glow: ["#06D6A0", "#F472B6"] },
  "ad-rebrand": { bg: ["#0C0A1C", "#2A1B5E"], glow: ["#F472B6", "#38BDF8"] },
  "ad-scene": { bg: ["#05040C", "#1E1B4B"], glow: ["#7C3AED", "#06D6A0"] },
  "ad-kinetic": { bg: ["#0A0718", "#2E1065"], glow: ["#06D6A0", "#A78BFA"] },
  "ad-notify": { bg: ["#05070F", "#1B1446"], glow: ["#38BDF8", "#7C3AED"] },
  "tip-intro": { bg: ["#0E0A2A", "#4C1D95"], glow: ["#06D6A0", "#8B5CF6"] },
  "tip-step": { bg: ["#0F0A26", "#3B1A86"], glow: ["#7C3AED", "#06D6A0"] },
  "tip-done": { bg: ["#06141A", "#4C1D95"], glow: ["#06D6A0", "#F472B6"] },
};
const lookOf = (tpl: string) => LOOKS[tpl] ?? LOOKS["ad-mascot"];

/** Ziarno filmowe: kafel szumu raz (deterministyczny), przesuwany co klatkę — tanie i bez migotania między wątkami renderu. */
const useNoiseTile = () =>
  useMemo(() => {
    if (typeof document === "undefined") return "";
    const c = document.createElement("canvas");
    c.width = c.height = 192;
    const ctx = c.getContext("2d");
    if (!ctx) return "";
    const img = ctx.createImageData(192, 192);
    let seed = 1337;
    for (let i = 0; i < img.data.length; i += 4) {
      seed = (seed * 1664525 + 1013904223) >>> 0;
      const v = seed >>> 24;
      img.data[i] = img.data[i + 1] = img.data[i + 2] = v;
      img.data[i + 3] = 255;
    }
    ctx.putImageData(img, 0, 0);
    return c.toDataURL("image/png");
  }, []);

const Backdrop: React.FC<{ layout: ReturnType<typeof sceneLayout>; tpls: string[] }> = ({ layout, tpls }) => {
  const f = useCurrentFrame();
  // bieżąca scena i płynne przejście kolorów ±8 klatek wokół cięcia
  const i = Math.max(0, layout.items.findIndex((it) => f >= it.from && f < it.from + it.frames));
  const cur = lookOf(tpls[i]);
  const next = i + 1 < tpls.length ? lookOf(tpls[i + 1]) : cur;
  const cut = i + 1 < layout.items.length ? layout.items[i + 1].from : null;
  const t = cut === null ? 0 : interpolate(f, [cut - 8, cut + 2], [0, 1], clamp);
  const mix = (a: string, b: string) => interpolateColors(t, [0, 1], [a, b]);
  const bg0 = mix(cur.bg[0], next.bg[0]), bg1 = mix(cur.bg[1], next.bg[1]);
  const g0 = mix(cur.glow[0], next.glow[0]), g1 = mix(cur.glow[1], next.glow[1]);
  const orb = (k: number) => ({ x: 540 + Math.sin(f / (80 + k * 31) + k * 2.1) * 380, y: 820 + Math.cos(f / (95 + k * 19) + k) * 560 });
  return (
    <AbsoluteFill style={{ background: `linear-gradient(165deg, ${bg0} 0%, ${bg1} 100%)` }}>
      {/* poświaty: miękkie gradienty zamiast filtra blur (dużo szybszy render) */}
      {[g0, g1].map((c, k) => (
        <div key={k} style={{ position: "absolute", left: orb(k).x - 700, top: orb(k).y - 700, width: 1400, height: 1400, borderRadius: "50%", background: `radial-gradient(circle, ${c} 0%, transparent 62%)`, opacity: 0.42 }} />
      ))}
      {/* smuga światła z góry */}
      <div style={{ position: "absolute", left: 60 + Math.sin(f / 90) * 120, top: -300, width: 720, height: 1700, background: "radial-gradient(ellipse 50% 60% at 50% 20%, rgba(255,255,255,.11), rgba(255,255,255,0) 100%)", transform: "rotate(18deg)" }} />
      <AbsoluteFill style={{ backgroundImage: "radial-gradient(rgba(255,255,255,.06) 2px, transparent 2px)", backgroundSize: "48px 48px", opacity: 0.6 }} />
    </AbsoluteFill>
  );
};

/** Ziarno i winieta nad wszystkim (filmowy wygląd). Ziarno nieruchome — ruchome rozdmuchuje plik i ginie w kompresji Instagrama. */
const Finish: React.FC = () => {
  const noise = useNoiseTile();
  return (
    <>
      <AbsoluteFill style={{ background: "radial-gradient(ellipse 85% 70% at 50% 42%, rgba(0,0,0,0) 55%, rgba(4,2,12,.62) 100%)", pointerEvents: "none" }} />
      {noise && (
        <AbsoluteFill style={{ backgroundImage: `url(${noise})`, opacity: 0.045, mixBlendMode: "overlay", pointerEvents: "none" }} />
      )}
    </>
  );
};

/* ---------------- typografia ---------------- */

const parseStars = (text: string) => {
  let on = false;
  return nbspPl(text).split(" ").filter(Boolean).map((w) => {
    const start = w.startsWith("*"), end = /.\*[.,!?:;…)”"]*$/.test(w);
    if (start) on = true;
    const hi = on;
    if (end) on = false;
    return { w: w.replace(/\*/g, ""), hi };
  });
};

/** Nagłówek kinetyczny: słowa wysuwają się spod maski, wyróżnione dostają kolor i podkreślenie. */
const Kinetic: React.FC<{ text: string; f: number; accent: string; top: number; size?: number; delay?: number; left?: number; right?: number; align?: "center" | "left"; color?: string }> = ({
  text, f, accent, top, size, delay = 2, left = 70, right = 70, align = "center", color = "#fff",
}) => {
  if (!text) return null;
  const words = parseStars(text);
  const fs = size ?? Math.max(60, Math.min(96, 1600 / Math.max(12, text.length)));
  return (
    <div style={{ position: "absolute", top, left, right, textAlign: align, fontFamily: display, fontWeight: 800, fontSize: fs, lineHeight: 1.12, letterSpacing: "-0.025em", color, textWrap: "balance" as any }}>
      {words.map(({ w, hi }, i) => {
        const p = prog(f, delay + i * 2.2, 16);
        const u = prog(f, delay + i * 2.2 + 9, 14);
        return (
          <span key={i} style={{ display: "inline-block", overflow: "hidden", verticalAlign: "top", padding: "0.04em 0.02em 0.14em", margin: `0 ${fs * 0.12}px -0.1em` }}>
            <span style={{ display: "inline-block", position: "relative", transform: `translateY(${(1 - p) * 115}%) rotate(${(1 - p) * 6}deg)`, opacity: Math.min(1, p * 5), color: hi ? accent : color }}>
              {w}
              {hi && w.length >= 3 && <span style={{ position: "absolute", left: 0, right: 0, bottom: "0.02em", height: fs * 0.09, borderRadius: fs * 0.05, background: accent, opacity: 0.85, transform: `scaleX(${u})`, transformOrigin: "0 50%" }} />}
            </span>
          </span>
        );
      })}
    </div>
  );
};

const paginate = (words: Word[]) => {
  const pages: Word[][] = [];
  let cur: Word[] = [];
  for (const w of words) {
    const prev = cur.at(-1);
    const chars = cur.reduce((s, x) => s + x.text.length + 1, 0);
    if (cur.length && (cur.length >= 3 || chars + w.text.length > 18 || (prev && w.startMs - prev.endMs > 220))) {
      // Keep short Polish prepositions together with the following word.
      const carry = prev && cur.length > 1 && /^(w|z|i|a|o|u|do|na|od|po|za|we|ze)$/iu.test(prev.text)
        && w.startMs - prev.endMs <= 220 && w.text.length + prev.text.length < 18 ? cur.pop() : undefined;
      pages.push(cur);
      cur = carry ? [carry] : [];
    }
    cur.push(w);
  }
  if (cur.length) pages.push(cur);
  return pages;
};

/** Napisy karaoke: po 1–3 słowa, w strefie bezpiecznej (nad opisem i przyciskami Reels/TikToka). */
const Subtitles: React.FC<{ words: Word[]; accent: string }> = ({ words, accent }) => {
  const f = useCurrentFrame();
  const ms = (f / FPS) * 1000;
  const pages = useMemo(() => paginate(words), [words]);
  if (words.length && ms > words[words.length - 1].endMs + 600) return null;
  const page = pages.find((p, i) => ms >= p[0].startMs - 60 && (i === pages.length - 1 || ms < pages[i + 1][0].startMs - 60));
  if (!page) return null;
  const start = ((page[0].startMs - 60) / 1000) * FPS;
  const s = spring({ frame: f - start, fps: FPS, config: { damping: 14, stiffness: 260 } });
  return (
    <div style={{ position: "absolute", top: SAFE.captions, left: 60, right: 60, height: 150, display: "flex", alignItems: "center", justifyContent: "center", flexWrap: "wrap", gap: "4px 16px", transform: `translateY(${(1 - s) * 24}px) scale(${0.92 + 0.08 * s})`, opacity: Math.min(1, s * 1.4) }}>
      {page.map((w, i) => {
        const active = ms >= w.startMs && ms < (page[i + 1]?.startMs ?? w.endMs + 220);
        const kick = active ? spring({ frame: f - (w.startMs / 1000) * FPS, fps: FPS, config: { damping: 10, stiffness: 320 } }) : 1;
        return (
          <span key={i} style={{
            fontFamily: body, fontWeight: 800, fontSize: Math.min(66, 1310 / Math.max(1,w.text.length)), letterSpacing: "-0.01em", textTransform: "uppercase", lineHeight: 1.1,
            color: active ? "#120E22" : "#fff", background: active ? accent : "transparent", borderRadius: 16, padding: "2px 14px",
            transform: `scale(${active ? 1 + 0.08 * kick : 1}) rotate(${active ? -1.5 : 0}deg)`,
            textShadow: active ? "none" : "0 4px 0 rgba(0,0,0,.55), 0 10px 26px rgba(0,0,0,.55)", opacity: ms >= w.startMs - 30 ? 1 : 0.6,
          }}>{w.text}</span>
        );
      })}
    </div>
  );
};

/* ---------------- telefon ---------------- */

type Focus = { y: number; text: string; at: number };

/**
 * Telefon z prawdziwym zrzutem: wjazd 3D, powolne przewijanie i „prowadzenie wzroku” po punktach:
 * powiększenie w okolice punktu, przyciemnienie reszty ekranu, dotyk (fala) i opis tuż pod punktem.
 */
const Phone: React.FC<{
  src?: string; size: { w: number; h: number }; f: number; fps: number; frames: number; cx: number; top: number; width: number;
  scroll?: number; focus?: Focus[]; accent: string;
}> = ({ src, size, f, fps, frames, cx, top, width, scroll = 0, focus = [], accent }) => {
  const screenH = Math.round(width * 2.16);
  const enter = spring({ frame: f, fps, config: { damping: 16, stiffness: 120, mass: 1.1 } });
  const imgH = size.w > 0 ? (size.h / size.w) * width : screenH;
  const maxScroll = Math.max(0, imgH - screenH);
  const sc = interpolate(f, [fps * 0.5, frames - fps * 0.4], [0, Math.min(1, scroll)], { ...clamp, easing: SOFT }) * maxScroll;

  // aktywny punkt (jeden naraz) i powiększenie płynnie między punktami
  const active = [...focus].reverse().find((p) => f >= p.at);
  const zoomIn = focus.length ? prog(f, focus[0].at - 4, 16, SOFT) * interpolate(f, [frames - 14, frames - 2], [1, 0.6], clamp) : 0;
  // środek powiększenia przechodzi od punktu do punktu (14 klatek)
  const inputs: number[] = [], outputs: number[] = [];
  focus.forEach((pt, i) => {
    const a = pt.at - 6, b = pt.at + 8;
    if (inputs.length && a <= inputs[inputs.length - 1]) return;
    inputs.push(a, b);
    outputs.push((i ? focus[i - 1].y : pt.y) * screenH, pt.y * screenH);
  });
  const originY = inputs.length ? interpolate(f, inputs, outputs, { ...clamp, easing: SOFT }) : screenH / 2;
  const z = 1 + 0.1 * zoomIn;
  const ry = (1 - enter) * -38 + Math.sin(f / 45) * 2.2;
  const rx = (1 - enter) * 18 + Math.cos(f / 52) * 1.2;
  const bez = 16, frame = 6;
  return (
    <div style={{ position: "absolute", left: cx - width / 2 - bez - frame, top, perspective: 2200, transform: `scale(${z})`, transformOrigin: `50% ${originY + bez + frame}px` }}>
      {/* poświata pod telefonem */}
      <div style={{ position: "absolute", left: -220, right: -220, top: -40, bottom: -200, background: `radial-gradient(ellipse 50% 50% at 50% 55%, ${accent}, transparent 70%)`, opacity: 0.3 * enter }} />
      <div style={{
        position: "relative", width: width + 2 * (bez + frame), height: screenH + 2 * (bez + frame), borderRadius: 86,
        background: "linear-gradient(140deg,#5B5574 0%,#1A1726 28%,#0E0C16 60%,#3A3550 100%)", padding: frame,
        boxShadow: "0 80px 140px rgba(0,0,0,.6), 0 30px 50px rgba(0,0,0,.35)",
        transform: `translateY(${(1 - enter) * 520}px) rotateY(${ry}deg) rotateX(${rx}deg)`, opacity: Math.min(1, enter * 1.6),
      }}>
        {/* przyciski boczne */}
        <div style={{ position: "absolute", left: -5, top: 230, width: 6, height: 90, borderRadius: 3, background: "#3A3550" }} />
        <div style={{ position: "absolute", left: -5, top: 340, width: 6, height: 90, borderRadius: 3, background: "#3A3550" }} />
        <div style={{ position: "absolute", right: -5, top: 280, width: 6, height: 140, borderRadius: 3, background: "#3A3550" }} />
        <div style={{ width: width + 2 * bez, height: screenH + 2 * bez, borderRadius: 80, background: "#05040A", padding: bez }}>
          <div style={{ width, height: screenH, borderRadius: 64, overflow: "hidden", background: "#F6F5FB", position: "relative" }}>
            <div style={{ position: "absolute", inset: 0, display: "flex", alignItems: "center", justifyContent: "center", fontFamily: display, fontSize: 44, color: "#7C3AED", fontWeight: 800 }}>Hantly</div>
            {src && <Img src={src} style={{ width, position: "absolute", top: -sc, left: 0 }} />}
            {/* przyciemnienie z „oknem” na aktywny punkt */}
            {active && (
              <div style={{ position: "absolute", inset: 0, background: `radial-gradient(ellipse ${width * 0.62}px 120px at 50% ${active.y * screenH}px, rgba(8,6,18,0) 60%, rgba(8,6,18,.5) 100%)`, opacity: prog(f, active.at, 10) }} />
            )}
            {active && (() => {
              const t = f - active.at;
              const ring = prog(f, active.at, 18);
              return (
                <>
                  <div style={{ position: "absolute", left: width / 2 - 40, top: active.y * screenH - 40, width: 80, height: 80, borderRadius: 40, border: `5px solid ${accent}`, transform: `scale(${0.4 + ring * 1.8})`, opacity: 1 - ring }} />
                  <div style={{ position: "absolute", left: width / 2 - 22, top: active.y * screenH - 22, width: 44, height: 44, borderRadius: 22, background: "rgba(255,255,255,.85)", boxShadow: `0 0 0 ${6 + Math.sin(t / 4) * 3}px ${accent}66`, transform: `scale(${t < 8 ? 0.7 + 0.3 * prog(f, active.at, 8) : 1})` }} />
                </>
              );
            })()}
            <div style={{ position: "absolute", top: 18, left: width / 2 - 64, width: 128, height: 36, borderRadius: 20, background: "#05040A" }} />
            <div style={{ position: "absolute", inset: 0, background: `linear-gradient(${110 + Math.sin(f / 60) * 8}deg, rgba(255,255,255,.18) 0%, rgba(255,255,255,0) 30%)`, pointerEvents: "none" }} />
          </div>
        </div>
      </div>
      {/* opis aktywnego punktu — tuż pod nim, na ekranie */}
      {active && (() => {
        const s = pop(f, fps, active.at + 3, 13);
        const below = active.y < 0.6;
        const y = active.y * screenH + bez + frame + (below ? 62 : -62);
        return (
          <div style={{ position: "absolute", left: 0, right: 0, ...(below ? { top: y } : { bottom: screenH + 2 * (bez + frame) - y }), display: "flex", justifyContent: "center", transform: `translateY(${(1 - s) * (below ? 26 : -26)}px) scale(${(0.85 + 0.15 * s) / z})`, transformOrigin: below ? "50% 0" : "50% 100%", opacity: s }}>
            <div style={{ position: "relative", maxWidth: width + 80, background: "#fff", color: "#16122A", fontFamily: body, fontWeight: 800, fontSize: 44, lineHeight: 1.15, padding: "18px 28px", borderRadius: 26, boxShadow: "0 24px 50px rgba(0,0,0,.45)", borderLeft: `10px solid ${accent}`, textAlign: "center", textWrap: "balance" as any }}>
              <div style={{ position: "absolute", ...(below ? { top: -14 } : { bottom: -14 }), left: "50%", marginLeft: -14, width: 28, height: 28, background: "#fff", transform: "rotate(45deg)", borderRadius: 4 }} />
              <span style={{ position: "relative" }}>{active.text}</span>
            </div>
          </div>
        );
      })()}
    </div>
  );
};

/* ---------------- ujęcia ---------------- */

/** Otwarcie: ekran blokady o 23:07 — wielka godzina od pierwszej klatki (dobra miniatura), wpadające powiadomienia z wibracją. */
const AdHook: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk }) => {
  const msgs = arr(p.messages).map((m) => str(m, 60)).filter(Boolean).slice(0, 4);
  const big = str(p.big, 24);
  const step = 8;
  const punch = msgs.length ? Math.min(Math.round(frames * 0.52), msgs.length * step + 12) : 8;
  const settle = prog(f, punch, 14, SOFT);
  const vib = msgs.reduce((s, _, i) => s + shake(f, i * step + 2, 7, 7), 0);
  const bigIn = prog(f, -14, 14);
  return (
    <AbsoluteFill>
      {big && (
        <div style={{ position: "absolute", top: SAFE.top + 10, left: 0, right: 0, textAlign: "center", transform: `scale(${1.04 - 0.04 * bigIn + shake(f, punch, 0.04, 8)})`, opacity: 0.6 + 0.4 * bigIn }}>
          <div style={{ fontFamily: display, fontWeight: 700, fontSize: big.length > 6 ? 170 : 236, lineHeight: 1, letterSpacing: "-0.04em", color: "#fff", textShadow: "0 0 70px rgba(96,165,250,.45)" }}>{big}</div>
        </div>
      )}
      <div style={{ position: "absolute", top: big ? 560 : 360, left: 70, right: 70, display: "flex", flexDirection: "column", gap: 18, transform: `translateX(${vib}px) translateY(${settle * 260}px) scale(${1 - settle * 0.12})`, opacity: 1 - settle * 0.88, filter: `blur(${settle * 7}px)`, transformOrigin: "50% 0" }}>
        {msgs.map((m, i) => {
          // pierwsze powiadomienie widać już w pierwszej klatce (miniatura filmu)
          const s = spring({ frame: f - i * step + (i === 0 ? 12 : 0), fps, config: { damping: 15, stiffness: 190 } });
          return (
            <div key={i} style={{
              transform: `translateY(${(1 - s) * -90}px) scale(${0.9 + 0.1 * s})`, opacity: s,
              background: "rgba(255,255,255,.92)", borderRadius: 34, padding: "20px 26px", display: "flex", gap: 20, alignItems: "center",
              boxShadow: "0 18px 40px rgba(0,0,0,.4)",
            }}>
              <div style={{ width: 64, height: 64, borderRadius: 18, background: "linear-gradient(140deg,#34D399,#059669)", display: "flex", alignItems: "center", justifyContent: "center", fontFamily: EMOJI, fontSize: 34, flexShrink: 0 }}>💬</div>
              <div style={{ minWidth: 0, flex: 1 }}>
                <div style={{ fontFamily: body, fontWeight: 800, fontSize: 26, color: "#6B6585", display: "flex", justifyContent: "space-between" }}><span>Klient</span><span>teraz</span></div>
                <div style={{ fontFamily: body, fontWeight: 700, fontSize: 42, color: "#16122A", lineHeight: 1.2 }}>{m}</div>
              </div>
            </div>
          );
        })}
      </div>
      {/* puenta po „uderzeniu” */}
      <div style={{ position: "absolute", top: 600, left: 0, right: 0, transform: `translateX(${shake(f, punch, 16, 10)}px)` }}>
        <div style={{ position: "absolute", left: 40, right: 40, top: -50, height: 320, borderRadius: 60, background: "radial-gradient(ellipse at 50% 50%, rgba(7,10,28,.85), rgba(7,10,28,0) 70%)", opacity: settle }} />
        <Kinetic text={str(p.line, 70)} f={f - punch} accent={accent} top={0} size={92} />
      </div>
      <div style={{ position: "absolute", left: 540 - 140, top: 960, transform: `translateY(${(1 - pop(f, fps, punch + 6)) * 200}px)`, opacity: pop(f, fps, punch + 6) }}>
        <Hantelek mood={mood(p.mood, "sleep")} frame={f} talk={talk} size={280} id="hk-hook" />
      </div>
    </AbsoluteFill>
  );
};

/** Hantelek na scenie: wejście z podskokiem, dymek pisany na żywo, podpis. */
const AdMascot: React.FC<Ctx> = ({ p, f, fps, frames, talk, accent }) => {
  const s = spring({ frame: f - 2, fps, config: { damping: 9, stiffness: 120, mass: 0.9 } });
  const squash = 1 + (1 - s) * 0.25;
  const bubble = str(p.bubble, 90);
  const shown = Math.round(bubble.length * prog(f, 8, Math.max(12, frames * 0.45), Easing.linear));
  const b = pop(f, fps, 6, 13);
  return (
    <AbsoluteFill>
      <div style={{ position: "absolute", left: 140, top: 520, width: 800, height: 800, borderRadius: "50%", background: `radial-gradient(circle, ${accent}55, transparent 65%)`, opacity: s }} />
      {bubble && (
        <div style={{ position: "absolute", left: 110, right: 110, top: SAFE.top + 20, transform: `scale(${0.6 + 0.4 * b})`, opacity: b, transformOrigin: "50% 100%" }}>
          <div style={{ background: "#fff", borderRadius: 44, padding: "30px 36px", fontFamily: body, fontWeight: 800, fontSize: 50, lineHeight: 1.2, color: "#16122A", textAlign: "center", boxShadow: "0 30px 70px rgba(0,0,0,.45)", minHeight: 120 }}>
            {bubble.slice(0, shown)}<span style={{ opacity: shown < bubble.length && Math.floor(f / 6) % 2 === 0 ? 1 : 0, color: accent }}>▍</span>
          </div>
          <div style={{ position: "absolute", left: "50%", marginLeft: -24, bottom: -28, width: 0, height: 0, borderLeft: "24px solid transparent", borderRight: "24px solid transparent", borderTop: "32px solid #fff" }} />
        </div>
      )}
      <div style={{ position: "absolute", left: 540 - 300, top: 520, transform: `translateY(${(1 - s) * 420}px) scale(${1 / squash}, ${squash})`, transformOrigin: "50% 100%" }}>
        <Hantelek mood={mood(p.mood, "hello")} frame={f} talk={talk} size={600} id="hk-big" />
      </div>
      {str(p.name, 30) && (
        <div style={{ position: "absolute", top: 1110, left: 0, right: 0, display: "flex", justifyContent: "center", opacity: pop(f, fps, 14), transform: `translateY(${(1 - pop(f, fps, 14)) * 30}px)` }}>
          <div style={{ fontFamily: body, fontWeight: 800, fontSize: 36, color: "#fff", padding: "12px 26px", borderRadius: 999, background: "rgba(255,255,255,.12)", border: "2px solid rgba(255,255,255,.22)" }}>
            <span style={{ color: accent }}>●</span> {str(p.name, 30)}
          </div>
        </div>
      )}
    </AbsoluteFill>
  );
};

/** Pozycje opisów przy telefonie: kolejność jak w scenariuszu, minimalny odstęp (zostawione dla zgodności i testów). */
export const calloutYs = (callouts: any[], phoneY: number, width: number) => {
  const top = phoneY - width * 1.08, h = width * 2.16, GAP = 150;
  const ys = callouts.map((c, i) => top + Math.max(0.08, Math.min(0.92, Number(c?.y) || 0.25 + i * 0.25)) * h);
  const order = ys.map((y, i) => [y, i] as const).sort((a, b) => a[0] - b[0]);
  const out = [...ys];
  let prev = -Infinity;
  for (const [y, i] of order) { out[i] = Math.max(y, prev + GAP); prev = out[i]; }
  const over = Math.max(0, prev - (top + h - 40));
  return out.map((y) => y - over);
};

/** Prawdziwy ekran aplikacji: telefon na środku, kamera prowadzi po punktach (callouts) jeden po drugim. */
const AdScreen: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk, shot, size }) => {
  const callouts = arr(p.callouts).slice(0, 3);
  const width = 470;
  const first = Math.round(frames * 0.2);
  const span = callouts.length ? (frames * 0.72 - first) / callouts.length : 0;
  const focus: Focus[] = callouts.map((c, i) => ({
    y: Math.max(0.1, Math.min(0.88, Number(c?.y) || 0.25 + i * 0.25)), text: str(c?.text, 30), at: Math.round(first + i * span),
  }));
  const side = p.side === "left" ? "left" : "right";
  return (
    <AbsoluteFill>
      <Phone src={shot(p.screen)} size={size(p.screen)} f={f} fps={fps} frames={frames} cx={540} top={470} width={width}
        scroll={typeof p.scroll === "number" ? p.scroll : 0} focus={focus} accent={accent} />
      <div style={{ position: "absolute", left: 0, right: 0, top: 0, height: 470, background: "linear-gradient(180deg, rgba(10,7,26,.55), rgba(10,7,26,0))" }} />
      <Kinetic text={str(p.caption, 44)} f={f} accent={accent} top={SAFE.top - 20} size={70} />
      <div style={{ position: "absolute", [side === "right" ? "right" : "left"]: 20, top: 1020, transform: `translateX(${(1 - pop(f, fps, 12)) * (side === "right" ? 240 : -240)}px)` }}>
        <Hantelek mood={mood(p.mood, "happy")} frame={f} talk={talk} size={210} id="hk-s" />
      </div>
    </AbsoluteFill>
  );
};

/** Asystent AI w akcji: czat — AI „pisze”, podpowiada, trener odpowiada. */
const AdAssistant: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk, brandName }) => {
  const msgs = arr(p.messages).slice(0, 4).map((m) => ({ from: m?.from === "me" ? "me" : "ai", text: str(m?.text, 120) }));
  const step = (frames * 0.78) / Math.max(1, msgs.length);
  const card = spring({ frame: f, fps, config: { damping: 16, stiffness: 120 } });
  return (
    <AbsoluteFill>
      <Kinetic text={str(p.title, 40) || `Asystent ${brandName}`} f={f} accent={accent} top={SAFE.top - 10} size={72} />
      <div style={{
        position: "absolute", left: 70, right: 70, top: 420, height: 820, borderRadius: 52, background: "#F7F6FC", overflow: "hidden",
        boxShadow: "0 70px 120px rgba(0,0,0,.55), 0 0 0 10px rgba(255,255,255,.06)", transform: `translateY(${(1 - card) * 300}px) rotateX(${(1 - card) * 20}deg) scale(${0.92 + 0.08 * card})`, opacity: card,
      }}>
        <div style={{ height: 132, background: "linear-gradient(100deg,#6D28D9,#8B5CF6)", display: "flex", alignItems: "center", gap: 20, padding: "0 30px" }}>
          <div style={{ width: 96, height: 96, borderRadius: 48, background: "#fff", display: "flex", alignItems: "center", justifyContent: "center" }}>
            <Hantelek mood="happy" frame={f} talk={talk} size={86} id="hk-av" />
          </div>
          <div style={{ fontFamily: body, color: "#fff" }}>
            <div style={{ fontWeight: 800, fontSize: 40 }}>{str(p.agent, 30) || "Asystent"}</div>
            <div style={{ fontWeight: 600, fontSize: 26, opacity: 0.85 }}><span style={{ color: "#6EE7B7" }}>●</span> online · AI</div>
          </div>
        </div>
        <div style={{ padding: 30, display: "flex", flexDirection: "column", gap: 20 }}>
          {msgs.map((m, i) => {
            const at = 10 + i * step;
            if (f < at) return null;
            const typing = m.from === "ai" && f < at + fps * 0.7;
            const s = pop(f, fps, m.from === "ai" ? at + fps * 0.7 : at, 14);
            const me = m.from === "me";
            return (
              <div key={i} style={{ alignSelf: me ? "flex-end" : "flex-start", maxWidth: "84%" }}>
                {typing ? (
                  <div style={{ background: "#fff", borderRadius: 30, padding: "22px 30px", display: "flex", gap: 10, boxShadow: "0 6px 16px rgba(0,0,0,.08)" }}>
                    {[0, 1, 2].map((d) => <div key={d} style={{ width: 16, height: 16, borderRadius: 8, background: "#8B5CF6", opacity: 0.35 + 0.65 * Math.abs(Math.sin((f + d * 4) / 4)) }} />)}
                  </div>
                ) : (
                  <div style={{
                    opacity: s, transform: `translateY(${(1 - s) * 24}px) scale(${0.96 + 0.04 * s})`, transformOrigin: me ? "100% 100%" : "0 100%",
                    background: me ? accent : "#fff", color: "#16122A", borderRadius: me ? "34px 34px 8px 34px" : "34px 34px 34px 8px",
                    padding: "24px 30px", fontFamily: body, fontWeight: 700, fontSize: 41, lineHeight: 1.25, boxShadow: "0 6px 16px rgba(0,0,0,.08)", border: me ? "none" : "2px solid #ECE8F7",
                  }}>{m.text}</div>
                )}
              </div>
            );
          })}
        </div>
      </div>
    </AbsoluteFill>
  );
};

/** Przed/po: karta „bez” przekreślana na czerwono, potem jasna karta „z Hantly”. */
const AdCompare: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk }) => {
  const before = arr(p.before).map((x) => str(x, 34)).slice(0, 3);
  const after = arr(p.after).map((x) => str(x, 34)).slice(0, 3);
  const swap = Math.round(frames * 0.45);
  const card1 = spring({ frame: f, fps, config: { damping: 16, stiffness: 140 } });
  const card2 = spring({ frame: f - swap, fps, config: { damping: 15, stiffness: 140 } });
  const dim = prog(f, swap, 12, SOFT);
  const Row = ({ t, i, good, start }: { t: string; i: number; good: boolean; start: number }) => {
    const s = pop(f, fps, start + i * 5, 14);
    const strike = !good ? interpolate(f, [swap - 10 + i * 3, swap + i * 3], [0, 100], clamp) : 0;
    return (
      <div style={{ display: "flex", alignItems: "center", gap: 22, opacity: s, transform: `translateX(${(1 - s) * -50}px)` }}>
        <div style={{ width: 62, height: 62, borderRadius: 20, background: good ? accent : "#EF4444", display: "flex", alignItems: "center", justifyContent: "center", fontFamily: display, fontWeight: 800, fontSize: 38, color: good ? "#0B1F18" : "#fff", flexShrink: 0, transform: `scale(${0.6 + 0.4 * s})` }}>{good ? "✓" : "✕"}</div>
        <div style={{ position: "relative", fontFamily: body, fontWeight: 800, fontSize: 48, color: good ? "#fff" : "#FDE2E2", lineHeight: 1.15 }}>
          {t}
          {!good && <div style={{ position: "absolute", left: -4, top: "54%", height: 7, width: `calc(${strike}% + 8px)`, background: "#EF4444", borderRadius: 4, transform: "rotate(-1.5deg)" }} />}
        </div>
      </div>
    );
  };
  return (
    <AbsoluteFill>
      <div style={{
        position: "absolute", top: SAFE.top + 10, left: 70, right: 70, padding: "34px 40px", borderRadius: 40, background: "rgba(239,68,68,.12)", border: "2px solid rgba(239,68,68,.35)",
        display: "flex", flexDirection: "column", gap: 24, opacity: card1 * (1 - dim * 0.55), transform: `translateY(${(1 - card1) * 80}px) scale(${1 - dim * 0.06})`, filter: `saturate(${1 - dim * 0.6})`,
      }}>
        <div style={{ fontFamily: display, fontWeight: 800, fontSize: 38, color: "#FCA5A5", letterSpacing: "0.08em" }}>{(str(p.beforeLabel, 20) || "BEZ HANTLY").toUpperCase()}</div>
        {before.map((t, i) => <Row key={`b${i}`} t={t} i={i} good={false} start={4} />)}
      </div>
      <div style={{
        position: "absolute", top: 720, left: 70, right: 70, padding: "34px 40px", borderRadius: 40, background: "linear-gradient(140deg, rgba(6,214,160,.22), rgba(124,58,237,.22))",
        border: `2px solid ${accent}88`, boxShadow: `0 30px 80px rgba(6,214,160,.18)`, display: "flex", flexDirection: "column", gap: 24,
        opacity: card2, transform: `translateY(${(1 - card2) * 160}px) scale(${0.94 + 0.06 * card2})`,
      }}>
        <div style={{ fontFamily: display, fontWeight: 800, fontSize: 38, color: accent, letterSpacing: "0.08em" }}>{(str(p.afterLabel, 20) || "Z HANTLY").toUpperCase()}</div>
        {after.map((t, i) => <Row key={`a${i}`} t={t} i={i} good start={swap + 6} />)}
      </div>
      <div style={{ position: "absolute", right: 20, top: 1060, opacity: pop(f, fps, swap + 4), transform: `scale(${pop(f, fps, swap + 4, 9)})` }}>
        <Hantelek mood="celebrate" frame={f} talk={talk} size={190} id="hk-cmp" />
      </div>
    </AbsoluteFill>
  );
};

/** Korzyści: karty wjeżdżają po kolei, ptaszki „odhaczają się”. */
const AdBenefits: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk }) => {
  const items = arr(p.items).map((x) => str(x, 40)).slice(0, 4);
  const gap = Math.max(6, Math.round(frames * 0.14));
  return (
    <AbsoluteFill>
      <Kinetic text={str(p.title, 40)} f={f} accent={accent} top={SAFE.top - 10} size={76} />
      <div style={{ position: "absolute", top: 480, left: 60, right: 60, display: "flex", flexDirection: "column", gap: 30 }}>
        {items.map((t, i) => {
          const s = spring({ frame: f - 8 - i * gap, fps, config: { damping: 14, stiffness: 150 } });
          const tick = prog(f, 14 + i * gap, 10);
          return (
            <div key={i} style={{
              display: "flex", alignItems: "center", gap: 24, background: "rgba(255,255,255,.09)", border: "2px solid rgba(255,255,255,.16)", borderRadius: 32,
              padding: "32px 34px", opacity: s, transform: `translateX(${(1 - s) * 160}px) rotate(${(1 - s) * 3}deg)`, boxShadow: "0 18px 40px rgba(0,0,0,.25)",
            }}>
              <div style={{ width: 66, height: 66, borderRadius: 22, background: accent, display: "flex", alignItems: "center", justifyContent: "center", flexShrink: 0, transform: `scale(${0.5 + 0.5 * tick}) rotate(${(1 - tick) * -120}deg)` }}>
                <svg width="38" height="38" viewBox="0 0 24 24"><path d="M5 12.5l4.2 4.2L19 7" fill="none" stroke="#0B1F18" strokeWidth="3.4" strokeLinecap="round" strokeLinejoin="round" strokeDasharray="24" strokeDashoffset={24 * (1 - tick)} /></svg>
              </div>
              <div style={{ fontFamily: body, fontWeight: 800, fontSize: 52, color: "#fff", lineHeight: 1.15 }}>{t}</div>
            </div>
          );
        })}
      </div>
      <div style={{ position: "absolute", right: 20, top: 1090, opacity: pop(f, fps, 10), transform: `translateY(${(1 - pop(f, fps, 10)) * 120}px)` }}>
        <Hantelek mood={mood(p.mood, "happy")} frame={f} talk={talk} size={190} id="hk-ben" />
      </div>
    </AbsoluteFill>
  );
};

/* ---------------- zmiana brandingu ---------------- */

type Theme = { name: string; color: string };
const HEX = /^#[0-9a-f]{6}$/i;
const FALLBACK_THEMES: Theme[] = [
  { name: "Twoje studio", color: "#7C3AED" }, { name: "Studio Forma", color: "#0EA5E9" },
  { name: "Moc Ruchu", color: "#F97316" }, { name: "Zielony Kettle", color: "#16A34A" },
];
const rgb = (hex: string) => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16));
/** Tekst na kolorze marki: biały albo ciemny — jak w aplikacji (kontrast WCAG). */
const onColor = (hex: string) => {
  const [r, g, b] = rgb(hex).map((v) => { const c = v / 255; return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4; });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.42 ? "#16122A" : "#FFFFFF";
};
const tint = (hex: string, a: number) => { const [r, g, b] = rgb(hex); return `rgba(${r},${g},${b},${a})`; };

/** Ekran aplikacji studia rysowany w kodzie (nie zrzut) — każdy element bierze kolor marki, więc zmiana jest widoczna wszędzie. */
const BrandedApp: React.FC<{ t: Theme; w: number; h: number; f: number }> = ({ t, w, h, f }) => {
  const c = t.color, on = onColor(c);
  const initial = (t.name.trim()[0] ?? "S").toUpperCase();
  const ring = 0.75;
  return (
    <div style={{ position: "absolute", inset: 0, width: w, height: h, background: "#F7F6FB", fontFamily: body, overflow: "hidden" }}>
      <div style={{ height: 210, background: `linear-gradient(150deg, ${c}, ${tint(c, 0.82)})`, padding: "64px 30px 0", display: "flex", alignItems: "center", gap: 18 }}>
        <div style={{ width: 74, height: 74, borderRadius: 22, background: on, color: c, display: "flex", alignItems: "center", justifyContent: "center", fontFamily: display, fontWeight: 800, fontSize: 42, flexShrink: 0 }}>{initial}</div>
        <div style={{ minWidth: 0 }}>
          <div style={{ fontFamily: display, fontWeight: 800, fontSize: 36, color: on, lineHeight: 1.05, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>{t.name}</div>
          <div style={{ fontWeight: 700, fontSize: 22, color: on, opacity: 0.8, marginTop: 4 }}>Cześć, Ola!</div>
        </div>
      </div>
      <div style={{ margin: "-26px 22px 0", background: "#fff", borderRadius: 28, padding: "24px 26px", boxShadow: "0 12px 30px rgba(20,16,40,.10)", display: "flex", alignItems: "center", gap: 20 }}>
        <svg width="92" height="92" viewBox="0 0 92 92" style={{ flexShrink: 0 }}>
          <circle cx="46" cy="46" r="38" fill="none" stroke={tint(c, 0.15)} strokeWidth="11" />
          <circle cx="46" cy="46" r="38" fill="none" stroke={c} strokeWidth="11" strokeLinecap="round" strokeDasharray={`${2 * Math.PI * 38 * ring} 999`} transform="rotate(-90 46 46)" />
          <text x="46" y="54" textAnchor="middle" fontFamily={display} fontWeight={800} fontSize="24" fill="#16122A">6/8</text>
        </svg>
        <div>
          <div style={{ fontWeight: 800, fontSize: 25, color: "#16122A", whiteSpace: "nowrap" }}>Zostały 2 wejścia</div>
          <div style={{ fontWeight: 600, fontSize: 20, color: "#6B6880", marginTop: 4 }}>karnet do 30 stycznia</div>
        </div>
      </div>
      <div style={{ margin: "22px 22px 0", background: "#fff", borderRadius: 28, padding: "24px 26px", boxShadow: "0 12px 30px rgba(20,16,40,.08)" }}>
        <div style={{ fontWeight: 700, fontSize: 20, color: c, letterSpacing: ".06em", textTransform: "uppercase" }}>Najbliższy trening</div>
        <div style={{ fontFamily: display, fontWeight: 800, fontSize: 32, color: "#16122A", marginTop: 6 }}>Czw · 18:00</div>
        <div style={{ fontWeight: 600, fontSize: 22, color: "#6B6880" }}>Trening siłowy · 60 min</div>
        <div style={{ display: "flex", gap: 10, marginTop: 18 }}>
          {["Pn 7:00", "Śr 18:00", "Pt 9:30"].map((x, i) => (
            <div key={x} style={{ flex: 1, textAlign: "center", padding: "12px 0", borderRadius: 16, fontWeight: 800, fontSize: 21,
              background: i === 1 ? c : tint(c, 0.1), color: i === 1 ? on : c }}>{x}</div>
          ))}
        </div>
        <div style={{ marginTop: 18, padding: "18px 0", borderRadius: 18, background: c, color: on, textAlign: "center", fontWeight: 800, fontSize: 26,
          boxShadow: `0 10px 24px ${tint(c, 0.35 + 0.1 * Math.sin(f / 6))}` }}>Zapisz się</div>
      </div>
      <div style={{ position: "absolute", left: 0, right: 0, bottom: 0, height: 96, background: "#fff", borderTop: "2px solid #EEEAF6", display: "flex", justifyContent: "space-around", alignItems: "center" }}>
        {[0, 1, 2, 3].map((i) => (
          <div key={i} style={{ display: "flex", flexDirection: "column", alignItems: "center", gap: 6 }}>
            <div style={{ width: 34, height: 34, borderRadius: i === 0 ? 10 : 17, background: i === 0 ? c : "#D9D5E6" }} />
            <div style={{ width: 30, height: 5, borderRadius: 3, background: i === 0 ? c : "transparent" }} />
          </div>
        ))}
      </div>
    </div>
  );
};

/**
 * Zmiana brandingu na żywo: obok telefonu paleta kolorów, palec stuka w kolor i nowa marka „rozlewa się” kołem
 * po ekranie (kolor, logo, nazwa studia). 2–4 motywy; ostatni zostaje do końca ujęcia.
 */
const AdRebrand: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk }) => {
  const given = arr(p.themes).map((t) => ({ name: str(t?.name, 20).trim(), color: str(t?.color, 7) }))
    .filter((t) => t.name && HEX.test(t.color)).slice(0, 4);
  const themes = given.length >= 2 ? given : FALLBACK_THEMES.slice(0, 3);
  const n = themes.length;
  const PW = 460, PH = 790, PX = 300, PY = 410;
  const SX = 150, SY0 = 540, SG = Math.min(170, 600 / Math.max(1, n - 1));
  // momenty stuknięć: od ~22% do ~78% ujęcia, równo
  const taps = Array.from({ length: n - 1 }, (_, k) => Math.round(frames * (0.22 + (n === 2 ? 0.2 : (0.56 * k) / (n - 2)))));
  const REVEAL = 22;
  const cur = taps.filter((t) => f >= t).length; // indeks motywu, który się rozlewa / już jest
  const phone = spring({ frame: f - 4, fps, config: { damping: 15, stiffness: 120 } });
  const sw = (k: number) => ({ x: SX, y: SY0 + k * SG });
  // palec: do następnego koloru w 14 klatek przed stuknięciem
  const nextK = Math.min(cur + 1, n - 1);
  const target = sw(nextK);
  const from = cur === 0 ? { x: SX + 120, y: SY0 + 260 } : sw(cur);
  const tNext = taps[cur] ?? frames;
  const move = cur >= n - 1 ? 1 : prog(f, tNext - 16, 14, SOFT);
  const hand = cur >= n - 1 ? sw(n - 1) : { x: from.x + (target.x - from.x) * move, y: from.y + (target.y - from.y) * move };
  const press = taps.some((t) => f >= t - 2 && f < t + 5) ? 0.86 : 1;
  const handIn = prog(f, 6, 12);
  const handOut = cur >= n - 1 ? 1 - prog(f, (taps[n - 2] ?? 0) + 18, 12) : 1;
  const base = themes[Math.max(0, cur - 1)], top = themes[cur];
  const r = cur === 0 ? 0 : interpolate(f, [taps[cur - 1], taps[cur - 1] + REVEAL], [0, 1300], { ...clamp, easing: EXPO });
  const origin = { x: SX - PX, y: sw(cur).y - PY };
  const glow = interpolateColors(r / 1300, [0, 1], [base.color, top.color]);
  return (
    <AbsoluteFill>
      <Kinetic text={str(p.title, 44) || "Twoja marka, *Twoje kolory*"} f={f} accent={accent} top={SAFE.top - 20} size={72} />
      {/* poświata w kolorze aktualnej marki */}
      <div style={{ position: "absolute", left: PX + PW / 2 - 650, top: PY + PH / 2 - 650, width: 1300, height: 1300, borderRadius: "50%",
        background: `radial-gradient(circle, ${tint(cur === 0 ? base.color : top.color, 0.55)} 0%, transparent 60%)`, opacity: 0.55 + 0.1 * Math.sin(f / 9), mixBlendMode: "screen" }} />
      <div style={{ position: "absolute", left: PX, top: PY, width: PW, height: PH, borderRadius: 64, background: "#121020", padding: 14,
        boxShadow: `0 40px 90px rgba(0,0,0,.45), 0 0 0 3px ${tint(glow, 0.5)}`, transform: `translateY(${(1 - phone) * 260}px) rotate(${(1 - phone) * -6 + Math.sin(f / 40) * 0.6}deg)`, opacity: phone }}>
        <div style={{ position: "relative", width: PW - 28, height: PH - 28, borderRadius: 50, overflow: "hidden" }}>
          <BrandedApp t={base} w={PW - 28} h={PH - 28} f={f} />
          {cur > 0 && (
            <div style={{ position: "absolute", inset: 0, clipPath: `circle(${r}px at ${origin.x - 14}px ${origin.y - 14}px)` }}>
              <BrandedApp t={top} w={PW - 28} h={PH - 28} f={f} />
            </div>
          )}
          {cur > 0 && r < 1300 && (
            <div style={{ position: "absolute", left: origin.x - 14 - r, top: origin.y - 14 - r, width: r * 2, height: r * 2, borderRadius: "50%",
              border: `10px solid ${tint("#FFFFFF", 0.75)}`, boxShadow: `0 0 40px ${tint(top.color, 0.8)}`, opacity: 1 - r / 1300 }} />
          )}
          <div style={{ position: "absolute", left: "50%", top: 14, width: 120, height: 30, marginLeft: -60, borderRadius: 16, background: "#121020" }} />
        </div>
      </div>
      {/* paleta */}
      {themes.map((t, k) => {
        const s = pop(f, fps, 8 + k * 4, 11);
        const active = k === cur;
        const tapAt = k > 0 ? taps[k - 1] : -99;
        const ripple = f >= tapAt && f < tapAt + 20 ? (f - tapAt) / 20 : 0;
        const { x, y } = sw(k);
        return (
          <div key={k} style={{ position: "absolute", left: x - 56, top: y - 56, width: 112, height: 112, transform: `scale(${s * (active ? 1.08 : 0.92)})` }}>
            {ripple > 0 && <div style={{ position: "absolute", inset: -40 * ripple, borderRadius: "50%", border: `5px solid ${t.color}`, opacity: 1 - ripple }} />}
            <div style={{ width: 112, height: 112, borderRadius: "50%", background: t.color, border: `6px solid ${active ? "#fff" : "rgba(255,255,255,.35)"}`,
              boxShadow: active ? `0 0 0 8px ${tint(t.color, 0.35)}, 0 16px 30px rgba(0,0,0,.35)` : "0 10px 22px rgba(0,0,0,.3)" }} />
          </div>
        );
      })}
      {/* nazwa aktualnej marki pod paletą */}
      <div style={{ position: "absolute", left: 40, width: 230, top: SY0 + (n - 1) * SG + 100, textAlign: "center", fontFamily: display, fontWeight: 800, fontSize: 30, color: "#fff", lineHeight: 1.1, opacity: prog(f, 14, 10) }}>
        <span key={cur} style={{ display: "inline-block", transform: `translateY(${(1 - prog(f, cur === 0 ? 14 : taps[cur - 1], 10)) * 30}px)`, opacity: prog(f, cur === 0 ? 14 : taps[cur - 1], 10) }}>{top.name}</span>
      </div>
      {/* palec */}
      <div style={{ position: "absolute", left: hand.x - 10, top: hand.y - 6, opacity: handIn * handOut, transform: `scale(${press})`, transformOrigin: "10px 6px" }}>
        <svg width="96" height="110" viewBox="0 0 48 55">
          <path d="M14 26V8a4 4 0 0 1 8 0v14l2-1a4 4 0 0 1 5 2l1 2 2-1a4 4 0 0 1 5 2l1 2 1-.5a4 4 0 0 1 5 2.5V40c0 8-6 13-14 13h-3c-5 0-8-2-11-6l-7-9a4 4 0 0 1 6-5z"
            fill="#fff" stroke="#16122A" strokeWidth="2.6" strokeLinejoin="round" />
        </svg>
      </div>
      {/* błysk przy każdej zmianie */}
      {taps.map((t, k) => {
        const q = f >= t && f < t + 16 ? (f - t) / 16 : 0;
        if (!q) return null;
        return Array.from({ length: 8 }).map((_, j) => {
          const a = (j / 8) * Math.PI * 2, d = 40 + q * 120;
          return <div key={`${k}-${j}`} style={{ position: "absolute", left: SX + Math.cos(a) * d - 7, top: sw(k + 1).y + Math.sin(a) * d - 7, width: 14, height: 14, borderRadius: 7, background: themes[k + 1].color, opacity: 1 - q, boxShadow: "0 0 0 3px #fff" }} />;
        });
      })}
      <div style={{ position: "absolute", right: 24, top: 1040, opacity: pop(f, fps, 12), transform: `translateY(${(1 - pop(f, fps, 12)) * 120}px)` }}>
        <Hantelek mood={mood(p.mood, "happy")} frame={f} talk={talk} size={150} id="hk-reb" />
      </div>
    </AbsoluteFill>
  );
};

/** Momenty stuknięć w ad-rebrand (to samo wyliczenie co w ujęciu) — pod dźwięki. */
const rebrandTaps = (p: P, frames: number) => {
  const n = Math.max(2, Math.min(4, arr(p.themes).filter((t) => str(t?.name, 20).trim() && HEX.test(str(t?.color, 7))).length || 3));
  return Array.from({ length: n - 1 }, (_, k) => Math.round(frames * (0.22 + (n === 2 ? 0.2 : (0.56 * k) / (n - 2)))));
};

/** Znak Hantly (jak w logo). */
const Mark: React.FC<{ size: number }> = ({ size }) => (
  <svg width={size} height={size} viewBox="0 0 64 64">
    <defs><linearGradient id="hm-cta" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stopColor="#9F67FF" /><stop offset="1" stopColor="#6D28D9" /></linearGradient></defs>
    <rect width="64" height="64" rx="18" fill="url(#hm-cta)" />
    <rect x="27" y="28" width="10" height="8" rx="2" fill="#06D6A0" />
    <rect x="10" y="13" width="10" height="38" rx="5" fill="#fff" /><rect x="22" y="21" width="6" height="22" rx="3" fill="#fff" />
    <rect x="44" y="13" width="10" height="38" rx="5" fill="#fff" /><rect x="36" y="21" width="6" height="22" rx="3" fill="#fff" />
  </svg>
);

/** Finał: Hantelek salto, logo, hasło, cena, przycisk z połyskiem i adres — wszystko w strefie bezpiecznej. */
const AdCta: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk, brandName, website }) => {
  const logo = spring({ frame: f - 4, fps, config: { damping: 11, stiffness: 140 } });
  const btn = spring({ frame: f - 18, fps, config: { damping: 10, stiffness: 150 } });
  const jump = interpolate(f, [fps * 0.2, fps * 1.2], [0, 1], clamp);
  const shine = ((f - 30) % 50) / 50;
  const price = str(p.price, 12);
  return (
    <AbsoluteFill>
      {Array.from({ length: 30 }).map((_, i) => {
        const x = (i * 197 + 40) % W, sp = 5 + (i % 5) * 2.2, y = -80 + ((f + 8) * sp + i * 83) % (H + 160);
        return <div key={i} style={{ position: "absolute", left: x, top: y, width: 16, height: 28, borderRadius: 4, background: ["#06D6A0", "#FBBF24", "#F472B6", "#60A5FA", "#A78BFA"][i % 5], transform: `rotate(${f * (4 + (i % 3)) + i * 40}deg)`, opacity: 0.8 }} />;
      })}
      <div style={{ position: "absolute", left: 540 - 165, top: SAFE.top - 30, transform: `scale(${logo})` }}>
        <Hantelek mood="celebrate" frame={f} talk={talk} size={330} jump={jump < 1 ? jump : 0} id="hk-cta" />
      </div>
      <div style={{ position: "absolute", top: 560, left: 0, right: 0, display: "flex", justifyContent: "center", alignItems: "center", gap: 26, transform: `scale(${0.6 + 0.4 * logo})`, opacity: logo }}>
        <Mark size={124} />
        <span style={{ fontFamily: display, fontWeight: 800, fontSize: 140, color: "#fff", letterSpacing: "-0.04em", lineHeight: 1 }}>{brandName.toLowerCase()}</span>
      </div>
      <Kinetic text={str(p.headline, 40)} f={f - 10} accent={accent} top={740} size={70} />
      {price && (
        <div style={{ position: "absolute", top: 930, left: 0, right: 0, display: "flex", justifyContent: "center", opacity: pop(f, fps, 14), transform: `rotate(-4deg) scale(${pop(f, fps, 14, 8)})` }}>
          <div style={{ background: "#FBBF24", color: "#1A1205", fontFamily: display, fontWeight: 800, fontSize: 60, padding: "8px 36px", borderRadius: 22, boxShadow: "0 16px 30px rgba(0,0,0,.35)" }}>{price}</div>
        </div>
      )}
      <div style={{ position: "absolute", top: 1060, left: 0, right: 0, display: "flex", justifyContent: "center" }}>
        <div style={{
          position: "relative", overflow: "hidden", transform: `scale(${btn * (1 + Math.max(0, Math.sin((f - 26) / 6)) * 0.035)})`, background: accent, color: "#0B1F18",
          fontFamily: display, fontWeight: 800, fontSize: 56, padding: "34px 66px", borderRadius: 90, boxShadow: `0 0 0 ${10 + Math.sin(f / 5) * 6}px ${accent}40, 0 30px 60px rgba(0,0,0,.45)`,
        }}>
          {str(p.button, 26) || "Zacznij za darmo"} →
          <div style={{ position: "absolute", top: -20, bottom: -20, width: 90, left: `${-30 + shine * 160}%`, background: "linear-gradient(90deg, rgba(255,255,255,0), rgba(255,255,255,.55), rgba(255,255,255,0))", transform: "skewX(-20deg)" }} />
        </div>
      </div>
      <div style={{ position: "absolute", top: 1240, left: 0, right: 0, textAlign: "center", opacity: pop(f, fps, 24) }}>
        <div style={{ fontFamily: display, fontWeight: 800, fontSize: 54, color: "#fff", letterSpacing: "-0.01em" }}>{website || `${brandName.toLowerCase()}.pl`}</div>
        {str(p.note, 60) && <div style={{ fontFamily: body, fontWeight: 700, fontSize: 34, color: "#E4DEFF", marginTop: 8 }}>{str(p.note, 60)}</div>}
      </div>
    </AbsoluteFill>
  );
};

/* ---------------- poradniki (Tip #N): prawdziwe kroki z konta demo ---------------- */

/** Otwarcie poradnika: „Poradnik #N”, tytuł i Hantelek — od pierwszej klatki (miniatura). */
const TipIntro: React.FC<Ctx> = ({ p, f, fps, accent, talk }) => {
  const n = Math.max(0, Math.min(999, Math.round(Number(p.number) || 0)));
  const chip = pop(f, fps, 0, 14);
  const hk = spring({ frame: f - 6, fps, config: { damping: 10, stiffness: 120 } });
  return (
    <AbsoluteFill>
      <div style={{ position: "absolute", top: SAFE.top, left: 0, right: 0, display: "flex", justifyContent: "center", gap: 18, transform: `scale(${0.85 + 0.15 * chip})`, opacity: 0.5 + 0.5 * chip }}>
        <div style={{ fontFamily: display, fontWeight: 800, fontSize: 46, color: "#0B1F18", background: accent, padding: "12px 30px", borderRadius: 999, letterSpacing: "0.02em" }}>
          PORADNIK{n ? ` #${n}` : ""}
        </div>
        <div style={{ fontFamily: display, fontWeight: 800, fontSize: 46, color: "#fff", background: "rgba(255,255,255,.12)", border: "2px solid rgba(255,255,255,.25)", padding: "10px 26px", borderRadius: 999 }}>⏱ 30 s</div>
      </div>
      <Kinetic text={str(p.title, 60)} f={f + 6} accent={accent} top={SAFE.top + 140} size={92} />
      {str(p.line, 80) && (
        <div style={{ position: "absolute", top: 700, left: 90, right: 90, textAlign: "center", fontFamily: body, fontWeight: 700, fontSize: 46, lineHeight: 1.25, color: "#E4DEFF", opacity: prog(f, 12, 14), transform: `translateY(${(1 - prog(f, 12, 14)) * 30}px)` }}>
          {str(p.line, 80)}
        </div>
      )}
      <div style={{ position: "absolute", left: 540 - 220, top: 840, transform: `translateY(${(1 - hk) * 300}px)` }}>
        <Hantelek mood={mood(p.mood, "hello")} frame={f} talk={talk} size={440} id="hk-tip" />
      </div>
    </AbsoluteFill>
  );
};

type Box = { x: number; y: number; w: number; h: number };
const boxOf = (v: any): Box | null => {
  const n = (k: string) => Number(v?.[k]);
  if (!v || [n("x"), n("y"), n("w"), n("h")].some((x) => !Number.isFinite(x))) return null;
  const x = Math.max(0, Math.min(1, n("x"))), y = Math.max(0, Math.min(1, n("y")));
  return { x, y, w: Math.max(0.01, Math.min(1 - x, n("w"))), h: Math.max(0.01, Math.min(1 - y, n("h"))) };
};

/**
 * Krok poradnika: telefon z prawdziwym zrzutem z konta demo, kamera najeżdża na przycisk, palec stuka
 * dokładnie w jego środek (fala + podświetlenie). Licznik kroków nad telefonem.
 */
const TipStep: React.FC<Ctx> = ({ p, f, fps, frames, accent, asset, assetSize }) => {
  const src = asset(p.shot);
  const size = assetSize(p.shot);
  const box = boxOf(p.box);
  const width = 520;
  const screenH = Math.round(width * (size.h / size.w || 2.16));
  const top = 430;
  const bez = 16, frame = 6;
  const enter = spring({ frame: f, fps, config: { damping: 16, stiffness: 120 } });
  const tapAt = Math.round(frames * 0.5);
  const zoom = box ? prog(f, Math.round(frames * 0.18), Math.max(10, tapAt - Math.round(frames * 0.18) - 4), SOFT) : prog(f, 0, frames, SOFT) * 0.3;
  // środek przycisku na ekranie telefonu (px)
  const bx = box ? (box.x + box.w / 2) * width : width / 2;
  const by = box ? (box.y + box.h / 2) * screenH : screenH / 2;
  const z = 1 + (box ? 0.42 : 0.08) * zoom;
  // przycisk płynie w stronę środka kadru, żeby powiększenie nie wypchnęło go poza ekran
  const ox = 540 - width / 2 - bez - frame, oy = top;
  const px = ox + bez + frame + bx, py = oy + bez + frame + by;
  const dx = (540 - px) * 0.55 * zoom, dy = (860 - py) * 0.55 * zoom;
  const t = f - tapAt;
  const press = box && t >= -6 && t < 8 ? 1 - Math.abs(t + 1) / 7 : 0; // wciśnięcie
  const ring = box ? prog(f, tapAt, 20) : 0;
  const finger = box ? prog(f, tapAt - 16, 12) * (1 - prog(f, tapAt + 14, 10)) : 0;
  const glow = box ? prog(f, tapAt, 8) : 0;
  const step = Math.max(1, Math.round(Number(p.step) || 1));
  const total = Math.max(step, Math.round(Number(p.total) || step));
  return (
    <AbsoluteFill>
      <div style={{ position: "absolute", left: ox, top: oy, transform: `translate(${dx}px, ${dy}px) scale(${z})`, transformOrigin: `${bez + frame + bx}px ${bez + frame + by}px` }}>
        <div style={{ position: "absolute", left: -220, right: -220, top: -40, bottom: -200, background: `radial-gradient(ellipse 50% 50% at 50% 55%, ${accent}, transparent 70%)`, opacity: 0.28 * enter }} />
        <div style={{
          position: "relative", width: width + 2 * (bez + frame), height: screenH + 2 * (bez + frame), borderRadius: 86, padding: frame,
          background: "linear-gradient(140deg,#5B5574 0%,#1A1726 28%,#0E0C16 60%,#3A3550 100%)", boxShadow: "0 80px 140px rgba(0,0,0,.6)",
          transform: `translateY(${(1 - enter) * 420}px)`, opacity: Math.min(1, enter * 1.6),
        }}>
          <div style={{ width: width + 2 * bez, height: screenH + 2 * bez, borderRadius: 80, background: "#05040A", padding: bez }}>
            <div style={{ width, height: screenH, borderRadius: 64, overflow: "hidden", background: "#F6F5FB", position: "relative" }}>
              <div style={{ position: "absolute", inset: 0, display: "flex", alignItems: "center", justifyContent: "center", fontFamily: display, fontSize: 44, color: "#7C3AED", fontWeight: 800 }}>Hantly</div>
              {src && <Img src={src} style={{ width, height: screenH, position: "absolute", top: 0, left: 0 }} />}
              {box && (
                <>
                  {/* przyciemnienie wszystkiego poza przyciskiem */}
                  <div style={{ position: "absolute", left: box.x * width - 10, top: box.y * screenH - 10, width: box.w * width + 20, height: box.h * screenH + 20, borderRadius: 18, boxShadow: `0 0 0 2000px rgba(8,6,18,${0.42 * zoom})`, border: `4px solid ${accent}`, opacity: zoom, transform: `scale(${1 + glow * 0.04 - press * 0.03})` }} />
                  <div style={{ position: "absolute", left: bx - 50, top: by - 50, width: 100, height: 100, borderRadius: 50, border: `6px solid ${accent}`, transform: `scale(${0.3 + ring * 1.9})`, opacity: ring > 0 ? 1 - ring : 0 }} />
                  {/* palec: półprzezroczysta opuszka, która „dociska” w momencie stuknięcia */}
                  <div style={{ position: "absolute", left: bx - 34, top: by - 34, width: 68, height: 68, borderRadius: 34, background: "rgba(255,255,255,.78)", border: "3px solid rgba(22,18,42,.35)", boxShadow: "0 10px 24px rgba(0,0,0,.35)", opacity: finger, transform: `translate(${(1 - finger) * 40}px, ${(1 - finger) * 60}px) scale(${1 - press * 0.18})` }} />
                </>
              )}
              <div style={{ position: "absolute", top: 18, left: width / 2 - 64, width: 128, height: 36, borderRadius: 20, background: "#05040A" }} />
            </div>
          </div>
        </div>
      </div>
      <div style={{ position: "absolute", left: 0, right: 0, top: 0, height: 470, background: "linear-gradient(180deg, rgba(10,7,26,.9) 55%, rgba(10,7,26,0))" }} />
      <div style={{ position: "absolute", top: SAFE.top - 40, left: 0, right: 0, display: "flex", justifyContent: "center", gap: 12, opacity: pop(f, fps, 0) }}>
        {Array.from({ length: Math.min(total, 8) }).map((_, i) => (
          <div key={i} style={{ width: i + 1 === step ? 70 : 22, height: 22, borderRadius: 11, background: i + 1 <= step ? accent : "rgba(255,255,255,.25)" }} />
        ))}
      </div>
      <Kinetic text={str(p.caption, 44)} f={f} accent={accent} top={SAFE.top + 10} size={70} />
    </AbsoluteFill>
  );
};

/** Finał poradnika: znacznik „gotowe”, puenta, znak i adres. */
const TipDone: React.FC<Ctx> = ({ p, f, fps, accent, talk, brandName, website }) => {
  const check = prog(f, 4, 16);
  const s = spring({ frame: f - 2, fps, config: { damping: 10, stiffness: 140 } });
  return (
    <AbsoluteFill>
      {Array.from({ length: 26 }).map((_, i) => {
        const x = (i * 211 + 30) % W, sp = 5 + (i % 5) * 2.2, y = -80 + ((f + 8) * sp + i * 97) % (H + 160);
        return <div key={i} style={{ position: "absolute", left: x, top: y, width: 16, height: 28, borderRadius: 4, background: ["#06D6A0", "#FBBF24", "#F472B6", "#60A5FA", "#A78BFA"][i % 5], transform: `rotate(${f * (4 + (i % 3)) + i * 40}deg)`, opacity: 0.75 }} />;
      })}
      <div style={{ position: "absolute", left: 540 - 110, top: SAFE.top, width: 220, height: 220, borderRadius: 110, background: accent, display: "flex", alignItems: "center", justifyContent: "center", transform: `scale(${s})`, boxShadow: `0 0 0 ${14 + Math.sin(f / 5) * 6}px ${accent}40` }}>
        <svg width="130" height="130" viewBox="0 0 24 24"><path d="M5 12.5l4.2 4.2L19 7" fill="none" stroke="#0B1F18" strokeWidth="3.2" strokeLinecap="round" strokeLinejoin="round" strokeDasharray="24" strokeDashoffset={24 * (1 - check)} /></svg>
      </div>
      <Kinetic text={str(p.headline, 70) || "*Gotowe!*"} f={f - 8} accent={accent} top={SAFE.top + 270} size={str(p.headline, 70).length > 34 ? 70 : 86} />
      {str(p.line, 80) && (
        <div style={{ position: "absolute", top: 790, left: 90, right: 90, textAlign: "center", fontFamily: body, fontWeight: 700, fontSize: 44, lineHeight: 1.25, color: "#E4DEFF", opacity: prog(f, 16, 12) }}>
          {parseStars(str(p.line, 80)).map((w, i) => <span key={i} style={w.hi ? { color: accent, fontWeight: 800 } : undefined}>{w.w} </span>)}
        </div>
      )}
      <div style={{ position: "absolute", left: 540 - 150, top: 900, opacity: pop(f, fps, 10), transform: `translateY(${(1 - pop(f, fps, 10)) * 160}px)` }}>
        <Hantelek mood={mood(p.mood, "celebrate")} frame={f} talk={talk} size={300} id="hk-tipd" />
      </div>
      <div style={{ position: "absolute", top: 1230, left: 0, right: 0, display: "flex", justifyContent: "center", alignItems: "center", gap: 18, opacity: pop(f, fps, 20) }}>
        <Mark size={70} />
        <span style={{ fontFamily: display, fontWeight: 800, fontSize: 60, color: "#fff", letterSpacing: "-0.03em" }}>{brandName.toLowerCase()}</span>
        <span style={{ fontFamily: body, fontWeight: 700, fontSize: 36, color: accent }}>{website || `${brandName.toLowerCase()}.pl`}</span>
      </div>
    </AbsoluteFill>
  );
};


/* ---------------- ilustracja AI, typografia, powiadomienia ---------------- */

/** Pełnoekranowa ilustracja AI: wejście z rozmycia, powolny najazd z paralaksą, smuga światła, nagłówek nad cieniem. */
const AdScene: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk, asset }) => {
  const src = asset(str(p.image, 60));
  const top = p.align === "top";
  const reveal = prog(f, 0, 16);
  const t = f / Math.max(1, frames);
  const zoom = 1.04 + 0.1 * Easing.bezier(0.33, 0, 0.2, 1)(Math.min(1, t));
  const drift = interpolate(t, [0, 1], [-26, 26]);
  const sweep = interpolate(f, [6, 6 + Math.max(20, frames * 0.5)], [-0.6, 1.6], clamp);
  const head = str(p.headline, 44);
  return (
    <AbsoluteFill>
      {src ? (
        <>
          <Img src={src} style={{ position: "absolute", left: -80, top: -80, width: W + 160, height: H + 160, objectFit: "cover", filter: "blur(46px) brightness(.45) saturate(1.2)" }} />
          <div style={{ position: "absolute", inset: 0, overflow: "hidden", opacity: reveal, filter: `blur(${(1 - reveal) * 16}px)` }}>
            <Img src={src} style={{ position: "absolute", left: 0, top: 0, width: W, height: H, objectFit: "cover", transform: `scale(${zoom}) translate(${drift}px, ${-drift * 0.4}px)`, transformOrigin: "50% 45%" }} />
          </div>
          <div style={{ position: "absolute", inset: 0, background: `linear-gradient(115deg, transparent ${(sweep - 0.25) * 100}%, rgba(255,255,255,.16) ${sweep * 100}%, transparent ${(sweep + 0.25) * 100}%)`, mixBlendMode: "screen" }} />
        </>
      ) : (
        <>
          <div style={{ position: "absolute", left: 90, top: 380, width: 900, height: 900, borderRadius: "50%", background: `radial-gradient(circle, ${accent}44, transparent 65%)` }} />
          <div style={{ position: "absolute", left: 540 - 260, top: 560, opacity: pop(f, fps, 4) }}>
            <Hantelek mood={mood(p.mood, "happy")} frame={f} talk={talk} size={520} id="hk-scene-fb" />
          </div>
        </>
      )}
      {/* cień pod napisy i nagłówek — czytelność na każdym obrazie */}
      <div style={{ position: "absolute", inset: 0, background: top
        ? "linear-gradient(180deg, rgba(5,4,12,.86) 0%, rgba(5,4,12,.55) 20%, rgba(5,4,12,0) 36%, rgba(5,4,12,0) 58%, rgba(5,4,12,.85) 76%, rgba(5,4,12,.94) 100%)"
        : "linear-gradient(180deg, rgba(5,4,12,.6) 0%, rgba(5,4,12,0) 20%, rgba(5,4,12,0) 42%, rgba(5,4,12,.78) 58%, rgba(5,4,12,.94) 80%)" }} />
      {head && <Kinetic text={head} f={f} accent={accent} top={top ? SAFE.top - 10 : 1010} size={Math.max(64, Math.min(92, 1500 / Math.max(14, head.length)))} delay={6} />}
      {src && p.hantelek !== true && (
        <div style={{ position: "absolute", right: 26, top: top ? 1040 : 760, opacity: pop(f, fps, 12), transform: `translateY(${(1 - pop(f, fps, 12)) * 90}px) rotate(-6deg)` }}>
          <Hantelek mood={mood(p.mood, "happy")} frame={f} talk={talk} size={170} id="hk-scene" />
        </div>
      )}
    </AbsoluteFill>
  );
};

/** Sama typografia: linijki wbijają się jedna po drugiej (skala, rozmycie, wstrząs), wyróżnienia na kolorowym pasku. */
const AdKinetic: React.FC<Ctx> = ({ p, f, fps, frames, accent }) => {
  const lines = arr(p.lines).map((x) => str(x, 24)).filter(Boolean).slice(0, 4);
  const step = Math.max(8, Math.round((frames * 0.62) / Math.max(1, lines.length)));
  const sizes = lines.map((l) => Math.max(84, Math.min(188, 1000 / (Math.max(4, l.replace(/\*/g, "").length) * 0.6))));
  const total = sizes.reduce((a, b) => a + b * 1.08, 0);
  let y = Math.max(SAFE.top + 40, (SAFE.captions - 60 + SAFE.top) / 2 - total / 2);
  const jolt = lines.reduce((a, _, i) => a + shake(f, 4 + i * step, 10, 8), 0);
  return (
    <AbsoluteFill style={{ transform: `translate(${jolt}px, ${jolt * 0.4}px)` }}>
      {/* ogromne, ledwo widoczne słowo w tle — głębia */}
      <div style={{ position: "absolute", left: -120, right: -120, top: 700, textAlign: "center", fontFamily: display, fontWeight: 800, fontSize: 420, letterSpacing: "-0.06em", color: "rgba(255,255,255,.04)", whiteSpace: "nowrap", transform: `translateX(${interpolate(f, [0, frames], [60, -60])}px)` }}>
        {(lines[0] ?? "").replace(/\*/g, "")}
      </div>
      {lines.map((line, i) => {
        const at = 4 + i * step;
        const s = spring({ frame: f - at, fps, config: { damping: 13, stiffness: 210, mass: 0.8 } });
        const fs = sizes[i];
        const top = y;
        y += fs * 1.08;
        const words = parseStars(line);
        return (
          <div key={i} style={{ position: "absolute", top, left: 50, right: 50, textAlign: "center", fontFamily: display, fontWeight: 800, fontSize: fs, lineHeight: 1.02, letterSpacing: "-0.04em",
            opacity: Math.min(1, s * 2), transform: `scale(${1.6 - 0.6 * s})`, filter: `blur(${(1 - Math.min(1, s)) * 18}px)`, transformOrigin: "50% 60%" }}>
            {words.map(({ w, hi }, k) => (
              <span key={k} style={{ display: "inline-block", margin: `0 ${fs * 0.1}px`, color: hi ? "#0B1F18" : "#fff", background: hi ? accent : "transparent", padding: hi ? `0 ${fs * 0.12}px` : 0, borderRadius: fs * 0.14, transform: hi ? `rotate(${-2 + Math.sin(f / 9 + k) * 0.6}deg)` : undefined }}>
                {w}
              </span>
            ))}
          </div>
        );
      })}
    </AbsoluteFill>
  );
};

/** Ekran blokady: zegar, powiadomienia z Hantly wpadają z góry jedno po drugim (aplikacja pracuje za trenera). */
const AdNotify: React.FC<Ctx> = ({ p, f, fps, frames, accent, talk }) => {
  const notes = arr(p.notes).slice(0, 3); // więcej zjechałoby na napisy
  const step = Math.max(8, Math.round((frames * 0.6) / Math.max(1, notes.length)));
  const title = str(p.title, 44);
  const clockTop = title ? 400 : SAFE.top + 40;
  return (
    <AbsoluteFill>
      <div style={{ position: "absolute", inset: 0, background: "radial-gradient(120% 70% at 50% 20%, rgba(124,58,237,.35), transparent 60%)" }} />
      {title && <Kinetic text={title} f={f} accent={accent} top={SAFE.top - 10} size={70} />}
      <div style={{ position: "absolute", top: clockTop, left: 0, right: 0, textAlign: "center", color: "#fff", opacity: prog(f, 0, 10) }}>
        <div style={{ fontFamily: display, fontWeight: 700, fontSize: 190, letterSpacing: "-0.04em", lineHeight: 1 }}>{str(p.time, 5) || "21:47"}</div>
      </div>
      <div style={{ position: "absolute", top: clockTop + 250, left: 56, right: 56, display: "flex", flexDirection: "column", gap: 22 }}>
        {notes.map((n, i) => {
          // pierwsze = najnowsze („teraz”, na górze) — wpada ostatnie, jak na prawdziwym ekranie blokady
          const s = spring({ frame: f - 6 - (notes.length - 1 - i) * step, fps, config: { damping: 15, stiffness: 190 } });
          if (s <= 0.001) return null;
          return (
            <div key={i} style={{ display: "flex", gap: 22, alignItems: "flex-start", padding: "26px 28px", borderRadius: 40, background: "rgba(255,255,255,.16)", border: "1.5px solid rgba(255,255,255,.22)",
              backdropFilter: "blur(24px)", boxShadow: "0 20px 50px rgba(0,0,0,.35)", opacity: Math.min(1, s * 1.4), transform: `translateY(${(1 - s) * -140}px) scale(${0.9 + 0.1 * s})` }}>
              <div style={{ flexShrink: 0, borderRadius: 18, overflow: "hidden", boxShadow: `0 0 0 ${i === 0 ? 3 : 0}px ${accent}` }}><Mark size={78} /></div>
              <div style={{ flex: 1, minWidth: 0 }}>
                <div style={{ display: "flex", justifyContent: "space-between", gap: 12, fontFamily: body, fontSize: 30, color: "rgba(255,255,255,.75)", fontWeight: 700 }}>
                  <span>{str(n?.title, 26) || "Hantly"}</span><span style={{ fontWeight: 600 }}>{str(n?.ago, 8) || "teraz"}</span>
                </div>
                <div style={{ fontFamily: body, fontWeight: 800, fontSize: 40, lineHeight: 1.2, color: "#fff", marginTop: 6 }}>{str(n?.text, 64)}</div>
              </div>
            </div>
          );
        })}
      </div>
      <div style={{ position: "absolute", right: 24, top: 1120, opacity: pop(f, fps, 16), transform: `translateY(${(1 - pop(f, fps, 16)) * 120}px)` }}>
        <Hantelek mood={mood(p.mood, "happy")} frame={f} talk={talk} size={160} id="hk-notify" />
      </div>
    </AbsoluteFill>
  );
};

export const AD_TEMPLATES: Record<string, React.FC<Ctx>> = {
  "ad-story": ({p, f, fps, frames, talk, words}) =>
    <Story mode={p.mode} f={f} fps={fps} talk={talk} beat={storyBeat(words ?? [],p.cue,frames,fps)} />,
  "ad-hook": AdHook, "ad-screen": AdScreen, "ad-assistant": AdAssistant, "ad-compare": AdCompare,
  "ad-benefits": AdBenefits, "ad-mascot": AdMascot, "ad-cta": AdCta, "ad-rebrand": AdRebrand,
  "ad-scene": AdScene, "ad-kinetic": AdKinetic, "ad-notify": AdNotify,
  "tip-intro": TipIntro, "tip-step": TipStep, "tip-done": TipDone,
};

/** Stopka marki na dole kadru (od 2. sceny, bez finału): znak i adres. */
const BrandFooter: React.FC<{ layout: ReturnType<typeof sceneLayout>; tpls: string[]; name: string; website: string; accent: string }> = ({ layout, tpls, name, website, accent }) => {
  const f = useCurrentFrame();
  const start = layout.items[1]?.from ?? 0;
  const end = layout.items.at(-1)?.from ?? layout.total;
  // bez stopki w scenach z telefonem (telefon sięga dołu kadru)
  const hide = layout.items.reduce((m, it, i) => (tpls[i] === "ad-screen" || tpls[i] === "tip-step" ? Math.max(m, interpolate(f, [it.from - 6, it.from, it.from + it.frames - 2, it.from + it.frames + 4], [0, 1, 1, 0], clamp)) : m), 0);
  const o = interpolate(f, [start, start + 10, end - 6, end], [0, 1, 1, 0], clamp) * (1 - hide);
  if (o <= 0) return null;
  const progress = interpolate(f, [0, layout.total], [0, 1], clamp);
  return (
    <div style={{ position: "absolute", left: 0, right: 0, top: 1500, display: "flex", flexDirection: "column", alignItems: "center", gap: 22, opacity: o * 0.9 }}>
      <div style={{ display: "flex", alignItems: "center", gap: 16 }}>
        <Mark size={58} />
        <span style={{ fontFamily: display, fontWeight: 800, fontSize: 44, color: "#fff", letterSpacing: "-0.03em" }}>{name.toLowerCase()}</span>
        {website && <span style={{ fontFamily: body, fontWeight: 700, fontSize: 30, color: accent, marginLeft: 6 }}>{website}</span>}
      </div>
      <div style={{ width: 360, height: 6, borderRadius: 3, background: "rgba(255,255,255,.15)", overflow: "hidden" }}>
        <div style={{ width: `${progress * 100}%`, height: "100%", background: accent }} />
      </div>
    </div>
  );
};

/* ---------------- montaż: kamera, przejścia, dźwięk ---------------- */

/** Kamera sceny: wejście z rozmyciem ruchu, powolny najazd, delikatna „ręka”, wyjście z rozmyciem. */
const Camera: React.FC<{ f: number; frames: number; index: number; children: React.ReactNode }> = ({ f, frames, index, children }) => {
  // pierwsza scena bez wejścia — pierwsza klatka filmu to miniatura, musi być pełna
  const enter = index === 0 ? 1 : prog(f, 0, 12);
  const exit = interpolate(f, [frames - 6, frames], [0, 1], { ...clamp, easing: Easing.in(Easing.quad) });
  const push = interpolate(f, [0, frames], [0, 0.035]);
  const dir = index % 2 ? 1 : -1;
  // „uderzenie” na starcie filmu (pod efekt impact): krótki najazd z odbiciem; klatka 0 bez zmian — to miniatura
  const punch = index === 0 && f > 0 ? Math.max(0, 1 - Math.abs(f - 3) / 7) * 0.05 : 0;
  const scale = 1 + (1 - enter) * 0.12 + push + exit * 0.1 + punch;
  const x = Math.sin(f / 37 + index) * 4 + (1 - enter) * 60 * dir;
  const y = Math.cos(f / 43 + index) * 5;
  const blur = (1 - enter) * 14 + exit * 10;
  return (
    <AbsoluteFill style={{ transform: `translate(${x}px, ${y}px) scale(${scale}) rotate(${Math.sin(f / 61 + index) * 0.25}deg)`, filter: blur > 0.3 ? `blur(${blur}px)` : undefined, opacity: Math.min(1, enter * 2.5) * (1 - exit * 0.6) }}>
      {children}
    </AbsoluteFill>
  );
};

/** Przejście w kolorach marki przykrywające cięcie (co drugie cięcie; pozostałe — samo rozmycie kamery). */
const Wipes: React.FC<{ layout: ReturnType<typeof sceneLayout>; accent: string }> = ({ layout, accent }) => {
  const f = useCurrentFrame();
  return (
    <>
      {layout.items.slice(1).map((it, k) => {
        if (k % 2 !== 0) return null;
        const t = interpolate(f, [it.from - 7, it.from + 7], [0, 1], { ...clamp, easing: Easing.inOut(Easing.cubic) });
        if (t <= 0 || t >= 1) return null;
        const dir = k % 4 === 0 ? 1 : -1;
        return (
          <AbsoluteFill key={k} style={{ pointerEvents: "none", overflow: "hidden" }}>
            {[accent, "#7C3AED"].map((c, j) => {
              const tt = Math.max(0, Math.min(1, t * 1.15 - j * 0.15));
              const left = dir > 0 ? -1700 + tt * 3400 : W + 200 - tt * 3400;
              return <div key={j} style={{ position: "absolute", top: -400, bottom: -400, width: 1500, left, background: c, transform: `skewX(${-16 * dir}deg)`, opacity: 0.97 }} />;
            })}
          </AbsoluteFill>
        );
      })}
    </>
  );
};

/**
 * Efekty dźwiękowe ujęć (biblioteka: StudioMedia.Library w Portalu, generowana raz przez ElevenLabs).
 * `alt` — starszy efekt, gdy nowego jeszcze nie ma w bibliotece (np. „tap” → „pop”), więc filmy brzmią dobrze od razu.
 * Zasady: dźwięk tylko pod ruch na ekranie (kliknięcie = dotyk, dymek = wiadomość), cicho pod lektorem, mocniej na starcie (hak).
 */
type Cue = { key: string; alt?: string; at: number; volume: number };
function storySounds(p: P, words: Word[], frames: number): Cue[] {
  const at = storyBeat(words, p.cue, frames, FPS);
  switch (p.mode) {
    case "snooze": return [{key:"vibrate",alt:"ding",at:0,volume:.28},{key:"whoosh",at,volume:.36}];
    case "lift": return [{key:"impact",alt:"stamp",at,volume:.4},{key:"confetti",alt:"sparkle",at,volume:.18}];
    case "send": return [{key:"swipe",alt:"whoosh",at,volume:.35},{key:"ding",at:Math.min(at+14,frames-1),volume:.24}];
    default: return [{key:"ding",at,volume:.3}];
  }
}

const adCues = (tpl: string, p: P, index: number, frames: number): Cue[] => {
  const at = (r: number) => Math.round(frames * r);
  const c: Cue[] = [];
  // przejścia: na zmianę świst i przesunięcie ekranu, żeby nie brzmiało jak w kółko to samo
  if (index > 0) c.push(index % 2 ? { key: "whoosh", at: 0, volume: 0.4 } : { key: "swipe", alt: "whoosh", at: 0, volume: 0.42 });
  // hak: uderzenie w pierwszej klatce filmu przyciąga uwagę przy przewijaniu
  if (index === 0 && (tpl === "ad-hook" || tpl === "tip-intro")) c.push({ key: "impact", at: 0, volume: tpl === "ad-hook" ? 0.5 : 0.3 });
  if (tpl === "ad-hook") {
    const msgs = arr(p.messages).slice(0, 4);
    msgs.forEach((_, i) => c.push(i === 0 ? { key: "vibrate", alt: "ding", at: 0, volume: 0.3 } : { key: "ding", at: i * 8, volume: 0.24 }));
    const stamp = msgs.length ? Math.min(at(0.52), msgs.length * 8 + 12) : 8;
    if (stamp >= 30) c.push({ key: "riser", at: stamp - 30, volume: 0.22 }); // narastanie przed hasłem
    c.push({ key: "stamp", at: stamp, volume: 0.5 });
  }
  if (tpl === "ad-screen") {
    const n = arr(p.callouts).slice(0, 3).length;
    const first = at(0.2), span = n ? (frames * 0.72 - first) / n : 0;
    for (let i = 0; i < n; i++) c.push({ key: "tap", alt: "pop", at: Math.round(first + i * span), volume: 0.34 });
  }
  if (tpl === "ad-assistant") {
    const msgs = arr(p.messages).slice(0, 4);
    const step = (frames * 0.78) / Math.max(1, msgs.length);
    msgs.forEach((m, i) => {
      const t0 = Math.round(10 + i * step);
      if (m?.from === "me") c.push({ key: "swipe", alt: "pop", at: t0, volume: 0.22 });
      else c.push({ key: "typing", at: t0, volume: 0.14 }, { key: "pop", at: t0 + 21, volume: 0.25 });
    });
  }
  if (tpl === "ad-compare") c.push({ key: "riser", at: Math.max(0, at(0.45) - 30), volume: 0.18 }, { key: "sparkle", at: at(0.45), volume: 0.35 });
  if (tpl === "ad-benefits") arr(p.items).slice(0, 4).forEach((_, i) => c.push({ key: "tick", alt: "pop", at: 14 + i * Math.max(6, at(0.14)), volume: 0.3 }));
  if (tpl === "ad-rebrand") rebrandTaps(p, frames).forEach((t) => c.push({ key: "tap", alt: "pop", at: t, volume: 0.4 }, { key: "whoosh", alt: "swipe", at: Math.min(t + 2, frames - 1), volume: 0.28 }, { key: "sparkle", at: Math.min(t + 6, frames - 1), volume: 0.22 }));
  if (tpl === "ad-scene") c.push({ key: "riser", at: 0, volume: 0.14 }, { key: "sparkle", alt: "whoosh", at: Math.min(frames - 1, 10), volume: 0.2 });
  if (tpl === "ad-kinetic") {
    const n = arr(p.lines).slice(0, 4).length, step = Math.max(8, Math.round((frames * 0.62) / Math.max(1, n)));
    for (let i = 0; i < n; i++) c.push({ key: "impact", alt: "stamp", at: 4 + i * step, volume: i === n - 1 ? 0.42 : 0.3 });
  }
  if (tpl === "ad-notify") {
    const n = arr(p.notes).slice(0, 3).length, step = Math.max(8, Math.round((frames * 0.6) / Math.max(1, n)));
    for (let i = 0; i < n; i++) c.push(i === 0 ? { key: "vibrate", alt: "ding", at: 6, volume: 0.3 } : { key: "ding", at: 6 + i * step, volume: 0.24 });
  }
  if (tpl === "ad-cta" || tpl === "tip-done") c.push({ key: "confetti", at: 2, volume: 0.45 }, { key: "success", alt: "ding", at: 18, volume: 0.35 });
  if (tpl === "tip-intro") c.push({ key: "sparkle", at: 4, volume: 0.3 });
  if (tpl === "tip-step" && p.box) c.push({ key: "tap", alt: "pop", at: at(0.5), volume: 0.42 });
  // płatność w scenie (np. „zapłacone”, „BLIK”) — dźwięk kasy pod koniec ujęcia
  if (/płat|zapłac|blik|przelew|pakiet/i.test(`${str(p.title)} ${str(p.caption)} ${str(p.headline)}`) && tpl !== "ad-hook")
    c.push({ key: "cash", at: at(0.6), volume: 0.28 });
  // akcenty wybrane przez scenarzystę (story.sfx: [{key, at 0–1}], tylko z biblioteki — Portal to pilnuje); bez dublowania
  arr(p.sfx).slice(0, 2).forEach((x) => {
    const key = str(x?.key, 20);
    const t = at(Math.min(0.95, Math.max(0, Number(x?.at) || 0.5)));
    if (key && !c.some((y) => y.key === key && Math.abs(y.at - t) < 8)) c.push({ key, at: t, volume: 0.32 });
  });
  return c.filter((x) => x.at >= 0 && x.at < frames);
};

/** Efekt do zagrania: wybrany, a gdy go nie ma w bibliotece — zastępczy; null = cisza. */
export const resolveCue = (cue: { key: string; alt?: string }, sfx: string[]) =>
  sfx.includes(cue.key) ? cue.key : cue.alt && sfx.includes(cue.alt) ? cue.alt : null;

/** Kiedy mówi lektor (klatki od początku filmu) — muzyka ścisza się pod głos i wraca w przerwach. */
export const speechMask = (layout: ReturnType<typeof sceneLayout>, audio: Timeline["audio"]) => {
  const mask = new Float32Array(layout.total);
  audio.forEach((a, i) => {
    const from = layout.items[i]?.from ?? 0;
    for (const w of a.words.length ? a.words : [{startMs:0, endMs:a.durationMs}]) {
      const s = from + Math.floor((w.startMs / 1000) * FPS), e = from + Math.ceil((w.endMs / 1000) * FPS);
      for (let k = Math.max(0, s - 3); k < Math.min(layout.total, e + 6); k++) mask[k] = 1;
    }
  });
  // łagodne wejście/wyjście (atak ~4 klatki, powrót ~12 klatek)
  const out = new Float32Array(layout.total);
  let v = 0;
  for (let k = 0; k < layout.total; k++) {
    v = mask[k] > 0 ? Math.min(1, v + 0.25) : Math.max(0, v - 0.08);
    out[k] = v;
  }
  return out;
};

const SceneShot: React.FC<{ tpl: string; p: P; frames: number; index: number; audioFile: string; words: Word[]; base: Omit<Ctx, "p" | "f" | "frames" | "fps" | "talk"> }> = ({ tpl, p, frames, index, audioFile, words, base }) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  const talk = useMouth(audioFile, words);
  const T = AD_TEMPLATES[tpl] ?? AdMascot;
  return (
    <Camera f={f} frames={frames} index={index}>
      <T {...base} p={p} f={f} frames={frames} fps={fps} talk={talk} words={words} />
    </Camera>
  );
};

export const AdShort: React.FC<{ episodeId: string; timeline?: Timeline; assetBase?: string }> = ({ episodeId, timeline, assetBase }) => {
  const t = timeline;
  const layout = useMemo(() => (t ? sceneLayout(t) : { items: [], total: 1 }), [t]);
  const duck = useMemo(() => (t ? speechMask(layout, t.audio) : new Float32Array(1)), [t, layout]);
  if (!t) return null;
  const accent = t.theme.accent;
  const root = assetBase ? assetBase.replace(/episodes\/[^/]+\/$/, "") : staticFile("");
  const libraryBase = root + "library/";
  const shotsBase = `${root}sources/${t.screensDir ?? "hantly"}/screens/`;
  const brandName = t.channel?.name ?? "Hantly";
  const website = (t.website ?? "").replace(/^https?:\/\//, "").replace(/\/$/, "");
  const base = {
    accent, brand: "#7C3AED", brandName, website,
    // tylko zrzuty z listy odcinka (Portal wpisuje tam wyłącznie istniejące pliki) – brakujący plik wywróciłby render
    shot: (file?: string) => (file && /^[A-Za-z0-9._-]+$/.test(file) && t.screens?.[file] ? shotsBase + file : undefined),
    size: (file?: string) => (file && t.screens?.[file]) || { w: 780, h: 1688 },
    asset: (file?: string) => (file && ((/^tip-\d+\.png$/.test(file) && t.tipShots?.[file]) || (/^art-[a-z0-9-]+\.png$/.test(file) && t.art?.includes(file)))
      ? (assetBase ?? staticFile(`episodes/${episodeId}/`)) + file : undefined),
    assetSize: (file?: string) => (file && t.tipShots?.[file]) || { w: 780, h: 1688 },
  };
  const sfx = t.sound?.sfx ?? [];
  const tpls = t.scenes.map((s) => String(s.story?.template ?? "ad-mascot"));
  const musicVolume = (t.sound?.musicVolume ?? 0.09) * 1.8;
  return (
    <AbsoluteFill style={{ backgroundColor: "#0B0817" }}>
      <Backdrop layout={layout} tpls={tpls} />
      {t.scenes.map((scene, i) => {
        const { from, frames } = layout.items[i];
        const audio = t.audio[i];
        const file = assetBase ? assetBase + audio.file : staticFile(`episodes/${episodeId}/${audio.file}`);
        const p = (scene.story ?? { template: "ad-mascot" }) as P;
        return (
          <Sequence key={i} from={from} durationInFrames={frames} name={`${i} ${p.template}`}>
            <Audio src={file} />
            {adCues(String(p.template), p, i, frames).concat(p.template === "ad-story" ? storySounds(p, audio.words, frames) : []).map((c) => ({ ...c, file: resolveCue(c, sfx) })).filter((c) => c.file).map((c, k) => (
              <Sequence key={k} from={c.at} durationInFrames={Math.max(1, Math.min(90, frames - c.at))} layout="none">
                <Audio src={`${libraryBase}sfx-${c.file}.mp3`} volume={(frame) => c.volume * (1 - 0.48 * (duck[from + c.at + frame] ?? 0))} />
              </Sequence>
            ))}
            <SceneShot tpl={String(p.template)} p={p} frames={frames} index={i} audioFile={file} words={audio.words} base={base} />
            {p.template !== "ad-cta" && p.template !== "tip-done" && <Subtitles words={audio.words} accent={accent} />}
          </Sequence>
        );
      })}
      <BrandFooter layout={layout} tpls={tpls} name={brandName} website={website} accent={accent} />
      <Wipes layout={layout} accent={accent} />
      <Finish />
      {t.sound?.music && (
        <Music file={t.sound.music} volume={1} total={layout.total} libraryBase={libraryBase} gain={(fr) => musicVolume * (1 - 0.55 * (duck[fr] ?? 0))} />
      )}
    </AbsoluteFill>
  );
};
