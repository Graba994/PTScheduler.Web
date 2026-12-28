import sys, os; sys.path.insert(0, os.path.dirname(__file__))
from common import *
def bell(m, L=1.0):
    """Hantla z okrągłymi głowicami, leży wzdłuż osi X."""
    parts = []
    def cyl(r, d, x, mt, bev=.05, v=96, sc=1):
        bpy.ops.mesh.primitive_cylinder_add(vertices=v, radius=r, depth=d, location=(x, 0, 0), rotation=(0, math.pi / 2, 0)); o = bpy.context.object; give(smooth(o, 0, bev, 6), mt); parts.append(o); return o
    cyl(.135, 1.5, 0, m['steel'], .01)
    for k in range(-3, 4):   # radełkowany chwyt
        bpy.ops.mesh.primitive_torus_add(major_radius=.14, minor_radius=.02, major_segments=64, minor_segments=10, location=(k * .13, 0, 0), rotation=(0, math.pi / 2, 0)); t = bpy.context.object; give(smooth(t), m['steel']); parts.append(t)
    for s in (-1, 1):
        cyl(.24, .16, s * .62, m['steel'], .03)
        cyl(.66, .52, s * .96, m['rubber'], .10)
        cyl(.68, .13, s * .96, m['color'], .03)
        cyl(.42, .05, s * 1.225, m['color'], .015); cyl(.30, .04, s * 1.25, m['steel'], .012)
        tx = bpy.data.curves.new('t', 'FONT'); tx.body = '16'; tx.size = .30; tx.extrude = .012; tx.align_x = 'CENTER'; tx.align_y = 'CENTER'; tx.materials.append(m['dark'])
        to = bpy.data.objects.new('t', tx); bpy.context.collection.objects.link(to); to.location = (s * 1.275, 0, 0); to.rotation_euler = (math.pi / 2, 0, s * math.pi / 2); parts.append(to)
    root = bpy.data.objects.new('root', None); bpy.context.collection.objects.link(root)
    for p in parts: p.parent = root
    return root
def build():
    m = dict(steel=mat('steel', (.78, .79, .82), .22, 1), rubber=mat('rubber', (.02, .02, .026), .5, 0, .25, bump=80, bump_strength=.12), color=mat('col', (.075, .055, .82), .28, 0, .6), dark=mat('dk', (.02, .02, .05), .5))
    a, b = bell(m), bell(m)
    a.location = (-.28, .55, 1.72); a.rotation_euler = (math.radians(20), math.radians(-34), math.radians(-34))
    b.location = (.30, -.45, .86); b.rotation_euler = (math.radians(-10), math.radians(14), math.radians(-52))
    return a, b
