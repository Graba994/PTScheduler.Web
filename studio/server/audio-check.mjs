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
