"""Dresses and poses the three riders on a realistic human base mesh.
Run: blender -b --factory-startup --disable-autoexec -P build_crew.py -- <human_base_meshes_bundle.blend> <Models folder> <Textures folder>

The body is "GEO-body_male_realistic" from Blender's Human Base Meshes bundle (CC0). Clothes are the body surface itself,
smoothed, pushed outwards and creased, so they fit in every pose. Gear is authored on the standing body in Unity space
(x right, y up, z forward) and bound rigidly to one bone."""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy, bmesh
import numpy as np
from mathutils import Vector, Matrix, noise
from mathutils.bvhtree import BVHTree
from rrmesh import *
import bake

BODY, OUT, TEX = sys.argv[sys.argv.index("--") + 1:][:3]
HERE = os.path.dirname(os.path.abspath(__file__))

# joints of the standing body in Unity space; limbs are mirrored
SPINE = [("pelvis", (0, .84, .0)), ("spine", (0, 1.0, 0)), ("chest", (0, 1.17, -.02)), ("neck", (0, 1.41, -.03)), ("head", (0, 1.50, 0)), ("", (0, 1.69, .01))]
ARM = [(.195, 1.315, -.025), (.29, 1.085, -.035), (.375, .875, .055), (.405, .80, .085), (.425, .755, .10), (.435, .72, .105)]
LEG = [(.10, .86, .0), (.128, .47, .012), (.155, .085, -.045), (.195, .02, .10)]


def B(p):
    return U(p)


def unity(v):
    return Vector((-v.x, v.z, -v.y))


def bones():
    """name -> (head, tail) in Unity space."""
    d = {SPINE[i][0]: (Vector(SPINE[i][1]), Vector(SPINE[i + 1][1])) for i in range(5)}
    for s, t in ((1, "R"), (-1, "L")):
        a = [Vector((x * s, y, z)) for x, y, z in ARM]; l = [Vector((x * s, y, z)) for x, y, z in LEG]
        for i, n in enumerate(("arm1", "arm2", "hand", "fing1", "fing2")):
            d[n + t] = (a[i], a[i + 1])
        for i, n in enumerate(("leg1", "leg2", "foot")):
            d[n + t] = (l[i], l[i + 1])
    return d


def dressed(top, trousers, cap, name, face="Cloth", vest=None):
    """The base body with its regions turned into clothes."""
    with bpy.data.libraries.load(BODY, link=False) as (a, b):
        b.objects = ["GEO-body_male_realistic"]
    o = b.objects[0]
    o.modifiers.clear()
    me = o.data
    bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.transform(bm, matrix=o.matrix_world, verts=bm.verts)
    bpy.data.objects.remove(o)
    xs = [v.co.x for v in bm.verts]; mid = (min(xs) + max(xs)) / 2
    bmesh.ops.translate(bm, verts=bm.verts, vec=(-mid, 0, 0))

    def region(p):
        x, y, z = abs(p.x), p.z, -p.y                         # Unity y up, z forward
        if y > 1.445 or (y > 1.40 and x < .062):
            back = z < .035 and y > 1.475
            crown = y > 1.615 + max(0, z - .06) * .3
            if cap and (crown or back):
                return "cap"
            return "face" if y < 1.548 else "skin"
        if x > .285 and y < .935 and x > .30 + (y - .72) * .1:
            return "glove"
        if y < .30:
            return "boot"
        if y < .955 and x < .27:
            return "legs"
        return "vest" if vest and x < .150 and 1.075 < y < 1.425 else "top"
    clothed = [f for f in bm.faces if region(f.calc_center_median()) in ("top", "legs", "vest")]
    bmesh.ops.subdivide_edges(bm, edges=list({e for f in clothed for e in f.edges}), cuts=1, use_grid_fill=True)
    bm.normal_update()
    kind = {v: region(v.co) for v in bm.verts}

    def relax(which, times, k=.5):
        vs = [v for v in bm.verts if kind[v] in which]
        for _ in range(times):
            new = [v.co.lerp(sum((e.other_vert(v).co for e in v.link_edges), Vector()) / max(1, len(v.link_edges)), k) for v in vs]
            for v, c in zip(vs, new):
                v.co = c
    relax(("top", "legs", "vest"), 26)           # muscles disappear under cloth
    relax(("boot",), 34)                 # toes become a boot
    relax(("cap",), 40 if cap == "Rust" else 24)
    relax(("face",), 26)
    relax(("glove",), 1)
    bm.normal_update()
    out = {"vest": .034, "face": .012, "top": .015, "legs": .014, "boot": .015, "glove": .0035, "cap": {"Leather": .013, "Rust": .026, "Cloth": .024}.get(cap, 0), "skin": 0}
    move = {}
    for v in bm.verts:
        p = v.co; k = kind[v]; d = out[k]
        if k in ("top", "legs"):
            q = Vector((p.x * 7, p.y * 7, p.z * 17))         # creases run round the limbs
            warp = noise.noise_vector(p * 6) * .9
            fold = 1 - abs(noise.noise(q + warp)) * 2.4
            joint = max(math.exp(-((p.z - 1.085) / .10) ** 2) if abs(p.x) > .2 else 0, math.exp(-((p.z - .47) / .11) ** 2), math.exp(-((p.z - .98) / .09) ** 2) if abs(p.x) < .2 else 0, math.exp(-((p.z - .32) / .06) ** 2))
            d += max(fold, 0) * (.007 + .015 * joint) - .003 + (.012 if .30 <= p.z < .37 else 0)      # trousers bunch over the boots
        elif k == "boot":
            d += .010 if p.z > .27 else 0
            if p.z < .03:
                p.z = -.012; d *= .6
        move[v] = v.normal * d
    for v, d in move.items():
        v.co += d
    mats = {"vest": vest or top, "face": face, "top": top, "legs": trousers, "boot": "Leather", "glove": "Leather", "cap": cap or "Skin", "skin": "Skin"}
    names = []
    for f in bm.faces:
        ks = [kind[v] for v in f.verts]; m = mats[max(set(ks), key=ks.count)]
        if m not in names:
            names.append(m)
        f.material_index = names.index(m); f.smooth = True
    foot = {s: [v.co.copy() for v in bm.verts if v.co.z < .125 and v.co.x * s < 0] for s in (1, -1)}
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.calc_center_median().z < .075], context="FACES")
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    for m in names:
        me.materials.append(material(m))
    o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o)
    return o, foot


def boot(p, pts):
    """A rounded shell round one foot, and its sole."""
    t = bmesh.new()
    for c in pts:
        t.verts.new(c)
    bmesh.ops.convex_hull(t, input=t.verts)
    bmesh.ops.delete(t, geom=[v for v in t.verts if not v.link_faces], context="VERTS")
    me = bpy.data.meshes.new("t"); t.to_mesh(me); t.free()
    o = bpy.data.objects.new("t", me); bpy.context.scene.collection.objects.link(o)
    r = o.modifiers.new("r", "REMESH"); r.mode, r.voxel_size = "VOXEL", .009
    m = o.modifiers.new("s", "SMOOTH"); m.factor, m.iterations = .5, 9
    d = o.modifiers.new("d", "DECIMATE"); d.ratio = .35
    g = o.modifiers.new("g", "DISPLACE"); g.strength, g.mid_level = .009, 0
    dg = bpy.context.evaluated_depsgraph_get(); me = bpy.data.meshes.new_from_object(o.evaluated_get(dg)); bpy.data.objects.remove(o)
    P = [unity(v.co) for v in me.vertices]; low = min(v.y for v in P)
    p._add(P, [tuple(f.vertices) for f in me.polygons], "Leather")
    sole = [v for v in P if v.y < low + .035]; n = 26
    c = sum(sole, Vector()) / len(sole); ring = []
    for i in range(n):
        a = 2 * math.pi * i / n; dr = Vector((math.cos(a), 0, math.sin(a)))
        ring.append(dr * (max((v - c).dot(dr) for v in sole) + .004))
    vs = [Vector((c.x, 0, c.z)) + q * k + Vector((0, y, 0)) for y, k in ((low - .022, .93), (low + .014, .95)) for q in ring]
    p._add(vs, [tuple(range(n)), tuple(range(n, 2 * n))] + [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)], "Rubber")


def skeleton():
    arm = bpy.data.armatures.new("Rig"); r = bpy.data.objects.new("Rig", arm); bpy.context.scene.collection.objects.link(r)
    bpy.context.view_layer.objects.active = r; bpy.ops.object.mode_set(mode="EDIT")
    for n, (h, t) in bones().items():
        b = arm.edit_bones.new(n); b.head, b.tail = B(h), B(t)
    bpy.ops.object.mode_set(mode="OBJECT")
    return r


def bind(o, rig):
    bpy.ops.object.select_all(action="DESELECT"); o.select_set(True); rig.select_set(True); bpy.context.view_layer.objects.active = rig
    bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    un = sum(1 for v in o.data.vertices if not v.groups)
    print("BOUND", o.name, len(o.data.vertices), "without weights", un)


def attach(o, parts):
    """parts: [(Part, bone)]. Joins gear to the body, each piece following a single bone."""
    dg = bpy.context.evaluated_depsgraph_get(); objs = []
    for p, bone in parts:
        g = p.finish(.004, 40, 1); bpy.context.view_layer.update(); dg.update()
        g.data = bpy.data.meshes.new_from_object(g.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg); g.modifiers.clear()
        vg = g.vertex_groups.new(name=bone); vg.add(range(len(g.data.vertices)), 1, "REPLACE"); objs.append(g)
    if objs:
        bpy.ops.object.select_all(action="DESELECT")
        for g in objs + [o]:
            g.select_set(True)
        bpy.context.view_layer.objects.active = o; bpy.ops.object.join()


def R(pitch=0, yaw=0, roll=0):
    """Unity-style rotation: positive pitch leans forward, positive yaw turns right."""
    return Matrix.Rotation(math.radians(yaw), 3, "Y") @ Matrix.Rotation(math.radians(pitch), 3, "X") @ Matrix.Rotation(math.radians(roll), 3, "Z")


def reach(a, target, l1, l2, pole):
    """Two-bone limb: where the middle joint and the end go."""
    d = target - a; L = min(d.length, (l1 + l2) * .995); d.normalize(); end = a + d * L
    x = (l1 * l1 - l2 * l2 + L * L) / (2 * L); h = math.sqrt(max(l1 * l1 - x * x, 0))
    side = pole - d * pole.dot(d); side.normalize()
    return a + d * x + side * h, end


def pose(rig, root, spine, hands, feet, curl=62):
    """root: pelvis position. spine: rotation per bone. hands/feet: side -> (target, pole, end direction)."""
    J = bones(); M = {}
    at = Vector(root)
    for (n, r) in zip(("pelvis", "spine", "chest", "neck", "head"), spine):
        h, t = J[n]; M[n] = (at.copy(), r); at = at + r @ (t - h)

    def carried(by, p):
        return M[by][0] + M[by][1] @ (p - J[by][0])

    def turn(n, head, tail_dir, base):
        h, t = J[n]; d = base @ (t - h)
        M[n] = (head, d.rotation_difference(tail_dir).to_matrix() @ base)
    for t, s in (("R", 1), ("L", -1)):
        a = carried("chest", J["arm1" + t][0]); l1, l2 = [(J[n + t][1] - J[n + t][0]).length for n in ("arm1", "arm2")]
        target, pole, aim = [Vector(v) for v in hands[t]]
        m, e = reach(a, target, l1, l2, pole); c = M["chest"][1]
        turn("arm1" + t, a, m - a, c); turn("arm2" + t, m, e - m, M["arm1" + t][1]); turn("hand" + t, e, aim, M["arm2" + t][1])
        # fingers close towards the palm, which faces the thigh on the standing body
        q = M["hand" + t][1]; axis = q @ Vector((0, .25, 1)).normalized(); at = e + q @ (J["hand" + t][1] - J["hand" + t][0])
        for i, n in enumerate(("fing1", "fing2")):
            f = Matrix.Rotation(math.radians(-s * curl * (i + 1)), 3, axis) @ q
            M[n + t] = (at.copy(), f); at = at + f @ (J[n + t][1] - J[n + t][0])
        a = carried("pelvis", J["leg1" + t][0]); l1, l2 = [(J[n + t][1] - J[n + t][0]).length for n in ("leg1", "leg2")]
        target, pole, aim = [Vector(v) for v in feet[t]]
        m, e = reach(a, target, l1, l2, pole); c = M["pelvis"][1]
        turn("leg1" + t, a, m - a, c); turn("leg2" + t, m, e - m, M["leg1" + t][1]); turn("foot" + t, e, aim, M["leg2" + t][1])
    # Unity -> Blender change of basis, then bone space
    K = Matrix(((-1, 0, 0), (0, 0, -1), (0, 1, 0)))
    for n, (h, r) in M.items():
        pb = rig.pose.bones[n]; rest = pb.bone.matrix_local.to_3x3()
        pb.matrix = Matrix.Translation(B(h)) @ (K @ r @ K.transposed() @ rest).to_4x4()
    bpy.context.view_layer.update()


def bake_pose(o, pivot=(0, 0, 0)):
    m = o.modifiers.new("soft", "CORRECTIVE_SMOOTH"); m.factor, m.iterations = .5, 6
    d = o.modifiers.new("less", "DECIMATE"); d.ratio = .5
    dg = bpy.context.evaluated_depsgraph_get(); dg.update()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    o.modifiers.clear(); o.parent = None; o.matrix_world = Matrix(); o.data = me; o.vertex_groups.clear()
    me.transform(Matrix.Translation(-B(pivot))); o.location = B(pivot)


def split_waist(o, name):
    """Copies the legs into their own object, with a band under the jacket so no gap opens when the shooter turns."""
    legs = o.copy(); legs.data = o.data.copy(); legs.name = name; bpy.context.scene.collection.objects.link(legs)
    for q, keep in ((o, lambda y: y > .885), (legs, lambda y: y < .975)):
        bm = bmesh.new(); bm.from_mesh(q.data)
        gone = [f for f in bm.faces if not keep(f.calc_center_median().z) and not (q is o and abs(f.calc_center_median().x) > .27)] if q is o else \
               [f for f in bm.faces if not keep(f.calc_center_median().z) or abs(f.calc_center_median().x) > .275]
        bmesh.ops.delete(bm, geom=gone, context="FACES")
        if q is legs:
            for v in bm.verts:
                if v.co.z > .86:
                    v.co.x *= .93; v.co.y *= .93
        bm.to_mesh(q.data); bm.free()
    return legs


# ---------------------------------------------------------------- gear, on the standing body
HC = (0, 1.585, .035)       # middle of the head
SKIN = None                 # surface of the dressed body being equipped


def touch(o, d):
    """Where a ray meets the clothes, and the way they face there (Unity space)."""
    h = SKIN.ray_cast(B(o), B(d))
    return (unity(h[0]), unity(h[1])) if h[0] else (None, None)


def wrap(p, c, axis, r, mat, lift=.4, n=30, far=.30, flat=None):
    """A strap that lies on whatever it goes round."""
    ax = Vector(axis).normalized(); a = ax.orthogonal().normalized(); b = ax.cross(a); c = Vector(c); pts = []
    for i in range(n):
        t = 2 * math.pi * i / n; d = a * math.cos(t) + b * math.sin(t); q, _ = touch(c + d * far, -d)
        pts.append((q - c).length if q else None)
    good = [v for v in pts if v]
    pts = [v or sum(good) / len(good) for v in pts]
    pts = [max(pts[i], (pts[i - 1] + pts[(i + 1) % n]) / 2) for i in range(n)]
    w = flat or r; vs = []
    for i in range(n):
        t = 2 * math.pi * i / n; d = a * math.cos(t) + b * math.sin(t); R0 = pts[i] - r * lift
        vs += [c + d * (R0 + x) + ax * y for x, y in ((-r, -w), (r, -w), (r, w), (-r, w))]
    fs = [(i * 4 + j, i * 4 + (j + 1) % 4, ((i + 1) % n) * 4 + (j + 1) % 4, ((i + 1) % n) * 4 + j) for i in range(n) for j in range(4)]
    p._add(vs, fs, mat)


def stick(p, o, d, size, mat, out=.3, spin=0, taper=(1, 1), rivets=0):
    """A box lying flat on the clothes. size: width, height, thickness."""
    q, n = touch(o, d)
    if not q:
        return
    n = (n + -Vector(d).normalized()).normalized()
    yaw = math.degrees(math.atan2(n.x, n.z)); pitch = -math.degrees(math.asin(max(-1, min(1, n.y))))
    c = q + n * size[2] * out
    p.box(c, (size[0], size[1], size[2]), mat, rot=(pitch, yaw, spin), taper=taper)
    if rivets:
        m = Matrix.Rotation(math.radians(yaw), 3, "Y") @ Matrix.Rotation(math.radians(pitch), 3, "X")
        for x in (-1, 1):
            for y in (-1, 1):
                k = c + m @ Vector((x * size[0] * .39, y * size[1] * .38, size[2] * .4)); p.cyl(k, k + n * size[2] * .45, .006, None, "DarkMetal", 8)


def goggles(p):
    x, y, z = HC
    wrap(p, (0, y + .012, z - .035), (0, 1, .04), .005, "Leather", .2, flat=.014)
    for s in (-1, 1):
        q, _ = touch((s * .034, y + .010, .4), (0, 0, -1)); f = q.z
        p.cyl((s * .034, y + .010, f - .012), (s * .037, y + .010, f + .026), .033, .030, "DarkMetal", 18)
        p.ring((s * .037, y + .010, f + .026), (s * .06, 0, 1), .028, .0045, "Metal", seg=18, tube=6)
        p.cyl((s * .037, y + .010, f + .018), (s * .0375, y + .010, f + .0275), .0265, None, "Goggles", 18)
    p.box((0, y + .010, f + .010), (.020, .014, .014), "DarkMetal")


def gasmask(p):
    x, y, z = HC
    q, _ = touch((0, y - .075, .4), (0, 0, -1)); f = q.z
    p.cyl((0, y - .070, f - .02), (0, y - .078, f + .030), .029, .025, "DarkMetal", 16)
    p.ring((0, y - .077, f + .026), (0, -.1, 1), .024, .004, "Metal", seg=16, tube=5)
    for s in (-1, 1):
        a = Vector((s * .034, y - .078, f - .022)); d = Vector((s * .75, -.32, .58)).normalized()
        p.cyl(a, a + d * .052, .031, None, "Metal", 18); p.cyl(a + d * .050, a + d * .060, .026, None, "Black", 18); p.ring(a + d * .040, d, .031, .004, "Rust", seg=18, tube=5)
    wrap(p, (0, y - .045, z - .035), (0, 1, .12), .004, "Leather", .2, flat=.010)


def scarf(p):
    for k, (r, t, dy) in enumerate(((.082, .030, 0), (.088, .026, -.026), (.076, .024, .024))):
        p.ring((0, 1.445 + dy, -.008), (.08 * (k - 1), 1, .10 - .1 * k), r, t, "Cloth", seg=22, tube=7)
    stick(p, (.045, 1.355, .4), (0, 0, -1), (.075, .15, .016), "Cloth", .3, 9, (.7, 1))


def armour(p, plates):
    front, back = (0, 0, -1), (0, 0, 1)
    if plates:
        for y, w in ((1.325, .20), (1.245, .23), (1.165, .22)):
            for z, d in ((.45, front), (-.45, back)):
                stick(p, (0, y, z), d, (w, .076, .016), "Rust" if (y > 1.3) == (z > 0) else "Metal", .3, rivets=1)
    else:
        for x in (-.075, .0, .075):
            stick(p, (x, 1.145, .45), front, (.062, .095, .040), "Leather", .35); stick(p, (x, 1.178, .45), front, (.066, .034, .048), "DarkMetal" if x == 0 else "Leather", .35)
        stick(p, (-.07, 1.31, .45), front, (.050, .080, .032), "DarkMetal", .35); stick(p, (.06, 1.33, .45), front, (.085, .030, .012), "Banner", .3)
        stick(p, (0, 1.27, -.45), back, (.20, .24, .085), "Cloth", .35, 0, (.86, .8)); stick(p, (0, 1.14, -.45), back, (.23, .075, .075), "Leather", .4)
    wrap(p, (0, 1.095, 0), (0, 1, 0), .006, "Leather", .3, far=.205, flat=.016)


def belt(p, y=.985):
    wrap(p, (0, y, 0), (0, 1, 0), .008, "Leather", .2, far=.215, flat=.021)
    stick(p, (0, y, .45), (0, 0, -1), (.055, .046, .020), "Metal", .7)
    for s in (-1, 1):
        stick(p, (s * .11, y - .035, .45), (0, 0, -1), (.066, .085, .042), "Leather", .4)
        stick(p, (s * .235, y - .055, -.01), (-s, 0, 0), (.085, .13, .040), "Leather" if s > 0 else "DarkMetal", .4)


def shoulder(p, s, kind):
    if kind == "tyre":
        for k in range(4):
            a = math.radians(66 - 27 * k); d = Vector((s * math.cos(a), math.sin(a), 0)); q, _ = touch(Vector((s * .195, 1.31, -.025)) + d * .3, -d)
            if q:
                p.box(q + d * .008, (.024, .044, .16), "Rubber", rot=(0, 0, s * math.degrees(a)))
                for z in (-.05, 0, .05):
                    p.box(q + d * .022, (.012, .040, .026), "Rubber", rot=(0, 0, s * math.degrees(a)))
    else:
        p.ball((s * .205, 1.330, -.026), .092, "Rust", (1.0, .82, 1.0), 18, 11)
        p.ring((s * .222, 1.322, -.026), (s, .6, 0), .082, .006, "Metal", seg=20, tube=5)
        for k in range(3):
            p.spike((s * .222, 1.392, -.075 + .05 * k), (s * .55, 1, 0), .062, .011, "Metal", 8)


def kneepad(p, s):
    q, _ = touch((s * .128, .475, .45), (0, 0, -1))
    p.ball((s * .128, .475, q.z - .018), .058, "Rust", (1.0, 1.28, .62), 14, 9)
    for y in (.435, .515):
        wrap(p, (s * .128, y, 0), (0, 1, 0), .004, "Leather", .2, 20, .10, .010)


def bracer(p, s):
    a, b = Vector((s * .315, 1.02, -.012)), Vector((s * .362, .905, .040))
    for t in (.0, .33, .66, 1.0):
        wrap(p, a.lerp(b, t), b - a, .005, "Leather" if t else "Metal", .1, 18, .09, .014)


def straps(p, s):
    for y in (.15, .235):
        wrap(p, (s * (.158 - (y - .1) * .10), y, -.035), (0, 1, 0), .005, "Leather", .1, 18, .11, .012)
        q, _ = touch((s * .30, y, -.035), (-s, 0, 0))
        if q:
            p.box(q, (.012, .026, .022), "Metal")

def rifle():
    """Aims along +z in the shooter's space; its muzzle matches the anchor in ContentBuilder."""
    p = Part("Rifle"); x, y = .09, 1.18
    p.box((x, y, .36), (.042, .062, .27), "DarkMetal"); p.box((x, y + .036, .36), (.034, .016, .25), "Metal")
    for k in range(9):
        p.box((x, y + .047, .26 + k * .024), (.026, .008, .013), "DarkMetal")
    p.box((x, y - .034, .30), (.036, .022, .12), "DarkMetal")
    p.box((x, y - .085, .262), (.030, .105, .044), "Wood", rot=(20, 0, 0), taper=(1, 1.1))
    p.pipe([(x, y - .042, .288), (x, y - .075, .312), (x, y - .072, .345), (x, y - .038, .355)], .004, "Metal", 6)
    for k in range(4):
        p.box((x, y - .060 - .036 * k, .388 + .010 * k * (k + 1) * .5), (.026, .042, .062), "Metal", rot=(-8 - 5 * k, 0, 0))
    p.box((x, y - .010, .165), (.034, .050, .14), "DarkMetal"); p.box((x, y - .030, .075), (.038, .110, .085), "Wood", taper=(.95, 1)); p.box((x, y - .030, .030), (.040, .118, .014), "Rubber")
    p.box((x, y + .002, .60), (.046, .052, .22), "Wood")
    for k in range(5):
        for s in (-1, 1):
            p.box((x + s * .0225, y + .004, .525 + k * .038), (.004, .020, .018), "Black")
    p.cyl((x, y + .006, .70), (x, y + .006, .965), .0115, None, "Metal", 12); p.cyl((x, y + .030, .66), (x, y + .030, .80), .009, None, "DarkMetal", 10)
    p.box((x, y + .018, .80), (.022, .040, .024), "DarkMetal"); p.box((x, y + .052, .80), (.005, .032, .008), "DarkMetal")
    p.cyl((x, y + .006, .955), (x, y + .006, 1.025), .019, .0175, "DarkMetal", 12)
    p.cyl((x, y + .082, .27), (x, y + .082, .44), .018, None, "Black", 14); p.cyl((x, y + .082, .42), (x, y + .082, .475), .018, .026, "Black", 14); p.cyl((x, y + .082, .245), (x, y + .082, .28), .023, .018, "Black", 14)
    p.cyl((x, y + .082, .473), (x, y + .082, .477), .023, None, "Goggles", 14)
    for z in (.30, .40):
        p.box((x, y + .062, z), (.020, .030, .022), "DarkMetal")
    p.pipe([(x + .020, y - .010, .56), (x + .035, y - .16, .42), (x + .030, y - .17, .22), (x + .018, y - .045, .10)], .006, "Leather", 6)
    return p


def person(name, top, trousers, cap, gear, **kw):
    """gear: [(bone, function, args...)]"""
    global SKIN
    o, foot = dressed(top, trousers, cap, name, **kw)
    SKIN = BVHTree.FromPolygons([v.co for v in o.data.vertices], [tuple(f.vertices) for f in o.data.polygons])
    parts = []
    for bone, fn, *a in gear + [("foot" + t, boot, foot[s]) for t, s in (("R", 1), ("L", -1))]:
        p = Part("gear"); fn(p, *a); parts.append((p, bone))
    rig = skeleton(); bind(o, rig); attach(o, parts)
    return o, rig

def crew():
    I = R()
    sides = (("R", 1), ("L", -1))
    both = lambda f: {t: f(s) for t, s in sides}
    limbs = [k for t, s in sides for k in (("leg2" + t, straps, s), ("arm2" + t, bracer, s))]
    # driver: origin is the seat, hands on the wheel
    d, rig = person("Driver", "Leather", "Denim", "Leather", [("head", goggles), ("chest", scarf), ("pelvis", belt), *limbs])
    pose(rig, (0, .09, -.03), [R(-8), R(-6), R(-3), R(4), R(3)], both(lambda s: ((s * .155, .37, .345), (s * 1, -.75, -.2), (-s * .25, .35, .9))),
         both(lambda s: ((s * .13, -.13, .60), (s * .15, 1, .2), (s * .15, .25, 1))))
    bake_pose(d); bpy.data.objects.remove(rig)
    # gunner: origin is the ring centre at roof level, hands on the grips
    g, rig = person("Gunner", "Cloth", "Denim", "Rust", [("head", goggles), ("chest", scarf), ("chest", armour, True), ("chest", shoulder, 1, "spikes"), ("chest", shoulder, -1, "tyre"), ("pelvis", belt), *limbs], vest="Leather")
    pose(rig, (0, -.20, -.21), [R(4), R(6), R(8), R(4), R(-2)], both(lambda s: ((s * .135, .37, -.07), (s * 1, -.8, -.2), (-s * .1, .45, .85))),
         both(lambda s: ((s * .17, -.86, -.10), (s * .2, .1, 1), (s * .25, -.15, 1))))
    bake_pose(g); bpy.data.objects.remove(rig)
    # shooter: feet on the bed, upper body turns with the aim
    up, rig = person("ShooterUpper", "Denim", "Cloth", "Cloth", [("head", goggles), ("head", gasmask), ("chest", scarf), ("chest", armour, False), ("chest", shoulder, -1, "spikes"), ("spine", belt, 1.0),
                     *[("leg1" + t, kneepad, s) for t, s in sides], *limbs], face="Rubber", vest="Leather")
    lo = split_waist(up, "ShooterLegs")
    lo.parent = rig
    pose(rig, (0, .63, -.03), [R(6), R(8, 12), R(9, 26), R(4, 14), R(2, 3, 6)], {"R": ((.105, 1.095, .235), (.75, -.8, -.1), (-.15, .10, 1)), "L": ((.055, 1.125, .555), (-.6, -1, .1), (.35, .20, 1))},
         {"R": ((.24, .085, -.20), (.45, .1, 1), (.5, -.15, 1)), "L": ((-.21, .085, .17), (-.3, .1, 1), (-.15, -.15, 1))})
    bake_pose(up, (0, .66, 0)); bake_pose(lo); bpy.data.objects.remove(rig)
    gun = rifle().finish(.0025, 40, 1); dg = bpy.context.evaluated_depsgraph_get(); dg.update()
    me = bpy.data.meshes.new_from_object(gun.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg); gun.modifiers.clear(); gun.data = me
    me.transform(Matrix.Translation(-B((0, .66, 0)))); gun.location = up.location
    bpy.ops.object.select_all(action="DESELECT"); gun.select_set(True); up.select_set(True); bpy.context.view_layer.objects.active = up; bpy.ops.object.join()
    return [d, g, lo, up]


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    objs = crew()
    for o, n in zip(objs, ("Driver", "Gunner", "ShooterLegs", "ShooterUpper")):
        o.name = n; o.data.name = n
    print("TRIS crew", [tris([o]) for o in objs], flush=True)
    bake.atlas(objs, "Crew", 2048, TEX, .35)
    export(os.path.join(OUT, "Crew.fbx"), objs)
    print("DONE crew")
