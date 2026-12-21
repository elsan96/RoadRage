"""Builds the three ROAD RAGE vehicles and their crew.
Run: blender -b --factory-startup -P build_vehicles.py -- <output Models folder>"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
from mathutils import Vector
from rrmesh import *

OUT = sys.argv[sys.argv.index("--") + 1]
HERE = os.path.dirname(os.path.abspath(__file__))

# zf/zr nose and tail, w half width, yb underside, belt body height, roof, wz* axle positions, r* wheel radii,
# tw half track, cab (rear, front) of cabin, tz turret z
SPECS = {
    "Scout": dict(zf=2.05, zr=-1.95, w=.80, yb=.42, belt=.92, roof=1.46, wzf=1.36, wzr=-1.28, rf=.42, rr=.48, tw=.90,
                  cab=(-.62, .62), tz=-.12, plates=0, spikes=7, blower=False, stacks=0, drums=1),
    "Warrior": dict(zf=2.45, zr=-2.35, w=.95, yb=.44, belt=1.02, roof=1.58, wzf=1.55, wzr=-1.50, rf=.46, rr=.53, tw=1.03,
                    cab=(-.72, .70), tz=-.14, plates=1, spikes=11, blower=True, stacks=2, drums=2),
    "Juggernaut": dict(zf=2.85, zr=-2.75, w=1.14, yb=.62, belt=1.42, roof=2.08, wzf=1.80, wzr=-1.75, rf=.62, rr=.66, tw=1.24,
                       cab=(-.70, .86), tz=.02, plates=2, spikes=13, blower=False, stacks=4, drums=3),
}


def side(f):
    for s in (-1, 1):
        f(s)


def wheel(name, r, w, lugs=18):
    p = Part(name)
    p.ring((0, 0, 0), (1, 0, 0), r - w * .42, w * .5, "Rubber", seg=28, tube=10, flat=.84)
    for i in range(lugs):
        a = 2 * math.pi * i / lugs
        for s in (-1, 1):
            b = a + s * .07
            p.box((s * w * .22, math.cos(b) * (r - .012), math.sin(b) * (r - .012)), (w * .42, .05, r * .13), "Rubber",
                  rot=(math.degrees(b), 0, 0))
    rim = r - w * .72
    p.cyl((-w * .34, 0, 0), (w * .34, 0, 0), rim, rim, "DarkMetal", 20)
    for s in (-1, 1):
        p.ring((s * w * .36, 0, 0), (1, 0, 0), rim * .95, .022, "Rust", seg=20, tube=6)
        p.cyl((s * w * .30, 0, 0), (s * w * .52, 0, 0), rim * .30, rim * .2, "Metal", 10)
        for i in range(6):
            a = 2 * math.pi * i / 6
            c = Vector((s * w * .38, math.cos(a), math.sin(a)))
            p.box((c.x, c.y * rim * .58, c.z * rim * .58), (.03, rim * .66, rim * .22), "Metal", rot=(math.degrees(a), 0, 0))
            p.cyl((s * w * .44, c.y * rim * .38, c.z * rim * .38), (s * w * .48, c.y * rim * .38, c.z * rim * .38), .017, None, "Rust", 6)
    return p


def body(S):
    p = Part("Body")
    w, yb, belt, zf, zr = S["w"], S["yb"], S["belt"], S["zf"], S["zr"]
    cr, cf = S["cab"]

    def sec(z, kw, lo, hi, crown=.05):
        W = w * kw
        return z, [(0, lo), (W * .82, lo), (W, lo + .13), (W * 1.0, (lo + hi) / 2 + .04), (W * .98, hi - .10), (W * .90, hi), (W * .45, hi + crown * .8), (0, hi + crown)]
    secs = [sec(zr, .86, yb + .12, belt - .08, .02), sec(zr + .12, .95, yb + .04, belt - .02, .02), sec(S["wzr"], 1, yb, belt + .02, .02),
            sec(cr, 1, yb, belt, .03), sec(cf, 1, yb, belt, .03), sec(cf + (zf - cf) * .45, .99, yb, belt - .03, .08),
            sec(zf - .25, .95, yb + .02, belt - .12, .06), sec(zf - .06, .90, yb + .08, belt - .18, .04), sec(zf, .82, yb + .14, belt - .26, .02)]
    floor = yb + .14
    cuts = [("box", (0, floor + 1, (cr + cf) / 2 + .02), (w * 1.56, 2, cf - cr - .14)),
            ("box", (0, floor + .1 + 1, (zr + cr) / 2), (w * 1.56, 2, cr - zr - .22))]
    for s in (-1, 1):
        for z, r in ((S["wzf"], S["rf"]), (S["wzr"], S["rr"])):
            cuts.append(("cyl", (s * (S["tw"] - .24), r, z), (s * 3, r, z), r + .12))
    p.loft(secs, "Paint", cuts)

    # fender flares, chassis rails, axles
    def flares(s):
        for z, r in ((S["wzf"], S["rf"]), (S["wzr"], S["rr"])):
            p.ring((s * (w + .02), r, z), (1, 0, 0), r + .13, .055, "Rust", seg=14, tube=6, arc=(-88, 88))
            for a in range(-75, 76, 25):
                t = math.radians(a)
                p.cyl((s * (w + .05), r + math.cos(t) * (r + .13), z + math.sin(t) * (r + .13)),
                      (s * (w + .085), r + math.cos(t) * (r + .13), z + math.sin(t) * (r + .13)), .016, None, "Metal", 6)
        p.box((s * w * .55, yb - .02, 0), (.12, .12, zf - zr - .5), "DarkMetal")
        p.pipe([(s * (w + .05), yb + .06, S["wzf"] - S["rf"] - .2), (s * (w + .07), yb + .04, S["wzr"] + S["rr"] + .22)], .055, "Metal", 10)
    side(flares)
    for z, r in ((S["wzf"], S["rf"]), (S["wzr"], S["rr"])):
        p.cyl((-S["tw"], r, z), (S["tw"], r, z), .055, None, "DarkMetal", 8)
        p.ball((0, r, z), .15, "DarkMetal", (1, .9, 1), 10, 7)

    # roll cage and roof
    rf, rw = S["roof"], w * .74
    top = rf - .02
    zA, zB, zC = cf - .02, cr + .06, cr - .55
    base = belt - .02
    r0 = .038 if S["plates"] < 2 else .052

    def cage(s):
        p.pipe([(s * w * .86, base, zA), (s * rw, top, zA - .42), (s * rw, top, zB)], r0, "DarkMetal")
        p.pipe([(s * w * .86, base, zB), (s * rw, top, zB), (s * w * .84, base, zC)], r0, "DarkMetal")
        p.pipe([(s * w * .86, base, (zA + zB) / 2 - .05), (s * rw, top, (zA + zB) / 2 - .05)], r0 * .8, "DarkMetal")
        if S["plates"]:
            for k in range(3):
                y = base + .12 + k * .13
                p.box((s * w * (.88 - k * .035), y, (zA + zB) / 2 - .26), (.022, .07, (zA - zB) * .46), "Rust", rot=(0, 0, s * 12))
    side(cage)
    for z in (zA - .42, zB):
        p.cyl((-rw, top, z), (rw, top, z), r0, None, "DarkMetal", 8)
    # roof plate with the gunner hatch left open (four strips around the ring)
    tz = S["tz"]; hr = .36
    zf0, zb0 = zA - .42, zB
    p.box((0, top + .03, (zf0 + tz + hr) / 2), (rw * 2, .05, max(zf0 - tz - hr, .06)), "Paint")
    p.box((0, top + .03, (zb0 + tz - hr) / 2), (rw * 2, .05, max(tz - hr - zb0, .06)), "Paint")
    side(lambda s: p.box((s * (rw + hr) / 2, top + .03, tz), (rw - hr, .05, hr * 2), "Rust"))
    p.ring((0, top + .07, tz), (0, 1, 0), hr + .03, .035, "Metal", seg=24, tube=6)
    # windscreen: broken frame with mesh bars
    y0, y1 = base + .03, top
    for k in range(-3, 4):
        x = k * w * .22
        p.cyl((x, y0, zA - .01), (x * .86, y1, zA - .41), .011, None, "Metal", 5)
    for k in (1, 2):
        t = k / 3
        p.cyl((-w * .82, y0 + (y1 - y0) * t, zA - .4 * t), (w * .82, y0 + (y1 - y0) * t, zA - .4 * t), .011, None, "Metal", 5)

    # interior: dash, seats, steering wheel, bulkhead
    p.box((0, belt - .1, cf - .16), (w * 1.5, .2, .22), "Leather")
    for s in (-1, 1):
        p.box((s * w * .42, floor + .18, (cr + cf) / 2 - .08), (w * .56, .16, .48), "Leather")
        p.box((s * w * .42, floor + .48, cr + .20), (w * .56, .62, .12), "Leather", rot=(-10, 0, 0))
    p.ring((-w * .42, belt - .01, cf - .36), (0, .45, -1), .16, .017, "DarkMetal", seg=16, tube=6)
    p.box((0, belt - .12, cr - .02), (w * 1.6, .34, .05), "Rust")
    # rear bed: floor grid, side rails, spare wheel
    p.box((0, floor + .12, (zr + cr) / 2), (w * 1.52, .03, cr - zr - .26), "Metal")
    side(lambda s: p.pipe([(s * w * .86, belt, zC), (s * w * .86, belt + .26, zC - .08), (s * w * .84, belt + .26, zr + .16), (s * w * .82, belt - .04, zr + .10)], .026, "DarkMetal"))
    p.cyl((-w * .84, belt + .26, zr + .16), (w * .84, belt + .26, zr + .16), .026, None, "DarkMetal", 8)

    # fuel drums / tank (the FuelTank hit zone)
    for k in range(S["drums"]):
        x = (k - (S["drums"] - 1) / 2) * .42
        p.cyl((x, belt - .22, zr - .03), (x, belt + .30, zr - .03), .185, None, "Banner" if k % 2 == 0 else "Rust", 16)
        for y in (.0, .17, .34):
            p.ring((x, belt - .14 + y, zr - .03), (0, 1, 0), .188, .012, "DarkMetal", seg=16, tube=5)
    p.box((0, belt - .26, zr - .02), (w * 1.3, .05, .42), "DarkMetal")

    # nose: grille, lights, bumper with spikes
    gy = (yb + belt) / 2 - .02
    for k in range(-5, 6):
        p.box((k * w * .10, gy, zf + .01), (.022, (belt - yb) * .42, .05), "DarkMetal")

    def lights(s):
        for k in (0, 1):
            x = s * w * (.60 + .19 * k)
            p.cyl((x, gy + .06, zf - .10), (x, gy + .06, zf + .035), .085, None, "DarkMetal", 14)
            p.cyl((x, gy + .06, zf + .02), (x, gy + .06, zf + .045), .070, None, "Light", 14)
        p.box((s * w * .74, belt - .20, zr + .005), (.24, .09, .05), "TailLight")
        p.cyl((s * rw * .62, top + .13, zA - .46), (s * rw * .62, top + .13, zA - .36), .075, None, "DarkMetal", 12)
        p.cyl((s * rw * .62, top + .13, zA - .37), (s * rw * .62, top + .13, zA - .345), .062, None, "Light", 12)
    side(lights)
    by = yb + .10
    p.cyl((-w * 1.02, by, zf + .13), (w * 1.02, by, zf + .13), .085, None, "Rust", 12)
    p.cyl((-w * .92, by + .22, zf + .10), (w * .92, by + .22, zf + .10), .045, None, "DarkMetal", 10)
    side(lambda s: p.box((s * w * .5, by + .08, zf), (.09, .28, .26), "DarkMetal"))
    n = S["spikes"]
    for k in range(n):
        t = k / (n - 1) * 2 - 1
        p.spike((t * w * .98, by, zf + .17), (t * .45, .10, 1), .34 + .10 * (1 - abs(t)), .038, "Metal")
        if k % 2:
            p.spike((t * w * .88, by + .22, zf + .12), (t * .35, .5, 1), .22, .024, "Bone")
    # rear bumper
    p.box((0, yb + .10, zr - .04), (w * 1.86, .16, .10), "Rust")

    # bonnet dressing: blower or scoop, straps, dents plates
    zb = cf + (zf - cf) * .42
    by = belt + .05
    if S["blower"]:
        p.box((0, by + .06, zb), (.40, .16, .56), "DarkMetal")
        p.box((0, by + .21, zb), (.30, .16, .46), "Metal")
        for k in range(6):
            p.box((0, by + .21, zb - .19 + k * .076), (.33, .13, .025), "DarkMetal")
        p.box((0, by + .36, zb + .05), (.36, .15, .34), "Rust", taper=(.8, .7))
        for k in range(3):
            p.cyl((-.10 + .10 * k, by + .38, zb + .20), (-.10 + .10 * k, by + .38, zb + .235), .042, None, "Black", 10)
        side(lambda s: [p.pipe([(s * .20, by + .05, zb - .20 + k * .13), (s * .36, by + .13, zb - .22 + k * .13), (s * .42, by + .30, zb - .26 + k * .13)], .028, "Metal") for k in range(4)])
    else:
        p.box((0, by + .05, zb), (.52, .13, .62), "Rust", taper=(.8, .7))
        p.box((0, by + .05, zb + .30), (.40, .07, .03), "Black")
        side(lambda s: p.box((s * w * .55, by - .01, zb), (.05, .02, .7), "Leather"))
    for k in range(S["stacks"]):
        s = -1 if k % 2 else 1
        z = cr - .10 - .16 * (k // 2)
        x = s * w * .96
        p.pipe([(x, yb + .22, z), (x, S["roof"] + .12, z), (x, S["roof"] + .26, z - .10)], .052, "Metal", 10)
        p.cyl((x, belt + .1, z), (x, S["roof"] - .1, z), .07, None, "Rust", 10)
    # skull ornament
    p.ball((0, belt - .10, zf + .02), .085, "Bone", (1, 1.05, 1), 10, 8)
    p.box((0, belt - .19, zf + .05), (.09, .06, .07), "Bone")
    side(lambda s: p.ball((s * .034, belt - .10, zf + .095), .022, "Black", (1, 1.2, .7), 6, 5))
    return p


def armor(S):
    """Separate object: hidden in Unity once the Armor component is destroyed."""
    p = Part("Armor")
    w, yb, belt = S["w"], S["yb"], S["belt"]
    cr, cf = S["cab"]
    zc = (cr + cf) / 2
    n = 1 + S["plates"]

    def sides(s):
        L = cf - cr + .06
        p.box((s * (w + .045), (yb + belt) / 2 + .06, zc), (.035, (belt - yb) * .74, L), "Rust", rot=(0, 0, s * 2))
        for k in range(n + 1):
            p.box((s * (w + .075), yb + .20 + k * (belt - yb - .2) / (n + 1), zc), (.03, .06, L * .96), "Metal", rot=(0, 0, s * 2))
        for i in range(5):
            for y in (yb + .16, belt - .06):
                z = cr + .06 + i * (L - .18) / 4
                p.cyl((s * (w + .05), y, z), (s * (w + .085), y, z), .018, None, "Metal", 6)
            p.spike((s * (w + .08), (yb + belt) / 2 + .02, cr + .08 + i * (L - .2) / 4), (s, .1, 0), .17, .022, "Metal", 5)
        if S["plates"]:
            p.box((s * w * .92, belt + .22, S["wzr"]), (.03, .34, .90), "Corrugated", rot=(0, 0, s * 6))
        if S["plates"] > 1:
            p.box((s * w * .84, belt + .34, zc + .1), (.05, .30, L * .8), "Metal", rot=(0, 0, s * 10))
            for z, r in ((S["wzf"], S["rf"]), (S["wzr"], S["rr"])):
                p.box((s * (S["tw"] + .19), r + .22, z), (.04, r * .85, r * 1.7), "Rust", taper=(1, .7))
    side(sides)
    if S["plates"] > 1:   # plough
        for s in (-1, 1):
            p.box((s * w * .56, yb + .16, S["zf"] + .44), (w * 1.22, .72, .06), "Metal", rot=(-14, s * 24, 0))
            for k in range(3):
                p.box((s * w * (.22 + .34 * k), yb + .16, S["zf"] + .56 - .15 * k), (.05, .70, .05), "Hazard", rot=(-14, s * 24, 0))
        p.box((0, S["roof"] + .02, cf - .30), (w * 1.45, .30, .05), "Rust", rot=(-28, 0, 0))
    else:
        p.box((0, belt - .02, S["zf"] - .55), (w * 1.0, .03, .36), "Metal", rot=(6, 0, 0))
    return p


def turret(S):
    y = S["roof"] + .06
    yaw = Part("TurretYaw", (0, y, S["tz"]))
    z = S["tz"]
    yaw.ring((0, y, z), (0, 1, 0), .37, .035, "DarkMetal", seg=24, tube=6)
    for s in (-1, 1):
        yaw.box((s * .13, y + .20, z + .36), (.04, .36, .16), "Metal")
        yaw.box((s * .33, y + .30, z + .40), (.34, .50, .025), "Rust", rot=(-8, s * -20, 0))
        yaw.box((s * .33, y + .30, z + .42), (.05, .52, .025), "Metal", rot=(-8, s * -20, 0))
    yaw.box((0, y + .03, z + .36), (.40, .05, .20), "DarkMetal")
    yaw.box((.30, y + .16, z + .22), (.18, .22, .26), "Hazard")
    g = (0, y + .36, z + .36)
    gun = Part("TurretGun", g)
    gun.box((0, g[1], g[2] + .02), (.14, .17, .52), "DarkMetal")
    gun.box((0, g[1] + .10, g[2] - .02), (.10, .04, .36), "Metal")
    heavy = S["plates"] > 1
    for s in ((-1, 1) if heavy else (0,)):
        x = s * .055
        gun.cyl((x, g[1], g[2] + .26), (x, g[1], g[2] + 1.02), .048 if not heavy else .040, None, "DarkMetal", 12)
        for k in range(6):
            gun.ring((x, g[1], g[2] + .34 + k * .10), (0, 0, 1), .050, .011, "Metal", seg=12, tube=5)
        gun.cyl((x, g[1], g[2] + 1.0), (x, g[1], g[2] + 1.22), .024, None, "Metal", 10)
        gun.cyl((x, g[1], g[2] + 1.20), (x, g[1], g[2] + 1.32), .042, .050, "DarkMetal", 10)
    gun.cyl((-.19, g[1] + .02, g[2] - .22), (-.19, g[1] + .02, g[2] + .66), .072, None, "Metal", 14)   # rocket tube
    gun.cyl((-.19, g[1] + .02, g[2] + .64), (-.19, g[1] + .02, g[2] + .70), .088, None, "Rust", 14)
    gun.cyl((-.19, g[1] + .02, g[2] + .695), (-.19, g[1] + .02, g[2] + .705), .064, None, "Black", 14)
    for s in (-1, 1):
        gun.pipe([(s * .06, g[1], g[2] - .22), (s * .13, g[1] - .02, g[2] - .34), (s * .13, g[1] + .10, g[2] - .38)], .015, "Metal")
    return yaw, gun


def limb(p, a, b, r0, r1, mat):
    p.cyl(a, b, r0, r1, mat, 10); p.ball(a, r0 * 1.03, mat, seg=10, rings=7); p.ball(b, r1 * 1.05, mat, seg=10, rings=7)


def head(p, c, style):
    x, y, z = c
    p.ball((x, y, z), .115, "Skin", (.86, 1.1, .98))
    p.cyl((x, y - .20, z - .01), (x, y - .07, z), .055, .05, "Skin", 10)
    p.ring((x, y - .125, z), (0, 1, 0), .082, .042, "Cloth", seg=16, tube=6)
    if style == 0:      # leather flying cap
        p.ball((x, y + .025, z - .015), .125, "Leather", (.92, 1.02, 1.02))
    elif style == 1:    # welded helmet
        p.ball((x, y + .04, z - .01), .137, "Rust", (.95, 1.0, 1.04))
        p.box((x, y + .13, z - .02), (.022, .07, .25), "Metal")
        for k in range(4):
            p.spike((x, y + .15, z - .11 + k * .06), (0, 1, -.2), .10, .012, "Metal", 5)
    else:               # hood
        p.ball((x, y + .02, z - .03), .142, "Cloth", (.94, 1.08, 1.05))
    p.box((x, y - .055, z + .085), (.125, .085, .06), "DarkMetal" if style else "Cloth")
    for s in (-1, 1):
        p.cyl((x + s * .043, y + .018, z + .07), (x + s * .046, y + .018, z + .128), .036, .034, "Leather", 10)
        p.cyl((x + s * .046, y + .018, z + .122), (x + s * .046, y + .018, z + .132), .028, None, "Goggles", 10)
        if style == 2:
            p.cyl((x + s * .055, y - .075, z + .09), (x + s * .085, y - .095, z + .14), .030, None, "Metal", 10)


def torso(p, hips, chest, mat="Leather", pads=True):
    h, c = Vector(hips), Vector(chest)
    m = h.lerp(c, .5)
    p.ball(h, .15, "Cloth", (1.08, .85, .85)); p.ball(m, .155, mat, (1.05, 1.2, .78)); p.ball(c, .175, mat, (1.14, .95, .80))
    p.box(m + Vector((0, -.06, .125)), (.26, .07, .04), "Cloth"); p.box(c + Vector((0, -.02, .125)), (.24, .17, .05), "DarkMetal", rot=(-6, 0, 0))
    p.cyl(c + Vector((-.17, .09, .11)), m + Vector((.14, -.08, .12)), .018, None, "Leather", 6)
    if pads:
        p.ball(c + Vector((.21, .07, 0)), .095, "Rust", (1.05, .75, 1.1)); p.spike(c + Vector((.24, .12, 0)), (.6, 1, 0), .11, .02, "Metal", 5)
        p.ball(c + Vector((-.21, .07, 0)), .085, "Rubber", (1.0, .75, 1.1))


def crew():
    """Three posed riders. Origins are the seat anchors used by the Unity prefab builder."""
    d = Part("Driver")          # origin: hip point on the seat, hands on the wheel ahead
    torso(d, (0, .10, 0), (0, .46, -.05), "Cloth", False)
    head(d, (0, .74, -.03), 0)
    for s in (-1, 1):
        limb(d, (s * .09, .08, .02), (s * .12, .16, .40), .078, .062, "Cloth")
        limb(d, (s * .12, .16, .40), (s * .11, -.10, .62), .060, .048, "Leather")
        limb(d, (s * .20, .52, -.04), (s * .25, .30, .14), .055, .045, "Cloth")
        limb(d, (s * .25, .30, .14), (s * .14, .40, .36), .044, .036, "Skin")
        d.ball((s * .14, .40, .37), .047, "Leather", seg=8, rings=6)
    g = Part("Gunner")          # origin: ring centre at roof level, hands on the grips
    torso(g, (0, -.42, -.12), (0, .10, -.10))
    head(g, (0, .40, -.06), 1)
    for s in (-1, 1):
        limb(g, (s * .10, -.44, -.12), (s * .13, -.86, -.08), .085, .068, "Cloth")
        limb(g, (s * .22, .16, -.10), (s * .30, .02, .02), .058, .046, "Cloth")
        limb(g, (s * .30, .02, .02), (s * .13, .30, .02), .045, .036, "Skin")
        g.ball((s * .13, .32, .01), .047, "Leather", seg=8, rings=6)
    lo = Part("ShooterLegs")    # origin: bed floor
    for s in (-1, 1):
        limb(lo, (s * .10, .62, 0), (s * .19, .34, .16 * s), .085, .064, "Cloth")
        limb(lo, (s * .19, .34, .16 * s), (s * .20, .05, .06 * s), .062, .050, "Leather")
        lo.box((s * .20, .035, .06 * s + .05), (.10, .07, .26), "Leather")
    lo.ball((0, .64, 0), .15, "Cloth", (1.1, .8, .9))
    up = Part("ShooterUpper", (0, .66, 0))
    torso(up, (0, .70, 0), (0, 1.06, .02))
    head(up, (0, 1.34, .05), 2)
    limb(up, (.21, 1.10, .02), (.29, .96, .16), .056, .045, "Cloth"); limb(up, (.29, .96, .16), (.13, 1.08, .24), .044, .036, "Skin")
    limb(up, (-.21, 1.10, .02), (-.22, .98, .26), .056, .045, "Cloth"); limb(up, (-.22, .98, .26), (.02, 1.10, .50), .044, .036, "Skin")
    for q in ((.12, 1.09, .25), (.04, 1.11, .51)):
        up.ball(q, .045, "Leather", seg=8, rings=6)
    rx, ry = .09, 1.17                                     # rifle
    up.box((rx, ry, .32), (.05, .085, .36), "DarkMetal"); up.box((rx, ry - .02, .06), (.045, .10, .20), "Wood", rot=(8, 0, 0))
    up.box((rx, ry - .12, .34), (.035, .17, .07), "Metal", rot=(-14, 0, 0)); up.box((rx, ry - .01, .56), (.05, .06, .20), "Wood")
    up.cyl((rx, ry + .005, .60), (rx, ry + .005, .96), .014, None, "Metal", 8); up.cyl((rx, ry + .005, .94), (rx, ry + .005, 1.02), .021, None, "DarkMetal", 8)
    up.cyl((rx, ry + .075, .24), (rx, ry + .075, .42), .024, None, "Black", 10)
    return d, g, lo, up


def studio(objs, path, cam, look, res=(1100, 640)):
    sc = bpy.context.scene
    for o in bpy.data.objects:
        if o.type == "MESH":
            o.hide_render = o not in objs
    if "Cam" not in bpy.data.objects:
        c = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam")); sc.collection.objects.link(c); sc.camera = c
        for n, rot, e, col in (("Key", (50, 0, 40), 4, (1, .85, .65)), ("Fill", (60, 0, -120), 1.5, (.6, .7, 1))):
            l = bpy.data.lights.new(n, "SUN"); l.energy, l.color = e, col
            lo = bpy.data.objects.new(n, l); lo.rotation_euler = [math.radians(a) for a in rot]; sc.collection.objects.link(lo)
        sc.world = bpy.data.worlds.new("W"); sc.world.use_nodes = True
        bg = next(n for n in sc.world.node_tree.nodes if n.type == "BACKGROUND")
        bg.inputs[0].default_value, bg.inputs[1].default_value = (.35, .30, .27, 1), .8
        sc.render.engine = "BLENDER_EEVEE"
    c = bpy.data.objects["Cam"]
    c.location = U(cam); c.rotation_euler = (U(look) - U(cam)).to_track_quat("-Z", "Y").to_euler()
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    prev = os.environ.get("RR_PREVIEW")
    x = 0
    shown = []
    people = [q.finish(.006, 50) for q in crew()]
    export(os.path.join(OUT, "Crew.fbx"), people)
    print("TRIS Crew", tris(people))
    for name, S in SPECS.items():
        yaw, gun = turret(S)
        parts = [body(S), armor(S), yaw, gun, wheel("WheelF", S["rf"], .30 + .07 * S["plates"]), wheel("WheelR", S["rr"], .36 + .08 * S["plates"])]
        objs = [q.finish(.010, 38) for q in parts]
        export(os.path.join(OUT, f"Vehicle_{name}.fbx"), objs)
        print("TRIS", name, tris(objs))
        # lay out a display copy in the .blend with wheels and crew in place
        wf, wr = objs[4], objs[5]
        ex = []
        for w0, zz, rr in ((wf, S["wzf"], S["rf"]), (wr, S["wzr"], S["rr"])):
            for s in (-1, 1):
                c = w0.copy(); bpy.context.scene.collection.objects.link(c); c.location = U((s * S["tw"], rr, zz)); ex.append(c)
        anchors = [(-S["w"] * .42, S["yb"] + .40, sum(S["cab"]) / 2 - .10), (0, S["roof"] + .06, S["tz"])]
        bed = (0, S["yb"] + .28, (S["zr"] + S["cab"][0]) / 2 + .05)
        for o, a in zip(people, (anchors[0], anchors[1], bed, (bed[0], bed[1] + .66, bed[2]))):
            c = o.copy(); bpy.context.scene.collection.objects.link(c); c.location = U(a); ex.append(c)
        bpy.data.objects.remove(wf); bpy.data.objects.remove(wr)
        group = objs[:4] + ex
        for o in group:
            o.name = f"{name}_{o.name.split('.')[0]}"
            o.location += U((x, 0, 0))
        shown += group
        x += 4.2
    for o in people:
        bpy.data.objects.remove(o)
    if prev:
        studio(shown, os.path.join(prev, "veh_front.png"), (7.5, 3.4, 9.5), (4.0, .8, 0), (1400, 700))
        studio(shown, os.path.join(prev, "veh_rear.png"), (0.5, 3.6, -9.5), (4.0, .8, 0), (1400, 700))
        studio(shown, os.path.join(prev, "veh_close.png"), (7.6, 2.3, 4.6), (4.2, .9, 0), (1400, 800))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "RoadRage_Vehicles.blend"))
