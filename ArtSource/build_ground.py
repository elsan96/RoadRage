"""Synthesises the 2K tileable ground set: <name>.jpg (colour), <name>_N.jpg (normal), <name>_M.png (R metal, G occlusion, B height, A smoothness).
Run: blender -b --factory-startup -P build_ground.py -- <Textures folder> [names...]"""
import sys, os, zlib, struct
import numpy as np
import bpy

ARGS = sys.argv[sys.argv.index("--") + 1:]
TEX, ONLY = ARGS[0], ARGS[1:]
N = 2048
F = np.float32
Y, X = np.mgrid[0:N, 0:N].astype(F) / N


def jpg(name, a, q=93):
    im = bpy.data.images.new(name, N, N, alpha=False)
    im.colorspace_settings.name = "Non-Color"
    im.pixels.foreach_set(np.dstack([np.clip(a, 0, 1), np.ones((N, N), F)]).astype(F).ravel())
    im.file_format = "JPEG"
    im.save(filepath=os.path.join(TEX, name + ".jpg"), quality=q)
    bpy.data.images.remove(im)


def png(name, a):
    a = np.clip(a * 255 + .5, 0, 255).astype(np.uint8)[::-1]
    h, w, c = a.shape
    raw = np.concatenate([np.zeros((h, 1), np.uint8), a.reshape(h, w * c)], 1).tobytes()
    ch = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    with open(os.path.join(TEX, name + ".png"), "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + ch(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) + ch(b"IDAT", zlib.compress(raw, 6)) + ch(b"IEND", b""))


KX = (np.fft.rfftfreq(N) * N).astype(F)[None, :]
KY = (np.fft.fftfreq(N) * N).astype(F)[:, None]


def fbm(seed, beta=1.8, lo=1, hi=N / 2, ang=0.0, stretch=1.0):
    """Periodic noise shaped by 1/f^beta; stretch > 1 draws it out along ang (radians)."""
    f = np.fft.rfft2(np.random.default_rng(seed).standard_normal((N, N), F))
    a = KX * np.cos(ang) + KY * np.sin(ang); b = -KX * np.sin(ang) + KY * np.cos(ang)
    r = np.sqrt((a * stretch) ** 2 + (b / stretch ** .3) ** 2); r[0, 0] = 1
    n = np.fft.irfft2(f * np.where((r >= lo) & (r <= hi), r ** -beta, 0), (N, N)).astype(F)
    n = (n - n.mean()) / n.std()
    return np.clip(n / 5 + .5, 0, 1)


def blur(h, px):
    return np.fft.irfft2(np.fft.rfft2(h) * np.exp(-2 * (np.pi * px / N) ** 2 * (KX ** 2 + KY ** 2)), (N, N)).astype(F)


def step(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)


def mix(a, b, t):
    t = t[..., None]; return np.asarray(a, F) * (1 - t) + np.asarray(b, F) * t


def worley(seed, g, warp=None, amp=0.0, jitter=.92):
    """Jittered-grid cells: nearest distance, second nearest, and a random id per cell. Distances in cell units."""
    r = np.random.default_rng(seed)
    ox, oy, idt = (r.random((g, g)).astype(F) for _ in range(3))
    ox = .5 + (ox - .5) * jitter; oy = .5 + (oy - .5) * jitter
    x, y = X * g, Y * g
    if warp is not None:
        x = x + (warp[0] - .5) * amp * g; y = y + (warp[1] - .5) * amp * g
    ix, iy = np.floor(x).astype(np.int32), np.floor(y).astype(np.int32)
    fx, fy = x - ix, y - iy
    d1 = np.full((N, N), 9, F); d2 = d1.copy(); cid = np.zeros((N, N), F)
    for j in (-1, 0, 1):
        for i in (-1, 0, 1):
            a, b = (iy + j) % g, (ix + i) % g
            d = np.hypot(i + ox[a, b] - fx, j + oy[a, b] - fy)
            near = d < d1
            d2 = np.where(near, d1, np.minimum(d2, d)); cid = np.where(near, idt[a, b], cid); d1 = np.where(near, d, d1)
    return d1, d2, cid


def stones(seed, g, warp, size, cover):
    """Rounded, individually shaded pebbles; returns height 0..1, mask and id."""
    d1, d2, c = worley(seed, g, warp, min(.02, .7 / g))
    r = size * (.55 + .45 * ((c * 7.13) % 1))
    m = (c < cover) * step(0, .10, np.minimum(r - d1, (d2 - d1) * .7))
    h = np.sqrt(np.clip(1 - (d1 / r) ** 2, 0, 1)) * m
    return h, m, (c * 31.7) % 1


def save(name, h, c, strength, smooth, wide=26):
    """Occlusion and edge wear come from the height, so light and colour agree."""
    h = h.astype(F)
    cav = h - blur(h, wide); fine = h - blur(h, 5)
    ao = np.clip(1 + np.minimum(cav, 0) * 2.2 + np.minimum(fine, 0) * 2.5, .25, 1)
    c = c * (.55 + .45 * ao)[..., None] * (1 + np.clip(fine, -.12, .12) * 1.1)[..., None]
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength; dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * strength
    n = np.stack([-dx, -dy, np.ones_like(h)], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True)
    jpg(name, c); jpg(name + "_N", n * .5 + .5, 95)
    lo, hi = np.percentile(h, (1, 99)); s = np.broadcast_to(np.asarray(smooth, F), (N, N))
    png(name + "_M", np.dstack([np.zeros((N, N), F), ao, np.clip((h - lo) / (hi - lo), 0, 1), s])[::2, ::2])
    print("GROUND", name, flush=True)


big, mid, fine, grit = fbm(1, 2.3), fbm(2, 1.7, 4), fbm(3, 1.2, 20), fbm(4, .5, 160)
W = (fbm(5, 2.6, 1, 12), fbm(6, 2.6, 1, 12))
W2 = (fbm(7, 2.0, 6, 200), fbm(8, 2.0, 6, 200))


def sand():
    ph = Y * 34 + (W[0] - .5) * 13 + (W2[0] - .5) * 1.4
    t = ph % 1; rip = np.where(t < .7, t / .7, (1 - t) / .3)          # steep lee side, like wind ripples
    rip = blur(rip.astype(F), 2.5) * step(.32, .62, big)
    p, m, c = stones(21, 90, W2, .30, .05)
    h = rip * .42 + mid * .45 + fine * .16 + grit * .07 + p * .35
    col = mix((.60, .42, .26), (.83, .63, .42), np.clip(rip * .35 + mid * .5 + (grit - .5) * .7 + .1, 0, 1))
    col = mix(col, (.70, .47, .31), step(.5, .8, fbm(22, 1.9)) * .5)
    save("Sand", h, mix(col, (.42, .32, .25), m * (.4 + .5 * c)), 16, .10)


def dirt():
    d1, d2, c = worley(31, 15, W2, .045)
    ck = (1 - step(0, .055, d2 - d1)) * step(.42, .62, W[1])
    p, m, pc = stones(32, 64, W2, .34, .16); q, m2, _ = stones(33, 150, W2, .4, .25)
    h = mid * .5 + fine * .30 + grit * .1 - ck * .45 + p * .38 + q * .14
    col = mix((.27, .175, .115), (.56, .40, .28), np.clip(mid * .7 + fine * .3 + (grit - .5) * .6 + (c - .5) * .12, 0, 1))
    col = mix(col, (.16, .10, .07), ck * .7); col = mix(col, mix((.36, .29, .24), (.60, .51, .43), pc), np.maximum(m, m2 * .5) * .85)
    save("Dirt", h, col, 17, .12)


def gravel():
    base = mid * .25 + fine * .18; h = base.copy()
    col = mix((.24, .185, .145), (.44, .35, .28), np.clip(fine * .7 + grit * .4, 0, 1))
    for s, g, r, cov, a in ((41, 120, .52, .85, .16), (42, 62, .52, .62, .30), (43, 30, .46, .34, .50)):
        p, m, c = stones(s, g, W2, r, cov)
        top = p * a + base * .5; k = m * (top > h - .05)
        shade = mix((.33, .28, .245), (.68, .61, .54), np.clip(c * .8 + (grit - .5) * .6 + (fine - .5) * .4 + .05, 0, 1)); shade = mix(shade, (.52, .34, .24), (((c * 5.3) % 1) > .74) * .6)
        col = mix(col, shade, k); h = np.where(k > .3, np.maximum(h, top), h)
    save("Gravel", h, col, 15, .14)


def rock():
    warp = (W[0] - .5) * 2.4 + (W2[0] - .5) * .5
    st = Y * 11 + warp; band = np.abs((st % 1) - .5) * 2
    ridge = 1 - np.abs(fbm(51, 1.7, 3) - .5) * 5
    d1, d2, c = worley(52, 7, W2, .06); e1, e2, c2 = worley(53, 19, W2, .035)
    ck = np.maximum(1 - step(0, .05, d2 - d1), (1 - step(0, .05, e2 - e1)) * .45) * step(.36, .60, mid)
    h = step(.15, .85, band) * .28 + np.clip(ridge, 0, 1) * .34 + fine * .22 + (c - .5) * .22 + (c2 - .5) * .10 - ck * .40 + grit * .05
    col = mix((.35, .20, .135), (.71, .48, .34), np.clip(h * .75 + (fine - .5) * .6 + (grit - .5) * .35 + .12, 0, 1))
    col = mix(col, (.80, .62, .47), step(.72, .95, band) * .35); col = mix(col, (.17, .11, .085), ck * .65)
    col = mix(col, (.45, .37, .31), step(.52, .80, fbm(54, 1.8)) * .5)
    save("Rock", h, col, 19, .13)


def snow():
    drift = fbm(61, 2.3, 2, 60, .5, 1.5); wind = fbm(62, 1.6, 8, 300, .5, 2.6)
    h = drift * .55 + wind * .16 + fine * .08 + grit * .05
    col = mix((.70, .77, .86), (.95, .965, .985), np.clip(drift * .8 + wind * .4 + (grit - .5) * .15, 0, 1))
    save("Snow", h, mix(col, (.62, .66, .72), step(.60, .85, fbm(63, 1.9)) * .25), 9, .32 + .25 * (grit > .78), 60)


def grass():
    h = np.zeros((N, N), F); tone = h.copy()
    for i in range(9):
        a = i * np.pi / 9 + .2
        n = fbm(70 + i, .75, 26, 700, a, 9.0)
        blade = step(.50, .76, n) * (.55 + .45 * fbm(80 + i, 1.4, 4, 90))
        tone = np.where(blade > h, i / 9 + (n - .5), tone); h = np.maximum(h, blade)
    clump = fbm(90, 1.9, 3, 60); h = h * (.55 + .5 * clump) + clump * .35
    col = mix((.075, .105, .03), (.30, .37, .12), np.clip(h * .95 + (tone - .5) * .30, 0, 1))
    col = mix(col, (.46, .41, .20), step(.50, .78, fbm(91, 1.8)) * (.35 + .4 * (tone > .6))); col = mix(col, (.14, .10, .06), (1 - step(.14, .34, h)) * .8)
    save("Grass", h, col, 13, .16)


def ash():
    p, m, c = stones(101, 170, W2, .5, .8); q, m2, c2 = stones(102, 46, W2, .42, .22)
    d1, d2, _ = worley(103, 9, W2, .05); ck = (1 - step(0, .06, d2 - d1)) * step(.42, .6, big)
    h = mid * .45 + fine * .2 + p * .12 + q * .4 - ck * .4
    col = mix((.050, .047, .047), (.225, .212, .205), np.clip(mid * .6 + (grit - .5) * .8 + c * .25, 0, 1))
    col = mix(col, mix((.06, .055, .055), (.24, .215, .20), c2), m2 * .8); col = mix(col, (.30, .285, .27), step(.55, .8, fbm(104, 2)) * .4); col = mix(col, (.015, .013, .013), ck)
    save("Ash", h, col, 15, .20)


def salt():
    d1, d2, c = worley(111, 9, W2, .035); e = d2 - d1
    rim = np.exp(-((e - .05) / .045) ** 2); ck = 1 - step(0, .022, e)
    e1, e2, _ = worley(112, 34, W2, .08); small = (1 - step(0, .05, e2 - e1)) * step(.45, .6, mid)
    h = rim * .45 + mid * .22 + fine * .16 + grit * .08 - ck * .5 - small * .10 + (c - .5) * .08
    col = mix((.73, .70, .65), (.95, .935, .905), np.clip(mid * .5 + rim * .4 + (grit - .5) * .6 + .25, 0, 1))
    col = mix(col, (.60, .50, .40), ck * .7 + small * .25); col = mix(col, (.82, .74, .66), step(.5, .8, big) * .35)
    save("Salt", h, col, 14, .24)


def mud():
    clod = fbm(121, 1.6, 8, 300); track = np.abs(fbm(122, 1.6, 6, 200, .15, 2.2) - .5) * 3
    p, m, c = stones(123, 60, W2, .32, .08)
    h = clod * .7 + np.clip(track, 0, 1) * .22 + fine * .16 + p * .2
    wet = 1 - step(.34, .50, blur(clod, 10) * .7 + big * .35)
    col = mix((.105, .080, .055), (.335, .265, .185), np.clip(clod * .8 + (grit - .5) * .5 + .05, 0, 1)); col = mix(col, col * .55, wet); col = mix(col, (.38, .33, .27), m * .6)
    save("Mud", h * (1 - .5 * wet) + .12 * wet, col, 15, .12 + .34 * wet)


def asphalt():
    p, m, c = stones(131, 230, W2, .56, .92); q, m2, c2 = stones(132, 120, W2, .46, .35)
    d1, d2, _ = worley(133, 6, W2, .09); ck = (1 - step(0, .018, d2 - d1)) * step(.40, .50, W[0]); f1, f2, _ = worley(134, 22, W2, .05); alli = (1 - step(0, .05, f2 - f1)) * step(.60, .70, big)
    ck = np.maximum(ck, alli * .8)
    h = p * .16 + q * .18 + fine * .10 + mid * .10 - ck * .5
    col = mix((.095, .092, .090), (.245, .238, .23), np.clip(c * .5 * m + (grit - .5) * .5 + mid * .3, 0, 1)); col = mix(col, mix((.15, .145, .14), (.36, .345, .33), c2), m2 * .65)
    col = mix(col, (.060, .058, .058), step(.52, .64, fbm(135, 2.2, 1, 40)) * .30); col = mix(col, (.022, .020, .019), ck); col = mix(col, (.42, .36, .29), step(.52, .85, fbm(136, 1.6)) * .14)
    save("Asphalt", h, col, 10, .20)


def concrete():
    pores = stones(141, 110, W2, .22, .14)[0]; d1, d2, _ = worley(142, 5, W2, .08)
    ck = (1 - step(0, .016, d2 - d1)) * step(.46, .56, W[1]); drip = fbm(143, 1.7, 2, N / 2, np.pi / 2, 2.2)
    h = mid * .16 + fine * .16 + grit * .08 - pores * .3 - ck * .5
    col = mix((.40, .385, .36), (.66, .64, .60), np.clip(mid * .7 + fine * .3 + (grit - .5) * .35, 0, 1))
    col = mix(col, (.27, .235, .20), step(.55, .85, drip) * .30); col = mix(col, (.10, .09, .08), np.maximum(ck, pores * .7)); col = mix(col, (.45, .30, .20), step(.66, .84, fbm(144, 1.7, 2, N / 2, np.pi / 2, 3)) * .16)
    save("Concrete", h, col, 10, .14)


def grey(name):
    """Neutral twin of a warm texture, for maps that are not desert; it shares the normal and mask maps."""
    im = bpy.data.images.load(os.path.join(TEX, name + ".jpg")); im.colorspace_settings.name = "Non-Color"
    a = np.empty(N * N * 4, F); im.pixels.foreach_get(a); c = a.reshape(N, N, 4)[..., :3]
    jpg(name + "Grey", mix(c, np.repeat((c @ np.array([.34, .46, .20], F) * 1.12)[..., None], 3, 2), np.full((N, N), .86, F)))
    print("GROUND", name + "Grey", flush=True)


ALL = dict(RockGrey=lambda: grey("Rock"), DirtGrey=lambda: grey("Dirt"), GravelGrey=lambda: grey("Gravel"), Sand=sand, Dirt=dirt, Gravel=gravel, Rock=rock, Snow=snow, Grass=grass, Ash=ash, Salt=salt, Mud=mud, Asphalt=asphalt, Concrete=concrete)
for k in ONLY or sorted(ALL, key=lambda n: n.endswith("Grey")):
    ALL[k]()