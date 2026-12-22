"""Builds the scenery the other eleven maps need: trees, ferns, ruins, lamps, ice, shipwreck.
Run: blender -b --factory-startup -P build_props_biomes.py -- <output Models folder> [preview.png]"""
import sys, os, math, random
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
from mathutils import Vector, noise
import rrmesh
from rrmesh import *
from build_vehicles import studio

ARGS = sys.argv[sys.argv.index("--") + 1:]
OUT = ARGS[0]
rrmesh.PALETTE.update(Leaf=(.10, .20, .05), Ice=(.45, .70, .85), Lamp=(1, .75, .45), Neon=(.1, .9, .8))


def blade(p, a, d, up, L, w, droop, mat, seg=4):
    """Flat tapering leaf that bends down along its length; both sides are modelled."""
    d, up = Vector(d).normalized(), Vector(up).normalized()
    side = d.cross(up).normalized(); vs = []
    pos = Vector(a)
    for i in range(seg + 1):
        t = i / seg
        k = w * (1 - t) ** .7 * min(1, .35 + t * 3) if i < seg else .004
        vs += [pos + side * k + up * .015, pos - side * k + up * .015]
        dd = (d - Vector((0, 1, 0)) * droop * t * 1.6).normalized(); pos = pos + dd * L / seg
    fs = [(2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2) for i in range(seg)]
    p._add(vs, fs, mat)
    p._add([v - up * .03 for v in vs], [tuple(reversed(f)) for f in fs], mat)


def pine(seed, h):
    p, r = Part("Pine"), random.Random(seed)
    p.cyl((0, -.4, 0), (r.uniform(-.1, .1), h, r.uniform(-.1, .1)), .024 * h + .05, .03, "Wood", 8)
    y = h * .09
    while y < h * .97:
        k = 1 - y / h; L = h * .27 * (k ** .8) + .25; n = int(8 + 7 * k)
        for i in range(n):
            a = 2 * math.pi * (i + r.random() * .7) / n; d = (math.cos(a), r.uniform(-.12, .12), math.sin(a))
            blade(p, (0, y + r.uniform(-.12, .12), 0), d, (0, 1, 0), L * r.uniform(.78, 1.1), L * .27, r.uniform(.3, .6), "Leaf", 3)
        y += h * .034 + .05 * k
    return p


def broad(seed, h):
    p, r = Part("BroadTree"), random.Random(seed)
    tips = []

    def grow(a, d, L, rad, n):
        b = a + d * L; p.cyl(a, b, rad, rad * .68, "Wood", 7 if n > 1 else 5)
        if n == 0:
            tips.append(b); return
        for _ in range(3):
            grow(b, (d + Vector((r.uniform(-1, 1), r.uniform(0, .5), r.uniform(-1, 1))) * .72).normalized(), L * r.uniform(.6, .78), rad * .6, n - 1)
    grow(Vector((0, -.3, 0)), Vector((.05, 1, .03)).normalized(), h * .34, h * .035, 2)
    for t in tips:
        s = h * r.uniform(.17, .25)
        for _ in range(58):
            d = Vector((r.gauss(0, 1), r.gauss(.15, .8), r.gauss(0, 1))).normalized(); a = t + d * s * r.uniform(.35, 1)
            e = Vector((r.gauss(0, 1), r.gauss(0, .5), r.gauss(0, 1))).normalized()
            blade(p, a, e, d, .95, .40, .25, "Leaf", 2)
    return p


def fern(seed):
    p, r = Part("Fern"), random.Random(seed)
    for i in range(16):
        a = 2 * math.pi * (i + r.random()) / 16; blade(p, (0, .02, 0), (math.cos(a), r.uniform(.6, 1.5), math.sin(a)), (0, 1, 0), r.uniform(.7, 1.15), r.uniform(.08, .13), r.uniform(.8, 1.2), "Leaf", 5)
    return p


def grass_tuft(seed):
    p, r = Part("GrassTuft"), random.Random(seed)
    for i in range(26):
        a = r.uniform(0, 6.28); q = r.uniform(0, .3); blade(p, (math.cos(a) * q, -.03, math.sin(a) * q), (math.cos(a) * .5, r.uniform(1.0, 2.2), math.sin(a) * .5), (math.cos(a), .2, math.sin(a)), r.uniform(.35, .75), .022, r.uniform(.3, .8), "Leaf", 3)
    return p


def ruin(name, seed, w, d, floors):
    """Bombed-out concrete frame building."""
    p, r = Part(name), random.Random(seed)
    H = 3.4; nx, nz = max(2, round(w / 4)), max(2, round(d / 4)); alive = {}
    for f in range(floors):
        for i in range(nx + 1):
            for k in range(nz + 1):
                ok = (f == 0 or alive.get((f - 1, i, k))) and r.random() > (0 if f == 0 else .10 + .13 * f); alive[f, i, k] = ok
                x, z = -w / 2 + i * w / nx, -d / 2 + k * d / nz
                if ok:
                    full = r.random() > .12 or f == 0; p.box((x, f * H + (H if full else H * .6) / 2, z), (.42, H if full else H * .6, .42), "Concrete")
                    if not full:
                        for e in range(3):
                            p.cyl((x + r.uniform(-.13, .13), f * H + H * .55, z + r.uniform(-.13, .13)), (x + r.uniform(-.4, .4), f * H + H * .6 + r.uniform(.5, 1.1), z + r.uniform(-.4, .4)), .022, None, "Rust", 4)
        for i in range(nx):
            for k in range(nz):
                c = [alive.get((f, i + a, k + b)) for a in (0, 1) for b in (0, 1)]; x, z = -w / 2 + (i + .5) * w / nx, -d / 2 + (k + .5) * d / nz
                if sum(map(bool, c)) == 4 and r.random() > .10:
                    p.box((x, (f + 1) * H + .13, z), (w / nx + .3, .28, d / nz + .3), "Concrete", rot=(r.uniform(-.6, .6), 0, r.uniform(-.6, .6)))
                elif sum(map(bool, c)) == 3:
                    p.box((x, (f + .62) * H, z), (w / nx, .26, d / nz), "Concrete", rot=(r.uniform(-24, 24), r.uniform(-8, 8), r.uniform(-24, 24)))
        for i in range(nx):
            for z in (-d / 2, d / 2):
                if alive[f, i, 0 if z < 0 else nz] and r.random() > .32:
                    x = -w / 2 + (i + .5) * w / nx; q = r.uniform(.9, 1.3) if r.random() < .6 else H; p.box((x, f * H + q / 2, z), (w / nx - .4, q, .2), "Concrete" if r.random() < .7 else "Rust")
        for k in range(nz):
            for x in (-w / 2, w / 2):
                if alive[f, 0 if x < 0 else nx, k] and r.random() > .32:
                    z = -d / 2 + (k + .5) * d / nz; q = r.uniform(.9, 1.3) if r.random() < .6 else H; p.box((x, f * H + q / 2, z), (.2, q, d / nz - .4), "Concrete")
    for _ in range(16):
        a = r.uniform(0, 6.28); q = r.uniform(.4, .62) * max(w, d); s = r.uniform(.3, 1.0); p.box((math.cos(a) * q, s * .2, math.sin(a) * q), (s * 1.6, s * .6, s), "Concrete", rot=(r.uniform(-30, 30), r.uniform(0, 360), r.uniform(-30, 30)))
    return p


def lamp():
    p = Part("LampPost")
    p.cyl((0, 0, 0), (0, .5, 0), .20, .16, "Concrete", 10); p.pipe([(0, .4, 0), (0, 8.2, 0), (0, 9.0, .9), (0, 9.1, 2.4)], .085, "Rust", 8)
    p.box((0, 9.06, 2.9), (.42, .16, 1.1), "DarkMetal"); p.box((0, 8.96, 2.95), (.34, .06, .9), "Lamp")
    return p


def neon_sign():
    p = Part("NeonSign")
    for x in (-2.6, 2.6):
        p.box((x, 3.4, -.15), (.24, 6.8, .24), "Rust")
    p.box((0, 5.6, 0), (6.2, 2.6, .16), "DarkMetal")
    for a, b in (((-2.8, 4.5), (2.8, 4.5)), ((2.8, 4.5), (2.8, 6.7)), ((2.8, 6.7), (-2.8, 6.7)), ((-2.8, 6.7), (-2.8, 4.5))):
        p.cyl((a[0], a[1], .13), (b[0], b[1], .13), .045, None, "Neon", 6)
    for k in range(3):
        x = -1.6 + k * 1.5; p.cyl((x - .5, 6.2, .13), (x + .3, 5.6, .13), .07, None, "Neon", 6); p.cyl((x + .3, 5.6, .13), (x - .5, 5.0, .13), .07, None, "Neon", 6)
    return p


def ice(seed):
    p, r = Part("IceSpike"), random.Random(seed)
    for i in range(7):
        a = r.uniform(0, 6.28); L = r.uniform(1.2, 3.2) if i else 4.6; q = 0 if i == 0 else r.uniform(.4, 1.0)
        b = Vector((math.cos(a) * q, -.4, math.sin(a) * q)); d = Vector((math.cos(a) * .35, 1, math.sin(a) * .35)).normalized() if i else Vector((.08, 1, .05)).normalized()
        w = L * .15; p.cyl(b, b + d * L * .62, w, w * .78, "Ice", 6); p.cyl(b + d * L * .62, b + d * L, w * .78, .02, "Ice", 6)
    return p


def ship():
    """Rusting coaster lying on a dried-out seabed."""
    p, r = Part("ShipWreck"), random.Random(12); secs = []
    for z, w, k, sh in ((-19, 3.6, 1.6, 7.4), (-14, 4.6, .3, 7.0), (-4, 5.0, 0, 6.6), (6, 4.9, 0, 6.6), (13, 3.6, .1, 7.4), (18, 1.5, .7, 8.4), (21, .16, 2.4, 9.2)):
        secs.append((z, [(0, k), (w * .62, k + .2), (w * .93, k + 1.7), (w, sh), (0, sh + .05)]))
    p.loft(secs, "Rust", cuts=[("box", (0, 6.6, -1), (6.8, 5.2, 6.5)), ("box", (0, 6.6, 8), (6.0, 5.2, 6)), ("cyl", (3, 2.6, 2), (8, 2.4, 2), 1.5), ("cyl", (3, 3.2, 5.6), (8, 3.6, 5.6), .9)])
    p.box((0, 9.0, -14), (7.2, 3.8, 6), "White"); p.box((0, 12.0, -14.4), (6.2, 2.4, 4.4), "White"); p.box((0, 12.3, -12.15), (5.4, .8, .12), "Black"); p.cyl((0, 13.2, -15.4), (0, 16.4, -15.8), .95, .85, "Banner", 16)
    for z in (3, 14):
        p.cyl((0, 7, z), (0, 15, z), .22, .14, "Rust", 8); p.cyl((0, 8.4, z), (2.6, 13.4, z - 3.4), .10, None, "Rust", 6)
    for z in range(-18, 19, 2):
        for s in (-1, 1):
            w = 4.7 if -14 <= z <= 10 else 3.0; p.cyl((s * w, 6.9, z), (s * w, 7.9, z), .035, None, "Rust", 4)
    return p


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    env = {"Pine_A": pine(1, 11), "Pine_B": pine(2, 7.5), "BroadTree": broad(3, 9), "Fern": fern(4), "GrassTuft": grass_tuft(5), "Ruin_A": ruin("Ruin_A", 6, 12, 9, 3), "Ruin_B": ruin("Ruin_B", 9, 9, 13, 5),
           "LampPost": lamp(), "NeonSign": neon_sign(), "IceSpike": ice(7), "ShipWreck": ship()}
    x = 0; objs = []
    for name, part in env.items():
        part.name = name; soft = name in ("Pine_A", "Pine_B", "BroadTree", "Fern", "GrassTuft", "IceSpike")
        o = part.finish(0 if soft else .02, 60 if soft and name != "IceSpike" else 32)
        if not soft or name == "IceSpike":      # the plants come from build_nature.py (scans)
            export(os.path.join(OUT, name + ".fbx"), [o])
        print("TRIS", name, tris([o]))
        half = max(o.dimensions.x / 2, .5); x += half + 1.2; o.location = U((x, 0, 0)); x += half; objs.append(o)
    if len(ARGS) > 1:
        studio(objs, ARGS[1], (x / 2, 16, 62), (x / 2, 4.5, 0), (1800, 560))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(os.path.dirname(os.path.abspath(__file__)), "RoadRage_Biomes.blend"))