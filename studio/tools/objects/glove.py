import sys, os; sys.path.insert(0, os.path.dirname(__file__))
from common import *
def blob(parts, voxel=.035, smooth_it=14):
    objs = []
    for loc, sc, rot in parts:
        bpy.ops.mesh.primitive_uv_sphere_add(segments=48, ring_count=32, radius=1, location=loc, rotation=rot); o = bpy.context.object; o.scale = sc; objs.append(o)
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]; bpy.ops.object.join(); o = bpy.context.object
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    r = o.modifiers.new('r', 'REMESH'); r.mode = 'VOXEL'; r.voxel_size = voxel; r.use_smooth_shade = True
    s = o.modifiers.new('s', 'SMOOTH'); s.factor = .8; s.iterations = smooth_it
    return o
def glove(m, side=1):
    """Rękawica stojąca na mankiecie, kciuk po stronie `side`."""
    R = math.radians
    fist = blob([((0, -.02, 1.52), (.78, .66, .62), (0, 0, 0)), ((0, -.16, 1.72), (.70, .60, .44), (R(-14), 0, 0)), ((0, .04, 1.05), (.66, .56, .60), (0, 0, 0)), ((0, .03, .62), (.52, .47, .50), (0, 0, 0))])
    give(fist, m['leather'])
    thumb = blob([((side * .60, -.26, 1.18), (.25, .27, .52), (R(10), R(side * -10), 0)), ((side * .52, -.38, 1.52), (.23, .25, .30), (R(24), R(side * -24), 0)), ((side * .50, -.10, .86), (.26, .28, .34), (0, R(side * 18), 0))], .03, 10)
    give(thumb, m['leather'])
    bpy.ops.mesh.primitive_cylinder_add(vertices=96, radius=.50, depth=.70, location=(0, .03, .12)); cuff = bpy.context.object
    for v in cuff.data.vertices:
        if v.co.z < 0: v.co.x *= 1.10; v.co.y *= 1.10
    cuff.scale = (1.02, .92, 1); give(smooth(cuff, 0, .07, 6), m['white'])
    bpy.ops.mesh.primitive_cylinder_add(vertices=96, radius=.535, depth=.34, location=(0, .03, .16)); st = bpy.context.object; st.scale = (1.03, .94, 1); give(smooth(st, 0, .04, 5), m['black'])
    parts = [fist, thumb, cuff, st]
    for z, r in ((-.235, .555), (.47, .50)):
        bpy.ops.mesh.primitive_torus_add(major_radius=r, minor_radius=.045, major_segments=96, minor_segments=14, location=(0, .03, z)); t = bpy.context.object; t.scale = (1.02, .92, 1); give(smooth(t), m['leather']); parts.append(t)
    # szew na kostkach
    cu = bpy.data.curves.new('s', 'CURVE'); cu.dimensions = '3D'; cu.bevel_depth = .012; sp = cu.splines.new('NURBS'); n = 16; sp.points.add(n - 1)
    for i, p in enumerate(sp.points):
        a = R(-68 + 136 * i / (n - 1)); p.co = (math.sin(a) * .79, -.02 - math.cos(a) * .70, 1.36 + .06 * math.cos(a), 1)
    sp.use_endpoint_u = True; so = bpy.data.objects.new('s', cu); bpy.context.collection.objects.link(so); cu.materials.append(m['dark']); parts.append(so)
    root = bpy.data.objects.new('root', None); bpy.context.collection.objects.link(root)
    for p in parts: p.parent = root
    return root
def build():
    m = dict(leather=mat('leather', (.62, .012, .018), .26, 0, .75, bump=38, bump_strength=.10), white=mat('w', (.86, .84, .82), .5, 0, .2), black=mat('b', (.015, .015, .018), .5, 0, .3), dark=mat('d', (.25, .0, .005), .5))
    a, b = glove(m, 1), glove(m, -1)
    a.location = (-.72, .10, .30); a.rotation_euler = (math.radians(6), math.radians(-17), math.radians(26))
    b.location = (.82, -.22, .12); b.rotation_euler = (math.radians(8), math.radians(19), math.radians(-24)); b.scale = (1.04,) * 3
    return a, b
