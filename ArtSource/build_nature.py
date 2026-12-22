"""Turns Poly Haven (CC0) scans into game-sized scenery with LODs, and grows trees from pictures of their branches.
Run: blender -b --factory-startup --disable-autoexec -P build_nature.py -- <Models folder> <Textures folder> [names]
RR_PH must point at the downloaded Poly Haven folder (model/<id>, tex/<id>).

Every model is <Name>_LOD0.. in one file, so Unity builds the LOD group itself. Textures are N_<set>.jpg/png, _N and _M."""
import sys, os, math, glob, random
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
import numpy as np
from mathutils import Vector, Matrix
from rrmesh import U, export, tris
import bake

ARGS = sys.argv[sys.argv.index("--") + 1:]
OUT, TEX, ONLY = ARGS[0], ARGS[1], ARGS[2:]
PH = os.environ["RR_PH"]


# ---------------------------------------------------------------- textures
def pixels(path):
    im = bpy.data.images.load(path, check_existing=True)
    if path.endswith(".exr"):
        im.colorspace_settings.name = "Non-Color"
    w, h = im.size; a = np.empty(w * h * 4, np.float32); im.pixels.foreach_get(a)
    return a.reshape(h, w, 4)


def half(a, size):
    while a.shape[0] > size:
        a = (a[::2, ::2] + a[1::2, ::2] + a[::2, 1::2] + a[1::2, 1::2]) / 4
    return a


def save(a, name, srgb):
    alpha = a.shape[2] == 4 and float(a[..., 3].min()) < .999
    ext = "png" if alpha else "jpg"
    im = bpy.data.images.new(name, a.shape[1], a.shape[0], alpha=alpha)
    im.colorspace_settings.name = "sRGB" if srgb else "Non-Color"; im.alpha_mode = "CHANNEL_PACKED"
    if a.shape[2] == 3:
        a = np.dstack([a, np.ones(a.shape[:2], np.float32)])
    im.pixels.foreach_set(np.clip(a, 0, 1).astype(np.float32).ravel())
    im.filepath_raw = os.path.join(TEX, f"{name}.{ext}"); im.file_format = "PNG" if alpha else "JPEG"
    im.save(quality=93) if not alpha else im.save()


def find(folder, *keys):
    for k in keys:
        for f in sorted(glob.glob(os.path.join(folder, "**", "*.*"), recursive=True)):
            if k in os.path.basename(f) and not f.endswith(".fbx"):
                return f
    return None


def bleed(a, times=24):
    """Pushes colour into the see-through parts so edges do not turn dark in the distance."""
    rgb, m = a[..., :3] * (a[..., 3:] > .4), (a[..., 3:] > .4).astype(np.float32)
    for _ in range(times):
        s = sum(np.roll(rgb, d, x) for d, x in ((1, 0), (-1, 0), (1, 1), (-1, 1))); n = sum(np.roll(m, d, x) for d, x in ((1, 0), (-1, 0), (1, 1), (-1, 1)))
        new = (m == 0) & (n > 0); rgb = np.where(new, s / np.maximum(n, 1), rgb); m = np.where(new, 1, m)
    mean = (rgb * m).sum((0, 1)) / max(m.sum(), 1)
    a[..., :3] = np.where(m > 0, rgb, mean)
    return a


def textures(name, mid, part="", size=1024, cut=False, kind="model"):
    d = os.path.join(PH, kind, mid); k = lambda *s: find(d, *[part + x for x in s])
    a = half(pixels(k("diff_1k", "Diffuse")), size).copy()
    if cut:
        al = half(pixels(k("alpha_1k")), size); a[..., 3] = al[..., 0]; a = bleed(a)
    else:
        a = a[..., :3]
    save(a, "N_" + name, True)
    save(half(pixels(k("nor_gl")), size)[..., :3], f"N_{name}_N", False)
    if kind == "tex":
        q = half(pixels(k("arm")), 512); ao, r, m = q[..., 0], q[..., 1], q[..., 2]
    else:
        r = half(pixels(k("rough")), 512)[..., 0]; f = k("metal"); m = half(pixels(f), 512)[..., 0] if f else np.zeros_like(r); ao = np.ones_like(r)
    save(np.dstack([m, ao, np.zeros_like(r), np.minimum(1 - r, .985)]), f"N_{name}_M", False)


def material(name):
    return bpy.data.materials.get("RR_N_" + name) or bpy.data.materials.new("RR_N_" + name)


# ---------------------------------------------------------------- scans
def scan(mid, *names):
    before = set(bpy.data.objects); f = glob.glob(os.path.join(PH, "model", mid, "**", "*.fbx"), recursive=True)[0]
    bpy.ops.import_scene.fbx(filepath=f); bpy.context.view_layer.update()
    got = [o for o in bpy.data.objects if o not in before and o.type == "MESH"]; keep = []
    for o in got:
        me = o.data.copy(); me.transform(o.matrix_world); o.parent = None; o.data = me; o.matrix_world = Matrix()
    for o in list(bpy.data.objects):
        if o not in before and not (o.type == "MESH" and (not names or o.name in names)):
            bpy.data.objects.remove(o)
        elif o not in before:
            keep.append(o)
    return sorted(keep, key=lambda o: names.index(o.name) if names else 0)


def join(objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    return objs[0]


def seat(o, scale=1.0, sink=0.0, about=None):
    P = np.array([v.co for v in o.data.vertices]); lo, hi = P.min(0), P.max(0)
    o.data.transform(Matrix.Scale(scale, 4) @ Matrix.Translation((-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, -lo[2] - sink * (hi[2] - lo[2]))))


def thin(o, count):
    n = sum(len(p.vertices) - 2 for p in o.data.polygons)
    if n > count:
        m = o.modifiers.new("d", "DECIMATE"); m.ratio = count / n; m.use_collapse_triangulate = True
        dg = bpy.context.evaluated_depsgraph_get(); dg.update(); me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
        o.modifiers.clear(); o.data = me
    return o


def clone(o):
    c = o.copy(); c.data = o.data.copy(); bpy.context.scene.collection.objects.link(c); return c


def one_material(o, name):
    o.data.materials.clear(); o.data.materials.append(material(name))
    o.data.polygons.foreach_set("material_index", [0] * len(o.data.polygons))


def solid(name, o, mat, counts):
    """Exports a scan as LODs with the given triangle counts."""
    one_material(o, mat); objs = []
    for i, c in enumerate(counts):
        q = thin(clone(o), c); q.name = f"{name}_LOD{i}"; q.data.name = q.name
        q.data.polygons.foreach_set("use_smooth", [True] * len(q.data.polygons)); objs.append(q)
    finish(name, objs); bpy.data.objects.remove(o)


def finish(name, objs):
    export(os.path.join(OUT, name + ".fbx"), objs); print("NATURE", name, [tris([o]) for o in objs], flush=True)
    for o in objs:
        bpy.data.objects.remove(o)


# ---------------------------------------------------------------- pictures of plants
def flat_material(src_mat, diff, alpha, extra=None):
    m = src_mat; m.use_nodes = True; nt = m.node_tree; nt.nodes.clear(); g = bake.Graph(nt)
    c = g.node("ShaderNodeTexImage", image=bpy.data.images.load(diff, check_existing=True)); em = g.node("ShaderNodeEmission"); g.put(em.inputs[0], c.outputs[0])
    out = g.node("ShaderNodeOutputMaterial"); s = em.outputs[0]
    if alpha:
        a = g.node("ShaderNodeTexImage", image=bpy.data.images.load(alpha, check_existing=True)); a.image.colorspace_settings.name = "Non-Color"
        mx = g.node("ShaderNodeMixShader"); g.put(mx.inputs[0], a.outputs[0]); g.put(mx.inputs[1], g.node("ShaderNodeBsdfTransparent").outputs[0]); g.put(mx.inputs[2], s); s = mx.outputs[0]
    g.put(out.inputs[0], s)


def picture(objs, name, px, view=(0, -1, 0), frame=None, gain=1.0, snow=False):
    """Orthographic colour picture with alpha. Returns its size in metres (width, bottom, top)."""
    sc = bpy.context.scene; bake.gpu(64); sc.cycles.transparent_max_bounces = 64
    P = np.concatenate([np.array([o.matrix_world @ v.co for v in o.data.vertices]) for o in objs])
    side = Vector(view).cross(Vector((0, 0, 1))).normalized(); s = P @ np.array(side)
    w = max(abs(s.min()), abs(s.max())) * 2.04; lo, hi = (P[:, 2].min(), P[:, 2].max()) if frame is None else frame
    size = max(w, hi - lo)
    cam = bpy.data.objects.new("c", bpy.data.cameras.new("c")); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.type = "ORTHO"; cam.data.ortho_scale = size; cam.data.clip_end = 200
    cam.location = Vector((0, 0, (lo + hi) / 2)) + Vector(view) * 60; cam.rotation_euler = (-Vector(view)).to_track_quat("-Z", "Y").to_euler()
    for o in bpy.data.objects:
        o.hide_render = o not in objs and o is not cam
    sc.render.film_transparent = True; sc.view_settings.view_transform = "Standard"; sc.render.image_settings.file_format = "PNG"; sc.render.image_settings.color_mode = "RGBA"
    sc.render.resolution_x, sc.render.resolution_y = int(px * w / size) // 4 * 4, int(px * (hi - lo) / size) // 4 * 4
    tmp = os.path.join(bpy.app.tempdir, name + "_t.png"); sc.render.filepath = tmp; bpy.ops.render.render(write_still=True); bpy.data.objects.remove(cam)
    im = bpy.data.images.load(tmp); a = np.empty(im.size[0] * im.size[1] * 4, np.float32); im.pixels.foreach_get(a); a = a.reshape(im.size[1], im.size[0], 4)
    a[..., :3] *= gain
    a = bleed(a)
    save(a, "N_" + name, True)
    if snow:
        rs = np.random.RandomState(4); n = rs.rand(a.shape[0] // 6 + 1, a.shape[1] // 6 + 1).repeat(6, 0).repeat(6, 1)[:a.shape[0], :a.shape[1]]
        for _ in range(3):
            n = (n + np.roll(n, 2, 0) + np.roll(n, 2, 1) + np.roll(n, -2, 1)) / 4
        lum = a[..., :3].mean(2); k = np.clip((n - .40) * 5 + (lum / max(lum[a[..., 3] > .5].mean(), .01) - 1) * .8, 0, 1)[..., None] * .9
        b = a.copy(); b[..., :3] = b[..., :3] * (1 - k) + np.array([.86, .90, .96]) * k; save(b, f"N_{name}_Snow", True)
    return w, lo, hi


class Leafy:
    """Collects quads and tubes with their own normals."""

    def __init__(self):
        self.v, self.f, self.uv, self.n, self.m = [], [], [], [], []

    def quad(self, pts, uvs, normals, mat):
        i = len(self.v); self.v += pts; self.n += normals; self.f.append((i, i + 1, i + 2, i + 3)); self.uv += uvs; self.m.append(mat)

    def card(self, base, along, across, length, width, bend, mat, centre, segs=2, u=(0, 1), v=(0, 1)):
        """A picture standing on `base`, curving by `bend` (metres of drop at the tip)."""
        for k in range(segs):
            q = []
            for t, s in ((k / segs, -.5), (k / segs, .5), ((k + 1) / segs, .5), ((k + 1) / segs, -.5)):
                q.append((base + along * length * t + across * width * s + Vector((0, 0, -bend * t * t)), (u[0] + (u[1] - u[0]) * (s + .5), v[0] + (v[1] - v[0]) * t)))
            self.quad([p for p, _ in q], [w for _, w in q], [((p - centre).normalized() + Vector((0, 0, .35))).normalized() for p, _ in q], mat)

    def tube(self, pts, radii, mat, seg=8, tile=1.0):
        rings = []; along = 0
        for i, p in enumerate(pts):
            d = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized(); a = Vector((1, 0, 0)) if abs(d.x) < .8 else Vector((0, 1, 0)); a = (a - d * a.dot(d)).normalized(); b = d.cross(a)
            along += (p - pts[i - 1]).length if i else 0
            rings.append(([(p + (a * math.cos(2 * math.pi * k / seg) + b * math.sin(2 * math.pi * k / seg)) * radii[i], (a * math.cos(2 * math.pi * k / seg) + b * math.sin(2 * math.pi * k / seg))) for k in range(seg + 1)], along))
        turns = max(1, round(2 * math.pi * radii[0] / tile))
        for (r0, l0), (r1, l1) in zip(rings, rings[1:]):
            for k in range(seg):
                q = (r0[k], r0[k + 1], r1[k + 1], r1[k]); self.quad([x[0] for x in q], [(k / seg * turns, l0 / tile), ((k + 1) / seg * turns, l0 / tile), ((k + 1) / seg * turns, l1 / tile), (k / seg * turns, l1 / tile)], [x[1] for x in q], mat)

    def build(self, name, mats):
        me = bpy.data.meshes.new(name); me.from_pydata([tuple(p) for p in self.v], [], self.f); uv = me.uv_layers.new(name="UVMap")
        uv.data.foreach_set("uv", [c for w in self.uv for c in w])
        for m in mats:
            me.materials.append(material(m))
        me.polygons.foreach_set("material_index", self.m); me.polygons.foreach_set("use_smooth", [True] * len(self.f)); me.update()
        me.normals_split_custom_set_from_vertices([tuple(n) for n in self.n])
        o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o); return o


def far_view(name, src, h):
    """The last LOD: crossed pictures of the finished tree."""
    pics = [(m, find(TEX, f"N_{m}.")) for m in [q.name.replace("RR_N_", "") for q in src.data.materials]]
    for (m, f), slot in zip(pics, range(len(pics))):
        t = bpy.data.materials.new("tmp"); flat_material(t, f, None); src.data.materials[slot] = t
        if f.endswith(".png"):
            g = bake.Graph(t.node_tree); im = next(n for n in t.node_tree.nodes if n.type == "TEX_IMAGE"); em = next(n for n in t.node_tree.nodes if n.type == "EMISSION"); out = next(n for n in t.node_tree.nodes if n.type == "OUTPUT_MATERIAL")
            hard = g.math("GREATER_THAN", im.outputs[1], .4); mx = g.node("ShaderNodeMixShader"); g.put(mx.inputs[0], hard); g.put(mx.inputs[1], g.node("ShaderNodeBsdfTransparent").outputs[0]); g.put(mx.inputs[2], em.outputs[0]); g.put(out.inputs[0], mx.outputs[0])
    w, lo, hi = picture([src], name + "Far", 512, frame=(0, h), gain=.92, snow=name.startswith("Pine"))
    for (m, _), slot in zip(pics, range(len(pics))):
        src.data.materials[slot] = material(m)
    L = Leafy()
    for k in range(3):
        a = math.pi * k / 3; L.card(Vector((0, 0, 0)), Vector((0, 0, 1)), Vector((math.cos(a), math.sin(a), 0)), h, w, 0, 0, Vector((0, 0, h * .35)), 1)
    return L.build("far", [name + "Far"])


def conifer(name, seed, h, leaf, ratio):
    """Whorls of branch pictures round a trunk."""
    lods = []
    for lod in range(2):
        r = random.Random(seed); L = Leafy(); n = 7
        lean = [Vector((r.uniform(-.03, .03) * h * (i / n) ** 2, r.uniform(-.03, .03) * h * (i / n) ** 2, h * i / n * .98 - .4)) for i in range(n + 1)]
        L.tube(lean, [max(.022, h * .0165 * (1 - i / n) ** .85) for i in range(n + 1)], 0, 9 if lod == 0 else 5, 1.0)
        y = h * .10
        while y < h * .97:
            t = y / h; reach = h * (.055 + .235 * (1 - t) ** .8) * (min(1, .45 + t * 4)); k = 6 if t < .8 else 4
            c = lean[0].lerp(lean[-1], (y + .4) / (h * .98 + .4)); c.z = y; off = r.uniform(0, 6.28)
            for i in range(k):
                a = off + 2 * math.pi * i / k + r.uniform(-.3, .3); tilt = math.radians(-8 + 62 * t ** 2.2 + r.uniform(-9, 9)); ln = reach * r.uniform(.8, 1.15); skip = lod and i % 2
                d = Vector((math.cos(a) * math.cos(tilt), math.sin(a) * math.cos(tilt), math.sin(tilt))); side = Vector((-math.sin(a), math.cos(a), 0))
                if skip:
                    continue
                wide = ln * ratio * (1.15 if lod == 0 else 1.9); mid = Vector((c.x, c.y, y - ln * .7))
                L.card(c, d, side, ln, wide, ln * .20, 1, mid)
                if lod == 0:
                    L.card(c, d, (side * .55 + d.cross(side) * .85).normalized(), ln * .95, wide * .85, ln * .20, 1, mid)
            y += h * (.040 if t < .8 else .030) * r.uniform(.85, 1.15)
        if lod == 0:
            top = Vector((lean[-1].x, lean[-1].y, h * .93))
            for a in (0, 1.57):
                L.card(top, Vector((0, 0, 1)), Vector((math.cos(a), math.sin(a), 0)), h * .10, h * .045, 0, 1, top - Vector((0, 0, 1)), 1)
        lods.append(L.build(f"{name}_LOD{lod}", ["PineBark", leaf]))
    f = far_view(name, lods[0], h); f.name = f"{name}_LOD2"
    finish(name, lods + [f])


def branches(L, r, a, d, length, rad, depth, ends, seg, wild=.55, up=.12, mat=0):
    pts, radii = [a], [rad]
    for i in range(4):
        d = (d + Vector((r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-.6, .8) + up)) * .16).normalized(); a = a + d * length / 4; pts.append(a); radii.append(rad * (1 - .11 * (i + 1)))
    if len(pts) > 1:
        L.tube(pts, radii, mat, max(4, seg), 1.0)
    if depth == 0:
        ends.append((a, d)); return
    for k in range(3 if depth > 2 else 2):
        nd = (d * .75 + Vector((r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-.25, .7))) * wild * 1.5).normalized()
        branches(L, r, pts[-1] if k < 2 else pts[2], nd, length * r.uniform(.62, .84), rad * .55 * r.uniform(.8, 1.05), depth - 1, ends, seg - 1, wild, up, mat)


def broadleaf(name, seed, ratio):
    lods = []
    for lod in range(2):
        r = random.Random(seed); L = Leafy(); ends = []
        branches(L, r, Vector((0, 0, -.35)), Vector((.05, .02, 1)).normalized(), 2.7, .27, 4, ends, 9 if lod == 0 else 5, .62, .22)
        cz = Vector((0, 0, 4.6)); q = random.Random(seed + 1)
        for i, (p, d) in enumerate(ends):
            if lod and i % 2:
                continue
            for k in range(3 if lod == 0 else 2):
                o = p + Vector((q.uniform(-.7, .7), q.uniform(-.7, .7), q.uniform(-.7, .3))); out = ((o - cz).normalized() + Vector((0, 0, .45))).normalized(); a = q.uniform(0, 6.28); sd = out.orthogonal().normalized(); sd = Matrix.Rotation(a, 3, out) @ sd
                s = q.uniform(1.35, 2.0) * (1 if lod == 0 else 1.4); base = o - out * s * .45
                L.card(base, out, sd, s, s * ratio, .15, 1, cz, 1)
                if lod == 0:
                    L.card(base, out, out.cross(sd), s, s * ratio, .15, 1, cz, 1)
        lods.append(L.build(f"{name}_LOD{lod}", ["Bark", "Leaves"]))
    h = max((v.co.z for v in lods[0].data.vertices)); f = far_view(name, lods[0], h); f.name = f"{name}_LOD2"
    finish(name, lods + [f])


def dead_tree(name, seed):
    lods = []
    for lod in range(2):
        r = random.Random(seed); L = Leafy(); L_ends = []
        branches(L, r, Vector((0, 0, -.25)), Vector((.08, .05, 1)).normalized(), 1.9, .17, 4 if lod == 0 else 4, L_ends, 9 if lod == 0 else 4, .62, .06)
        if lod == 0:
            for p, d in L_ends:             # twigs
                for _ in range(2):
                    e = p + (d + Vector((r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-.4, .8)))).normalized() * r.uniform(.25, .5); L.tube([p, e], [.010, .002], 0, 3)
        lods.append(L.build(f"{name}_LOD{lod}", ["Bark"]))
    finish(name, lods)


def plant(name, objs, mat, scale, px, mid):
    """A scanned plant up close, crossed pictures of it further away."""
    d = os.path.join(PH, "model", mid); o = join(objs); seat(o, scale)
    P = np.array([v.co for v in o.data.vertices]); h = P[:, 2].max()
    t = bpy.data.materials.new("t"); flat_material(t, find(d, "diff_1k"), find(d, "alpha_1k")); o.data.materials.clear(); o.data.materials.append(t); o.data.polygons.foreach_set("material_index", [0] * len(o.data.polygons))
    w, lo, hi = picture([o], name + "Far", px, frame=(0, h))
    one_material(o, mat); o.name = name + "_LOD0"; o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
    # soft light: plants shade like a rounded clump, not like single leaves
    c = Vector((0, 0, -h * .4)); me = o.data
    me.normals_split_custom_set_from_vertices([tuple(((v.co - c).normalized() * .8 + v.normal * .35).normalized()) for v in me.vertices])
    L = Leafy()
    for k in range(3):
        a = math.pi * k / 3 + .3; L.card(Vector((0, 0, 0)), Vector((0, 0, 1)), Vector((math.cos(a), math.sin(a), 0)), h, w, 0, 0, c, 1)
    f = L.build(name + "_LOD1", [name + "Far"]); finish(name, [o, f])


# ---------------------------------------------------------------- the list
def rocks():
    for name, mid, tex, wide, sink in (("Rock_A", "namaqualand_boulder_03", "Boulder3", 2.2, .10), ("Rock_B", "namaqualand_boulder_06", "Boulder6", 1.75, .10), ("Rock_C", "namaqualand_boulder_02", "Boulder2", 3.1, .12), ("Rock_D", "boulder_01", "Boulder1", 1.9, .10)):
        o = scan(mid)
        for q in o[1:]:
            bpy.data.objects.remove(q)
        o = o[0]; textures(tex, mid); seat(o, wide / max(o.dimensions[:2]), sink); solid(name, o, tex, (3200, 900, 220))
    textures("Moss", "rock_moss_set_01")
    for name, k in (("Rock_E", 1), ("Rock_F", 3), ("Rock_G", 4), ("Rock_H", 5)):
        o = scan("rock_moss_set_01", f"rock_moss_set_01_rock0{k}")[0]; seat(o, 2.3 / max(o.dimensions[:2]), .08); solid(name, o, "Moss", (3000, 800, 220))


def trees():
    textures("PineBark", "pine_bark", kind="tex"); textures("Bark", "bark_brown_02", kind="tex")
    for leaf, mid, obj, trunk, twig in (("Fir", "fir_sapling", "fir_sapling_a", "branches_", "twigs_"), ("Pine", "pine_sapling_small", "pine_sapling_small_a", "bark_", "twig_")):
        o = scan(mid, obj)[0]; d = os.path.join(PH, "model", mid); seat(o)
        for m in {s.material for s in o.material_slots}:
            t = twig if "twig" in m.name.lower() else trunk
            flat_material(m, find(d, t + "diff"), find(d, t + "alpha"))
        w, lo, hi = picture([o], leaf, 1024, gain=1.05, snow=True); bpy.data.objects.remove(o); print("CARD", leaf, w, hi - lo)
        conifer("Pine_A" if leaf == "Fir" else "Pine_B", 5 if leaf == "Fir" else 8, 11.0 if leaf == "Fir" else 7.6, leaf, w / (hi - lo))
    o = scan("searsia_lucida", "searsia_lucida_b_LOD0")[0]; d = os.path.join(PH, "model", "searsia_lucida"); seat(o)
    for m in {s.material for s in o.material_slots}:
        flat_material(m, find(d, "diff_1k"), find(d, "alpha_1k"))
    w, lo, hi = picture([o], "Leaves", 1024); bpy.data.objects.remove(o)
    broadleaf("BroadTree", 21, w / (hi - lo)); dead_tree("DeadTree", 11)


def plants():
    textures("Bush", "wild_rooibos_bush", cut=True); plant("DryBush", scan("wild_rooibos_bush", "wild_rooibos_bush_b"), "Bush", 1.7, 512, "wild_rooibos_bush")
    textures("FernLeaf", "fern_02", cut=True); plant("Fern", scan("fern_02", "fern_02_b"), "FernLeaf", 1.7, 512, "fern_02")
    textures("Grass", "grass_medium_01", cut=True); g = scan("grass_medium_01", "grass_medium_01_mid_a_LOD0", "grass_medium_01_mid_b_LOD0", "grass_medium_01_mid_c_LOD0")
    for o, p in zip(g, ((0, 0), (.11, .06), (-.08, .10))):
        seat(o); o.data.transform(Matrix.Translation((*p, 0)))
    plant("GrassTuft", g, "Grass", 2.6, 512, "grass_medium_01")
    textures("Shrub", "shrub_02", cut=True); plant("Shrub", scan("shrub_02", "shrub_02_b_LOD0"), "Shrub", 1.25, 512, "shrub_02")


def cover():
    """Small stuff strewn over the terrain, drawn in the thousands."""
    r = random.Random(9); im = bpy.data.images.load(find(TEX, "N_GrassTuftFar.")); asp = im.size[0] / im.size[1]; L = Leafy()
    for i in range(6):
        a, q = r.uniform(0, 6.28), .75 * math.sqrt(r.random()); o = Vector((math.cos(a) * q, math.sin(a) * q, -.03)); h = r.uniform(.26, .46)
        for k in range(2):
            b = a + k * 1.6; L.card(o, Vector((r.uniform(-.2, .2), r.uniform(-.2, .2), 1)).normalized(), Vector((math.cos(b), math.sin(b), 0)), h, h * asp, 0, 0, Vector((0, 0, -2)), 1)
    finish("GrassCover", [L.build("GrassCover", ["GrassTuftFar"])])
    src = scan("boulder_01", "boulder_01_LOD3")[0]; seat(src); one_material(src, "Boulder1"); src = thin(src, 44); all_ = []
    for i in range(7):
        a, q, k = r.uniform(0, 6.28), .9 * math.sqrt(r.random()), r.uniform(.05, .17); c = clone(src)
        c.data.transform(Matrix.Translation((math.cos(a) * q, math.sin(a) * q, -.02)) @ Matrix.Rotation(r.uniform(0, 6.28), 4, "Z") @ Matrix.Rotation(r.uniform(-.5, .5), 4, "X") @ Matrix.Scale(k, 4)); all_.append(c)
    bpy.data.objects.remove(src); o = join(all_); o.name = "PebbleCover"; o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons)); finish("PebbleCover", [o])


def objects():
    textures("Barrel", "barrel_03"); o = scan("barrel_03")[0]; seat(o); solid("Barrel", o, "Barrel", (1600, 420))
    textures("Barrier", "concrete_road_barrier_02"); o = scan("concrete_road_barrier_02", "concrete_road_barrier_02_LOD2")[0]; seat(o)
    if o.dimensions[0] > o.dimensions[1]:
        o.data.transform(Matrix.Rotation(math.pi / 2, 4, "Z"))
    q = clone(o); o.data.transform(Matrix.Translation((0, .81, 0))); q.data.transform(Matrix.Rotation(math.pi, 4, "Z")); q.data.transform(Matrix.Translation((.02, -.81, 0))); solid("Barrier", join([o, q]), "Barrier", (6000, 1500, 300))
    textures("Tyre", "old_tyre"); t = scan("old_tyre")[0]; P = t.dimensions; ax = min(range(3), key=lambda i: P[i]); r = random.Random(3)
    t.data.transform(Matrix.Rotation(math.pi / 2, 4, "X" if ax == 1 else "Y") if ax < 2 else Matrix()); seat(t, 1.45); hgt = max(v.co.z for v in t.data.vertices); all_ = []
    for i in range(5):
        c = clone(t); c.data.transform(Matrix.Translation((r.uniform(-.06, .06), r.uniform(-.06, .06), i * hgt * .93)) @ Matrix.Rotation(r.uniform(0, 6), 4, "Z")); all_.append(c)
    bpy.data.objects.remove(t); solid("TireStack", join(all_), "Tyre", (8000, 2000, 500))
    textures("Log", "dead_tree_trunk_02"); o = scan("dead_tree_trunk_02", "dead_tree_trunk_02_LOD3")[0]; seat(o, 1.3, .12); solid("Log", o, "Log", (3500, 900, 250))
    textures("Stump", "tree_stump_01"); o = scan("tree_stump_01")[0]; seat(o, .9, .06); solid("Stump", o, "Stump", (3500, 900, 250))


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for n, f in (("rocks", rocks), ("trees", trees), ("plants", plants), ("cover", cover), ("objects", objects)):
        if not ONLY or n in ONLY:
            f()
    print("DONE nature")
