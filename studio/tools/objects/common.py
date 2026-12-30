"""Wspólne dla sprzętu z filmu „Twoja strona może wyglądać tak”: scena, światło studyjne, materiały (Blender/Cycles, przezroczyste tło)."""
import bpy, math
from mathutils import Vector

def reset(px=1000, samples=96, w=None, h=None):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    s.render.engine = 'CYCLES'; s.cycles.device = 'CPU'; s.cycles.samples = samples
    s.cycles.use_denoising = True
    s.render.film_transparent = True
    s.render.resolution_x, s.render.resolution_y = w or px, h or px
    s.render.image_settings.file_format = 'PNG'; s.render.image_settings.color_mode = 'RGBA'
    s.view_settings.view_transform = 'AgX'
    try: s.view_settings.look = 'AgX - Punchy'
    except Exception: pass
    w_ = bpy.data.worlds.new('w'); s.world = w_
    try: w_.use_nodes = True
    except Exception: pass
    bg = w_.node_tree.nodes.get('Background')
    bg.inputs[0].default_value = (.75, .8, 1, 1); bg.inputs[1].default_value = .35
    return s

def area(loc, size, power, color=(1, 1, 1), target=(0, 0, 0)):
    d = bpy.data.lights.new('a', 'AREA'); d.size = size; d.energy = power; d.color = color
    o = bpy.data.objects.new('a', d); bpy.context.collection.objects.link(o); o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler(); return o

def camera(loc, target, lens=70):
    c = bpy.data.cameras.new('c'); c.lens = lens
    o = bpy.data.objects.new('c', c); bpy.context.collection.objects.link(o); o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    bpy.context.scene.camera = o; return o

def studio(accent=(1, 1, 1)):
    area((-3.5, -4, 5), 3.2, 520, (1, .97, .93)); area((4.5, -2, 2.5), 2, 260, (.86, .92, 1))
    area((2.5, 4, 3.5), 2.5, 620, accent); area((-3.5, 3, 1.5), 1.6, 340, accent)

def mat(name, color, rough=.4, metal=0., coat=0., bump=None, bump_strength=.15, sheen=0., mottled=0.):
    m = bpy.data.materials.new(name)
    try: m.use_nodes = True
    except Exception: pass
    nt = m.node_tree; b = nt.nodes['Principled BSDF']
    b.inputs['Base Color'].default_value = (*color, 1); b.inputs['Roughness'].default_value = rough; b.inputs['Metallic'].default_value = metal
    if coat: b.inputs['Coat Weight'].default_value = coat; b.inputs['Coat Roughness'].default_value = .12
    if sheen: b.inputs['Sheen Weight'].default_value = sheen
    if bump or mottled:
        tc = nt.nodes.new('ShaderNodeTexCoord')
        n = nt.nodes.new('ShaderNodeTexNoise'); n.inputs['Scale'].default_value = bump or 6; n.inputs['Detail'].default_value = 6
        nt.links.new(tc.outputs['Object'], n.inputs['Vector'])
        if bump:
            bp = nt.nodes.new('ShaderNodeBump'); bp.inputs['Strength'].default_value = bump_strength; bp.inputs['Distance'].default_value = .02
            nt.links.new(n.outputs[0], bp.inputs['Height']); nt.links.new(bp.outputs['Normal'], b.inputs['Normal'])
    return m

def give(o, m):
    o.data.materials.clear(); o.data.materials.append(m); return o

def smooth(o, sub=0, bevel=0, seg=3):
    if bevel:
        x = o.modifiers.new('b', 'BEVEL'); x.width = bevel; x.segments = seg; x.limit_method = 'ANGLE'
    if sub:
        x = o.modifiers.new('s', 'SUBSURF'); x.levels = x.render_levels = sub
    for p in o.data.polygons: p.use_smooth = True
    return o

def render(path):
    bpy.context.scene.render.filepath = path; bpy.ops.render.render(write_still=True)
