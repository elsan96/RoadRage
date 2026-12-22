"""Packs Poly Haven (CC0) surfaces for the buildings: <Name>.jpg, <Name>_N.jpg and <Name>_M.png (metal, occlusion, height, smoothness).
Run: blender -b --factory-startup -P build_surfaces.py -- <Textures folder>      RR_PH = downloaded Poly Haven folder"""
import sys, os, glob
import bpy
import numpy as np

OUT, PH = sys.argv[sys.argv.index("--") + 1], os.environ["RR_PH"]
SETS = {"Corrugated": "worn_corrugated_iron", "Rust": "rust_coarse_01", "Metal": "metal_plate_02", "Wood": "weathered_planks"}


def read(mid, key, size):
    f = [p for p in glob.glob(os.path.join(PH, "tex", mid, "**", "*.jpg"), recursive=True) if key in os.path.basename(p)][0]
    im = bpy.data.images.load(f); w, h = im.size; a = np.empty(w * h * 4, np.float32); im.pixels.foreach_get(a); a = a.reshape(h, w, 4)
    while a.shape[0] > size:
        a = (a[::2, ::2] + a[1::2, ::2] + a[::2, 1::2] + a[1::2, 1::2]) / 4
    return a


def write(a, name, png):
    im = bpy.data.images.new(name, a.shape[1], a.shape[0], alpha=png); im.alpha_mode = "CHANNEL_PACKED"
    im.pixels.foreach_set(a.astype(np.float32).ravel()); im.filepath_raw = os.path.join(OUT, name + (".png" if png else ".jpg")); im.file_format = "PNG" if png else "JPEG"
    im.save() if png else im.save(quality=93)


for name, mid in SETS.items():
    write(read(mid, "Diffuse", 2048), name, False); write(read(mid, "nor_gl", 2048), name + "_N", False)
    q = read(mid, "arm", 1024); m = np.empty_like(q); m[..., 0], m[..., 1], m[..., 2], m[..., 3] = q[..., 2], q[..., 0], .5, np.minimum(1 - q[..., 1], .985)
    write(m, name + "_M", True); d = read(mid, "Diffuse", 64); print("SURF", name, [round(float(v), 2) for v in d[..., :3].mean((0, 1))], "metal", round(float(m[..., 0].mean()), 2))