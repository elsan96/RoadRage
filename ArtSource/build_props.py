"""Builds the wasteland environment, race gates, pickups and projectiles.
Run: blender -b --factory-startup -P build_props.py -- <output Models folder>"""
import sys, os, math, random
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
from mathutils import Vector
from rrmesh import *
from build_vehicles import SPECS, body, studio, limb

OUT = sys.argv[sys.argv.index("--") + 1]
HERE = os.path.dirname(os.path.abspath(__file__))
R = random.Random(7)


# These come from build_nature.py now (scans), so the versions here are only for the preview
SCANNED = ("Rock_A", "Rock_B", "Rock_C", "Rock_D", "DeadTree", "DryBush", "Barrel", "Barrier", "TireStack")


def dead_tree(seed):
    p, r = Part("DeadTree"), random.Random(seed)

    def grow(a, d, L, rad, n):
        b = a + d * L
        p.cyl(a, b, rad, rad * .66, "Wood", 7 if n > 1 else 5)
        if n == 0:
            return
        for _ in range(3 if n > 2 else 2):
            nd = (d + Vector((r.uniform(-1, 1), r.uniform(-.1, .6), r.uniform(-1, 1))) * .75).normalized()
            grow(b, nd, L * r.uniform(.6, .8), rad * .62, n - 1)
    grow(Vector((0, -.2, 0)), Vector((.08, 1, .05)).normalized(), 1.7, .19, 4)
    return p


def bush(seed):
    p, r = Part("DryBush"), random.Random(seed)
    for _ in range(46):
        a = r.uniform(0, 2 * math.pi); e = r.uniform(.25, 1.35); L = r.uniform(.35, .8)
        d = Vector((math.cos(a) * math.cos(e), math.sin(e), math.sin(a) * math.cos(e)))
        m = d * L * .55
        p.cyl((0, 0, 0), m, .012, .009, "Wood", 4)
        p.cyl(m, m + (d + Vector((r.uniform(-.6, .6), r.uniform(-.2, .3), r.uniform(-.6, .6)))) * L * .4, .009, .002, "Wood", 4)
    return p


def shack(seed, w, d, h):
    p, r = Part("Shack"), random.Random(seed)
    for sx in (-1, 1):
        for sz in (-1, 1):
            p.box((sx * w / 2, h / 2, sz * d / 2), (.16, h, .16), "Wood", rot=(r.uniform(-2, 2), 0, r.uniform(-2, 2)))
    n = int(w / .95)
    for i in range(n):
        x = -w / 2 + (i + .5) * w / n
        for z in (-d / 2, d / 2):
            if z > 0 and i == n // 2:
                continue        # doorway
            q = r.uniform(.78, 1.02)
            p.box((x, h * q / 2, z), (w / n * 1.03, h * q, .05), r.choice(("Corrugated", "Rust", "Corrugated")), rot=(r.uniform(-3, 3), 0, r.uniform(-2, 2)))
    m = int(d / .95)
    for i in range(m):
        z = -d / 2 + (i + .5) * d / m
        for x in (-w / 2, w / 2):
            q = r.uniform(.72, 1.0)
            p.box((x, h * q / 2, z), (.05, h * q, d / m * 1.03), r.choice(("Corrugated", "Wood", "Rust")), rot=(r.uniform(-2, 2), 0, r.uniform(-3, 3)))
    for i in range(3):
        p.box((-w / 3 + i * w / 3, h + .12 + r.uniform(-.05, .05), 0), (w / 3 * 1.12, .06, d * 1.18), r.choice(("Corrugated", "Rust")), rot=(r.uniform(4, 8), r.uniform(-3, 3), 0))
    p.box((w * .2, h + .42, d * .1), (.7, .5, .6), "Metal"); p.cyl((-w * .3, h, -d * .2), (-w * .3, h + 1.3, -d * .2), .11, None, "Rust", 10)
    for i in range(3):
        p.ring((w / 2 + .55, .17 + i * .25, d * .3), (0, 1, 0), .30, .13, "Rubber", seg=16, tube=7)
    return p


def lattice(p, base, top, h, y0=0, bays=6, r=.09, mat="Rust"):
    def c(t, sx, sz):
        k = (base + (top - base) * t) / 2
        return (sx * k, y0 + h * t, sz * k)
    cs = ((-1, -1), (1, -1), (1, 1), (-1, 1))
    for i, (sx, sz) in enumerate(cs):
        p.cyl(c(0, sx, sz), c(1, sx, sz), r, r * .8, mat, 6)
        nx, nz = cs[(i + 1) % 4]
        for b in range(bays):
            a, e = b / bays, (b + 1) / bays
            p.cyl(c(a, sx, sz), c(e, nx, nz), r * .5, None, mat, 5)
            p.cyl(c(e, sx, sz), c(e, nx, nz), r * .5, None, mat, 5)


def water_tower():
    p = Part("WaterTower")
    lattice(p, 5, 3.4, 9)
    p.cyl((0, 9.1, 0), (0, 13, 0), 2.6, None, "Corrugated", 24); p.cyl((0, 13, 0), (0, 14.2, 0), 2.8, .2, "Rust", 24); p.cyl((0, 8.2, 0), (0, 9.1, 0), .5, 2.6, "Rust", 24)
    for y in (9.6, 10.8, 12.2):
        p.ring((0, y, 0), (0, 1, 0), 2.62, .06, "DarkMetal", 24, 5)
    p.pipe([(0, 8.4, 0), (0, 0, 0)], .18, "Metal")
    return p


def refinery_tower():
    p = Part("RefineryTower")
    p.cyl((0, 0, 0), (0, 22, 0), 1.7, 1.5, "Metal", 20); p.ball((0, 22, 0), 1.5, "Metal", (1, .6, 1), 20, 8)
    for y in (3, 7, 11, 15, 19):
        p.ring((0, y, 0), (0, 1, 0), 1.72, .12, "Rust", 20, 5)
        p.cyl((0, y + 1, 0), (0, y + 1.1, 0), 2.7, None, "DarkMetal", 20); p.ring((0, y + 2.1, 0), (0, 1, 0), 2.65, .04, "Rust", 20, 4)
        for k in range(10):
            a = k * math.pi / 5; p.cyl((math.cos(a) * 2.65, y + 1.1, math.sin(a) * 2.65), (math.cos(a) * 2.65, y + 2.1, math.sin(a) * 2.65), .035, None, "Rust", 4)
    p.pipe([(1.9, 0, 0), (1.9, 20, 0), (0, 23.2, 0), (-4, 23.2, 0), (-4, 0, 0)], .24, "Rust", 10)
    lattice(p, 1.2, 1.0, 21, bays=14, r=.05, mat="DarkMetal")
    return p


def storage_tank():
    p = Part("StorageTank")
    p.cyl((0, 0, 0), (0, 6.5, 0), 5, None, "Corrugated", 36); p.cyl((0, 6.5, 0), (0, 7.6, 0), 5.1, .4, "Rust", 36)
    for y in (.4, 2.4, 4.4, 6.4):
        p.ring((0, y, 0), (0, 1, 0), 5.02, .09, "Rust", 36, 5)
    for k in range(26):
        a = math.radians(-60 + k * 5.5); y = k * .26
        p.box((math.cos(a) * 5.5, y + .1, math.sin(a) * 5.5), (.9, .06, .5), "DarkMetal", rot=(0, -math.degrees(a), 0))
    p.pipe([(-5.2, .8, 1), (-7.5, .8, 1), (-7.5, .8, 6)], .28, "Metal", 10)
    return p


def warehouse():
    p, r = Part("Warehouse"), random.Random(3)
    w, d, h = 16, 24, 7
    for i in range(7):
        z = -d / 2 + i * d / 6
        for s in (-1, 1):
            p.box((s * w / 2, h / 2, z), (.35, h, .35), "Rust"); p.cyl((s * w / 2, h, z), (0, h + 2.6, z), .15, None, "Rust", 6)
        p.cyl((-w / 2, h, z), (w / 2, h, z), .09, None, "DarkMetal", 5)
    ang = math.degrees(math.atan2(2.6, w / 2))
    for i in range(12):
        z = -d / 2 + (i + .5) * 2
        for s in (-1, 1):
            if r.random() > .14:
                p.box((s * (w / 2 + .1), h / 2 + .3, z), (.08, h - .6, 2.02), r.choice(("Corrugated", "Corrugated", "Rust")))
            if r.random() > .2:
                p.box((s * w / 4, h + 1.42, z), (w / 2 / math.cos(math.radians(ang)) + .3, .08, 2.02), r.choice(("Corrugated", "Rust")), rot=(0, 0, -s * ang))
    for s in (-1, 1):
        p.box((s * 6.1, h / 2, -d / 2), (3.6, h, .1), "Corrugated"); p.box((s * 6.1, h / 2, d / 2), (3.6, h, .1), "Corrugated")
    return p


def pumpjack():
    p = Part("Pumpjack")
    p.box((0, .15, 0), (2.4, .3, 8), "Concrete")
    for s in (-1, 1):
        p.cyl((s * .9, .3, -.9), (0, 4.6, 0), .13, None, "Rust", 6); p.cyl((s * .9, .3, .9), (0, 4.6, 0), .13, None, "Rust", 6)
        p.cyl((s * .5, 1.2, -3.0), (s * .4, 4.1, -2.9), .08, None, "DarkMetal", 6)
    p.box((0, 4.75, .2), (.4, .55, 6.8), "Hazard", rot=(9, 0, 0)); p.box((0, 4.1, 3.7), (.5, 1.9, .8), "Rust", rot=(-8, 0, 0)); p.cyl((0, .3, 4.0), (0, 3.4, 4.0), .05, None, "Metal", 6)
    p.box((0, 1.1, -2.9), (1.0, 1.6, 1.6), "DarkMetal"); p.box((0, 1.6, -3.9), (1.3, 1.8, .7), "Metal")
    return p


def pylon():
    p = Part("Pylon")
    lattice(p, 4.2, .9, 19, bays=9, r=.11, mat="Metal")
    for y, L in ((14, 5), (17, 3.6)):
        for s in (-1, 1):
            p.cyl((0, y, 0), (s * L, y + .2, 0), .1, .05, "Metal", 5); p.cyl((0, y + 1.2, 0), (s * L, y + .2, 0), .06, None, "Metal", 5)
            p.cyl((s * L, y + .2, 0), (s * L, y - .7, 0), .08, None, "DarkMetal", 6)
    return p


def billboard():
    p, r = Part("Billboard"), random.Random(5)
    for x in (-3.5, 0, 3.5):
        p.box((x, 3.5, -.2), (.28, 7, .28), "Rust"); p.cyl((x, 0, -2.4), (x, 5.2, -.3), .1, None, "Rust", 6)
    for i in range(6):
        if i != 4:
            p.box((-4.1 + i * 1.65, 6.2 + r.uniform(-.1, .1), 0), (1.62, 3.9, .08), r.choice(("Banner", "White", "Banner", "Corrugated")), rot=(r.uniform(-2, 2), 0, r.uniform(-1.5, 1.5)))
    p.box((0, 4.1, .35), (9.6, .1, .8), "DarkMetal")
    return p


def container():
    p = Part("Container")
    p.box((0, 1.3, 0), (2.4, 2.5, 6), "Corrugated")
    for sx in (-1, 1):
        for sz in (-1, 1):
            p.box((sx * 1.2, 1.3, sz * 3), (.16, 2.62, .16), "Rust")
        for y in (.06, 2.56):
            p.box((sx * 1.2, y, 0), (.14, .14, 6.1), "Rust")
    for x in (-.55, .55):
        p.cyl((x, .2, 3.05), (x, 2.4, 3.05), .035, None, "Metal", 6)
    return p


def wreck():
    S = dict(SPECS["Warrior"]); S.update(spikes=2, stacks=0, drums=1, blower=False)
    p = body(S); p.name = "Wreck"
    return p


def barrel():
    p = Part("Barrel")
    p.cyl((0, 0, 0), (0, .9, 0), .30, None, "Banner", 18)
    for y in (.03, .3, .6, .88):
        p.ring((0, y, 0), (0, 1, 0), .30, .018, "Rust", 18, 5)
    p.cyl((.13, .9, 0), (.13, .93, 0), .04, None, "DarkMetal", 8)
    return p


def barrier():
    p = Part("Barrier")
    p.loft([(z, [(0, 0), (.32, 0), (.32, .14), (.14, .42), (.10, .85), (0, .85)]) for z in (-1.6, 1.6)], "Concrete")
    for z in (-1, 0, 1):
        p.box((.135, .62, z), (.04, .16, .5), "Hazard", rot=(0, 0, 6)); p.box((-.135, .62, z), (.04, .16, .5), "Hazard", rot=(0, 0, -6))
    return p


def tire_stack():
    p, r = Part("TireStack"), random.Random(2)
    for i in range(5):
        p.ring((r.uniform(-.07, .07), .13 + i * .25, r.uniform(-.07, .07)), (r.uniform(-.05, .05), 1, r.uniform(-.05, .05)), .33, .14, "Rubber", 18, 8)
    return p


def spike_trap():
    p = Part("SpikeTrap")
    p.box((0, .06, 0), (4.2, .10, .5), "DarkMetal")
    for i in range(15):
        for z in (-.12, .12):
            p.spike((-1.96 + i * .28, .10, z), (0, 1, -.35 if z < 0 else .35), .30, .03, "Metal", 5)
    return p


def ramp():
    p = Part("Ramp")
    w, L, h = 7, 9, 2.0
    p._add([(-w / 2, 0, -L / 2), (w / 2, 0, -L / 2), (w / 2, 0, L / 2), (-w / 2, 0, L / 2), (w / 2, h, L / 2), (-w / 2, h, L / 2)],
           [(0, 1, 2, 3), (0, 1, 4, 5), (2, 3, 5, 4), (1, 2, 4), (0, 3, 5)], "Wood")
    n = 9
    for i in range(n):
        t = (i + .5) / n
        p.box((0, h * t + .05, -L / 2 + L * t), (w + .3, .07, L / n * .86), "Rust" if i % 3 else "Hazard", rot=(-math.degrees(math.atan2(h, L)), 0, 0))
    return p


def viaduct():
    """Broken highway overpass, spans x, clearance 9 m."""
    p, r = Part("Viaduct"), random.Random(9)
    for x in (-26, -13, 13, 26):
        p.box((x, 5, 0), (1.8, 10, 5.5), "Concrete", taper=(.85, .92)); p.box((x, 10.2, 0), (2.6, 1.0, 9.6), "Concrete")
    for x0, x1, tilt in ((-33, -13, 0), (-13, 2, -2.2), (13, 33, 0)):
        c = (x0 + x1) / 2
        p.box((c, 11.3, 0), (x1 - x0 - .15, 1.1, 10), "Concrete", rot=(0, 0, tilt))
        for s in (-1, 1):
            p.box((c, 12.3, s * 4.8), (x1 - x0 - .3, .9, .3), "Concrete", rot=(0, 0, tilt))
    for i in range(12):
        z = -4.4 + i * .8
        p.pipe([(1.8, 10.9, z), (2.8 + r.random(), 10.6, z + .1), (3.3 + r.random(), 9.7 + r.random() * .5, z)], .035, "Rust", 5)
        p.pipe([(13.1, 11.2, z), (12.0, 11.0, z), (11.5, 10.2 + r.random() * .6, z + .1)], .035, "Rust", 5)
    return p


def gate(name, half, h, finish):
    p, r = Part(name), random.Random(4)
    for s in (-1, 1):
        q = Part("t"); lattice(q, 1.8, 1.3, h, bays=6, r=.10, mat="Rust")
        import bmesh
        me = bpy.data.meshes.new("t"); bmesh.ops.translate(q.bm, verts=q.bm.verts, vec=U((s * half, 0, 0))); q.bm.to_mesh(me)
        k = len(p.bm.faces); p.bm.from_mesh(me); p.bm.faces.ensure_lookup_table(); idx = p._mat("Rust")
        for f in p.bm.faces[k:]:
            f.material_index = idx
        for i in range(4):
            p.ring((s * half, .16 + i * .28, 1.4), (0, 1, 0), .36, .15, "Rubber", 16, 7)
        for i in range(6):
            p.spike((s * half, 1 + i * (h - 1) / 6, .7), (r.uniform(-.4, .4), .3, 1), .7, .06, "Metal")
        p.cyl((s * half, h, 0), (s * half, h + .9, 0), .22, .30, "DarkMetal", 10); p.ball((s * half, h + 1.15, 0), .34, "Light", (1, 1.3, 1), 10, 8)
    for y in (h - .2, h - 1.7):
        p.cyl((-half, y, 0), (half, y, 0), .11, None, "Rust", 8)
    n = 12
    for i in range(n):
        x0 = -half + 2 * half * i / n; x1 = x0 + 2 * half / n
        p.cyl((x0, h - .2 if i % 2 else h - 1.7, 0), (x1, h - 1.7 if i % 2 else h - .2, 0), .06, None, "Rust", 6)
    if finish:
        c = 1.5 * half / 16
        for i in range(16):
            for j in range(3):
                p.box((-c * 8 + (i + .5) * c, h - .55 - j * c * .8, .16), (c, c * .8, .05), "White" if (i + j) % 2 else "Black")
        for s in (-1, 1):
            p.ball((s * half * .84, h - .7, .25), .62, "Bone", (1, 1.08, 1), 14, 10); p.box((s * half * .84, h - 1.42, .42), (.62, .38, .5), "Bone")
            for e in (-1, 1):
                p.ball((s * half * .84 + e * .24, h - .72, .78), .16, "Black", (1, 1.2, .7), 8, 6); p.spike((s * half * .84 + e * .5, h - .3, .2), (e, .55, 0), .9, .12, "Bone")
    else:
        for k in range(3):
            p.box((-2.2 + k * 2.2, h - .95, .16), (1.9, 1.5, .06), "Banner" if k != 1 else "Hazard", rot=(0, 0, r.uniform(-2, 2)))
        for s in (-1, 1):
            p.box((s * .28, h - .95, .22), (.95, .22, .05), "Black", rot=(0, 0, -s * 42))
    return p


def crate(kind):
    """Pickup: open steel frame with a glowing symbol. Origin at the centre."""
    p, g = Part("Pickup_" + kind), "Glow" + kind
    a = .55
    for x in (-a, a):
        for y in (-a, a):
            p.box((x, y, 0), (.045, .045, 2 * a), "Metal"); p.box((x, 0, y), (.045, 2 * a, .045), "Metal"); p.box((0, x, y), (2 * a, .045, .045), "Metal")
            for z in (-a, a):
                p.box((x, y, z), (.15, .15, .15), "Hazard")
    p.ring((0, -a + .02, 0), (0, 1, 0), .40, .03, g, 28, 6)
    if kind == "Nitro":
        p.cyl((0, -.36, 0), (0, .16, 0), .19, None, g, 16); p.ball((0, .16, 0), .19, g, (1, .7, 1), 16, 8); p.cyl((0, .26, 0), (0, .42, 0), .06, None, "Metal", 10); p.box((0, .42, 0), (.24, .05, .08), "Metal")
    elif kind == "Repair":
        # a wrench: the machine's own item, so it cannot be mistaken for the medkit
        p.box((0, 0, 0), (.13, .46, .12), g); p.ring((0, -.31, 0), (0, 0, 1), .11, .05, g, 18, 8)
        p.box((-.13, .32, 0), (.10, .20, .13), g, rot=(0, 0, 8)); p.box((.13, .32, 0), (.10, .20, .13), g, rot=(0, 0, -8)); p.box((0, .22, 0), (.34, .11, .13), g)
    elif kind == "Medkit":
        p.box((0, -.03, 0), (.74, .56, .34), "White"); p.box((0, .30, 0), (.26, .10, .10), "DarkMetal")
        for z in (-.18, .18):
            p.box((0, -.03, z), (.36, .13, .03), g); p.box((0, -.03, z), (.13, .36, .03), g)
        for x in (-.38, .38):
            p.box((x, -.03, 0), (.03, .13, .24), g); p.box((x, -.03, 0), (.03, .36, .09), g)
    elif kind == "Ammo":
        for x in (-.22, 0, .22):
            p.cyl((x, -.34, 0), (x, .12, 0), .085, None, g, 12); p.cyl((x, .12, 0), (x, .36, 0), .085, .015, "Metal", 12)
    elif kind == "Armor":
        p.loft([(-.06, [(0, -.40), (.16, -.24), (.29, -.02), (.29, .28), (.14, .33), (0, .40)]), (.06, [(0, -.40), (.16, -.24), (.29, -.02), (.29, .28), (.14, .33), (0, .40)])], g)
    elif kind == "EMP":
        p.ball((0, 0, 0), .17, g)
        for ax in ((0, 1, 0), (1, .4, 0), (-1, .4, 0)):
            p.ring((0, 0, 0), ax, .36, .03, g, 24, 6)
    elif kind == "Mine":
        p.cyl((0, -.13, 0), (0, .05, 0), .33, .27, "DarkMetal", 18); p.ball((0, .06, 0), .12, g)
        for k in range(8):
            t = k * math.pi / 4; p.spike((math.cos(t) * .28, 0, math.sin(t) * .28), (math.cos(t), .4, math.sin(t)), .18, .035, "Metal")
    return p


def mine():
    p = Part("Mine")
    p.cyl((0, 0, 0), (0, .16, 0), .50, .42, "DarkMetal", 20); p.ring((0, .08, 0), (0, 1, 0), .47, .05, "Rust", 20, 6); p.cyl((0, .16, 0), (0, .21, 0), .15, .12, "Metal", 12); p.ball((0, .22, 0), .07, "GlowMine", seg=10, rings=6)
    for k in range(8):
        t = k * math.pi / 4; p.spike((math.cos(t) * .38, .12, math.sin(t) * .38), (math.cos(t), .9, math.sin(t)), .22, .035, "Metal")
    return p


def rocket():
    p = Part("Rocket")
    p.cyl((0, 0, -.38), (0, 0, .22), .055, None, "Metal", 12); p.cyl((0, 0, .22), (0, 0, .48), .085, .01, "Banner", 12); p.cyl((0, 0, -.44), (0, 0, -.38), .045, .055, "DarkMetal", 12)
    for k in range(4):
        t = k * math.pi / 2 + .785; p.box((math.cos(t) * .10, math.sin(t) * .10, -.30), (.13, .012, .16), "Rust", rot=(0, 0, math.degrees(t)))
    return p


def corpse_pole():
    p = Part("SkullPole")
    p.cyl((0, -.3, 0), (0, 3.2, 0), .07, .05, "Wood", 7); p.cyl((-.6, 2.5, 0), (.6, 2.6, 0), .045, None, "Wood", 6)
    p.ball((0, 3.25, 0), .20, "Bone", (1, 1.1, 1), 12, 8); p.box((0, 3.05, .07), (.19, .11, .15), "Bone"); p.box((.02, 1.9, .02), (1.0, 1.1, .03), "Banner", rot=(2, 0, 3))
    for e in (-1, 1):
        p.ball((e * .075, 3.26, .17), .05, "Black", seg=8, rings=5)
    return p


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    env = {
        "Rock_A": rock("Rock_A", 1, 1.0, (1.2, .8, 1.0)), "Rock_B": rock("Rock_B", 2, 1.0, (1.0, 1.25, .8)),
        "Rock_C": rock("Rock_C", 3, 1.0, (1.6, .65, 1.1)), "Rock_D": rock("Rock_D", 4, 1.0, (.8, 1.9, .9), cuts=12),
        "Mesa_A": mesa("Mesa_A", 1, 26, 34), "Mesa_B": mesa("Mesa_B", 2, 17, 46, 20, 48, .5), "Mesa_C": mesa("Mesa_C", 5, 40, 26, 13, 64, .3),
        "DeadTree": dead_tree(3), "DryBush": bush(4), "Shack_A": shack(1, 4.6, 3.8, 2.7), "Shack_B": shack(8, 6.8, 4.6, 3.1),
        "WaterTower": water_tower(), "RefineryTower": refinery_tower(), "StorageTank": storage_tank(), "Warehouse": warehouse(),
        "Pumpjack": pumpjack(), "Pylon": pylon(), "Billboard": billboard(), "Container": container(), "Wreck": wreck(),
        "Barrel": barrel(), "Barrier": barrier(), "TireStack": tire_stack(), "SpikeTrap": spike_trap(), "Ramp": ramp(),
        "Viaduct": viaduct(), "SkullPole": corpse_pole(),
        "CheckpointGate": gate("CheckpointGate", 13, 8.5, False), "FinishGate": gate("FinishGate", 13, 10, True),
        "Mine": mine(), "Rocket": rocket(),
    }
    for k in ("Nitro", "Repair", "Ammo", "Armor", "EMP", "Mine", "Medkit"):
        env["Pickup_" + k] = crate(k)
    natural = ("Rock", "Mesa", "Dry", "Dead")
    x, objs, place = 0, [], {}
    for name, part in env.items():
        part.name = name
        nat = name.startswith(natural)
        o = part.finish(0 if nat else .015, 52 if name.startswith(("Rock", "Mesa")) else 38)
        if name not in SCANNED:
            export(os.path.join(OUT, name + ".fbx"), [o])
        objs.append(o)
        print("TRIS", name, tris([o]))
    prev = os.environ.get("RR_PREVIEW")

    def row(names, gap, z):
        cx = 0
        for n in names:
            o = bpy.data.objects[n]; half = max(o.dimensions.x / 2, .3)
            cx += half + gap; o.location = U((cx, 0, z)); cx += half
        return cx
    small = ["Rock_A", "Rock_B", "Rock_C", "Rock_D", "DeadTree", "DryBush", "Barrel", "Barrier", "TireStack", "SpikeTrap", "SkullPole", "Mine", "Rocket"]
    crates = [n for n in env if n.startswith("Pickup")]
    big = ["Shack_A", "Shack_B", "Container", "Wreck", "Ramp", "Pumpjack", "Billboard", "WaterTower", "StorageTank", "Warehouse", "RefineryTower", "Pylon"]
    giant = ["CheckpointGate", "FinishGate", "Viaduct", "Mesa_A", "Mesa_B", "Mesa_C"]
    w0, w1, w2, w3 = row(small, .7, 0), row(crates, .5, -40), row(big, 2.5, -90), row(giant, 6, -200)
    if prev:
        G = lambda ns: [bpy.data.objects[n] for n in ns]
        studio(G(small), os.path.join(prev, "p_small.png"), (w0 / 2, 5, 24), (w0 / 2, 1.2, 0), (1500, 420))
        studio(G(crates), os.path.join(prev, "p_crates.png"), (w1 / 2, 2, -30), (w1 / 2, 0, -40), (1200, 330))
        studio(G(big), os.path.join(prev, "p_big.png"), (w2 / 2, 26, 38), (w2 / 2, 5, -90), (1600, 560))
        studio(G(giant), os.path.join(prev, "p_giant.png"), (w3 / 2, 60, 130), (w3 / 2, 10, -200), (1600, 520))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "RoadRage_Props.blend"))
