# Logo de A16 Control renderizado en Blender (Cycles).
# Uso: blender.exe -b --factory-startup --python logo.py -- <salida.png> [tam] [muestras]
import bpy, bmesh, math, sys
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = argv[0] if argv else "logo.png"
SIZE = int(argv[1]) if len(argv) > 1 else 1024
SAMPLES = int(argv[2]) if len(argv) > 2 else 256

bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene

def link(ob):
    sc.collection.objects.link(ob)
    return ob

def mesh_obj(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me); bm.free()
    return link(bpy.data.objects.new(name, me))

def node(mat, t):
    return next(n for n in mat.node_tree.nodes if n.type == t)

def principled(name, color, metallic=0.0, rough=0.4, coat=0.0):
    m = bpy.data.materials.new(name); m.use_nodes = True
    b = node(m, "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Metallic"].default_value = metallic
    b.inputs["Roughness"].default_value = rough
    if "Coat Weight" in b.inputs: b.inputs["Coat Weight"].default_value = coat
    return m

# ---------- Baldosa (squircle) ----------
def rounded_rect(w, r, seg=28):
    pts = []
    for cx, cy, a0 in ((w-r, w-r, 0), (-w+r, w-r, 90), (-w+r, -w+r, 180), (w-r, -w+r, 270)):
        for i in range(seg + 1):
            a = math.radians(a0 + 90 * i / seg)
            pts.append((cx + r*math.cos(a), cy + r*math.sin(a)))
    return pts

bm = bmesh.new()
outline = rounded_rect(1.0, 0.44)
vs = [bm.verts.new((x, y, 0)) for x, y in outline]
f = bm.faces.new(vs)
ext = bmesh.ops.extrude_face_region(bm, geom=[f])
for v in [e for e in ext["geom"] if isinstance(e, bmesh.types.BMVert)]:
    v.co.z = 0.28
bm.normal_update()
tile = mesh_obj("Tile", bm)
bev = tile.modifiers.new("bev", "BEVEL"); bev.width = 0.07; bev.segments = 10; bev.limit_method = "ANGLE"
bpy.context.view_layer.objects.active = tile
for p in tile.data.polygons: p.use_smooth = True
tile.modifiers.new("wn", "WEIGHTED_NORMAL")

tm = bpy.data.materials.new("TileMat"); tm.use_nodes = True
nt = tm.node_tree; b = node(tm, "BSDF_PRINCIPLED")
b.inputs["Metallic"].default_value = 0.0
b.inputs["Roughness"].default_value = 0.32
if "Coat Weight" in b.inputs: b.inputs["Coat Weight"].default_value = 0.25
# degradado vertical sutil: grafito arriba más claro
tc = nt.nodes.new("ShaderNodeTexCoord"); sep = nt.nodes.new("ShaderNodeSeparateXYZ")
ramp = nt.nodes.new("ShaderNodeValToRGB")
nt.links.new(tc.outputs["Object"], sep.inputs[0])
mr = nt.nodes.new("ShaderNodeMapRange"); mr.inputs["From Min"].default_value = -1; mr.inputs["From Max"].default_value = 1
nt.links.new(sep.outputs["Y"], mr.inputs["Value"]); nt.links.new(mr.outputs["Result"], ramp.inputs["Fac"])
ramp.color_ramp.elements[0].color = (0.012, 0.014, 0.022, 1)
ramp.color_ramp.elements[1].color = (0.055, 0.06, 0.08, 1)
nt.links.new(ramp.outputs["Color"], b.inputs["Base Color"])
tile.data.materials.append(tm)

TOP = 0.28

# ---------- Hueco circular ----------
bm = bmesh.new()
bmesh.ops.create_cone(bm, cap_ends=True, segments=128, radius1=0.80, radius2=0.80, depth=0.06)
well = mesh_obj("Well", bm); well.location.z = TOP - 0.025
for p in well.data.polygons: p.use_smooth = True
well.data.materials.append(principled("WellMat", (0.004, 0.005, 0.008), 0.0, 0.55))

# ---------- Anillo RGB ----------
bpy.ops.mesh.primitive_torus_add(major_radius=0.80, minor_radius=0.05, major_segments=192, minor_segments=24,
                                 location=(0, 0, TOP + 0.012))
ring = bpy.context.active_object; ring.name = "Ring"
bpy.ops.object.shade_smooth()
rm = bpy.data.materials.new("RingMat"); rm.use_nodes = True
nt = rm.node_tree
for n in list(nt.nodes):
    if n.type != "OUTPUT_MATERIAL": nt.nodes.remove(n)
out = node(rm, "OUTPUT_MATERIAL")
tc = nt.nodes.new("ShaderNodeTexCoord")
grad = nt.nodes.new("ShaderNodeTexGradient"); grad.gradient_type = "RADIAL"
nt.links.new(tc.outputs["Object"], grad.inputs["Vector"])
cr = nt.nodes.new("ShaderNodeValToRGB")
els = cr.color_ramp.elements
stops = [(0.0, (1.0, 0.18, 0.55)), (0.22, (0.62, 0.22, 1.0)), (0.45, (0.10, 0.45, 1.0)),
         (0.66, (0.0, 0.85, 0.95)), (0.84, (0.25, 1.0, 0.45)), (1.0, (1.0, 0.18, 0.55))]
els[0].position, els[0].color = stops[0][0], (*stops[0][1], 1)
els[1].position, els[1].color = stops[-1][0], (*stops[-1][1], 1)
for p, c in stops[1:-1]:
    e = els.new(p); e.color = (*c, 1)
nt.links.new(grad.outputs["Fac"], cr.inputs["Fac"])
em = nt.nodes.new("ShaderNodeEmission"); em.inputs["Strength"].default_value = 1.5
nt.links.new(cr.outputs["Color"], em.inputs["Color"])
nt.links.new(em.outputs[0], out.inputs["Surface"])
ring.data.materials.append(rm)

# resplandor del anillo sobre el hueco (disco emisivo muy tenue)
bm = bmesh.new()
bmesh.ops.create_circle(bm, cap_ends=True, segments=128, radius=0.76)
glow = mesh_obj("Glow", bm); glow.location.z = TOP + 0.0055
gm = bpy.data.materials.new("GlowMat"); gm.use_nodes = True; gm.blend_method = "BLEND" if hasattr(gm, "blend_method") else None
nt = gm.node_tree
for n in list(nt.nodes):
    if n.type != "OUTPUT_MATERIAL": nt.nodes.remove(n)
out = node(gm, "OUTPUT_MATERIAL")
tc = nt.nodes.new("ShaderNodeTexCoord")
g2 = nt.nodes.new("ShaderNodeTexGradient"); g2.gradient_type = "RADIAL"
nt.links.new(tc.outputs["Object"], g2.inputs["Vector"])
cr2 = nt.nodes.new("ShaderNodeValToRGB")
els2 = cr2.color_ramp.elements
els2[0].position, els2[0].color = 0.0, (*stops[0][1], 1)
els2[1].position, els2[1].color = 1.0, (*stops[-1][1], 1)
for p, c in stops[1:-1]:
    e2 = els2.new(p); e2.color = (*c, 1)
nt.links.new(g2.outputs["Fac"], cr2.inputs["Fac"])
vl = nt.nodes.new("ShaderNodeVectorMath"); vl.operation = "LENGTH"
nt.links.new(tc.outputs["Object"], vl.inputs[0])
pw = nt.nodes.new("ShaderNodeMath"); pw.operation = "POWER"; pw.inputs[1].default_value = 5.0
nt.links.new(vl.outputs["Value"], pw.inputs[0])
em2 = nt.nodes.new("ShaderNodeEmission")
mul = nt.nodes.new("ShaderNodeMath"); mul.operation = "MULTIPLY"; mul.inputs[1].default_value = 0.8
nt.links.new(pw.outputs[0], mul.inputs[0]); nt.links.new(mul.outputs[0], em2.inputs["Strength"])
nt.links.new(cr2.outputs["Color"], em2.inputs["Color"])
tr = nt.nodes.new("ShaderNodeBsdfTransparent"); mix = nt.nodes.new("ShaderNodeAddShader")
nt.links.new(tr.outputs[0], mix.inputs[0]); nt.links.new(em2.outputs[0], mix.inputs[1])
nt.links.new(mix.outputs[0], out.inputs["Surface"])
glow.data.materials.append(gm)

# ---------- Ventilador ----------
metal = principled("Blade", (0.86, 0.88, 0.92), 0.75, 0.28)
NB, R0, R1, SWEEP = 11, 0.20, 0.70, math.radians(46)
for k in range(NB):
    base = 2 * math.pi * k / NB
    bm = bmesh.new()
    n = 14
    lead, trail = [], []
    for i in range(n + 1):
        t = i / n
        r = R0 + (R1 - R0) * t
        a = base + SWEEP * (t ** 1.25)
        wdt = math.radians(17) * (0.55 + 0.45 * math.sin(math.pi * min(1, t * 1.1)))  # ancho de la pala
        lead.append((r * math.cos(a), r * math.sin(a)))
        trail.append((r * math.cos(a - wdt), r * math.sin(a - wdt)))
    pts = lead + trail[::-1]
    vs = [bm.verts.new((x, y, 0)) for x, y in pts]
    face = bm.faces.new(vs)
    bmesh.ops.triangulate(bm, faces=[face])
    res = bmesh.ops.extrude_face_region(bm, geom=bm.faces[:])
    for v in [e for e in res["geom"] if isinstance(e, bmesh.types.BMVert)]:
        v.co.z = 0.035
    bm.normal_update()
    ob = mesh_obj(f"Blade{k}", bm)
    ob.location.z = TOP - 0.005
    # inclinación de la pala: gira sobre su eje radial
    mid = base + SWEEP * 0.5
    ob.rotation_mode = "AXIS_ANGLE"
    ob.rotation_axis_angle = (math.radians(14), math.cos(mid), math.sin(mid), 0)
    bv = ob.modifiers.new("b", "BEVEL"); bv.width = 0.008; bv.segments = 3
    for p in ob.data.polygons: p.use_smooth = True
    ob.modifiers.new("wn", "WEIGHTED_NORMAL")
    ob.data.materials.append(metal)

# buje
bm = bmesh.new()
bmesh.ops.create_cone(bm, cap_ends=True, segments=96, radius1=0.22, radius2=0.20, depth=0.09)
hub = mesh_obj("Hub", bm); hub.location.z = TOP + 0.03
bv = hub.modifiers.new("b", "BEVEL"); bv.width = 0.03; bv.segments = 8; bv.limit_method = "ANGLE"
for p in hub.data.polygons: p.use_smooth = True
hub.data.materials.append(principled("HubMat", (0.02, 0.022, 0.03), 0.6, 0.25, 1.0))
# punto de luz en el buje
bpy.ops.mesh.primitive_torus_add(major_radius=0.11, minor_radius=0.012, major_segments=96, minor_segments=12,
                                 location=(0, 0, TOP + 0.077))
dot = bpy.context.active_object; bpy.ops.object.shade_smooth()
dm = bpy.data.materials.new("DotMat"); dm.use_nodes = True
nt = dm.node_tree
for n in list(nt.nodes):
    if n.type != "OUTPUT_MATERIAL": nt.nodes.remove(n)
e = nt.nodes.new("ShaderNodeEmission"); e.inputs["Color"].default_value = (0.75, 0.95, 1.0, 1); e.inputs["Strength"].default_value = 1.6
nt.links.new(e.outputs[0], node(dm, "OUTPUT_MATERIAL").inputs["Surface"])
dot.data.materials.append(dm)

# ---------- Sombra ----------
pass

# ---------- Luces ----------
def area(name, loc, size, power, color=(1, 1, 1)):
    d = bpy.data.lights.new(name, "AREA"); d.size = size; d.energy = power; d.color = color
    o = link(bpy.data.objects.new(name, d)); o.location = loc
    o.rotation_euler = (Vector((0, 0, 0)) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    return o
area("Key", (-2.5, 3.0, 5.0), 3.0, 140)
area("Rim", (3.0, -2.0, 2.0), 2.0, 45, (0.7, 0.8, 1.0))
area("Top", (0, 0, 6), 4.0, 25)

w = bpy.data.worlds.new("W"); sc.world = w; w.use_nodes = True
bg = node(w, "BACKGROUND"); bg.inputs["Color"].default_value = (0.02, 0.022, 0.03, 1); bg.inputs["Strength"].default_value = 0.12
# reflejos: estudio gris claro arriba, oscuro abajo (no se ve: película transparente)
wn = w.node_tree
lp = wn.nodes.new("ShaderNodeLightPath")
sky = wn.nodes.new("ShaderNodeBackground"); sky.inputs["Strength"].default_value = 1.0
gtc = wn.nodes.new("ShaderNodeTexCoord"); gsep = wn.nodes.new("ShaderNodeSeparateXYZ")
wn.links.new(gtc.outputs["Generated"], gsep.inputs[0])
gr = wn.nodes.new("ShaderNodeValToRGB")
gr.color_ramp.elements[0].position = 0.45; gr.color_ramp.elements[0].color = (0.01, 0.01, 0.015, 1)
gr.color_ramp.elements[1].position = 0.8; gr.color_ramp.elements[1].color = (0.35, 0.37, 0.42, 1)
wn.links.new(gsep.outputs["Z"], gr.inputs["Fac"]); wn.links.new(gr.outputs["Color"], sky.inputs["Color"])
wmix = wn.nodes.new("ShaderNodeMixShader")
wn.links.new(lp.outputs["Is Camera Ray"], wmix.inputs[0])
wn.links.new(sky.outputs[0], wmix.inputs[1]); wn.links.new(bg.outputs[0], wmix.inputs[2])
wn.links.new(wmix.outputs[0], next(n for n in wn.nodes if n.type == "OUTPUT_WORLD").inputs["Surface"])

# ---------- Cámara ----------
cd = bpy.data.cameras.new("Cam"); cd.type = "ORTHO"; cd.ortho_scale = 2.34
cam = link(bpy.data.objects.new("Cam", cd)); cam.location = (0, -0.04, 10); sc.camera = cam

# ---------- Render ----------
r = sc.render
r.engine = "CYCLES"
r.resolution_x = r.resolution_y = SIZE; r.resolution_percentage = 100
r.film_transparent = True
r.image_settings.file_format = "PNG"; r.image_settings.color_mode = "RGBA"; r.image_settings.color_depth = "16"
sc.cycles.samples = SAMPLES; sc.cycles.use_denoising = True
sc.view_settings.view_transform = "Standard"
try: sc.view_settings.look = "None"
except TypeError: pass
try:
    prefs = bpy.context.preferences.addons["cycles"].preferences
    prefs.compute_device_type = "OPTIX"; prefs.get_devices()
    for d in prefs.devices: d.use = d.type == "OPTIX"
    sc.cycles.device = "GPU"
except Exception as ex:
    print("GPU no disponible:", ex)
r.filepath = OUT
bpy.ops.render.render(write_still=True)
print("OK", OUT)
