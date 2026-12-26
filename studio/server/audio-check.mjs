import {execFile} from "node:child_process";
import {promisify} from "node:util";

const run = promisify(execFile);

// Decode the actual stream. A soundtrack can mask a missing voice, so
// check the individual takes as well as the final muxed file.
export async function checkAudio(file, label) {
  let log;
  try {
    ({stderr: log} = await run("ffmpeg", ["-nostdin", "-hide_banner", "-nostats", "-xerror",
      "-i", file, "-map", "0:a:0", "-af", "volumedetect", "-f", "null", "-"],
      {timeout: 90000, maxBuffer: 1024 * 1024}));
  } catch (error) {
    if (error.code === "ENOENT") throw new Error("Brak FFmpeg. Zaktualizuj kontener renderera.");
    throw new Error(label + " — nie można odczytać ścieżki audio.");
  }
  const peak = Number(log.match(/max_volume:\s*(-?[\d.]+) dB/)?.[1]);
  if (!Number.isFinite(peak) || peak < -50)
    throw new Error(label + " — cisza lub zbyt cichy dźwięk. Sprawdź nagranie.");
}

/** Wyrównanie głośności mowy do −16 LUFS (szczyt najwyżej −1,5 dB), żeby lektor był wyraźny nad muzyką. */
export async function evenLoudness(from, to, target = -16) {
  const {stderr: log} = await run("ffmpeg", ["-nostdin", "-hide_banner", "-nostats", "-i", from, "-af", "ebur128", "-f", "null", "-"],
    {timeout: 90000, maxBuffer: 4 * 1024 * 1024});
  const lufs = Number([...log.matchAll(/I:\s+(-?[\d.]+) LUFS/g)].at(-1)?.[1]);
  const gain = Number.isFinite(lufs) && lufs > -60 ? Math.max(-12, Math.min(18, target - lufs)) : 0;
  await run("ffmpeg", ["-nostdin", "-y", "-hide_banner", "-loglevel", "error", "-i", from,
    "-af", `volume=${gain.toFixed(2)}dB,alimiter=limit=0.84:level=false:attack=2:release=40`, "-ar", "48000", "-b:a", "192k", to], {timeout: 90000});
  return gain;
}
