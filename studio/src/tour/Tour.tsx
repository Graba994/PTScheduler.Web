import React from "react";
import { AbsoluteFill, Easing, Img, interpolate, staticFile, useCurrentFrame } from "remotion";
import { Tap, clamp, pop, prog, thud } from "../spot/kit";

/**
 * Film na stronę hantly.pl (30 s, bez dźwięku i bez napisów w obrazie): prawdziwe ekrany aplikacji z konta demonstracyjnego,
 * w rozmiarze ekranu telefonu. Podpisy rozdziałów stoją obok na stronie (HomeFilm.razor), więc są ostre i czyta je czytnik ekranu.
 * Początki rozdziałów (CHAPTERS) muszą się zgadzać z HomeFilm.Chapters — pilnuje tego test HomeLandingStage2Tests.
 *
 *   npx remotion render src/index.ts Tour out.mp4 --concurrency=3   (potem kompresja: README, „Film na stronę”)
 */
export const TOUR = { width: 780, height: 1688, frames: 900 };
export const CHAPTERS = [0, 270, 405, 525, 765];

/** Rezerwacja (visit-*) to te same ekrany, co w reklamie „Twoja strona może wyglądać tak”. */
const shot = (n: string) => staticFile(`${n.startsWith("visit-") ? "spots/ui" : "tour"}/${n}.webp`);
const Screen: React.FC<{ n: string; y?: number; opacity?: number }> = ({ n, y = 0, opacity = 1 }) => (
  <Img src={shot(n)} style={{ position: "absolute", left: 0, top: -y, width: TOUR.width, opacity }} />
);
const ease = Easing.inOut(Easing.cubic);
const go = (f: number, a: number, d: number, to: number) => interpolate(f, [a, a + d], [0, to], { ...clamp, easing: ease });

/** Kolejny ekran wjeżdża z prawej, poprzedni odsuwa się w lewo i lekko ciemnieje — jak w telefonie. */
const Slide: React.FC<{ f: number; at: number; children: React.ReactNode }> = ({ f, at, children }) => {
  if (f < at) return null;
  const p = prog(f, at, 14);
  return (
    <>
      <AbsoluteFill style={{ background: `rgba(20,11,46,${0.22 * p})` }} />
      <AbsoluteFill style={{ transform: `translateX(${(1 - p) * 100}%)`, boxShadow: "-30px 0 60px rgba(20,11,46,.25)", background: "#fff", overflow: "hidden" }}>{children}</AbsoluteFill>
    </>
  );
};

/** Zmiana telefonu (klient ↔ trener): nowy ekran wyrasta od dołu. */
const Rise: React.FC<{ f: number; at: number; children: React.ReactNode }> = ({ f, at, children }) => {
  if (f < at) return null;
  const p = prog(f, at, 18);
  return <AbsoluteFill style={{ transform: `translateY(${(1 - p) * 100}%)`, borderRadius: (1 - p) * 90, background: "#fff", overflow: "hidden", boxShadow: "0 -30px 70px rgba(20,11,46,.35)" }}>{children}</AbsoluteFill>;
};

const Ring: React.FC<{ f: number; at: number; until: number; x: number; y: number; w: number; h: number; r?: number }> = ({ f, at, until, x, y, w, h, r = 26 }) => {
  const p = pop(f, at, 13, 190), out = interpolate(f, [until - 8, until], [1, 0], clamp);
  return f < at || f > until ? null : (
    <div style={{ position: "absolute", left: x - 8, top: y - 8, width: w + 16, height: h + 16, boxSizing: "border-box", borderRadius: r + 8, border: "7px solid #06D6A0", boxShadow: "0 0 0 10px rgba(6,214,160,.22)", transform: `scale(${1.12 - 0.12 * p})`, opacity: Math.min(1, p * 1.4) * out }} />
  );
};

/** Grafik trenera: rząd Oli pojawia się między 8:00 a 11:00, a dalsze treningi zsuwają się na swoje miejsca. */
const Landing: React.FC<{ f: number }> = ({ f }) => {
  const top = 890, bottom = 1560, row = 121;
  const p = interpolate(f, [0, 16], [0, 1], { ...clamp, easing: ease });
  return (
    <>
      <Screen n="grafik-2" />
      {p < 1 && (
        <div style={{ position: "absolute", left: 0, top, width: TOUR.width, height: bottom - top, overflow: "hidden", clipPath: `inset(${p * row}px 0 0 0)` }}>
          <Img src={shot("grafik-1")} style={{ position: "absolute", left: 0, top: -top + p * row, width: TOUR.width }} />
        </div>
      )}
      {p < 1 && <div style={{ position: "absolute", left: 0, top: bottom, width: TOUR.width, height: TOUR.height - bottom, overflow: "hidden" }}><Img src={shot("grafik-1")} style={{ position: "absolute", left: 0, top: -bottom, width: TOUR.width }} /></div>}
    </>
  );
};

export const Tour: React.FC = () => {
  const f = useCurrentFrame();
  const [, grafik, start, trening, postepy] = CHAPTERS;
  const g = f - grafik, s = f - start, t = f - trening, e = f - postepy;
  const press = (at: number) => 1 - thud(f, at) * 0.008;
  const chart = interpolate(e, [16, 70], [0, 1], { ...clamp, easing: Easing.inOut(Easing.quad) });
  return (
    <AbsoluteFill style={{ background: "#fff", overflow: "hidden" }}>
      {/* 1. Klientka wybiera termin z linku */}
      {f < 70 && <AbsoluteFill style={{ transform: `translateX(${-prog(f, 50, 14) * 22}%) scale(${press(44)})` }}><Screen n="visit-1" /></AbsoluteFill>}
      {f >= 50 && f < 190 && (
        <Slide f={f} at={50}>
          <AbsoluteFill style={{ transform: `translateX(${-prog(f, 164, 14) * 22}%)` }}>
            <Screen n={f < 101 ? "visit-2" : "visit-3"} y={go(f, 114, 26, 638)} />
          </AbsoluteFill>
        </Slide>
      )}
      {f >= 164 && f < 245 && <Slide f={f} at={164}><AbsoluteFill style={{ transform: `translateX(${-prog(f, 222, 14) * 22}%)` }}><Screen n="visit-4" y={go(f, 178, 22, 506)} /></AbsoluteFill></Slide>}
      {f >= 222 && f < grafik + 20 && <Slide f={f} at={222}><Screen n="visit-5" /></Slide>}
      <Tap f={f} at={44} x={390} y={1233} />
      <Tap f={f} at={100} x={593} y={926} />
      <Tap f={f} at={156} x={390} y={1386} />
      <Tap f={f} at={214} x={390} y={1384} />

      {/* 2. Trener widzi ją w grafiku */}
      {f >= grafik && f < start + 20 && (
        <Rise f={f} at={grafik}>
          {g < 36 ? <Screen n="grafik-1" /> : <Landing f={g - 36} />}
          <Ring f={g} at={52} until={132} x={32} y={900} w={712} h={102} />
        </Rise>
      )}

      {/* 3. Klientka ma termin i pakiet w telefonie */}
      {f >= start && f < trening + 20 && (
        <Rise f={f} at={start}>
          <Screen n="start" />
          <Ring f={s} at={26} until={58} x={32} y={272} w={716} h={466} r={36} />
          <Ring f={s} at={60} until={98} x={32} y={772} w={716} h={302} r={30} />
          <Tap f={s} at={112} x={207} y={206} />
        </Rise>
      )}

      {/* 4. Trening: serie odhaczane po kolei */}
      {f >= trening && f < postepy + 20 && (
        <Slide f={f} at={trening}>
          {t < 150 ? <Screen n={t < 41 ? "trening-0" : t < 71 ? "trening-1" : t < 101 ? "trening-2" : "trening-3"} /> : <Screen n="trening-9" />}
          <Tap f={t} at={40} x={668} y={1056} color="#15803D" />
          <Tap f={t} at={70} x={668} y={1190} color="#15803D" />
          <Tap f={t} at={100} x={668} y={1324} color="#15803D" />
          <Tap f={t} at={172} x={643} y={319} color="#15803D" />
          {t >= 180 && <AbsoluteFill style={{ opacity: prog(t, 180, 10) }}><Screen n="trening-koniec" /></AbsoluteFill>}
        </Slide>
      )}

      {/* 5. Postępy: wykres rysuje się od lewej */}
      {f >= postepy && (
        <Slide f={f} at={postepy}>
          <Screen n="postepy" />
          <div style={{ position: "absolute", left: 194 + 508 * chart, top: 352, width: 508 * (1 - chart), height: 420, background: "#fff" }} />
        </Slide>
      )}
    </AbsoluteFill>
  );
};
