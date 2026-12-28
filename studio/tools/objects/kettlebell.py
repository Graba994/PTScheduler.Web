import sys, os; sys.path.insert(0, os.path.dirname(__file__))
from common import *
def build():
    iron = mat('iron', (.018, .018, .022), .42, .55, .25, bump=70, bump_strength=.22)
    band = mat('band', (.93, .20, .015), .35, 0, .5)
    # kula ze ściętym spodem
    bpy.ops.mesh.primitive_uv_sphere_add(segments=96, ring_count=64, radius=1, location=(0, 0, .86)); ball = bpy.context.object
    for v in ball.data.vertices:
        if v.co.z < -.86: v.co.z = -.86
        if v.co.z > .5: f = (v.co.z - .5) / .5; v.co.z += .16 * f * f
    give(smooth(ball), iron)
    # uchwyt: rura po łuku zwężonym ku górze
    cu = bpy.data.curves.new('h', 'CURVE'); cu.dimensions = '3D'; cu.bevel_depth = .152; cu.bevel_resolution = 12; cu.resolution_u = 40
    sp = cu.splines.new('BEZIER'); pts = [(-.52, 1.42), (-.66, 2.08), (-.40, 2.52), (.40, 2.52), (.66, 2.08), (.52, 1.42)]
    sp.bezier_points.add(len(pts) - 1)
    for p, (x, z) in zip(sp.bezier_points, pts): p.co = (x, 0, z); p.handle_left_type = p.handle_right_type = 'AUTO'; 
    sp.bezier_points[0].radius = sp.bezier_points[-1].radius = 1.5; sp.bezier_points[1].radius = sp.bezier_points[-2].radius = 1.12
    h = bpy.data.objects.new('h', cu); bpy.context.collection.objects.link(h); cu.materials.append(iron)
    # kolorowy pas i napis z wagą
    bpy.ops.mesh.primitive_torus_add(major_radius=.998, minor_radius=.05, major_segments=128, minor_segments=20, location=(0, 0, .86)); t = bpy.context.object; t.scale = (1, 1, 1.7); give(smooth(t), band)
    tx = bpy.data.curves.new('t', 'FONT'); tx.body = '24'; tx.size = .62; tx.extrude = .02; tx.bevel_depth = .008; tx.align_x = 'CENTER'; tx.align_y = 'CENTER'
    white = mat('white', (.92, .92, .92), .5); tx.materials.append(white)
    to = bpy.data.objects.new('t', tx); bpy.context.collection.objects.link(to); to.location = (0, -.965, 1.18); to.rotation_euler = (math.radians(72), 0, 0)
    root = bpy.data.objects.new('r', None); bpy.context.collection.objects.link(root)
    for o in (ball, h, t, to): o.parent = root
    root.rotation_euler = (0, math.radians(-13), math.radians(-24)); root.location = (0, 0, .12)
    return (root,)
