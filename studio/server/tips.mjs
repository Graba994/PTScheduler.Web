// Robot od poradników („Tip #N: jak zrobić X w Hantly”): na koncie demo przechodzi kroki scenariusza jak człowiek
// — otwiera stronę, przewija do przycisku, robi zrzut ekranu telefonu i zapamiętuje, gdzie jest przycisk (do animacji
// dotyku w filmie), a potem klika albo wpisuje tekst. Ostatnie kroki „zapisz” tylko pokazujemy (go: false) — demo zostaje czyste.
// RODO: wyłącznie konto demo z danymi fikcyjnymi; e-maile kont z hideEmails są podmieniane przed każdym zrzutem.
import fs from "node:fs/promises";
import path from "node:path";
import { CHROME, HIDE_CSS, preparePage, settle, enter, sleep, fail } from "./screens.mjs";

const W = 390, H = 844;

/** „text:Dodaj klienta” → selektor Puppeteera po tekście; reszta (CSS, także z ::-p-text) bez zmian. */
export const selectorOf = (target) => (target.startsWith("text:") ? `::-p-text(${target.slice(5)})` : target);

async function hideMails(page, mails) {
  if (!mails.length) return;
  await page.evaluate((list) => {
    const esc = (m) => m.replace(/[^a-z0-9]/gi, (c) => "\\" + c);
    const re = new RegExp(list.map(esc).join("|"), "gi");
    const w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    for (let n = w.nextNode(); n; n = w.nextNode()) {
      const v = n.nodeValue.replace(re, "trener@hantly.pl");
      if (v !== n.nodeValue) n.nodeValue = v;
    }
    document.querySelectorAll("input").forEach((i) => { i.value = i.value.replace(re, "trener@hantly.pl"); });
  }, mails);
}

/** Pierwszy widoczny element pasujący do selektora (przyciski bywają zdublowane: wersja na komputer i na telefon). */
async function findVisible(page, selector, timeout = 6000) {
  const until = Date.now() + timeout;
  while (Date.now() < until) {
    for (const h of await page.$$(selector).catch(() => [])) {
      const visible = await h.evaluate((e) => {
        const r = e.getBoundingClientRect(), s = getComputedStyle(e);
        return r.width > 1 && r.height > 1 && s.visibility !== "hidden" && s.display !== "none" && Number(s.opacity) > 0.05;
      }).catch(() => false);
      if (visible) return h;
    }
    await sleep(300);
  }
  return null;
}

// Poradnik pokazuje samą funkcję — bez kart „Pierwsze kroki”, które konto demo ma zawsze otwarte.
const TIP_CSS = HIDE_CSS + `\n.setx-guide,section.fw{display:none!important}`;

/** Przewija element na środek i czeka, aż przestanie się ruszać (dociągane karty przesuwają układ). */
async function steadyBox(el) {
  let last = null;
  for (let i = 0; i < 16; i++) {
    await el.evaluate((e) => {
      const r = e.getBoundingClientRect();
      if (r.top < 70 || r.bottom > innerHeight - 90 || r.left < 0 || r.right > innerWidth) e.scrollIntoView({ block: "center", inline: "center" });
    });
    await sleep(i === 0 ? 450 : 300);
    const b = await el.boundingBox();
    if (b && last && Math.abs(b.x - last.x) < 1 && Math.abs(b.y - last.y) < 1 && Math.abs(b.height - last.height) < 1) return b;
    last = b;
  }
  return last;
}

/** „{dzien-roboczy}” w ścieżce = najbliższy kolejny dzień roboczy (yyyy-MM-dd) — wieczorem dzisiejsze wizyty
 *  są już zakończone i nie mają przycisków „Przełóż” / „Rozpocznij trening”. */
export function expandPath(p, now = new Date()) {
  if (!p.includes("{dzien-roboczy}")) return p;
  const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1);
  while (d.getDay() === 0 || d.getDay() === 6) d.setDate(d.getDate() + 1);
  const iso = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  return p.replaceAll("{dzien-roboczy}", iso);
}

/**
 * steps: [{ path?, target?, action?: "click"|"fill"|"select"|"look", value?, go?: true, wait? }]
 * Wynik: { shots: [{ file, w, h, box: {x,y,w,h} | null }] } — box w ułamkach ekranu 390×844 (dotyk w filmie).
 */
export async function captureTip(DATA, opts, log) {
  const { slug, entry, steps = [] } = opts;
  if (!/^[A-Za-z0-9._-]+$/.test(slug ?? "")) throw fail("Zły identyfikator filmu.");
  if (!/^https?:\/\//.test(entry ?? "")) throw fail("Brak linku wejścia na konto demo.");
  if (!steps.length || steps.length > 12) throw fail("Scenariusz musi mieć od 1 do 12 kroków.");
  const hide = (Array.isArray(opts.hideEmails) ? opts.hideEmails : []).filter((e) => typeof e === "string" && e.includes("@"));
  const dir = path.join(DATA, "episodes", slug);
  await fs.mkdir(dir, { recursive: true });
  for (const f of await fs.readdir(dir)) if (/^tip-\d+\.png$/.test(f)) await fs.rm(path.join(dir, f), { force: true });

  const puppeteer = (await import("puppeteer-core")).default;
  const browser = await puppeteer.launch({ executablePath: CHROME, headless: true, args: ["--no-sandbox", "--lang=pl-PL", "--hide-scrollbars"] });
  const shots = [];
  try {
    const { ctx, page } = await preparePage(browser, W, H);
    try {
      const role = opts.role === "client" ? "client" : "trainer";
      const origin = await enter(page, { mode: "sso", entries: { [role]: entry } }, role, log);
      for (const [i, step] of steps.entries()) {
        const n = i + 1;
        if (step.path) {
          if (typeof step.path !== "string" || !step.path.startsWith("/") || step.path.startsWith("//")) throw fail(`Krok ${n}: zła ścieżka.`);
          const resp = await page.goto(origin + expandPath(step.path), { waitUntil: "domcontentloaded", timeout: 30000 });
          if (resp && resp.status() >= 400) throw fail(`Krok ${n}: ${step.path} odpowiada HTTP ${resp.status()}.`);
          await settle(page);
          const now = new URL(page.url()).pathname;
          if (/\/Account\/(Login|AccessDenied)/i.test(now)) throw fail(`Krok ${n}: ${step.path} wymaga innego konta (brak dostępu).`);
        }
        await page.addStyleTag({ content: TIP_CSS }).catch(() => {});
        if (step.wait) await sleep(Math.min(5000, Number(step.wait) || 0));

        let el = null, box = null;
        if (step.target) {
          el = await findVisible(page, selectorOf(step.target));
          if (!el) throw fail(`Krok ${n}: nie znalazłem „${step.target}” na ${new URL(page.url()).pathname}.`);
          const b = await steadyBox(el);
          if (b) box = { x: +(b.x / W).toFixed(4), y: +(b.y / H).toFixed(4), w: +(b.width / W).toFixed(4), h: +(b.height / H).toFixed(4) };
        }
        await hideMails(page, hide);
        const file = `tip-${n}.png`;
        await page.screenshot({ path: path.join(dir, file), type: "png", captureBeyondViewport: false }); // to, co widać na ekranie
        shots.push({ file, w: W * 2, h: H * 2, box });
        log(`poradnik ${slug}: krok ${n} → ${file}${box ? ` (${Math.round(box.x * W)},${Math.round(box.y * H)})` : ""}`);

        // akcja po zrzucie — następny krok pokaże jej skutek
        const action = step.action ?? (step.target ? "click" : "look");
        if (step.go === false || !el || action === "look") continue;
        if (action === "fill") {
          await el.click({ clickCount: 3 }).catch(() => {});
          await el.type(String(step.value ?? ""), { delay: 25 });
          await sleep(300);
        } else if (action === "select") {
          await el.evaluate((e, v) => {
            const opt = [...e.options].find((o) => o.text.includes(v)) ?? e.options[Math.min(1, e.options.length - 1)];
            if (opt) { e.value = opt.value; e.dispatchEvent(new Event("change", { bubbles: true })); }
          }, String(step.value ?? ""));
          await sleep(500);
        } else {
          await el.click();
          await page.waitForNetworkIdle({ idleTime: 500, timeout: 8000 }).catch(() => {});
          await sleep(900);
        }
      }
    } finally {
      await ctx.close().catch(() => {});
    }
  } finally {
    await browser.close().catch(() => {});
  }
  return { shots };
}
