"""Unwraps finished models into one atlas and bakes worn, dirty, photo-based surfaces into it with Cycles.

Writes <name>_A (colour, alpha = how much of the team colour shows), <name>_M (metal, occlusion, -, smoothness)
and <name>_N (normal). Photo textures are Poly Haven (CC0) scans; RR_PH points at the downloaded folder."""
import os, math
import bpy
import numpy as np

PH = os.environ.get("RR_PH", "")
KEEP = ("Light", "TailLight")           # these glow, so they stay separate materials

# photo, tint, how much photo colour stays, metal, roughness, scale, rust, bare edge, dirt, team paint
SURF = {
    "Paint":      dict(photo="blue_metal_plate", tint=(.80, .80, .80), grey=1, metal=0, rough=.40, scale=.9, rust=.58, edge=1, dirt=.8, team=1),
    "Rust":       dict(photo="rusty_metal_02", tint=(.95, .85, .80), metal=.35, rough=.78, scale=.9, rust=.25, edge=.6, dirt=.4),
    "Metal":      dict(photo="metal_plate_02", tint=(.62, .60, .58), grey=1, metal=1, rough=.42, scale=.8, rust=.28, edge=.5, dirt=.45),
    "DarkMetal":  dict(photo="metal_plate_02", tint=(.10, .10, .105), grey=1, metal=.55, rough=.5, scale=.8, rust=.22, edge=1, dirt=.5),
    "Corrugated": dict(photo="rusty_painted_metal", tint=(1, 1, 1), metal=.2, rough=.7, scale=.7, rust=.2, edge=.6, dirt=.4),
    "Rubber":     dict(photo="", tint=(.022, .021, .020), metal=0, rough=.86, scale=1, rust=0, edge=0, dirt=.75),
    "Leather":    dict(photo="brown_leather", tint=(.55, .42, .34), metal=0, rough=.6, scale=1.6, rust=0, edge=.12, dirt=.65, folds=.35),
    "Cloth":      dict(photo="rough_linen", tint=(.40, .31, .20), grey=1, metal=0, rough=.92, scale=2.2, rust=0, edge=.10, dirt=.9, folds=.4),
    "Denim":      dict(photo="denim_fabric", tint=(.42, .36, .32), metal=0, rough=.92, scale=2.4, rust=0, edge=.12, dirt=1, folds=.4),
    "Banner":     dict(photo="blue_metal_plate", tint=(.48, .045, .028), grey=1, metal=0, rough=.45, scale=.9, rust=.40, edge=.8, dirt=.5),
    "Hazard":     dict(photo="blue_metal_plate", tint=(.80, .42, .04), grey=1, metal=0, rough=.48, scale=.9, rust=.36, edge=.8, dirt=.5),
    "White":      dict(photo="blue_metal_plate", tint=(.82, .79, .72), grey=1, metal=0, rough=.45, scale=.9, rust=.15, edge=.5, dirt=.45),
    "Black":      dict(photo="", tint=(.018, .018, .02), metal=0, rough=.45, scale=1, rust=0, edge=.2, dirt=.3),
    "Bone":       dict(photo="", tint=(.62, .54, .40), metal=0, rough=.62, scale=1, rust=0, edge=.1, dirt=.8),
    "Wood":       dict(photo="weathered_planks", tint=(.75, .62, .50), metal=0, rough=.8, scale=.9, rust=0, edge=.1, dirt=.5),
    "Skin":       dict(photo="", tint=(.46, .27, .185), metal=0, rough=.52, scale=1, rust=0, edge=0, dirt=.5),
    "Goggles":    dict(photo="", tint=(.012, .013, .016), metal=.2, rough=.08, scale=1, rust=0, edge=0, dirt=.12),
}
RUST, DUST = "rust_coarse_01", (.40, .29, .19)


def gpu(samples):
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    pref = bpy.context.preferences.addons["cycles"].preferences
    for kind in ("OPTIX", "CUDA"):
        try:
            pref.compute_device_type = kind
        except TypeError:
            continue
        pref.get_devices()
        for d in pref.devices:
            d.use = d.type == kind
        if any(d.use for d in pref.devices):
            sc.cycles.device = "GPU"
            break
    sc.cycles.samples = samples
    sc.cycles.use_denoising = False


class Graph:
    def __init__(self, tree):
        self.t = tree

    def node(self, kind, **kw):
        n = self.t.nodes.new(kind)
        for k, v in kw.items():
            setattr(n, k, v)
        return n

    def put(self, socket, v):
        if hasattr(v, "links"):
            self.t.links.new(v, socket)
        elif socket.type == "RGBA" and len(v) == 3:
            socket.default_value = (*v, 1)
        else:
            socket.default_value = v

    def math(self, op, a, b=0.0, clamp=False):
        n = self.node("ShaderNodeMath", operation=op, use_clamp=clamp)
        self.put(n.inputs[0], a); self.put(n.inputs[1], b)
        return n.outputs[0]

    def mix(self, a, b, f, mode="MIX"):
        n = self.node("ShaderNodeMix", data_type="RGBA", blend_type=mode)
        self.put(n.inputs[0], f)
        self.put(n.inputs[6], a); self.put(n.inputs[7], b)
        return n.outputs[2]

    def lerp(self, a, b, f):
        return self.math("ADD", self.math("MULTIPLY", a, self.math("SUBTRACT", 1.0, f)), self.math("MULTIPLY", b, f))

    def ramp(self, v, lo, hi):
        n = self.node("ShaderNodeMapRange", interpolation_type="SMOOTHSTEP")
        self.put(n.inputs[0], v); n.inputs[1].default_value = lo; n.inputs[2].default_value = hi
        return n.outputs[0]

    def noise(self, pos, scale, detail=6, rough=.6):
        n = self.node("ShaderNodeTexNoise")
        self.put(n.inputs["Vector"], pos)
        n.inputs["Scale"].default_value = scale; n.inputs["Detail"].default_value = detail; n.inputs["Roughness"].default_value = rough
        return n.outputs[0]

    def photo(self, pos, asset, channel, scale, data=False):
        path = os.path.join(PH, "tex", asset, f"{asset}_{channel}.jpg")
        im = bpy.data.images.load(path, check_existing=True)
        if data:
            im.colorspace_settings.name = "Non-Color"
        m = self.node("ShaderNodeVectorMath", operation="SCALE"); self.put(m.inputs[0], pos); m.inputs["Scale"].default_value = scale
        n = self.node("ShaderNodeTexImage", image=im, projection="BOX", projection_blend=.25)
        self.put(n.inputs[0], m.outputs[0])
        return n.outputs[0]


def surface(name, small):
    """Builds the material and returns its output sockets for each bake."""
    s = SURF[name]
    m = bpy.data.materials.new("bake_" + name); m.use_nodes = True
    m.node_tree.nodes.clear()
    g = Graph(m.node_tree)
    pos = g.node("ShaderNodeNewGeometry")
    p, nrm = pos.outputs["Position"], pos.outputs["Normal"]
    patches, grit = g.noise(p, 2.6 / small), g.noise(p, 26 / small, 8, .7)
    ao = g.node("ShaderNodeAmbientOcclusion", samples=16, only_local=True); ao.inputs["Distance"].default_value = .28 * small
    open_ = ao.outputs["AO"]
    cavity = g.math("SUBTRACT", 1.0, open_)
    bev = g.node("ShaderNodeBevel", samples=8); bev.inputs["Radius"].default_value = .032 * small
    dot = g.node("ShaderNodeVectorMath", operation="DOT_PRODUCT"); g.put(dot.inputs[0], bev.outputs[0]); g.put(dot.inputs[1], nrm)
    edge = g.math("MULTIPLY", g.math("SUBTRACT", 1.0, dot.outputs["Value"]), 16.0, True)
    edge = g.math("MULTIPLY", g.ramp(g.math("ADD", edge, g.math("MULTIPLY", g.math("SUBTRACT", grit, .5), 1.5)), .30, .62), s["edge"])

    colour, rough, bump = s["tint"], g.math("ADD", s["rough"], g.math("MULTIPLY", g.math("SUBTRACT", grit, .5), .35), True), g.math("MULTIPLY", grit, .25)
    if s["photo"]:
        c = g.photo(p, s["photo"], "Diffuse", s["scale"])
        if s.get("grey"):
            bw = g.node("ShaderNodeRGBToBW"); g.put(bw.inputs[0], c)
            # keep the photo's scratches and stains, not its colour
            k = g.math("ADD", .78, g.math("MULTIPLY", g.math("SUBTRACT", bw.outputs[0], .25), .9), True)
            cc = g.node("ShaderNodeCombineColor")
            for i in range(3):
                g.put(cc.inputs[i], k)
            c = cc.outputs[0]
        colour = g.mix(c, s["tint"], 1.0, "MULTIPLY")
        arm = g.node("ShaderNodeSeparateColor"); g.put(arm.inputs[0], g.photo(p, s["photo"], "arm", s["scale"], True))
        rough = g.math("ADD", g.math("MULTIPLY", rough, .55), g.math("MULTIPLY", arm.outputs[1], .45), True)
        nb = g.node("ShaderNodeRGBToBW"); g.put(nb.inputs[0], c)
        bump = g.math("ADD", bump, g.math("MULTIPLY", nb.outputs[0], .5))
    if s.get("folds"):
        # small creases the mesh is too coarse for
        n = g.noise(p, 5 / small, 2, .45); ridge = g.math("ABSOLUTE", g.math("SUBTRACT", n, .5))
        bump = g.math("SUBTRACT", bump, g.math("MULTIPLY", g.math("MINIMUM", g.math("MULTIPLY", ridge, 9.0), 1.0), 1.7 * s["folds"]))
    metal, team = float(s["metal"]), float(s.get("team", 0))
    if s["rust"]:
        # rust creeps out of corners and seams first
        r = g.math("ADD", g.math("MULTIPLY", patches, .85), g.math("ADD", g.math("MULTIPLY", grit, .30), g.math("MULTIPLY", cavity, .42)))
        r = g.ramp(r, 1.02 - s["rust"] * .62, 1.10 - s["rust"] * .62)
        rc = g.mix(g.photo(p, RUST, "Diffuse", 1.3), (.95, .72, .60), 1.0, "MULTIPLY")
        colour = g.mix(colour, rc, r); rough = g.lerp(rough, .88, r); metal = g.math("MULTIPLY", metal, g.math("SUBTRACT", 1.0, r))
        team = g.math("MULTIPLY", team, g.math("SUBTRACT", 1.0, r)); bump = g.math("SUBTRACT", bump, g.math("MULTIPLY", r, .35))
    if s["edge"]:
        soft = name in ("Leather", "Cloth", "Denim", "Wood", "Bone")
        colour = g.mix(colour, (.62, .55, .44) if soft else (.52, .50, .48), edge)
        if not soft:
            rough = g.lerp(rough, .34, edge); metal = g.lerp(metal, .95, edge); team = g.math("MULTIPLY", team, g.math("SUBTRACT", 1.0, edge))
    # road dust: in corners, low on the machine and on faces that look up
    xyz = g.node("ShaderNodeSeparateXYZ"); g.put(xyz.inputs[0], nrm)
    hgt = g.node("ShaderNodeSeparateXYZ"); g.put(hgt.inputs[0], p)
    low = g.math("SUBTRACT", 1.0, g.ramp(hgt.outputs[2], .15, 1.15))
    d = g.math("ADD", g.math("MULTIPLY", cavity, .75), g.math("ADD", g.math("MULTIPLY", low, .42), g.math("MULTIPLY", g.math("MAXIMUM", xyz.outputs[2], 0.0), .14)))
    d = g.math("MULTIPLY", g.ramp(g.math("ADD", d, g.math("MULTIPLY", g.math("SUBTRACT", patches, .5), .9)), .18, .85), s["dirt"], True)
    colour = g.mix(colour, DUST, d); rough = g.lerp(rough, .93, d); metal = g.math("MULTIPLY", metal, g.math("SUBTRACT", 1.0, d)); team = g.math("MULTIPLY", team, g.math("SUBTRACT", 1.0, g.math("MULTIPLY", d, .8)))
    # deep corners get darker in the colour as well: it survives any lighting
    k = g.math("ADD", .52, g.math("MULTIPLY", open_, .48))
    cc = g.node("ShaderNodeCombineColor")
    for i in range(3):
        g.put(cc.inputs[i], k)
    colour = g.mix(colour, cc.outputs[0], 1.0, "MULTIPLY")

    mask = g.node("ShaderNodeCombineColor")
    g.put(mask.inputs[0], metal); g.put(mask.inputs[1], open_); g.put(mask.inputs[2], g.math("SUBTRACT", 1.0, rough, True))
    tm = g.node("ShaderNodeCombineColor"); g.put(tm.inputs[0], team)
    bn = g.node("ShaderNodeBump"); bn.inputs["Strength"].default_value = .55; bn.inputs["Distance"].default_value = .006 * small
    g.put(bn.inputs["Height"], bump); g.put(bn.inputs["Normal"], bev.outputs[0])
    dif = g.node("ShaderNodeBsdfDiffuse"); g.put(dif.inputs["Normal"], bn.outputs[0])
    em = g.node("ShaderNodeEmission"); out = g.node("ShaderNodeOutputMaterial")
    target = g.node("ShaderNodeTexImage"); m.node_tree.nodes.active = target
    return dict(mat=m, g=g, colour=colour, mask=mask.outputs[0], team=tm.outputs[0], dif=dif.outputs[0], em=em, out=out, target=target)


def atlas(objs, name, size, folder, small=1.0, samples=12):
    """objs keep their shape and origin but get one UV set and one material, RR_<name>."""
    sc = bpy.context.scene
    dg = bpy.context.evaluated_depsgraph_get()
    for o in objs:                                          # apply bevels
        me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
        o.modifiers.clear(); o.data = me
        while me.uv_layers:
            me.uv_layers.remove(me.uv_layers[0])
        me.uv_layers.new(name="UVMap")
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=.0, area_weight=.2, correct_aspect=False, scale_to_bounds=False)
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(rotate=True, margin_method="ADD", margin=.0008, shape_method="AABB")
    bpy.ops.object.mode_set(mode="OBJECT")
    print("UNWRAPPED", name, flush=True)

    mats = {}
    slots = {o: [m.name.split(".")[0].replace("RR_", "") for m in o.data.materials] for o in objs}
    for o in objs:
        for i, n in enumerate(slots[o]):
            base = "Black" if n in KEEP else n
            if base not in mats:
                mats[base] = surface(base, small)
            o.data.materials[i] = mats[base]["mat"]
    gpu(samples)
    sc.render.bake.margin = 6; sc.render.bake.use_selected_to_active = False
    got = {}
    for what in ("colour", "mask", "team", "normal"):
        im = bpy.data.images.new(f"{name}_{what}", size, size, alpha=False, float_buffer=False)
        im.colorspace_settings.name = "sRGB" if what == "colour" else "Non-Color"
        for s in mats.values():
            g = s["g"]; s["target"].image = im
            if what == "normal":
                g.put(s["out"].inputs["Surface"], s["dif"])
            else:
                g.put(s["em"].inputs["Color"], s[what]); g.put(s["out"].inputs["Surface"], s["em"].outputs[0])
        first = True
        for o in objs:
            bpy.ops.object.select_all(action="DESELECT"); o.select_set(True); bpy.context.view_layer.objects.active = o
            bpy.ops.object.bake(type="NORMAL" if what == "normal" else "EMIT", use_clear=first, margin=6)
            first = False
        a = np.empty(size * size * 4, np.float32); im.pixels.foreach_get(a)
        got[what] = a.reshape(size, size, 4)
        print("BAKED", name, what, flush=True)
    colour, mask = got["colour"].copy(), got["mask"].copy()
    colour[..., 3] = got["team"][..., 0]
    mask[..., 3] = got["mask"][..., 2]; mask[..., 2] = 0
    for tag, a, srgb in (("A", colour, True), ("M", mask, False), ("N", got["normal"], False)):
        im = bpy.data.images.new(name + tag, size, size, alpha=True)
        im.colorspace_settings.name = "sRGB" if srgb else "Non-Color"
        im.alpha_mode = "CHANNEL_PACKED"
        im.pixels.foreach_set(a.ravel()); im.filepath_raw = os.path.join(folder, f"{name}_{tag}.png"); im.file_format = "PNG"; im.save()

    # one atlas material for everything that does not glow
    for o in objs:
        me = o.data
        names = slots[o]
        glow = [n for n in KEEP if n in names]
        new = ["Atlas" if n not in KEEP else n for n in names]
        order = (["Atlas"] if "Atlas" in new else []) + glow
        idx = np.empty(len(me.polygons), np.int32); me.polygons.foreach_get("material_index", idx)
        remap = np.array([order.index(n) for n in new], np.int32)
        me.materials.clear()
        for n in order:
            key = "RR_" + (name if n == "Atlas" else n)
            me.materials.append(bpy.data.materials.get(key) or bpy.data.materials.new(key))
        me.polygons.foreach_set("material_index", remap[idx]); me.update()
