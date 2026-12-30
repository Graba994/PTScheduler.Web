import sys, os; sys.path.insert(0, os.path.dirname(__file__))
from common import *
def build():
    teal = mat('mat', (.012, .30, .27), .72, 0, 0, bump=120, bump_strength=.35); inner = mat('in', (.02, .42, .37), .75, bump=120, bump_strength=.3)
    ball_m = mat('ball', (.93, .90, .84), .38, 0, .35, bump=140, bump_strength=.05); strap = mat('strap', (.80, .62, .42), .7); cork = mat('cork', (.62, .38, .19), .85, bump=60, bump_strength=.5)
    # zwinięta mata: spirala wyciągnięta wzdłuż X
    turns, r0, r1, n, w = 5.2, .10, .56, 420, 2.5; vs, fs = [], []
    th = (r1 - r0) / turns * .80
    for i in range(n + 1):
        u = i / n; a = u * turns * 2 * math.pi; r = r0 + (r1 - r0) * u
        for rr in (r, r + th):
            for x in (-w / 2, w / 2): vs.append((x, math.cos(a) * rr, math.sin(a) * rr))
    for i in range(n):
        k = i * 4; q = k + 4
        fs += [(k, k + 1, q + 1, q), (k + 2, q + 2, q + 3, k + 3), (k, q, q + 2, k + 2), (k + 1, k + 3, q + 3, q + 1)]
    e = n * 4; fs += [(0, 2, 3, 1), (e, e + 1, e + 3, e + 2)]
    me = bpy.data.meshes.new('m'); me.from_pydata(vs, [], fs); me.update(); o = bpy.data.objects.new('mata', me); bpy.context.collection.objects.link(o); give(o, teal)
    bpy.context.view_layer.objects.active = o; o.select_set(True); bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT'); bpy.ops.mesh.normals_make_consistent(inside=False); bpy.ops.object.mode_set(mode='OBJECT')
    try: bpy.ops.object.shade_auto_smooth(angle=math.radians(35))
    except Exception: pass
    straps = []
    for x in (-.62, .62):
        bpy.ops.mesh.primitive_cylinder_add(vertices=128, radius=r1 + th + .015, depth=.13, location=(x, 0, 0), rotation=(0, math.pi / 2, 0)); t = bpy.context.object
        t.modifiers.new('b', 'BEVEL').width = .02; give(t, strap); straps.append(t)
    root = bpy.data.objects.new('root', None); bpy.context.collection.objects.link(root)
    for p in [o] + straps: p.parent = root
    root.location = (-.20, .35, 1.98); root.rotation_euler = (math.radians(24), math.radians(-24), math.radians(-32))
    bpy.ops.mesh.primitive_uv_sphere_add(segments=128, ring_count=96, radius=.80, location=(.82, -.35, .84)); ball = bpy.context.object; give(smooth(ball), ball_m)
    for k in range(-4, 5):   # rowki na piłce
        z = k * .155; r = math.sqrt(max(.01, .80 ** 2 - z * z)); bpy.ops.mesh.primitive_torus_add(major_radius=r, minor_radius=.011, major_segments=128, minor_segments=8, location=(.82, -.35, .84 + z)); t = bpy.context.object; give(smooth(t), ball_m); t.parent = ball; t.matrix_parent_inverse = ball.matrix_world.inverted()
    ball.rotation_euler = (math.radians(12), math.radians(-18), 0)
    bpy.ops.mesh.primitive_cube_add(size=1, location=(-.88, -.52, .46)); bl = bpy.context.object; bl.scale = (1.02, .56, .70); bpy.ops.object.transform_apply(location=False, rotation=False, scale=True); give(smooth(bl, 0, .07, 6), cork); bl.rotation_euler = (math.radians(4), math.radians(9), math.radians(24))
    return root, ball, bl
