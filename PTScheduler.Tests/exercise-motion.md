# Hantly exercise player

The Portal viewer uses a locally hosted mesh. Exercise keys match the identifiers in the exercise catalog. Each sampled pose is generated procedurally. No motion capture clips or third-party workout videos are distributed. Muscle highlights are illustrative.

## Rebuilding the athlete

The mesh, targets and skin weights are bundled MakeHuman assets, released under [CC0](https://github.com/makehumancommunity/makehuman/blob/master/LICENSE.md). Source revision [a8bc2d5](https://github.com/makehumancommunity/makehuman/tree/a8bc2d54ff0ac92e78ff71431b1023eda42bf482/makehuman/data).

Place these files from makehuman/data in one working directory and run `node path/to/PTScheduler.Tests/bake-motion.mjs` there with Node 22. Repeat with `--female` using the female targets below. Copy trainer.bin and trainer-f.bin to PTScheduler.Portal/wwwroot/motion.

- 3dobjs/base.obj
- rigs/default_weights.mhw
- targets/macrodetails/caucasian-male-young.target
- targets/macrodetails/universal-male-young-maxmuscle-averageweight.target

- targets/macrodetails/caucasian-female-young.target
- targets/macrodetails/universal-female-young-maxmuscle-averageweight.target

The female mesh blends the muscle target at 34%. Both meshes are registered to shared bind coordinates. At runtime the rig uses model-specific hip and shoulder spacing, grip placement, head offsets and limb widths. The mesh contains eyelids, with separate eye geometry anchored to the head transform.

The rig uses landmarks from rigs/default.mhskel. The baker applies the body targets, discards non-body helper geometry, merges skin influences into fourteen transforms and packs the four strongest per vertex.

The asset baker stores local ambient occlusion in byte 9 of each 18-byte vertex. Both athletes share a mipmapped copy of the portal's hantly-logo-dark.svg. The shader maps the print in bind coordinates, reversing the horizontal axis on the back. A missing image leaves the unprinted shirt usable.

## Rendering

The viewer renders with Three.js (WebGL 2): physically based materials, image-based lighting from RoomEnvironment, soft shadows from the key light, camera-following rim lights, bloom on the muscle glow and a vignette. motion/body.js patches MeshPhysicalMaterial so the GPU skins the baked mesh with the fourteen transforms from skin.js and shades the kit, face and muscle maps in bind coordinates. A shadow-only depth material uses the same skinning. Browsers without WebGL 2 keep the static muscle map.

## Three.js build

motion/three.min.js is a tree-shaken, minified build of three@0.187.0 (MIT licence, notice kept at the end of the file). It exports only what the viewer uses. To rebuild, copy PTScheduler.Tests/three-entry.mjs into an empty working directory, run `npm i three@0.187.0 esbuild@0.25.10` there, then `npx esbuild three-entry.mjs --bundle --format=esm --minify --target=es2020 --legal-comments=eof --outfile=three.min.js` and copy the result to PTScheduler.Portal/wwwroot/motion. Add any new import to three-entry.mjs first.

## Timing references

The preview squat now uses a continuous four-second repetition with a slower descent (2.24 s) and faster return (1.76 s).

- [Push-up protocol](https://pmc.ncbi.nlm.nih.gov/articles/PMC3867095/) and [pronated pull-up protocol](https://www.academia.edu/63349324/Differences_in_muscle_activity_during_the_chin_up_versus_lat_pulldown_exercise_An_electromyographic_study) use two seconds per phase.

These references inform cadence only. The skeleton and poses are not clinically validated. Run `node --test PTScheduler.Tests/exercise-motion.test.mjs` to check animated joint geometry.
