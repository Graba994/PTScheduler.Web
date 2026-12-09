// Podgląd klatek (lokalnie): node stills-preview.mjs <katalog> <ułamki sceny…> — po jednej klatce z każdej sceny.
import { bundle } from "@remotion/bundler";
import { renderStill, selectComposition } from "@remotion/renderer";
import path from "node:path";
import fs from "node:fs/promises";
const out = process.argv[2];
const at = (process.argv[3] ?? "0.6").split(",").map(Number);
const browserExecutable = process.env.BROWSER;
const serveUrl = await bundle({ entryPoint: path.resolve("src/index.ts") });
const comp = await selectComposition({ serveUrl, id: "Ad", inputProps: { episodeId: "ad-demo" }, browserExecutable });
const tl = JSON.parse(await fs.readFile("public/episodes/ad-demo/timeline.json", "utf8"));
let cursor = 0; const starts = [];
tl.audio.forEach((a, i) => { const last = a.words.at(-1)?.endMs ?? a.durationMs; let fr = Math.ceil(Math.min(a.durationMs, last + 380) / 1000 * 30); if (i === tl.audio.length - 1) fr += 45; starts.push([cursor, fr]); cursor += fr; });
await fs.mkdir(out, { recursive: true });
for (const [i, [from, fr]] of starts.entries())
  for (const a of at) {
    const frame = Math.min(comp.durationInFrames - 1, from + Math.round(fr * a));
    await renderStill({ serveUrl, composition: comp, frame, output: `${out}/s${i}-${Math.round(a * 100)}.jpeg`, imageFormat: "jpeg", jpegQuality: 80, scale: 0.5, inputProps: comp.props, browserExecutable });
  }
console.log("ok", starts.length);
