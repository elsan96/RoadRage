"""Small mesh-building kit used by the ROAD RAGE Blender scripts.

Everything is authored in Unity space (x right, y up, z forward, metres) and converted on
insertion, so numbers in the build scripts match what you see in the Unity inspector.
"""
import math, os, random
import bpy, bmesh
from mathutils import Vector, Matrix, noise

PALETTE = {
    "Paint": (0.55, 0.50, 0.44), "Rust": (0.35, 0.16, 0.08), "Metal": (0.42, 0.41, 0.40),
    "DarkMetal": (0.10, 0.10, 0.11), "Rubber": (0.03, 0.03, 0.03), "Light": (1.0, 0.75, 0.4),
    "TailLight": (0.9, 0.08, 0.03), "Cloth": (0.30, 0.24, 0.17), "Leather": (0.13, 0.08, 0.05),
    "Denim": (0.10, 0.12, 0.17), "Skin": (0.55, 0.36, 0.25), "Goggles": (0.02, 0.02, 0.03), "Rock": (0.50, 0.27, 0.16),
    "Concrete": (0.45, 0.42, 0.38), "Wood": (0.28, 0.19, 0.12), "Corrugated": (0.40, 0.30, 0.24),
    "Bone": (0.75, 0.70, 0.58), "Banner": (0.42, 0.05, 0.03), "Hazard": (0.85, 0.50, 0.05),
    "White": (0.80, 0.78, 0.72), "Black": (0.03, 0.03, 0.03), "GlowNitro": (0.05, 0.45, 1.0),
    "GlowRepair": (0.15, 0.9, 0.2), "GlowAmmo": (1.0, 0.6, 0.05), "GlowArmor": (0.7, 0.75, 0.8),
    "GlowEMP": (0.5, 0.2, 1.0), "GlowMine": (1.0, 0.08, 0.05), "GlowMedkit": (1.0, 0.05, 0.10),
}


def U(p):
    """Unity -> Blender (matches Blender's default FBX axes as Unity imports them)."""
    return Vector((-p[0], -p[2], p[1]))


def material(name):
    key = "RR_" + name
    m = bpy.data.materials.get(key)
    if m is None:
        m = bpy.data.materials.new(key)
        c = PALETTE[name]
        m.diffuse_color = (*c, 1)
        m.use_nodes = True
        b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        b.inputs["Base Color"].default_value = (*c, 1)
        b.inputs["Roughness"].default_value = 0.7
        if name in ("Metal", "DarkMetal", "Rust"):
            b.inputs["Metallic"].default_value = 0.6
        if name.startswith("Glow") or name.endswith("Light"):
            b.inputs["Emission Color"].default_value = (*c, 1)
            b.inputs["Emission Strength"].default_value = 3
    return m


class Part:
    """One exported object. `pivot` is its origin in Unity space."""

    def __init__(self, name, pivot=(0, 0, 0)):
        self.name, self.pivot = name, pivot
        self.bm = bmesh.new()
        self.mats = []

    def _mat(self, name):
        if name not in self.mats:
            self.mats.append(name)
        return self.mats.index(name)

    def _add(self, verts, faces, mat):
        i = self._mat(mat)
        vs = [self.bm.verts.new(U(v)) for v in verts]
        fs = []
        for f in faces:
            try:
                fc = self.bm.faces.new([vs[k] for k in f])
                fc.material_index = i
                fs.append(fc)
            except ValueError:
                pass
        bmesh.ops.recalc_face_normals(self.bm, faces=fs)
        return vs

    def box(self, c, s, mat, rot=(0, 0, 0), taper=(1, 1)):
        """taper scales the top face in x and z. rot is degrees about x, y, z."""
        r = (Matrix.Rotation(math.radians(rot[1]), 3, "Y") @ Matrix.Rotation(math.radians(rot[0]), 3, "X")
             @ Matrix.Rotation(math.radians(rot[2]), 3, "Z"))
        vs = []
        for y in (-.5, .5):
            tx, tz = taper if y > 0 else (1, 1)
            for x, z in ((-.5, -.5), (.5, -.5), (.5, .5), (-.5, .5)):
                vs.append(Vector(c) + r @ Vector((x * s[0] * tx, y * s[1], z * s[2] * tz)))
        self._add(vs, [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], mat)
        return self

    def cyl(self, p0, p1, r0, r1=None, mat="Metal", seg=12):
        r1 = r0 if r1 is None else r1
        p0, p1 = Vector(p0), Vector(p1)
        d = (p1 - p0).normalized()
        a = d.orthogonal().normalized()
        b = d.cross(a)
        vs, fs = [], []
        for p, r in ((p0, r0), (p1, max(r1, 1e-4))):
            for k in range(seg):
                t = 2 * math.pi * (k + .5) / seg
                vs.append(p + (a * math.cos(t) + b * math.sin(t)) * r)
        for k in range(seg):
            n = (k + 1) % seg
            fs.append((k, n, seg + n, seg + k))
        fs += [tuple(range(seg)), tuple(range(seg, 2 * seg))]
        self._add(vs, fs, mat)
        return self

    def pipe(self, pts, r, mat="Metal", seg=8):
        for a, b in zip(pts, pts[1:]):
            self.cyl(a, b, r, r, mat, seg)
        for p in pts[1:-1]:
            self.ball(p, r * 1.02, mat, seg=seg, rings=5)
        return self

    def spike(self, p, d, length, r, mat="Metal", seg=6):
        d = Vector(d).normalized()
        return self.cyl(p, Vector(p) + d * length, r, 0.004, mat, seg)

    def ball(self, c, r, mat, scale=(1, 1, 1), seg=14, rings=9):
        vs, fs = [], []
        c = Vector(c)
        vs.append(c + Vector((0, r * scale[1], 0)))
        for i in range(1, rings):
            ph = math.pi * i / rings
            for k in range(seg):
                t = 2 * math.pi * k / seg
                vs.append(c + Vector((math.sin(ph) * math.cos(t) * r * scale[0], math.cos(ph) * r * scale[1],
                                      math.sin(ph) * math.sin(t) * r * scale[2])))
        vs.append(c - Vector((0, r * scale[1], 0)))
        for k in range(seg):
            n = (k + 1) % seg
            fs.append((0, 1 + k, 1 + n))
            for i in range(rings - 2):
                a = 1 + i * seg
                fs.append((a + k, a + n, a + seg + n, a + seg + k))
            a = 1 + (rings - 2) * seg
            fs.append((a + k, a + n, len(vs) - 1))
        self._add(vs, fs, mat)
        return self

    def ring(self, c, axis, R, r, mat, seg=20, tube=8, arc=(0, 360), flat=1.0):
        """Torus (or closed arc of one). flat squashes the tube along the radius."""
        ax = Vector(axis).normalized()
        a = Vector((0, 1, 0)) if abs(ax.y) < .9 else Vector((0, 0, 1))
        a = (a - ax * a.dot(ax)).normalized()
        b = ax.cross(a)
        full = arc[1] - arc[0] >= 360
        n = seg if full else seg + 1
        vs, fs = [], []
        for i in range(n):
            t = math.radians(arc[0] + (arc[1] - arc[0]) * i / seg)
            o = a * math.cos(t) + b * math.sin(t)
            for j in range(tube):
                q = 2 * math.pi * (j + .5) / tube
                vs.append(Vector(c) + o * (R + math.cos(q) * r * flat) + ax * math.sin(q) * r)
        for i in range(seg):
            m = (i + 1) % n
            for j in range(tube):
                k = (j + 1) % tube
                fs.append((i * tube + j, i * tube + k, m * tube + k, m * tube + j))
        if not full:
            fs += [tuple(range(tube)), tuple(range((n - 1) * tube, n * tube))]
        self._add(vs, fs, mat)
        return self

    def loft(self, sections, mat, cuts=()):
        """sections: [(z, [(x, y) ... half profile, bottom centre to top centre])], mirrored in x.
        cuts: ('box', centre, size) or ('cyl', p0, p1, r) volumes removed with an exact boolean."""
        rings = []
        for z, half in sections:
            pts = [(x, y, z) for x, y in half]
            pts += [(-x, y, z) for x, y in reversed(half) if x > 1e-6]
            rings.append(pts)
        n = len(rings[0])
        vs = [p for r in rings for p in r]
        fs = [(i * n + k, i * n + (k + 1) % n, (i + 1) * n + (k + 1) % n, (i + 1) * n + k)
              for i in range(len(rings) - 1) for k in range(n)]
        fs += [tuple(range(n)), tuple(range((len(rings) - 1) * n, len(rings) * n))]
        if not cuts:
            self._add(vs, fs, mat)
            return self
        base = Part("tmp_hull"); base._add(vs, fs, mat)
        obj = base._raw_object()
        temps = [obj]
        for c in cuts:
            t = Part("tmp_cut")
            t.box(c[1], c[2], mat) if c[0] == "box" else t.cyl(c[1], c[2], c[3], c[3], mat, 24)
            o = t._raw_object()
            temps.append(o)
            m = obj.modifiers.new("cut", "BOOLEAN")
            m.operation, m.object, m.solver = "DIFFERENCE", o, "EXACT"
        dg = bpy.context.evaluated_depsgraph_get()
        me = bpy.data.meshes.new_from_object(obj.evaluated_get(dg))
        idx = self._mat(mat)
        for p in me.polygons:
            p.material_index = idx
        self.bm.from_mesh(me)
        for o in temps:
            bpy.data.objects.remove(o)
        return self

    def _raw_object(self):
        me = bpy.data.meshes.new(self.name)
        self.bm.to_mesh(me)
        o = bpy.data.objects.new(self.name, me)
        bpy.context.scene.collection.objects.link(o)
        bpy.context.view_layer.update()
        return o

    def finish(self, bevel=0.012, smooth=38, segments=1):
        bm = self.bm
        piv = U(self.pivot)
        bmesh.ops.translate(bm, verts=bm.verts, vec=-piv)
        bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=1e-5)
        bm.normal_update()
        uv = bm.loops.layers.uv.verify()
        for f in bm.faces:
            n = f.normal
            ax = max(range(3), key=lambda i: abs(n[i]))
            for l in f.loops:
                p = l.vert.co + piv
                l[uv].uv = ((p.y, p.z), (p.x, p.z), (p.x, p.y))[ax]
        me = bpy.data.meshes.new(self.name)
        bm.to_mesh(me)
        bm.free()
        for m in self.mats:
            me.materials.append(material(m))
        o = bpy.data.objects.new(self.name, me)
        bpy.context.scene.collection.objects.link(o)
        o.location = piv
        me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
        me.set_sharp_from_angle(angle=math.radians(smooth))
        if bevel:
            b = o.modifiers.new("bevel", "BEVEL")
            b.width, b.segments, b.limit_method, b.angle_limit = bevel, segments, "ANGLE", math.radians(smooth)
            b.harden_normals = True
            b.use_clamp_overlap = True
        return o


def rock(name, seed, r, scale=(1, 1, 1), cuts=9, rough=.22, subdiv=4, mat="Rock"):
    """Faceted boulder: icosphere clipped by random planes, then broken up with noise."""
    rnd = random.Random(seed)
    p = Part(name)
    res = bmesh.ops.create_icosphere(p.bm, subdivisions=subdiv, radius=1)
    planes = [(Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-.4, 1))).normalized(), rnd.uniform(.55, .85))
              for _ in range(cuts)]
    off = Vector((seed * 3.1, seed * 1.7, 0))
    for v in res["verts"]:
        c = v.co.copy()
        for n, d in planes:
            e = c.dot(n) - d
            if e > 0:
                c -= n * e
        c *= 1 + rough * noise.fractal(c * 1.7 + off, 1.0, 2.1, 4) * .5
        c.z += .035 * math.sin(c.z * 16 + noise.noise(c * 2 + off) * 3)
        v.co = Vector((c.x * scale[0], c.y * scale[2], max(c.z, -.35) * scale[1])) * r
    p._mat(mat)
    for f in p.bm.faces:
        f.material_index = 0
    return p


def mesa(name, seed, r, h, layers=16, seg=56, talus=.35):
    """Stratified butte with ledges, gullies and a talus skirt."""
    p = Part(name)
    rnd = random.Random(seed)
    off = Vector((seed * 7.3, seed * 2.9, 0))
    prof = []
    rad = 1.0
    for i in range(layers + 1):
        t = i / layers
        skirt = max(0, 1 - t / .28)
        ledge = (.035 if i % 3 == 0 else -.012) + rnd.uniform(-.012, .012)
        rad = 1 + talus * skirt ** 1.6 - .16 * t + ledge
        prof.append((t * h, rad))
    vs, fs = [], []
    for y, k in prof:
        for s in range(seg):
            a = 2 * math.pi * s / seg
            d = Vector((math.cos(a), math.sin(a), 0))
            big = noise.fractal(d * 1.3 + off, 1.0, 2.0, 3) * .34
            gully = -abs(noise.noise(d * 5 + off)) * .17
            fine = noise.noise(Vector((d.x * 9, d.y * 9, y * .35)) + off) * .035
            q = r * k * (1 + big + gully + fine)
            vs.append((d.x * q, y + noise.noise(d * 4 + off * 2) * h * .03 * (y / h), d.y * q))
    n = len(prof)
    for i in range(n - 1):
        for s in range(seg):
            t = (s + 1) % seg
            fs.append((i * seg + s, i * seg + t, (i + 1) * seg + t, (i + 1) * seg + s))
    vs.append((0, h * 1.02, 0)); top = len(vs) - 1
    fs += [((n - 1) * seg + s, (n - 1) * seg + (s + 1) % seg, top) for s in range(seg)]
    fs.append(tuple(range(seg)))
    p._add(vs, fs, "Rock")
    return p


def export(path, objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"MESH"}, use_mesh_modifiers=True,
                             mesh_smooth_type="FACE", apply_scale_options="FBX_SCALE_ALL", bake_space_transform=True,
                             add_leaf_bones=False, bake_anim=False, use_tspace=False)


def tris(objs):
    dg = bpy.context.evaluated_depsgraph_get()
    n = 0
    for o in objs:
        me = o.evaluated_get(dg).to_mesh()
        n += sum(len(p.vertices) - 2 for p in me.polygons)
    return n
