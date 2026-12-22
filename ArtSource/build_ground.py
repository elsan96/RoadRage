"""Turns photo-scanned CC0 textures from polyhaven.com into the 2K ground set:
<name>.jpg (colour), <name>_N.jpg (normal), <name>_M.png (R metal, G occlusion, B height, A smoothness).
Download the 2K JPG maps Diffuse, nor_gl, arm and Displacement of every source below as <source>_<map>.jpg, then run:
blender -b --factory-startup -P build_ground.py -- <download folder> <Textures folder> [names...]"""
import sys, os, zlib, struct, shutil
import numpy as np
import bpy

ARGS = sys.argv[sys.argv.index("--") + 1:]
SRC, TEX, ONLY = ARGS[0], ARGS[1], ARGS[2:]
N, F = 2048, np.float32

# name: source, average colour the map tints are balanced for, contrast
SET = dict(
    Sand=("sand_03", (.676, .487, .317), 1.0),
    Dirt=("dry_ground_rocks", (.396, .278, .194), 1.0),
    Gravel=("ganges_river_pebbles", (.401, .329, .275), .85),
    Rock=("rock_face_03", (.472, .314, .228), 1.0),
    Snow=("snow_02", (.816, .859, .920), .45),
    Grass=("aerial_grass_rock", (.275, .315, .117), .9),
    Ash=("gravel_stones", (.129, .123, .117), .8),
    Salt=("mud_cracked_dry_riverbed_002", (.797, .771, .732), .75),
    Mud=("brown_mud", (.184, .145, .101), 1.0),
    Asphalt=("asphalt_02", (.130, .125, .118), 1.0),
    Concrete=("concrete_floor_damaged_01", (.499, .479, .445), .9))
GREY = ("Rock", "Dirt", "Gravel")   # these also get a neutral twin for maps that are not desert


def load(source, kind):
    im = bpy.data.images.load(os.path.join(SRC, f"{source}_{kind}.jpg")); im.colorspace_settings.name = "Non-Color"
    assert tuple(im.size) == (N, N), source
    a = np.empty(N * N * 4, F); im.pixels.foreach_get(a); bpy.data.images.remove(im)
    return a.reshape(N, N, 4)[..., :3]


def jpg(name, a, q=93):
    im = bpy.data.images.new(name, N, N, alpha=False); im.colorspace_settings.name = "Non-Color"
    im.pixels.foreach_set(np.dstack([np.clip(a, 0, 1), np.ones((N, N), F)]).astype(F).ravel())
    im.file_format = "JPEG"; im.save(filepath=os.path.join(TEX, name + ".jpg"), quality=q); bpy.data.images.remove(im)


def png(name, a):
    a = np.clip(a * 255 + .5, 0, 255).astype(np.uint8)[::-1]
    h, w, c = a.shape
    raw = np.concatenate([np.zeros((h, 1), np.uint8), a.reshape(h, w * c)], 1).tobytes()
    ch = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    with open(os.path.join(TEX, name + ".png"), "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + ch(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) + ch(b"IDAT", zlib.compress(raw, 6)) + ch(b"IEND", b""))


def blur(h, px):
    kx, ky = np.fft.rfftfreq(N)[None, :], np.fft.fftfreq(N)[:, None]
    return np.fft.irfft2(np.fft.rfft2(h) * np.exp(-2 * (np.pi * px) ** 2 * (kx ** 2 + ky ** 2)), (N, N)).astype(F)


for name in ONLY or SET:
    source, target, contrast = SET[name]
    c = load(source, "Diffuse")
    for i in range(3):
        ch = c[..., i]; m = ch.mean()
        ch = ch - (blur(ch, 170) - m) * .6                       # evens out large patches, which would show the tiling
        c[..., i] = target[i] * (1 + (ch / m - 1) * contrast)
    jpg(name, c)
    if name in GREY:
        jpg(name + "Grey", c * .14 + (c @ np.array([.34, .46, .20], F) * 1.12)[..., None] * .86)
    shutil.copyfile(os.path.join(SRC, source + "_nor_gl.jpg"), os.path.join(TEX, name + "_N.jpg"))
    arm, h = load(source, "arm"), load(source, "Displacement")[..., 0]
    lo, hi = np.percentile(h, (1, 99))
    png(name + "_M", np.dstack([np.zeros((N, N), F), arm[..., 0], np.clip((h - lo) / max(hi - lo, 1e-3), 0, 1), (1 - arm[..., 1]) * .7])[::2, ::2])
    print("GROUND", name, np.round(c.mean((0, 1)), 3).tolist(), "smooth", round(float((1 - arm[..., 1]).mean() * .7), 2), flush=True)