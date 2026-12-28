// Renderer Studia reklam Hantly: wewnętrzny serwis HTTP (tylko sieć Dockera „ptscheduler”, bez portu na zewnątrz).
//   GET  /health                                                                      {ok, rendering, progress, commit, api}
//   POST /tts            {slug, voice, credentials, scenes:[{index,text,regenerate}]} -> scene-N.mp3 + timeline.json
//   POST /preview-voice  {voice, credentials, text}                                 -> audio/mpeg
//   POST /render         {slug}                                                      -> video.mp4
//   POST /stills         {slug}                                                      -> klatki kontrolne (JPEG base64)
//   POST /post           {props}                                                     -> grafika posta 4:5 (PNG base64)
//   POST /screens        {dir, entries:{trainer?,client?} | startUrl, hideEmails?, pages} -> zrzuty aplikacji
//   POST /tip            {slug, role, entry, hideEmails?, steps}                     -> kroki poradnika: episodes/<slug>/tip-N.png + położenie przycisków
//   GET  /files/episodes/<slug>/<file>, /files/library/<file>, /files/sources/<dir>/screens/<file>  (Chromium w trakcie renderu,
//        podgląd i publikacja filmu; nagłówek Range dla mp4)
//   PUT  /files/<ta sama ścieżka>                                                   -> zapis pliku (Portal wysyła dane wejściowe)
//   DELETE /files/episodes/<slug>[/<file>]                                            -> usunięcie filmu albo pliku
//   POST /list           {dir: "episodes/<slug>" | "library" | "sources/<dir>/screens"} -> {files:[{name,size,sha256}]}
// Klucze API przychodzą w każdym żądaniu od Portalu – renderer niczego nie przechowuje.
// Dane: DATA_DIR (/data) = udział „hantly-studio” na serwerze, ten sam, który Portal ma w /opt/ptscheduler/studio.
// Renderer domowy (poza serwerem Portalu): RENDERER_TOKEN wymagany w nagłówku x-renderer-token (poza /health i żądaniami
// z samego kontenera). Portal wysyła mu dane wejściowe przez PUT, a gotowe filmy zostają u niego.
import { checkAudio } from "./audio-check.mjs";
import http from "node:http";
import fs from "node:fs/promises";
import { createReadStream, createWriteStream } from "node:fs";
import { createHash, timingSafeEqual } from "node:crypto";
import { pipeline } from "node:stream/promises";
import path from "node:path";
import { synthesize, displayWords } from "./tts.mjs";
import { withCaptions } from "./captions.mjs";
import { evenLoudness } from "./audio-check.mjs";
import { placeVoice } from "../src/spot/voice.mjs";
import { captureScreens } from "./screens.mjs";
import { captureTip } from "./tips.mjs";

const PORT = Number(process.env.PORT ?? 3000);
const X264_PRESET = ["ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower"].includes(process.env.RENDER_PRESET ?? "")
  ? process.env.RENDER_PRESET : "slow";
const DATA = path.resolve(process.env.DATA_DIR ?? "/data");
const EPISODES = path.join(DATA, "episodes");
const CONCURRENCY = Number(process.env.RENDER_CONCURRENCY ?? 2);
const SELF = `http://127.0.0.1:${PORT}`;

const log = (...a) => console.log(new Date().toISOString(), ...a);
const safe = (name) => {
  if (!/^[A-Za-z0-9._-]+$/.test(name) || name === "." || name === "..") throw httpError(400, `Niedozwolona nazwa: ${name}`);
  return name;
};
const httpError = (status, message) => Object.assign(new Error(message), { status });
const episodeDir = (slug) => path.join(EPISODES, safe(slug));

const COMMIT = (process.env.RENDERER_BUILD_COMMIT ?? "").slice(0, 7) || null;
// Czego Portal może od nas wymagać. Podnieś razem z RendererClient.RequiredApi, gdy Portal zacznie liczyć na nową umiejętność —
// starszy renderer dostanie wtedy w panelu prośbę o aktualizację zamiast niezrozumiałego błędu.
// 1: gotowe reklamy · 2: lektor w gotowych reklamach · 3: napisy z zatwierdzonego tekstu · 4: lektor dopasowany do całego filmu
// 5: film o stronie trenera i zakończenie „Napisz DEMO”
const API = 5;
const TOKEN = (process.env.RENDERER_TOKEN ?? "").trim();

/* ---------------- Dostęp i pliki ---------------- */
const isLoopback = (req) => ["127.0.0.1", "::1", "::ffff:127.0.0.1"].includes(req.socket.remoteAddress ?? "");
function authorized(req) {
  if (!TOKEN || isLoopback(req)) return true;
  const given = Buffer.from(String(req.headers["x-renderer-token"] ?? ""));
  const expected = Buffer.from(TOKEN);
  return given.length === expected.length && timingSafeEqual(given, expected);
}

/** Ścieżka pliku w DATA z części adresu /files/… — tylko trzy dozwolone miejsca. */
function dataFile(parts) {
  const [area, ...rest] = parts.map((p) => decodeURIComponent(p));
  if (area === "episodes" && rest.length === 2) return path.join(episodeDir(rest[0]), safe(rest[1]));
  if (area === "library" && rest.length === 1) return path.join(DATA, "library", safe(rest[0]));
  if (area === "sources" && rest.length === 3 && rest[1] === "screens") return path.join(DATA, "sources", safe(rest[0]), "screens", safe(rest[2]));
  throw httpError(404, "brak pliku");
}

/** Katalog dla /list: odcinek, biblioteka albo zrzuty. */
function dataDir(rel) {
  const parts = String(rel ?? "").split("/");
  if (parts[0] === "episodes" && parts.length === 2) return episodeDir(parts[1]);
  if (parts[0] === "library" && parts.length === 1) return path.join(DATA, "library");
  if (parts[0] === "sources" && parts.length === 3 && parts[2] === "screens") return path.join(DATA, "sources", safe(parts[1]), "screens");
  throw httpError(400, `Niedozwolony katalog: ${rel}`);
}

// Pliki robocze (w trakcie renderu, wgrywania, klatki kontrolne) nie są częścią danych.
const isWorkFile = (name) => name.startsWith("_") || name.startsWith(".") || name.includes(".tmp") || name.includes(".upload-");

const hashes = new Map(); // ścieżka -> {size, mtimeMs, sha256}
async function sha256Of(p, st) {
  const cached = hashes.get(p);
  if (cached && cached.size === st.size && cached.mtimeMs === st.mtimeMs) return cached.sha256;
  const h = createHash("sha256");
  await pipeline(createReadStream(p), h);
  const sha256 = h.digest("hex");
  hashes.set(p, { size: st.size, mtimeMs: st.mtimeMs, sha256 });
  return sha256;
}

async function list(rel) {
  const dir = dataDir(rel);
  const names = await fs.readdir(dir).catch(() => []);
  const files = [];
  for (const name of names) {
    if (isWorkFile(name)) continue;
    const p = path.join(dir, name);
    const st = await fs.stat(p).catch(() => null);
    if (!st?.isFile()) continue;
    // Filmy (setki MB) bez skrótu — wystarczy rozmiar.
    files.push({ name, size: st.size, sha256: st.size <= 64 * 1024 * 1024 ? await sha256Of(p, st) : null });
  }
  return { files };
}

const MIME = {
  ".mp3": "audio/mpeg", ".wav": "audio/wav", ".m4a": "audio/mp4", ".mp4": "video/mp4", ".json": "application/json",
  ".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".webp": "image/webp", ".svg": "image/svg+xml",
};

/** Plik z obsługą Range (odtwarzacz w panelu i Instagram pobierają film kawałkami). */
async function sendFile(req, res, p) {
  const st = await fs.stat(p).catch(() => null);
  if (!st?.isFile()) return send(res, 404, { error: "brak pliku" });
  const headers = {
    "content-type": MIME[path.extname(p).toLowerCase()] ?? "application/octet-stream",
    "accept-ranges": "bytes",
    "access-control-allow-origin": "*",
    "cache-control": "no-store",
  };
  const m = /^bytes=(\d*)-(\d*)$/.exec(String(req.headers.range ?? ""));
  if (m && (m[1] || m[2]) && st.size > 0) {
    const start = m[1] ? Number(m[1]) : Math.max(0, st.size - Number(m[2]));
    const end = m[1] && m[2] ? Math.min(Number(m[2]), st.size - 1) : st.size - 1;
    if (start > end || start >= st.size) {
      res.writeHead(416, { "content-range": `bytes */${st.size}` });
      return res.end();
    }
    res.writeHead(206, { ...headers, "content-range": `bytes ${start}-${end}/${st.size}`, "content-length": end - start + 1 });
    return createReadStream(p, { start, end }).pipe(res);
  }
  res.writeHead(200, { ...headers, "content-length": st.size });
  return createReadStream(p).pipe(res);
}

/** Zapis pliku od Portalu: najpierw plik tymczasowy, potem podmiana (renderer nigdy nie czyta połowy pliku). */
async function receiveFile(req, p) {
  await fs.mkdir(path.dirname(p), { recursive: true });
  const tmp = `${p}.upload-${process.pid}-${Date.now()}`;
  try {
    await pipeline(req, createWriteStream(tmp));
    await fs.rename(tmp, p);
  } finally {
    await fs.rm(tmp, { force: true });
  }
  const st = await fs.stat(p);
  return { size: st.size };
}
const isSpot = (episode) => episode.format === "spot";
const compositionOf = (episode) => {
  if (isSpot(episode)) return "Spot";
  if ((episode.format ?? "ad") !== "ad") throw httpError(400, `Nieznany format filmu: ${episode.format}`);
  return "Ad";
};

/* ---------------- Remotion (bundle raz, przy starcie) ---------------- */
let bundlePromise;
const getBundle = () =>
  (bundlePromise ??= (async () => {
    const { bundle } = await import("@remotion/bundler");
    log("Bundluję kompozycję…");
    const url = await bundle({ entryPoint: path.resolve(import.meta.dirname, "..", "src", "index.ts") });
    log("Bundle gotowy");
    return url;
  })().catch((e) => {
    bundlePromise = undefined;
    throw e;
  }));

// Jedno ciężkie zadanie naraz (render, klatki, post, zrzuty) – serwer ma 4 rdzenie i dzieli je z Portalem i studiami.
let renderChain = Promise.resolve();
const state = { rendering: null, progress: 0, busy: null, queued: 0, voicing: 0 };

/** Kolejka ciężkich zadań: jedno naraz. „busy” w /health mówi Guardianowi, że teraz nie wolno podmieniać kontenera. */
function enqueue(name, fn) {
  state.queued++;
  const job = renderChain.then(async () => {
    state.queued--;
    state.busy = name;
    try { return await fn(); } finally { state.busy = null; }
  });
  renderChain = job.catch(() => {});
  return job;
}

/** Gotowa reklama: który film, format i — jeśli Portal podał tekst lektora — nagrania ustawione pod montaż. */
async function spotProps(slug, dir, episode) {
  if (!/^[a-z0-9-]{1,40}$/.test(episode.spot ?? "")) throw httpError(400, "Niepoprawna nazwa gotowej reklamy.");
  const props = { spot: episode.spot, aspect: episode.aspect === "4x5" ? "4x5" : "9x16" };
  const lines = Array.isArray(episode.voice) ? episode.voice : [];
  if (lines.length === 0) return props;
  const { audio: takes = [] } = JSON.parse(await fs.readFile(path.join(dir, "timeline.json"), "utf8"));
  const script = path.resolve(import.meta.dirname, "../src/spot/spots", `${episode.spot.replace(/-(start|dm)$/, "")}.json`);
  const total = JSON.parse(await fs.readFile(script, "utf8")).scenes.reduce((a, x) => a + x.frames, 0);
  const placed = placeVoice(lines, takes, total);
  const voice = [];
  for (const [i, take] of takes.entries()) {
    if (!/^scene-\d+\.mp3$/.test(take?.file ?? "")) throw httpError(409, "Niepoprawna nazwa nagrania.");
    await checkAudio(path.join(dir, take.file), `Lektor, linia ${i + 1}`);
    // każda linia tak samo głośna, niezależnie od głosu i dostawcy (plik roboczy „_”, nie wraca do Portalu)
    await evenLoudness(path.join(dir, take.file), path.join(dir, `_say-${i}.mp3`));
    voice.push({ ...placed[i], file: `${SELF}/files/episodes/${slug}/_say-${i}.mp3`, words: take.words ?? [] });
  }
  return { ...props, voice };
}

/** Film z lektorem: głos musi pasować do scen i nie może być pusty. */
async function adProps(slug, dir, episode) {
  const timeline = JSON.parse(await fs.readFile(path.join(dir, "timeline.json"), "utf8"));
  if (!Array.isArray(timeline.audio) || timeline.audio.length !== episode.scenes.length)
    throw httpError(409, "Głos nie pasuje do scen – najpierw wygeneruj głos.");
  for (const [i, take] of timeline.audio.entries()) {
    if (!/^scene-\d+\.mp3$/.test(take?.file ?? "")) throw httpError(409, "Niepoprawna nazwa nagrania.");
    await checkAudio(path.join(dir, take.file), `Scena ${i+1}`);
  }
  return { episodeId: slug, timeline: { ...episode, audio: withCaptions(timeline.audio, episode.scenes) }, assetBase: `${SELF}/files/episodes/${slug}/` };
}

async function render(slug) {
  const dir = episodeDir(slug);
  const episode = JSON.parse(await fs.readFile(path.join(dir, "episode.json"), "utf8"));
  // Gotowa reklama (spot): treść i dźwięk są w paczce renderera, z Portalu przychodzi tylko który film i w jakim formacie
  const inputProps = isSpot(episode) ? await spotProps(slug, dir, episode) : await adProps(slug, dir, episode);
  const { selectComposition, renderMedia } = await import("@remotion/renderer");
  const serveUrl = await getBundle();
  const compositionId = compositionOf(episode);
  const composition = await selectComposition({ serveUrl, id: compositionId, inputProps });
  const tmp = path.join(dir, `video.tmp.mp4`);
  const started = Date.now();
  state.rendering = slug;
  state.progress = 0;
  let logged = 0;
  try {
    await renderMedia({
      composition,
      serveUrl,
      codec: "h264",
      // jakość pod Reels/TikTok: klatki prawie bez strat (JPEG 95 zamiast 80 — gradienty i ilustracje bez „schodków”),
      // niższe CRF i wolniejszy, dokładniejszy preset x264 (platformy i tak kompresują ponownie — im lepszy wsad, tym lepiej),
      // kolory BT.709 (bez wyblakłych barw na telefonach). RENDER_PRESET=medium na słabszym komputerze.
      crf: 16,
      x264Preset: X264_PRESET,
      jpegQuality: 95,
      colorSpace: "bt709",
      audioBitrate: "320k",
      outputLocation: tmp,
      inputProps,
      concurrency: CONCURRENCY,
      onProgress: ({ progress }) => {
        const p = Math.round(progress * 100);
        if (p >= logged + 10) { logged = p; log(`render ${slug}: ${p}%`); }
        state.progress = p;
      },
    });
  } finally {
    state.rendering = null;
  }
  try {
    await checkAudio(tmp, "Gotowy film");
    await fs.rename(tmp, path.join(dir, "video.mp4"));
  } catch (error) {
    await fs.rm(tmp, {force:true});
    throw error;
  }
  const seconds = composition.durationInFrames / composition.fps;
  log(`render ${slug} gotowy: ${seconds.toFixed(1)} s filmu w ${((Date.now() - started) / 1000).toFixed(0)} s`);
  // voice: Portal poznaje po tym, że renderer umie lektora w gotowych reklamach (starszy po cichu by go pominął)
  return { durationSeconds: seconds, renderSeconds: (Date.now() - started) / 1000, voice: !isSpot(episode) || (inputProps.voice?.length ?? 0) > 0 };
}


/* ---------------- Klatki kontrolne (dla kontroli jakości przez AI) ---------------- */
const TAIL_MS = 380, OUTRO_HOLD = 45, FPS = 30;
function sceneFrames(audio) {
  let cursor = 0;
  return audio.map((a, i) => {
    const last = a.words?.at(-1)?.endMs ?? a.durationMs;
    let frames = Math.ceil((Math.min(a.durationMs, last + TAIL_MS) / 1000) * FPS);
    if (i === audio.length - 1) frames += OUTRO_HOLD;
    const item = { from: cursor, frames };
    cursor += frames;
    return item;
  });
}

async function stills(slug) {
  const dir = episodeDir(slug);
  const episode = JSON.parse(await fs.readFile(path.join(dir, "episode.json"), "utf8"));
  const timeline = JSON.parse(await fs.readFile(path.join(dir, "timeline.json"), "utf8"));
  const { selectComposition, renderStill } = await import("@remotion/renderer");
  const serveUrl = await getBundle();
  const audio = withCaptions(timeline.audio, episode.scenes);
  const inputProps = { episodeId: slug, timeline: { ...episode, audio }, assetBase: `${SELF}/files/episodes/${slug}/` };
  const id = compositionOf(episode);
  const composition = await selectComposition({ serveUrl, id, inputProps });
  const out = [];
  const tmp = path.join(dir, "_still.jpg");
  for (const [i, s] of sceneFrames(audio).entries()) {
    for (const ratio of [0.35, 0.8]) {
      const frame = Math.min(composition.durationInFrames - 1, s.from + Math.round(s.frames * ratio));
      await renderStill({ composition, serveUrl, inputProps, frame, output: tmp, imageFormat: "jpeg", jpegQuality: 78, scale: 0.5 });
      out.push({ scene: i, ratio, frame, jpeg: (await fs.readFile(tmp)).toString("base64") });
    }
  }
  await fs.rm(tmp, { force: true });
  return { stills: out };
}

/** Grafika posta promocyjnego (Still "Post", PNG 1080×1350) – props od panelu, wynik base64 */
async function post(props) {
  const { selectComposition, renderStill } = await import("@remotion/renderer");
  const serveUrl = await getBundle();
  if (typeof props.screenImage === "string" && /^sources\/[A-Za-z0-9._-]+\/screens\/[A-Za-z0-9._-]+\.png$/.test(props.screenImage))
    props = { ...props, screen: { ...(props.screen ?? {}), image: `${SELF}/files/${props.screenImage}` } };
  const composition = await selectComposition({ serveUrl, id: "Post", inputProps: props });
  const tmp = path.join(DATA, `_post-${Date.now()}.png`);
  try {
    await renderStill({ composition, serveUrl, inputProps: props, frame: 0, output: tmp, imageFormat: "png" });
    return { png: (await fs.readFile(tmp)).toString("base64") };
  } finally {
    await fs.rm(tmp, { force: true });
  }
}

/* ---------------- TTS ---------------- */

async function tts({ slug, voice, credentials, scenes, display }) {
  const dir = episodeDir(slug);
  await fs.mkdir(dir, { recursive: true });
  let previous = [];
  try {
    previous = JSON.parse(await fs.readFile(path.join(dir, "timeline.json"), "utf8")).audio ?? [];
  } catch {}

  const audio = [];
  for (const s of scenes) {
    const file = `scene-${s.index}.mp3`;
    const prev = previous[s.index];
    const exists = await fs.access(path.join(dir, file)).then(() => true, () => false);
    if (!s.regenerate && prev && exists) {
      audio[s.index] = prev;
      continue;
    }
    const pace = { calm: "0.92", normal: "1.00", brisk: "1.10" }[s.pace];
    const sceneVoice = voice.provider?.toLowerCase() === "elevenlabs" && typeof pace === "string"
      ? {...voice, rate: pace} : voice;
    const r = await synthesize(sceneVoice, credentials, s.text);
    await fs.writeFile(path.join(dir, file), r.audio);
    audio[s.index] = { file, durationMs: r.durationMs, words: displayWords(r.words, display) };
    log(`tts ${slug} scena ${s.index}: ${(r.durationMs / 1000).toFixed(1)} s`);
  }
  const ordered = scenes.map((s) => audio[s.index]);
  await fs.writeFile(path.join(dir, "timeline.json"), JSON.stringify({ audio: ordered }, null, 2));
  return { scenes: ordered.map((a) => ({ durationMs: a.durationMs, words: a.words.length })) };
}

/* ---------------- HTTP ---------------- */
const readJson = async (req) => {
  const chunks = [];
  for await (const c of req) chunks.push(c);
  return JSON.parse(Buffer.concat(chunks).toString("utf8") || "{}");
};
const send = (res, status, body, type = "application/json") => {
  res.writeHead(status, { "content-type": type });
  res.end(type === "application/json" ? JSON.stringify(body) : body);
};

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, SELF);
  try {
    if (req.method === "GET" && url.pathname === "/health") return send(res, 200, { ok: true, ...state, commit: COMMIT, api: API });

    if (!authorized(req)) return send(res, 401, { error: "Zły token renderera (RENDERER_TOKEN)." });

    if (url.pathname.startsWith("/files/")) {
      const parts = url.pathname.slice("/files/".length).split("/");
      if (req.method === "GET") return await sendFile(req, res, dataFile(parts));
      if (req.method === "PUT") return send(res, 200, await receiveFile(req, dataFile(parts)));
      if (req.method === "DELETE" && parts[0] === "episodes" && parts.length === 2) {
        await fs.rm(episodeDir(decodeURIComponent(parts[1])), { recursive: true, force: true });
        return send(res, 200, { ok: true });
      }
      if (req.method === "DELETE") {
        await fs.rm(dataFile(parts), { force: true });
        return send(res, 200, { ok: true });
      }
    }

    if (req.method === "POST" && url.pathname === "/list") {
      const { dir } = await readJson(req);
      return send(res, 200, await list(dir));
    }

    if (req.method === "POST" && url.pathname === "/tts") {
      const body = await readJson(req);
      state.voicing++; // głos nie czeka w kolejce renderu (to tylko zapytania do TTS), ale też blokuje podmianę kontenera
      try { return send(res, 200, await tts(body)); } finally { state.voicing--; }
    }

    if (req.method === "POST" && url.pathname === "/preview-voice") {
      const { voice, credentials, text } = await readJson(req);
      const r = await synthesize(voice, credentials, (text ?? "").slice(0, 400));
      return send(res, 200, r.audio, "audio/mpeg");
    }

    if (req.method === "POST" && url.pathname === "/stills") {
      const { slug } = await readJson(req);
      return send(res, 200, await enqueue("stills", () => stills(slug)));
    }

    if (req.method === "POST" && url.pathname === "/post") {
      const { props } = await readJson(req);
      return send(res, 200, await enqueue("post", () => post(props ?? {})));
    }

    if (req.method === "POST" && url.pathname === "/screens") {
      const body = await readJson(req);
      safe(body.dir ?? "");
      const urls = [body.startUrl, body.entries?.trainer, body.entries?.client].filter(Boolean);
      if (!urls.length || !urls.every((u) => /^https?:\/\//.test(u))) throw httpError(400, "Brak adresu wejścia do aplikacji");
      return send(res, 200, await enqueue("screens", () => captureScreens(DATA, body, log)));
    }

    if (req.method === "POST" && url.pathname === "/tip") {
      const body = await readJson(req);
      return send(res, 200, await enqueue("tip", () => captureTip(DATA, body, log)));
    }

    if (req.method === "POST" && url.pathname === "/render") {
      const { slug } = await readJson(req);
      return send(res, 200, await enqueue("render", () => render(slug)));
    }

    send(res, 404, { error: "nie ma takiej ścieżki" });
  } catch (e) {
    log("BŁĄD", url.pathname, e.message);
    if (!res.headersSent) send(res, e.status ?? 500, { error: e.message });
    else res.end();
  }
});

server.requestTimeout = 0; // render trwa kilka minut
server.headersTimeout = 60_000;
server.listen(PORT, () => {
  log(`Renderer nasłuchuje na :${PORT}, dane: ${DATA}`);
  getBundle().catch((e) => log("Bundle nieudany:", e.message));
});
