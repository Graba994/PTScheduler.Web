import test from "node:test";
import assert from "node:assert/strict";
import {execFileSync} from "node:child_process";
import {mkdtemp, rm} from "node:fs/promises";
import {tmpdir} from "node:os";
import {join} from "node:path";
import {checkAudio} from "./audio-check.mjs";

test("voice, silence and silent video", async () => {
  const dir = await mkdtemp(join(tmpdir(),"hantly-"));
  try {
    const make = (name,src) => {
      const file = join(dir,name);
      execFileSync("ffmpeg",["-loglevel","error","-f","lavfi","-i",src,"-t","0.5",file]);
      return file;
    };
    await checkAudio(make("voice.mp3","sine=frequency=440"),"Test");
    await assert.rejects(checkAudio(make("silent.mp3","anullsrc"),"Test"), /cisza/);
    await assert.rejects(checkAudio(make("video.mp4","color=blue"),"Test"), /audio/);
  } finally { await rm(dir,{recursive:true,force:true}); }
});
