"""Renders the animated smoke and fire sheets (8 x 8 frames) from noise volumes with Cycles.
Run: blender -b --factory-startup -P build_smoke.py -- <Textures folder> smoke|fire"""
import sys, os, math, tempfile
import bpy
import numpy as np

OUT, KIND = sys.argv[sys.argv.index("--") + 1:][:2]
GRID, SIZE = 8, 192
FIRE = KIND == "fire"

bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
sc.render.engine = "CYCLES"
pref = bpy.context.preferences.addons["cycles"].preferences
for kind in ("OPTIX", "CUDA"):
    try:
        pref.compute_device_type = kind
        pref.get_devices()
        for d in pref.devices:
            d.use = d.type == kind
        if any(d.use for d in pref.devices):
            sc.cycles.device = "GPU"
            break
    except TypeError:
        pass
sc.cycles.samples = 28
sc.cycles.use_denoising = True
sc.cycles.volume_bounces = 3
sc.render.film_transparent = True
sc.render.resolution_x = sc.render.resolution_y = SIZE
sc.render.image_settings.file_format = "PNG"
sc.render.image_settings.color_mode = "RGBA"
sc.view_settings.view_transform = "Standard"

cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
cam.data.type, cam.data.ortho_scale = "ORTHO", 1.72
cam.location, cam.rotation_euler = (0, -6, 0), (math.pi / 2, 0, 0)
sc.collection.objects.link(cam); sc.camera = cam
sun = bpy.data.lights.new("Sun", "SUN"); sun.energy, sun.angle = 5.5, .2
so = bpy.data.objects.new("Sun", sun); so.rotation_euler = (math.radians(38), math.radians(20), 0); sc.collection.objects.link(so)
sc.world = bpy.data.worlds.new("W"); sc.world.use_nodes = True
bg = next(n for n in sc.world.node_tree.nodes if n.type == "BACKGROUND")
bg.inputs[0].default_value, bg.inputs[1].default_value = (.75, .85, 1, 1), .55

bpy.ops.mesh.primitive_cube_add(size=2.1)
box = bpy.context.object
mat = bpy.data.materials.new("Vol"); mat.use_nodes = True
nt = mat.node_tree; nt.nodes.clear()


def node(kind, **values):
    n = nt.nodes.new(kind)
    for k, v in values.items():
        setattr(n, k, v)
    return n


def math_node(op, a, b=None, clamp=False):
    n = node("ShaderNodeMath", operation=op, use_clamp=clamp)
    for i, v in enumerate((a, b)):
        if v is None:
            continue
        if isinstance(v, (int, float)):
            n.inputs[i].default_value = v
        else:
            nt.links.new(v, n.inputs[i])
    return n.outputs[0]


geo = node("ShaderNodeNewGeometry")
length = node("ShaderNodeVectorMath", operation="LENGTH"); nt.links.new(geo.outputs["Position"], length.inputs[0])
big = node("ShaderNodeTexNoise", noise_dimensions="4D"); big.inputs["Scale"].default_value = 1.5; big.inputs["Detail"].default_value = 7; big.inputs["Roughness"].default_value = .58
nt.links.new(geo.outputs["Position"], big.inputs["Vector"])
puff = node("ShaderNodeTexVoronoi", voronoi_dimensions="4D", feature="SMOOTH_F1"); puff.inputs["Scale"].default_value = 3.1
nt.links.new(geo.outputs["Position"], puff.inputs["Vector"])
radius = node("ShaderNodeValue"); thin = node("ShaderNodeValue")
# solid where the ball, pushed about by the noise, is still inside its radius
shape = math_node("SUBTRACT", radius.outputs[0], length.outputs["Value"])
shape = math_node("ADD", shape, math_node("MULTIPLY", math_node("SUBTRACT", big.outputs[0], .5), 1.25))
shape = math_node("SUBTRACT", shape, math_node("MULTIPLY", puff.outputs["Distance"], .42))
edge = math_node("MULTIPLY", math_node("SUBTRACT", 1.0, length.outputs["Value"]), 7, True)
dens = math_node("MULTIPLY", math_node("MULTIPLY", shape, 5, True), edge)
dens = math_node("MULTIPLY", dens, thin.outputs[0])
vol = node("ShaderNodeVolumePrincipled")
vol.inputs["Color"].default_value = (.93, .93, .93, 1) if not FIRE else (.12, .10, .09, 1)
vol.inputs["Anisotropy"].default_value = .25
nt.links.new(dens, vol.inputs["Density"])
heat = node("ShaderNodeValue")
if FIRE:
    hot = math_node("MULTIPLY", math_node("SUBTRACT", shape, math_node("SUBTRACT", .62, heat.outputs[0])), 3.2, True)
    ramp = node("ShaderNodeValToRGB"); e = ramp.color_ramp.elements
    e[0].position, e[0].color = 0, (.05, .004, 0, 1)
    e[1].position, e[1].color = 1, (1, .80, .38, 1)
    m = e.new(.35); m.color = (.85, .13, .012, 1)
    m = e.new(.68); m.color = (1, .42, .06, 1)
    nt.links.new(hot, ramp.inputs[0])
    nt.links.new(ramp.outputs[0], vol.inputs["Emission Color"])
    nt.links.new(math_node("MULTIPLY", hot, 30), vol.inputs["Emission Strength"])
nt.links.new(vol.outputs[0], node("ShaderNodeOutputMaterial").inputs["Volume"])
box.data.materials.append(mat)

sheet = np.zeros((GRID * SIZE, GRID * SIZE, 4), np.float32)
tmp = os.path.join(tempfile.mkdtemp(), "f.png")
for i in range(GRID * GRID):
    t = i / (GRID * GRID - 1)
    big.inputs["W"].default_value = t * .85
    puff.inputs["W"].default_value = t * .6
    radius.outputs[0].default_value = .52 + .34 * (1 - (1 - t) ** 2) - .30 * max(0, t - .45) / .55
    thin.outputs[0].default_value = (26 if FIRE else 20) * (1 - t) ** .8 + 1.2
    heat.outputs[0].default_value = .95 - 1.0 * t
    sc.render.filepath = tmp
    bpy.ops.render.render(write_still=True)
    im = bpy.data.images.load(tmp, check_existing=False)
    a = np.array(im.pixels[:], np.float32).reshape(SIZE, SIZE, 4)
    bpy.data.images.remove(im)
    a[..., 3] *= min(1, (1 - t) * 5)
    row, col = GRID - 1 - i // GRID, i % GRID
    sheet[row * SIZE:(row + 1) * SIZE, col * SIZE:(col + 1) * SIZE] = a
# clear pixels keep a neighbour's colour, so mip maps show no dark rims
seen = sheet[..., 3] > .02
sheet[~seen, :3] = sheet[seen, :3].mean(0)
name = "P_Fireball" if FIRE else "P_Smoke"
im = bpy.data.images.new(name, GRID * SIZE, GRID * SIZE, alpha=True)
im.alpha_mode = "STRAIGHT"
im.pixels.foreach_set(sheet.ravel())
im.filepath_raw = os.path.join(OUT, name + ".png"); im.file_format = "PNG"; im.save()
print("SHEET", name, "alpha", float(sheet[..., 3].mean()))
