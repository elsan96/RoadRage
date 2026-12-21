"""Synthesises the tileable textures and all sound effects with numpy (bundled with Blender).
Run: blender -b --factory-startup -P build_textures_audio.py -- <Textures folder> <Audio folder>"""
import sys, os, zlib, struct, wave
import numpy as np

TEX, AUD = sys.argv[sys.argv.index("--") + 1:][:2]
os.makedirs(TEX, exist_ok=True); os.makedirs(AUD, exist_ok=True)
N = 1024


# ---------------------------------------------------------------- textures
def png(name, a):
    a = np.clip(a * 255 + .5, 0, 255).astype(np.uint8)[::-1]
    h, w, c = a.shape
    raw = np.concatenate([np.zeros((h, 1), np.uint8), a.reshape(h, w * c)], 1).tobytes()
    ch = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    with open(os.path.join(TEX, name + ".png"), "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + ch(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, {3: 2, 4: 6}[c], 0, 0, 0)) + ch(b"IDAT", zlib.compress(raw, 6)) + ch(b"IEND", b""))


def fbm(seed, beta=1.8, lo=1, hi=N / 2, ax=1.0, ay=1.0):
    """Periodic noise: white noise shaped by 1/f^beta in frequency space, normalised to 0..1."""
    f = np.fft.fft2(np.random.default_rng(seed).standard_normal((N, N)))
    k = np.fft.fftfreq(N) * N
    r = np.sqrt((k[None, :] * ax) ** 2 + (k[:, None] * ay) ** 2); r[0, 0] = 1
    n = np.real(np.fft.ifft2(f * np.where((r >= lo) & (r <= hi), r ** -beta, 0)))
    n = (n - n.mean()) / n.std()
    return np.clip(n / 5 + .5, 0, 1)


def step(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t)


def mix(a, b, t):
    t = t[..., None]; return np.asarray(a) * (1 - t) + np.asarray(b) * t


def normal(name, h, k):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * k; dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * k
    n = np.stack([-dx, -dy, np.ones_like(h)], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True)
    png(name + "_N", n * .5 + .5)


def cells(seed, n):
    """Distance to nearest and second nearest of n wrapped points."""
    p = np.random.default_rng(seed).random((n, 2)) * N
    y, x = np.mgrid[0:N:2, 0:N:2]
    d1 = np.full(x.shape, 1e9); d2 = d1.copy()
    for px, py in p:
        ax = np.abs(x - px); ay = np.abs(y - py)
        d = np.hypot(np.minimum(ax, N - ax), np.minimum(ay, N - ay))
        d2 = np.where(d < d1, d1, np.minimum(d2, d)); d1 = np.minimum(d1, d)
    return np.kron(d1, np.ones((2, 2))), np.kron(d2, np.ones((2, 2)))


def rgba(c, a):
    return np.dstack([c, a])


def textures():
    y, x = np.mgrid[0:N, 0:N] / N
    big, mid, fine, grit = fbm(1, 2.2), fbm(2, 1.6, 4), fbm(3, 1.1, 16), fbm(4, .4, 90)
    # ground layers (rgb + smoothness in alpha)
    warp = fbm(5, 2.4, 1, 10)
    rip = .5 + .5 * np.sin(2 * np.pi * (y * 26 + (warp - .5) * 9))
    h = rip * .28 * step(.35, .65, big) + mid * .5 + fine * .3
    png("Sand", rgba(mix((.60, .38, .22), (.80, .56, .35), np.clip(h * .8 + grit * .3, 0, 1)), np.full((N, N), .08))); normal("Sand", h, 5)
    d1, d2 = cells(6, 420)
    crack = step(0, 7, d2 - d1)
    h = crack * .35 + mid * .5 + fine * .25
    png("Dirt", rgba(mix((.30, .17, .10), (.57, .37, .24), np.clip(h * .95 + (grit - .5) * .4, 0, 1)), np.full((N, N), .10))); normal("Dirt", h, 7)
    d1, d2 = cells(7, 900)
    peb = 1 - np.clip(d1 / 16, 0, 1) ** 2
    h = peb * .7 + fine * .3
    png("Gravel", rgba(mix((.26, .16, .11), (.62, .45, .33), np.clip(h * .8 + (mid - .5) * .7, 0, 1)), np.full((N, N), .12))); normal("Gravel", h, 9)
    strata = .5 + .5 * np.sin(2 * np.pi * (y * 9 + (warp - .5) * 3)); ridge = 1 - np.abs(mid - .5) * 4
    h = strata * .30 + np.clip(ridge, 0, 1) * .45 + fine * .35
    c = mix((.36, .16, .09), (.74, .43, .27), np.clip(h * .85 + (grit - .5) * .25, 0, 1)); c = mix(c, (.80, .58, .42), step(.80, .97, strata) * .45)
    png("Rock", rgba(c, np.full((N, N), .10))); normal("Rock", h, 11)
    d1, d2 = cells(8, 38)
    ck = 1 - step(0, 5, d2 - d1 + (fine - .5) * 12)
    ck = ck * step(.42, .56, big)
    h = grit * .55 + fine * .3 - ck * 1.2
    c = mix((.12, .115, .11), (.25, .238, .225), np.clip(grit * .8 + (mid - .5) * .8, 0, 1)); c = mix(c, (.03, .028, .025), ck); c = mix(c, (.42, .33, .25), step(.45, .85, fbm(9, 1.2)) * .38)
    png("Asphalt", rgba(c, np.full((N, N), .18))); normal("Asphalt", h, 4)
    # surface textures for models (rgb + smoothness in alpha)
    rust = np.clip(mid * .6 + fine * .55 + (grit - .5) * .5, 0, 1)
    rustc = mix((.17, .065, .03), (.52, .235, .10), rust)
    wear = step(.55, .63, mid * .65 + fine * .45)
    scr = step(.72, .80, fbm(10, .8, 20, N / 2, .06, 1.6))
    c = mix(np.ones(3) * .92, np.ones(3) * .70, big); c = mix(c, (.55, .53, .50), scr * .6); c = mix(c, rustc * 1.15, wear); c = mix(c, (.62, .47, .33), step(.5, .8, big) * .35)
    png("Paint", rgba(c, .42 * (1 - wear) * (1 - .4 * big) + .08)); normal("Paint", (1 - wear) * .5 + fine * .12 + scr * -.1, 4)
    png("Rust", rgba(rustc * 1.1, .10 + .16 * rust)); normal("Rust", rust, 5)
    brush = fbm(11, .7, 8, N / 2, .05, 1.0)
    c = mix((.30, .295, .29), (.66, .64, .61), np.clip(brush * .8 + (mid - .5) * .6, 0, 1)); c = mix(c, rustc, step(.60, .70, mid * .6 + fine * .5) * .8)
    png("Metal", rgba(c, .35 + .25 * brush)); normal("Metal", brush * .3 + fine * .3, 3)
    cor = .5 + .5 * np.sin(2 * np.pi * x * 12); drip = step(.52, .68, fbm(12, 1.5, 2, N / 2, 1.6, .16))
    c = mix((.46, .43, .40), (.62, .58, .53), cor * .6 + fine * .4); c = mix(c, rustc * 1.1, np.clip(drip + wear * .5, 0, 1))
    png("Corrugated", rgba(c, .22 * (1 - drip) + .06)); normal("Corrugated", cor * 2.6 + fine * .3, 8)
    stain = step(.5, .8, fbm(13, 1.8, 2, N / 2, 1.2, .3))
    h = fine * .5 + grit * .3 - ck * .9
    c = mix((.38, .35, .31), (.63, .58, .51), np.clip(mid * .7 + fine * .4, 0, 1)); c = mix(c, (.27, .20, .15), stain * .6); c = mix(c, (.12, .1, .09), ck)
    png("Concrete", rgba(c, np.full((N, N), .10))); normal("Concrete", h, 5)
    grain = fbm(14, 1.1, 3, N / 2, 2.2, .07); plank = step(0, .03, np.abs((x * 6) % 1 - .5) * -1 + .5)
    c = mix((.15, .10, .065), (.45, .33, .22), np.clip(grain, 0, 1)) * (.35 + .65 * plank[..., None])
    png("Wood", rgba(c, np.full((N, N), .08))); normal("Wood", grain * .6 + plank * .6, 6)
    wv = .25 * (np.sin(2 * np.pi * x * 128) + np.sin(2 * np.pi * y * 128)) + .5
    c = np.ones((N, N, 3)) * (.55 + .3 * wv + .5 * (mid - .5))[..., None]; c = mix(c, (.33, .24, .16), step(.55, .75, big) * .6)
    png("Cloth", rgba(c, np.full((N, N), .05))); normal("Cloth", wv * .4 + mid * .6, 4)
    # soft particles, white with alpha
    v, u = np.mgrid[0:256, 0:256] / 127.5 - 1
    r = np.hypot(u, v); cloud = fbm(15, 1.7, 1)[:256, :256] * .6 + fbm(16, 1.5, 3)[::4, ::4] * .4
    a = np.clip(1 - r, 0, 1) ** .8 * step(.25, .7, cloud + (1 - r) * .35)
    png("P_Smoke", np.dstack([np.ones((256, 256, 3)) * (.75 + .5 * (cloud - .5))[..., None], a]))
    png("P_Glow", np.dstack([np.ones((256, 256, 3)), np.clip(1 - r, 0, 1) ** 2.2]))
    ang = np.arctan2(v, u); star = np.clip(1 - r / (.35 + .6 * np.abs(np.cos(ang * 2.5 + .4)) ** 5), 0, 1)
    png("P_Flash", np.dstack([np.ones((256, 256, 3)), np.clip(star * 1.6 + np.clip(1 - r * 2.2, 0, 1), 0, 1)]))


# ---------------------------------------------------------------- audio
SR = 44100
rng = np.random.default_rng(5)


def wav(name, x, peak=.85, loop=False):
    x = np.asarray(x, float); x = x - x.mean(); x = x / (np.abs(x).max() + 1e-9) * peak
    if not loop:
        k = min(300, len(x) // 8); x[-k:] *= np.linspace(1, 0, k)
    with wave.open(os.path.join(AUD, name + ".wav"), "wb") as f:
        f.setnchannels(1); f.setsampwidth(2); f.setframerate(SR); f.writeframes((x * 32767).astype("<i2").tobytes())


def band(n, lo, hi, tilt=0.0):
    """Looping band-limited noise."""
    f = np.fft.rfft(rng.standard_normal(n)); k = np.fft.rfftfreq(n, 1 / SR); k[0] = 1
    y = np.fft.irfft(f * np.where((k > lo) & (k < hi), k ** tilt, 0), n); return y / np.abs(y).max()


def T(s):
    return np.arange(int(SR * s)) / SR


def drive(x, k):
    return np.tanh(x * k) / np.tanh(k)


def shot(dur, body, crack, decay, lo=60):
    t = T(dur); n = len(t)
    thump = np.sin(2 * np.pi * np.cumsum(lo + 170 * np.exp(-t * 45)) / SR) * np.exp(-t * decay * .8)
    return drive(thump * body + band(n, 300, 9000, -.3) * np.exp(-t * decay) * crack + band(n, 80, 900, -.6) * np.exp(-t * decay * .35) * .45, 2.2)


def boom(dur, deep=38, k=2.6):
    t = T(dur); n = len(t)
    s = np.sin(2 * np.pi * np.cumsum(deep + 90 * np.exp(-t * 14)) / SR) * np.exp(-t * 2.2)
    r = band(n, 25, 700, -.8) * np.exp(-t * 1.7) * 1.3 + band(n, 500, 7000, -.4) * np.exp(-t * 9)
    crackle = band(n, 1200, 8000) * (rng.random(n) > .9985).astype(float) * 6 * np.exp(-t * 1.3)
    return drive(s * 1.2 + r + np.convolve(crackle, np.exp(-np.arange(400) / 60), "same") * .25, k)


def engine(f0, cyl, rough, dur=2.0):
    """Seamless loop at a fixed firing rate; Unity shifts the pitch with RPM."""
    t = T(dur); f0 = round(f0 * dur) / dur; y = np.zeros_like(t)
    lfo = 1 + .10 * np.sin(2 * np.pi * f0 / 4 * t) + .07 * np.sin(2 * np.pi * f0 / 2 * t + 1)
    for h in range(1, 26):
        y += np.sin(2 * np.pi * f0 * h * t + h * h * .7) / h ** (.75 + .02 * cyl) * (1.35 if h % 3 == 0 else 1)
    pulse = np.maximum(0, np.sin(2 * np.pi * f0 * t)) ** 6
    return drive(y * lfo * .5 + band(len(t), 90, 2600, -.5) * pulse * rough, 1.9)


def ping(t, fs, d):
    return sum(np.sin(2 * np.pi * f * t + i) * np.exp(-t * d * (1 + .35 * i)) / (1 + .3 * i) for i, f in enumerate(fs))


def audio():
    wav("Engine_Scout", engine(92, 4, .8), .7, True); wav("Engine_Warrior", engine(62, 8, 1.2), .75, True); wav("Engine_Juggernaut", engine(44, 6, 1.6), .8, True)
    wav("MachineGun", shot(.34, 1.0, 1.0, 26)); wav("AssaultRifle", shot(.28, .6, 1.15, 34, 95)); wav("Shotgun", shot(.7, 1.25, 1.1, 13, 52)); wav("Sniper", shot(1.1, 1.1, 1.3, 9, 70))
    t = T(1.0); wav("RocketLaunch", drive(band(len(t), 150, 6000, -.35) * np.minimum(t * 40, 1) * np.exp(-t * 3.2) + np.sin(2 * np.pi * np.cumsum(190 * np.exp(-t * 6) + 40) / SR) * np.exp(-t * 7), 2.5))
    wav("Explosion", boom(2.8), .95); wav("ExplosionSmall", boom(1.4, 55, 2.2), .9)
    t = T(.5); wav("CrashMetal", drive(ping(t, (212, 387, 611, 1033, 1710, 2590), 11) * .5 + band(len(t), 200, 7000, -.4) * np.exp(-t * 17), 2.6))
    t = T(.22); wav("HitMetal", ping(t, (920, 1570, 2740, 4110), 26) + band(len(t), 1500, 9000) * np.exp(-t * 70)); wav("HitFlesh", band(len(t), 60, 900, -.5) * np.exp(-t * 28) + np.sin(2 * np.pi * 95 * t) * np.exp(-t * 34))
    n = SR * 2; wav("SkidLoop", drive(band(n, 700, 2300, -.2) * (1 + .3 * np.sin(2 * np.pi * 31 * T(2))) + .35 * np.sin(2 * np.pi * 880 * T(2) + 3 * np.sin(2 * np.pi * 7 * T(2))), 1.3), .5, True)
    wav("GravelLoop", band(n, 120, 3800, -.45) * (1 + .5 * band(n, 4, 40)), .55, True); wav("NitroLoop", drive(band(n, 180, 7000, -.25) + .4 * np.sin(2 * np.pi * 70 * T(2)), 2), .7, True)
    n = SR * 8; wav("WindLoop", band(n, 60, 900, -.7) * (1 + .7 * band(n, .1, .6)), .6, True); wav("StormLoop", band(n, 40, 2600, -.55) * (1 + .5 * band(n, .2, 1.4)), .85, True)
    t = T(.9); wav("PickupGet", sum(np.where(t > d, ping(np.maximum(t - d, 0), (f, f * 2.01, f * 3.02), 7), 0) for d, f in ((0, 440), (.08, 660), (.16, 880))))
    wav("Checkpoint", sum(np.where(t > d, drive(ping(np.maximum(t - d, 0), (f, f * 1.5, f * 2), 5), 2), 0) for d, f in ((0, 196), (.13, 294)))); t = T(.18); wav("UIClick", ping(t, (310, 720, 1490), 45)); wav("CountBeep", drive(ping(T(.35), (330, 660), 9), 3))
    t = T(1.5); horn = sum(np.sign(np.sin(2 * np.pi * f * t)) * .3 + np.sin(2 * np.pi * f * t) for f in (174, 220, 262)); wav("GoHorn", drive(horn * np.minimum(t * 25, 1) * np.exp(-np.maximum(t - .8, 0) * 7), 1.5), .8)
    t = T(1.2); wav("EMP", drive(np.sin(2 * np.pi * np.cumsum(1900 * np.exp(-t * 4) + 60) / SR) * np.exp(-t * 3) + band(len(t), 2000, 9000) * (np.sin(2 * np.pi * 43 * t) > .4) * np.exp(-t * 4) * .7, 2)); t = T(.45); wav("Reload", sum(np.where(t > d, ping(np.maximum(t - d, 0), (510, 1340, 2210), 40), 0) for d in (0, .14, .3)))
    t = T(.35); wav("Overheat", band(len(t), 2500, 9000) * np.exp(-t * 6)); t = T(.12); wav("DryFire", ping(t, (800, 1900), 60)); t = T(.10); wav("HitMarker", ping(t, (1250, 2500), 48))
    # music: tribal war drums over a distorted drone, seamless 8 bars at 126 bpm
    bpm = 126; beat = 60 / bpm; bars = 8; L = int(SR * beat * 4 * bars); mus = np.zeros(L)

    def put(s, at, g):
        i = (int(at * beat * SR) + np.arange(len(s))) % L; mus[i] += s * g
    td = T(.5); kick = drive(np.sin(2 * np.pi * np.cumsum(46 + 120 * np.exp(-td * 32)) / SR) * np.exp(-td * 7), 2)
    tom = lambda f: np.sin(2 * np.pi * np.cumsum(f * (1 + .5 * np.exp(-td * 22))) / SR) * np.exp(-td * 9) + band(len(td), 200, 2500, -.4) * np.exp(-td * 40) * .4
    clang = ping(td, (430, 1130, 1870, 2930), 13); hat = band(len(td), 5000, 12000) * np.exp(-td * 60)
    for b in range(bars):
        o = b * 4
        for q in (0, 1.5, 2, 3.5):
            put(kick, o + q, .9)
        for q, f in ((.5, 92), (.75, 92), (1, 118), (1.75, 80), (2.5, 118), (2.75, 92), (3, 80), (3.25, 80)):
            put(tom(f), o + q, .42)
        put(clang, o + 1, .22); put(clang, o + 3, .22)
        for q in range(16):
            put(hat, o + q / 4, .05 + .05 * (q % 4 == 2))
        if b % 4 == 3:
            for q in range(8):
                put(tom(80 + q * 9), o + 3 + q / 8, .4)
    t = np.arange(L) / SR; notes = (36.71, 36.71, 43.65, 36.71, 36.71, 36.71, 48.99, 41.20); bass = np.zeros(L)
    for b, f in enumerate(notes):
        a, e = b * L // bars, (b + 1) * L // bars; tt = t[a:e] - t[a]; gate = .55 + .45 * (np.sin(2 * np.pi * 2 / beat * tt) > -.2)
        env = np.minimum(1, np.minimum(tt * 60, (tt[-1] - tt) * 60)); bass[a:e] = drive(sum(np.sin(2 * np.pi * f * h * tt) / h for h in range(1, 14)) + .5 * np.sin(2 * np.pi * f * 1.5 * 2 * tt), 3) * gate * env
    k = np.exp(-np.arange(200) / 26); k /= k.sum(); wav("MusicRace", drive(mus * .8 + np.convolve(bass, k, "same") * .42, 1.3), .8, True)
    drone = sum(np.sin(2 * np.pi * round(f * L / SR) / (L / SR) * t + 2 * np.sin(2 * np.pi * 3 / (L / SR) * t)) / (i + 1) for i, f in enumerate((36.7, 55, 73.4, 110.3, 146.5))); slow = np.zeros(L); mus[:] = 0
    for b in range(bars):
        put(tom(62), b * 4, .9); put(tom(62), b * 4 + .5, .5); put(clang, b * 4 + 2.5, .12)
    wav("MusicMenu", drone * .35 + mus + band(L, 60, 700, -.7) * .3, .7, True)


textures(); print("TEXTURES OK")
audio(); print("AUDIO OK")
