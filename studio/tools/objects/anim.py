"""Sprzęt 3D do spotów: obrót na wejściu (22 klatki, 30/s, z rozmyciem ruchu); ostatnia to poza końcowa.

  python3 -m venv .venv && .venv/bin/pip install bpy pillow        # Blender jako moduł Pythona
  .venv/bin/python tools/objects/anim.py kettlebell 600 20 out/kettlebell        # wszystkie klatki
  .venv/bin/python tools/objects/anim.py kettlebell 1000 80 out/kettlebell-end 21 # sama poza końcowa
Przedmioty: kettlebell, glove, bells, mat. Wynik (PNG z przezroczystością) zapisz jako webp: public/spots/props/<przedmiot>/00…20.webp i end.webp.
Modele są nasze, zbudowane w tych plikach — bez cudzych praw.
"""
import sys, os; sys.path.insert(0, os.path.dirname(__file__))
name, px, smp, outdir = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), sys.argv[4]
only = [int(x) for x in sys.argv[5].split(',')] if len(sys.argv) > 5 else None
from common import *
import importlib
N = 22
# przedmiot: (kolor kontry, obrót początkowy X/Y/Z w stopniach, kadr: kamera, cel, ogniskowa, środek obrotu)
SET = {
  'kettlebell': ((1, .5, .16), (35, -70, -260), (0, -9.4, 2.35), (0, 0, 1.38), 92, (0, 0, 1.25)),
  'glove': ((1, .28, .22), (-60, 20, 70), (0, -9.2, 2.2), (0, 0, 1.18), 73, (0, 0, 1.1)),
  'bells': ((.42, .40, 1), (120, -60, -200), (0, -9.4, 2.3), (0, 0, 1.25), 78, (0, 0, 1.25)),
  'mat': ((.45, 1, .85), (-50, 90, -150), (0, -9.4, 2.3), (0, 0, 1.36), 80, (0, 0, 1.3)),
}
acc, rot, cam, tgt, lens, piv = SET[name]
s = reset(px, smp); studio(acc)
mod = importlib.import_module(name); tops = mod.build()
bpy.context.view_layer.update()
p = bpy.data.objects.new('spin', None); bpy.context.collection.objects.link(p); p.location = piv; bpy.context.view_layer.update()
for o in tops:
    mw = o.matrix_world.copy(); o.parent = p; o.matrix_parent_inverse = p.matrix_world.inverted(); o.matrix_world = mw
ease = lambda u: 1 - (1 - u) ** 3.2
for f in range(0, N + 1):
    u = min(1, f / (N - 1)); k = 1 - ease(u)
    p.rotation_euler = [math.radians(a * k) for a in rot]; p.keyframe_insert('rotation_euler', frame=f + 1)
s.render.use_motion_blur = True; s.render.motion_blur_shutter = .45
camera(cam, tgt, lens)
os.makedirs(outdir, exist_ok=True)
for f in (only or range(N)):
    s.frame_set(f + 1); render(os.path.join(outdir, f'{f:02d}.png'))
