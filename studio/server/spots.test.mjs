import { test } from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { execFileSync } from "node:child_process";

const root = path.resolve(import.meta.dirname, "..");
const dir = path.join(root, "src/spot/spots");
const spots = fs.readdirSync(dir).filter((f) => f.endsWith(".json")).map((f) => JSON.parse(fs.readFileSync(path.join(dir, f), "utf8")));

for (const s of spots) {
  test(`${s.id}: dźwięk ma dokładnie długość filmu`, () => {
    const frames = s.scenes.reduce((a, x) => a + x.frames, 0);
    const out = execFileSync("ffprobe", ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path.join(root, `public/spots/audio/${s.id}.mp3`)], { encoding: "utf8" });
    assert.ok(Math.abs(Number(out) - frames / 30) < 0.08, `film ${frames / 30} s, dźwięk ${out.trim()} s — uruchom tools/spot_audio.py ${s.id}`);
  });

  test(`${s.id}: uderzenia i stuknięcia mieszczą się w scenach`, () => {
    for (const x of s.scenes) {
      for (const h of [...(x.hits ?? []), ...(x.taps ?? [])]) assert.ok(h >= 0 && h < x.frames - 6, `${x.kind}: ${h}/${x.frames}`);
      if (x.messages) {
        assert.equal(x.hits.length, x.messages.length, "każda wiadomość ma swoje uderzenie");
        for (const m of x.messages) assert.ok(m.text.length <= 31, `za długa wiadomość: ${m.text}`);
      }
      if (x.kind === "lift") assert.ok(x.launch > x.hits.at(-1) && x.launch < x.frames);
      // hasło: najwyżej dwie linie, każda czytelna na telefonie
      const [plain, hi] = [x.headline.replace(/\*[^*]+\*/g, "").trim(), (x.headline.match(/\*([^*]+)\*/) ?? [])[1] ?? ""];
      assert.ok(plain.length <= 21 && hi.length <= 21, `za długie hasło: ${x.headline}`);
    }
  });
}
