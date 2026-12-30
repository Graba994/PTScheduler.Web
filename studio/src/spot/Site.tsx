import React from "react";
import { AbsoluteFill, Easing, Img, interpolate, random, staticFile } from "remotion";
import { body, display } from "../fonts";
import { nbspPl } from "../ad/AdShort";
import { Box, INK, Mark, PAD, Phone, Plate, Tap, W, beat, clamp, lines, pop, prog, thud, ui } from "./kit";
import type { SiteStyle, SpotScene } from "./types";

/**
 * „Twoja strona może wyglądać tak”: hasło stoi, a stuknięcie w kolor zmienia wszystko naraz — tło, przedmiot 3D i stronę.
 * Strony to prawdziwe szablony z kreatora (konto demo). Przedmioty (rendery z tools/objects) latają obok, nie na stronie:
 * nie udajemy efektu, którego szablon nie ma.
 */

type S = Extract<SpotScene, { kind: "site" }>;
type Look = { bg: string; ring: string; text: string; hiBg: string; hiText: string; accent: string; word: string; obj: string; bits: "chalk" | "leaf" | "spark" | "disc" };
const LOOKS: Record<SiteStyle["key"], Look> = {
  sport: { bg: "#F2600C", ring: "#FF7A2B", text: "#fff", hiBg: "#140B2E", hiText: "#fff", accent: "#F2600C", word: "rgba(255,255,255,.2)", obj: "kettlebell", bits: "chalk" },
  mindful: { bg: "#C9F1EA", ring: "#ADE5DB", text: "#0B2A26", hiBg: "#00897B", hiText: "#fff", accent: "#00897B", word: "rgba(0,137,123,.17)", obj: "mat", bits: "leaf" },
  combat: { bg: "#25070A", ring: "#451015", text: "#fff", hiBg: "#E5202E", hiText: "#fff", accent: "#E5202E", word: "rgba(229,32,46,.34)", obj: "glove", bits: "spark" },
  personal: { bg: "#5B52F0", ring: "#7068F7", text: "#fff", hiBg: "#fff", hiText: "#4338CA", accent: "#5B52F0", word: "rgba(255,255,255,.17)", obj: "bells", bits: "disc" },
};
/** Klatki obrotu przedmiotu na wejściu (00…20), potem poza końcowa. */
const SPIN = 21, LAND = 15;
const obj = (name: string, file: string) => staticFile(`spots/props/${name}/${file}.webp`);

/* ---------- układ: wszystko do przeczytania w pasie 965 px od `top` ---------- */
const plan = (box: Box) => {
  const tall = box.H > 1500, t = box.top;
  return {
    tall, head: t + 92, bar: t + 334, row: t + 364, desk: t + 462, deskW: W - 2 * PAD,
    tel: tall ? { x: 660, y: t + 772, w: 330 } : { x: 746, y: t + 716, w: 262 },
    big: tall ? { w: 540, y: t + 462 } : { w: 470, y: t + 462 },
    obj: tall ? { x: 322, y: t + 1128, s: 680 } : { x: 296, y: t + 1030, s: 500 },
  };
};
const dot = (i: number, n: number) => W - PAD - 34 - (n - 1 - i) * 82;

/** Drobiny wokół przedmiotu: magnezja, liście, iskry albo małe krążki. Wybuchają przy lądowaniu i powoli dryfują. */
const Bits: React.FC<{ kind: Look["bits"]; f: number; x: number; y: number; size: number; seed: string }> = ({ kind, f, x, y, size, seed }) => {
  const n = kind === "chalk" ? 46 : kind === "leaf" ? 16 : 30;
  if (f < 2) return null;
  return (
    <>
      {kind === "chalk" && Array.from({ length: 9 }, (_, i) => {
        const p = prog(f, LAND - 3, 34), r = (k: string) => random(`${seed}c${i}${k}`);
        const a = Math.PI * (0.04 + 0.92 * (i / 8)), d = size * (0.26 + 0.3 * r("d")) * p;
        const s = size * (0.3 + 0.3 * r("s")) * (0.5 + 0.7 * p);
        return f < LAND - 3 ? null : <div key={`c${i}`} style={{ position: "absolute", left: x + Math.cos(a) * d * 1.5 - s / 2, top: y + size * 0.36 - Math.sin(a) * d * 0.32 - s / 2, width: s, height: s, borderRadius: "50%", background: "radial-gradient(closest-side, rgba(255,250,244,.85), rgba(255,250,244,.32) 55%, rgba(255,250,244,0))", opacity: interpolate(f, [LAND - 3, LAND + 2, LAND + 60], [0, 0.95, 0.45], clamp) }} />;
      })}
      {Array.from({ length: n }, (_, i) => {
        const r = (k: string) => random(`${seed}${i}${k}`);
        const a = r("a") * Math.PI * 2, p = prog(f, 3 + r("t") * 6, 30);
        const d = size * (0.34 + 0.44 * r("d")) * p;
        const px = x + Math.cos(a) * d * 1.12 + Math.sin(f / 26 + i) * 7, py = y + Math.sin(a) * d + Math.cos(f / 30 + i) * 7 + p * 10;
        const rot = r("r") * 360 + f * (r("v") - 0.5) * 5 + (1 - p) * 260;
        const s = kind === "leaf" ? 22 + r("s") * 34 : kind === "chalk" ? 4 + r("s") ** 2.4 * 22 : 8 + r("s") * 22;
        const base = { position: "absolute" as const, left: px, top: py, opacity: Math.min(1, p * 4), transform: `translate(-50%,-50%) rotate(${rot}deg)` };
        if (kind === "chalk") return <div key={i} style={{ ...base, width: s, height: s * 0.86, borderRadius: "46% 54% 40% 60%", background: "#FFF8F0" }} />;
        if (kind === "leaf") return <svg key={i} width={s} height={s * 2} viewBox="0 0 20 40" style={base}><path d="M10 0C20 12 20 27 10 40 0 27 0 12 10 0z" fill={i % 3 ? "#1E8E6E" : "#69B99A"} /><path d="M10 4v32" stroke="rgba(255,255,255,.5)" strokeWidth="1.2" /></svg>;
        if (kind === "spark") return <div key={i} style={{ ...base, width: 5 + s * 0.2, height: s * 2.1, borderRadius: 9, background: i % 3 ? "#FF4B4B" : "#FFC24B", transform: `translate(-50%,-50%) rotate(${(a * 180) / Math.PI + 90}deg)` }} />;
        return <div key={i} style={{ ...base, width: s * 1.4, height: s * 1.4, borderRadius: 99, border: `${Math.max(4, s * 0.28)}px solid ${i % 3 ? "#fff" : "#06D6A0"}`, boxSizing: "border-box" }} />;
      })}
    </>
  );
};

/** Sprzęt: wpada z obrotem (klatki z Blendera), ląduje na uderzenie i lekko się unosi. */
const Thing: React.FC<{ name: string; f: number; x: number; y: number; size: number }> = ({ name, f, x, y, size }) => {
  const come = prog(f, 0, LAND, Easing.out(Easing.cubic));
  const hit = thud(f, LAND);
  const drift = Math.min(1, Math.max(0, f - LAND) / 20);
  return (
    <Img src={obj(name, f < SPIN ? String(Math.max(0, Math.floor(f))).padStart(2, "0") : "end")}
      style={{ position: "absolute", width: size, height: size, left: x - size / 2, top: y - size / 2, transform: `translate(${(1 - come) * -260}px, ${(1 - come) * 420 + hit * 16 + Math.sin(f / 17) * 9 * drift}px) scale(${0.62 + 0.38 * come}, ${(0.62 + 0.38 * come) * (1 - hit * 0.05)}) rotate(${Math.sin(f / 23) * 2.4 * drift}deg)`, filter: "drop-shadow(0 34px 30px rgba(20,8,30,.38))" }} />
  );
};

/** Okno przeglądarki ze stroną; `scroll` 0…1 przewija do cennika. */
const Desk: React.FC<{ k: SiteStyle["key"]; scroll: number; width: number; accent: string }> = ({ k, scroll, width, accent }) => {
  const h = Math.round(width * 0.625);
  return (
    <div style={{ width, borderRadius: 26, overflow: "hidden", background: "#fff", boxShadow: "0 44px 90px rgba(20,8,30,.42), 0 0 0 2px rgba(255,255,255,.16)" }}>
      <div style={{ height: 40, background: "#1B1530", display: "flex", alignItems: "center", gap: 10, padding: "0 20px" }}>
        {[accent, "#5A5175", "#5A5175"].map((c, i) => <div key={i} style={{ width: 14, height: 14, borderRadius: 9, background: c }} />)}
      </div>
      <div style={{ position: "relative", height: h, overflow: "hidden" }}>
        <Img src={ui(`site-${k}-pc`)} style={{ position: "absolute", left: 0, top: -scroll * h, width, filter: scroll > 0 && scroll < 1 ? "blur(3px)" : undefined }} />
        {scroll > 0 && <Img src={ui("site-offer-pc")} style={{ position: "absolute", left: 0, top: (1 - scroll) * h, width }} />}
      </div>
    </div>
  );
};

/** Ekrany rezerwacji: który zrzut, skąd dokąd przewinięty (w px strony o szerokości 390) i w jakich klatkach sceny. */
const screens = (s: S) => {
  const [a, b, c, d] = s.visit, from = s.steps[2]?.at ?? 0;
  return [
    { img: "visit-1", at: from, y: [150, 238], t: [from + 4, from + 18] },
    { img: "visit-2", at: a + 2, y: [138, 138], t: [a, a + 1] },
    { img: "visit-3", at: b + 1, y: [138, 700], t: [b + 4, b + 12] },
    { img: "visit-4", at: c + 2, y: [150, 632], t: [c + 6, c + 22] },
    { img: "visit-5", at: d + 2, y: [198, 198], t: [d, d + 1] },
  ];
};
/** Miejsca stuknięć na tych ekranach (px strony, już po przewinięciu). */
const FINGERS: [number, number][] = [[195, 617 - 238], [298, 463 - 138], [195, 1014 - 700], [195, 947 - 632]];

const Site: React.FC<{ s: S; f: number; box: Box; audience: string }> = ({ s, f, box, audience }) => {
  const g = plan(box);
  const cur = s.styles.reduce((a, x, i) => (f >= x.at ? i : a), 0);
  const step = s.steps.reduce((a, x, i) => (f >= x.at ? i : a), 0);
  const WIPE = 10;
  const wiping = cur > 0 && f < s.styles[cur].at + WIPE;
  const n = s.styles.length;
  const visitAt = s.steps[2]?.at ?? s.frames, offerAt = s.steps[1]?.at ?? s.frames;
  const focus = prog(f, visitAt - 3, 16);            // telefon wychodzi na środek
  const scroll = prog(f, offerAt - 2, 13, Easing.inOut(Easing.cubic));
  const done = s.visit.at(-1) ?? s.frames;
  const kick = s.styles.reduce((a, x) => a + (x.at > 0 ? thud(f, x.at) : 0), 0);

  /** Cały kadr w jednym stylu; przy zmianie nowy styl rozlewa się kołem od stukniętego koloru. */
  const layer = (i: number) => {
    const st = s.styles[i], c = LOOKS[st.key];
    const lf = i === 0 ? f + 6 : f - st.at;          // pierwszy przedmiot jest już w locie: pierwsza klatka to okładka
    const wipe = i === cur && wiping ? prog(f, st.at, WIPE, Easing.inOut(Easing.quad)) : 1;
    const { plain, hi } = lines(s.headline);
    const fs = 97;
    const tw = g.tel.w + (g.big.w - g.tel.w) * focus, tx = g.tel.x + ((W - g.big.w) / 2 - g.tel.x) * focus, ty = g.tel.y + (g.big.y - g.tel.y) * focus;
    const word = st.word.length;
    const ox = g.obj.x + (g.tall ? -120 : -130) * focus, oy = g.obj.y + (g.tall ? 90 : 40) * focus, os = g.obj.s * (1 - 0.26 * focus);
    const jump = thud(f, done) * -34;
    return (
      <AbsoluteFill key={i} style={{ background: c.bg, ...(wipe < 1 ? { clipPath: `circle(${30 + wipe * 2350}px at ${dot(i, n)}px ${g.row + 34}px)` } : {}) }}>
        <Plate bg={c.bg} ring={c.ring} f={f} H={box.H} cx={g.obj.x + 60} cy={g.obj.y} />
        <div style={{ position: "absolute", left: -40, right: -40, bottom: g.tall ? 40 : -34, textAlign: "center", fontFamily: display, fontWeight: 800, fontSize: Math.min(g.tall ? 400 : 320, 1300 / word), lineHeight: 1, letterSpacing: "-0.05em", whiteSpace: "nowrap", color: c.word, transform: `translateX(${interpolate(lf, [0, 90], [90, -30], clamp)}px)` }}>{st.word}</div>

        <div style={{ position: "absolute", left: PAD, top: box.top, right: PAD, display: "flex", alignItems: "center", gap: 16 }}>
          <Mark size={60} />
          <span style={{ fontFamily: display, fontWeight: 800, fontSize: 47, letterSpacing: "-0.04em", color: c.text }}>hantly</span>
          <span style={{ marginLeft: 6, fontFamily: body, fontWeight: 700, fontSize: 33, color: c.hiText, background: c.hiBg, borderRadius: 999, padding: "10px 24px 12px", whiteSpace: "nowrap" }}>{nbspPl(audience)}</span>
        </div>
        <div style={{ position: "absolute", left: PAD, top: g.head, fontFamily: display, fontWeight: 800, fontSize: fs, lineHeight: 1.12, letterSpacing: "-0.045em", wordSpacing: "0.07em", color: c.text, whiteSpace: "nowrap" }}>
          {plain.map((x) => x.w).join(" ")}<br />
          <span style={{ display: "inline-block", marginLeft: -12, marginTop: 4, padding: "0 20px 12px", borderRadius: 18, background: c.hiBg, color: c.hiText, transform: `rotate(-1.2deg) scale(${1 + Math.max(0, kick) * 0.03})`, transformOrigin: "0 50%" }}>{hi.map((x) => x.w).join(" ")}</span>
        </div>

        <div style={{ position: "absolute", left: PAD, top: g.desk, transform: `translateY(${-focus * 60}px) scale(${1 + kick * 0.02 - focus * 0.1})`, opacity: 1 - focus * 0.62, transformOrigin: "50% 40%", filter: focus > 0 ? `blur(${focus * 7}px)` : undefined }}>
          <Desk k={st.key} scroll={scroll} width={g.deskW} accent={c.accent} />
        </div>

        <Bits kind={c.bits} f={lf} x={ox} y={oy} size={os} seed={st.key} />
        <div style={{ position: "absolute", left: tx, top: ty, transform: `rotate(${(1 - focus) * (2.2 + kick * 3)}deg) translateY(${Math.sin(f / 21) * 6 * (1 - focus)}px)` }}>
          <Phone width={tw}>
            <Img src={ui(`site-${st.key}-tel`)} style={{ position: "absolute", left: 0, top: `${-scroll * 100}%`, width: "100%" }} />
            {scroll > 0 && <Img src={ui("site-offer-tel")} style={{ position: "absolute", left: 0, top: `${(1 - scroll) * 100}%`, width: "100%" }} />}
            {f >= visitAt - 1 && <Visit s={s} f={f} z={(tw * 0.948) / 390} />}
          </Phone>
        </div>
        <Thing name={c.obj} f={lf} x={ox} y={oy + jump} size={os} />
      </AbsoluteFill>
    );
  };

  const c = LOOKS[s.styles[wiping && f < s.styles[cur].at + 5 ? cur - 1 : cur].key];
  const total = s.frames;
  return (
    <AbsoluteFill>
      {wiping && layer(cur - 1)}
      {layer(cur)}

      {/* postęp: trzy odcinki, jak długo trwa który krok */}
      <div style={{ position: "absolute", left: PAD, right: PAD, top: g.bar, display: "flex", gap: 14 }}>
        {s.steps.map((x, i) => {
          const end = s.steps[i + 1]?.at ?? total;
          return <div key={x.label} style={{ flex: 1, height: 12, borderRadius: 9, background: c.text === "#fff" ? "rgba(255,255,255,.28)" : "rgba(11,42,38,.16)", overflow: "hidden" }}><div style={{ width: `${interpolate(f, [x.at, end], [0, 100], clamp)}%`, height: "100%", borderRadius: 9, background: c.text }} /></div>;
        })}
      </div>
      {s.steps.map((x, i) => {
        if (i !== step) return null;
        const p = i === 0 ? 1 : pop(f, x.at, 14, 220);
        return (
          <div key={x.label} style={{ position: "absolute", left: PAD, top: g.row, height: 68, display: "flex", alignItems: "center", gap: 20, transform: `translateX(${(1 - p) * -120}px)`, opacity: Math.min(1, p * 2) }}>
            <div style={{ width: 64, height: 64, borderRadius: 99, background: c.text, color: c.text === "#fff" ? c.bg : "#fff", fontFamily: display, fontWeight: 800, fontSize: 38, display: "flex", alignItems: "center", justifyContent: "center" }}>{i + 1}</div>
            <span style={{ fontFamily: display, fontWeight: 800, fontSize: 51, letterSpacing: "-0.035em", color: c.text, whiteSpace: "nowrap" }}>{nbspPl(x.label)}</span>
          </div>
        );
      })}
      {/* kolory do stuknięcia */}
      {f < offerAt + 10 && s.styles.map((x, i) => {
        const on = i === cur, out = prog(f, offerAt - 4, 10, Easing.in(Easing.cubic));
        return <div key={x.key} style={{ position: "absolute", left: dot(i, n) - 31, top: g.row + 3, width: 62, height: 62, boxSizing: "border-box", borderRadius: 99, background: LOOKS[x.key].accent, border: "6px solid #fff", boxShadow: on ? `0 0 0 6px ${INK}, 0 10px 22px rgba(20,8,30,.35)` : "0 8px 18px rgba(20,8,30,.28)", transform: `translateX(${out * 420}px) scale(${on ? 1.06 + Math.max(0, thud(f, x.at)) * 0.25 : 0.92})` }} />;
      })}
      {s.styles.map((x, i) => (x.at > 0 ? <Tap key={x.key} f={f} at={x.at} x={dot(i, n)} y={g.row + 34} color="#fff" /> : null))}

      {/* oferta: pakiety wskakują na stronę, na uderzenia */}
      {f < visitAt + 8 && s.offers.map((o, i) => {
        if (f < o.at - 1) return null;
        const p = pop(f, o.at - 1, 13, 230), out = prog(f, visitAt - 5, 11, Easing.in(Easing.cubic));
        return (
          <div key={o.name} style={{ position: "absolute", left: PAD + 34 + i * 16, top: g.desk + 192 + i * 116, width: 690, height: 108, boxSizing: "border-box", borderRadius: 32, background: "#fff", display: "flex", alignItems: "center", gap: 22, padding: "0 34px 0 24px", boxShadow: "0 26px 50px rgba(20,8,30,.36)", transform: `translate(${-out * 1100}px, ${(1 - p) * -120}px) scale(${0.7 + 0.3 * p}) rotate(${[-1.4, 0.9, -0.7][i % 3]}deg)`, opacity: Math.min(1, p * 2.5) }}>
            <div style={{ width: 64, height: 64, borderRadius: 20, background: "#E7E5FF", color: "#4F46E5", fontFamily: display, fontWeight: 800, fontSize: 46, lineHeight: 1, display: "flex", alignItems: "center", justifyContent: "center", paddingBottom: 6, boxSizing: "border-box" }}>+</div>
            <span style={{ flex: 1, fontFamily: display, fontWeight: 800, fontSize: 45, letterSpacing: "-0.035em", color: INK, whiteSpace: "nowrap" }}>{nbspPl(o.name)}</span>
            <span style={{ fontFamily: display, fontWeight: 800, fontSize: 45, letterSpacing: "-0.035em", color: "#4F46E5", whiteSpace: "nowrap" }}>{nbspPl(o.price)}</span>
          </div>
        );
      })}

      {f >= visitAt && <Fingers s={s} f={f} x={(W - g.big.w) / 2 + g.big.w * 0.026} y={g.big.y + g.big.w * 0.026} z={(g.big.w * 0.948) / 390} />}
      {f >= done && <Confetti f={f - done} x={W / 2} y={g.big.y + 250} />}
      <Card s={s} f={f} c={LOOKS[s.styles[cur].key]} x={620 + focus * 40} y={g.desk + 34 + focus * (g.tall ? 560 : 520)} kick={kick} />
    </AbsoluteFill>
  );
};
export { Site };

const Visit: React.FC<{ s: S; f: number; z: number }> = ({ s, f, z }) => {
  const list = screens(s), k = list.reduce((a, x, i) => (f >= x.at ? i : a), 0);
  return (
    <>
      <div style={{ position: "absolute", inset: 0, background: "linear-gradient(#E9EDFF, #F8FAFC 46%)", opacity: prog(f, list[0].at - 1, 6) }} />
      {list.slice(Math.max(0, k - 1), k + 1).map((x, i, a) => {
        const top = i === a.length - 1, come = top ? prog(f, x.at, x.img === "visit-3" ? 1 : 6) : 1;
        const y = interpolate(f, x.t, x.y, { ...clamp, easing: Easing.inOut(Easing.cubic) });
        return <Img key={x.img} src={ui(x.img)} style={{ position: "absolute", left: 0, top: -y * z, width: "100%", transform: `translateX(${(1 - come) * 100}%)` }} />;
      })}
    </>
  );
};

const Fingers: React.FC<{ s: S; f: number; x: number; y: number; z: number }> = ({ s, f, x, y, z }) => (
  <>{s.visit.map((at, i) => <Tap key={at} f={f} at={at} x={x + FINGERS[i][0] * z} y={y + FINGERS[i][1] * z} color="#06D6A0" />)}</>
);

const Confetti: React.FC<{ f: number; x: number; y: number }> = ({ f, x, y }) => (
  <>
    {Array.from({ length: 44 }, (_, i) => {
      const r = (k: string) => random(`konf${i}${k}`), a = -Math.PI * (0.02 + 0.96 * r("a")), v = 26 + r("v") * 40;
      const px = x + Math.cos(a) * v * f * 0.62 * Math.exp(-f / 60), py = y + Math.sin(a) * v * f * 0.7 * Math.exp(-f / 40) + 0.62 * f * f;
      return <div key={i} style={{ position: "absolute", left: px, top: py, width: 14 + r("w") * 14, height: 22 + r("h") * 16, borderRadius: 5, background: ["#06D6A0", "#FFC24B", "#fff", "#FF6B8B", "#7DD3FC"][i % 5], transform: `rotate(${r("r") * 360 + f * (r("s") - 0.5) * 40}deg) scaleY(${Math.cos(f * 0.4 + i)})` }} />;
    })}
  </>
);

/** Naklejka z wezwaniem — jest na ekranie przez cały film, w strefie, której nic nie zasłania. */
const Card: React.FC<{ s: S; f: number; c: Look; x: number; y: number; kick: number }> = ({ s, f, c, x, y, kick }) => (
  <div style={{ position: "absolute", left: x, top: y, background: "#fff", borderRadius: 34, padding: "20px 34px 24px", boxShadow: "0 26px 54px rgba(20,8,30,.42)", transform: `rotate(${4 + kick * 3}deg) scale(${1 + beat(f) * 0.018 + Math.max(0, kick) * 0.05})`, transformOrigin: "50% 50%" }}>
    <div style={{ fontFamily: display, fontWeight: 800, fontSize: 50, lineHeight: 1.1, letterSpacing: "-0.035em", color: c.accent, whiteSpace: "nowrap" }}>{nbspPl(s.card.title)}</div>
    <div style={{ fontFamily: body, fontWeight: 800, fontSize: 35, lineHeight: 1.2, color: INK, marginTop: 2, whiteSpace: "nowrap" }}>{nbspPl(s.card.sub)}</div>
  </div>
);
