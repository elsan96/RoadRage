using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RoadRage.EditorTools
{
    /// Turns the Blender exports into materials, specs and networked prefabs. Safe to run again.
    public static class ContentBuilder
    {
        public const string Root = "Assets/RoadRage/";
        const string Tex = Root + "Textures/", Mod = Root + "Models/", Mat = Root + "Materials/", Pre = Root + "Prefabs/", Aud = Root + "Audio/", Res = Root + "Resources/", Dat = Root + "Data/";

        static readonly Dictionary<string, Material> Materials = new();

        public static T Load<T>(string path) where T : Object
        {
            var o = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!o) throw new FileNotFoundException(path);
            return o;
        }

        public static GameObject Prefab(string name) => Load<GameObject>(Pre + name + ".prefab");
        public static Material Material(string name) => Load<Material>(Mat + "RR_" + name + ".mat");
        public static Texture2D Tex2D(string name) => Load<Texture2D>(Tex + name + (File.Exists(Tex + name + ".jpg") ? ".jpg" : ".png"));
        static AudioClip Clip(string n) => Load<AudioClip>(Aud + n + ".wav");

        public static T Asset<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a) return a;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            a = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        public static void Build()
        {
            foreach (var d in new[] { Mat, Pre, Res, Dat }) Directory.CreateDirectory(d);
            SetupLayers();
            ImportTextures(); ImportSkies();
            BuildMaterials();
            ImportModels();
            ImportAudio();
            BuildEffects();
            var cfg = Asset<GameConfig>(Res + "GameConfig.asset");
            BuildWeapons(cfg);
            BuildProps();
            BuildVehicles(cfg);
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssets();
        }

        static void SetupLayers()
        {
            var so = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var l = so.FindProperty("layers");
            l.GetArrayElementAtIndex(Layers.Vehicle).stringValue = "Vehicle";
            l.GetArrayElementAtIndex(Layers.HitZone).stringValue = "HitZone";
            so.ApplyModifiedPropertiesWithoutUndo();
            for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(Layers.HitZone, i, true);
        }

        // ---------------------------------------------------------------- import
        static void ImportTextures()
        {
            foreach (var p in Directory.GetFiles(Tex).Where(f => f.EndsWith(".png") || f.EndsWith(".jpg")).Select(f => f.Replace('\\', '/')))
            {
                var imp = (TextureImporter)AssetImporter.GetAtPath(p);
                string n = Path.GetFileNameWithoutExtension(p);
                bool particle = n.StartsWith("P_");
                imp.textureType = n.EndsWith("_N") ? TextureImporterType.NormalMap : TextureImporterType.Default;
                imp.sRGBTexture = !n.EndsWith("_M") && !n.EndsWith("_N");
                imp.alphaIsTransparency = particle;
                imp.wrapMode = particle ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                imp.anisoLevel = 8;
                // leaves keep their fullness in the distance
                bool cut = n.StartsWith("N_") && p.EndsWith(".png") && !n.EndsWith("_M"); imp.mipMapsPreserveCoverage = cut; imp.alphaTestReferenceValue = .4f; if (cut) imp.wrapMode = TextureWrapMode.Clamp;
                imp.maxTextureSize = 2048;
                if (n.EndsWith("_A") || n.StartsWith("P_") || n.StartsWith("Vehicle_") || n.StartsWith("Crew_")) imp.textureCompression = TextureImporterCompression.CompressedHQ;
                if (AssetDatabase.WriteImportSettingsIfDirty(p)) AssetDatabase.ImportAsset(p);
            }
        }

        static void ImportSkies()
        {
            foreach (var p in Directory.GetFiles(Tex + "Skies", "*.hdr").Select(f => f.Replace('\\', '/')))
            {
                var imp = (TextureImporter)AssetImporter.GetAtPath(p);
                imp.textureShape = TextureImporterShape.TextureCube; imp.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
                imp.sRGBTexture = false; imp.mipmapEnabled = true; imp.maxTextureSize = 1024; imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.wrapMode = TextureWrapMode.Clamp;
                if (AssetDatabase.WriteImportSettingsIfDirty(p)) AssetDatabase.ImportAsset(p);
            }
        }

        static Material Lit(string name, string tex, float tile, Color tint, float metal, float smooth = 1, float bump = 1, Color? glow = null)
        {
            string path = Mat + "RR_" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) AssetDatabase.CreateAsset(m = new Material(Shader.Find("Universal Render Pipeline/Lit")), path);
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Smoothness", smooth);
            if (tex != null)
            {
                m.SetTexture("_BaseMap", Tex2D(tex));
                m.SetTextureScale("_BaseMap", Vector2.one * tile);
                m.SetTexture("_BumpMap", Tex2D(tex + "_N"));
                m.SetFloat("_BumpScale", bump);
                m.EnableKeyword("_NORMALMAP");
                // Ground textures carry a mask (metal, occlusion, height, smoothness); the others keep smoothness in alpha
                bool mask = File.Exists(Tex + tex + "_M.png");
                m.SetTexture("_MetallicGlossMap", mask ? Tex2D(tex + "_M") : null); m.SetTexture("_OcclusionMap", mask ? Tex2D(tex + "_M") : null);
                m.SetFloat("_SmoothnessTextureChannel", mask ? 0 : 1);
                foreach (var (k, on) in new[] { ("_METALLICSPECGLOSSMAP", mask), ("_OCCLUSIONMAP", mask), ("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A", !mask) }) if (on) m.EnableKeyword(k); else m.DisableKeyword(k);
            }
            if (glow is { } g)
            {
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                m.SetColor("_EmissionColor", g);
            }
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            Materials[name] = m;
            return m;
        }

        /// Material for a model with its own baked texture set: <name>_A, _M and _N.
        static void Baked(string name, Color team)
        {
            string path = Mat + "RR_" + name + ".mat"; var shader = Load<Shader>(Root + "Shaders/Vehicle.shader");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) AssetDatabase.CreateAsset(m = new Material(shader), path);
            m.shader = shader; m.SetColor("_BaseColor", team);
            m.SetTexture("_BaseMap", Tex2D(name + "_A")); m.SetTexture("_MaskMap", Tex2D(name + "_M")); m.SetTexture("_BumpMap", Tex2D(name + "_N"));
            EditorUtility.SetDirty(m);
            Materials[name] = m;
        }

        /// Materials for the scanned scenery: every N_<name> picture becomes RR_N_<name>, see-through where it is a png.
        static void NatureMaterials()
        {
            foreach (var f in Directory.GetFiles(Tex, "N_*").Where(f => !f.EndsWith(".meta")))
            {
                string n = Path.GetFileNameWithoutExtension(f); if (n.EndsWith("_N") || n.EndsWith("_M") || n.EndsWith("_Snow")) continue;
                bool set = File.Exists(Tex + n + "_N.jpg"), cut = f.EndsWith(".png");
                var m = Lit(n, set ? n : null, 1, Color.white, 0, set ? 1 : .12f, 1);
                m.SetTexture("_BaseMap", Tex2D(n)); m.SetFloat("_AlphaClip", cut ? 1 : 0); m.SetFloat("_Cutoff", .4f); m.SetFloat("_Cull", cut ? 0 : 2);
                if (cut) { m.EnableKeyword("_ALPHATEST_ON"); m.SetOverrideTag("RenderType", "TransparentCutout"); m.renderQueue = 2450; }
                m.enableInstancing = true; EditorUtility.SetDirty(m);
            }
        }

        static Color C(float r, float g, float b) => new(r, g, b);

        static void BuildMaterials()
        {
            Materials.Clear();
            Lit("Paint", "Paint", .45f, C(.75f, .6f, .45f), .25f);
            Lit("Rust", "Rust", .55f, C(1, .92f, .86f), .3f);
            Lit("Metal", "Metal", .6f, C(1.5f, 1.5f, 1.5f), .8f);
            Lit("DarkMetal", "Metal", .7f, C(.62f, .60f, .60f), .65f);
            Lit("Rubber", "Cloth", 1.4f, C(.085f, .078f, .072f), 0, .6f, .5f);
            Lit("Cloth", "Cloth", 1.3f, C(.62f, .50f, .36f), 0);
            Lit("Leather", "Cloth", .9f, C(.27f, .17f, .11f), 0, 1, .7f);
            Lit("Banner", "Paint", .5f, C(.62f, .11f, .06f), 0);
            Lit("Hazard", "Paint", .6f, C(.95f, .58f, .08f), .1f);
            Lit("White", "Paint", .5f, C(.92f, .87f, .78f), 0);
            Lit("Black", "Paint", .5f, C(.06f, .055f, .05f), 0);
            Lit("Bone", "Concrete", .8f, C(1.25f, 1.16f, .98f), 0);
            Lit("Rock", "Rock", .11f, C(1.05f, .95f, .88f), 0, 1, 1.3f);
            Lit("Concrete", "Concrete", .28f, C(1, .95f, .88f), 0);
            Lit("Wood", "Wood", .45f, C(1.35f, 1.2f, 1.05f), 0);
            Lit("Corrugated", "Corrugated", .42f, C(1.15f, .92f, .78f), .3f);
            Lit("Asphalt", "Asphalt", .11f, C(1.15f, 1.08f, 1f), 0);
            Lit("LinePaint", "Paint", .3f, C(.80f, .66f, .36f), 0);
            Lit("Burnt", "Rust", .8f, C(.13f, .11f, .10f), .2f, .4f);
            Lit("Skin", null, 1, C(.50f, .32f, .22f), 0, .3f);
            Lit("Goggles", null, 1, C(.05f, .05f, .06f), .4f, .9f);
            Lit("Light", null, 1, C(1, .85f, .6f), 0, .8f, 1, C(1f, .66f, .30f) * 3.2f);
            Lit("TailLight", null, 1, C(.7f, .05f, .02f), 0, .7f, 1, C(1f, .05f, .02f) * 2.2f);
            Lit("GlowNitro", null, 1, C(.05f, .35f, .9f), 0, .6f, 1, C(.05f, .45f, 1f) * 3);
            Lit("GlowRepair", null, 1, C(.1f, .7f, .15f), 0, .6f, 1, C(.12f, .9f, .18f) * 2.4f);
            Lit("GlowAmmo", null, 1, C(.9f, .55f, .1f), 0, .6f, 1, C(1f, .5f, .05f) * 2.4f);
            Lit("GlowArmor", null, 1, C(.7f, .75f, .8f), .3f, .7f, 1, C(.7f, .8f, .9f) * 1.5f);
            Lit("GlowEMP", null, 1, C(.5f, .2f, .9f), 0, .6f, 1, C(.5f, .16f, 1f) * 3.2f);
            Lit("GlowMedkit", null, 1, C(.9f, .04f, .07f), 0, .6f, 1, C(1f, .02f, .05f) * 2.2f);
            Lit("GlowMine", null, 1, C(.9f, .08f, .05f), 0, .6f, 1, C(1f, .06f, .03f) * 3);
            Lit("Leaf", null, 1, C(.30f, .42f, .16f), 0, .25f);
            Lit("Ice", null, 1, C(.62f, .82f, .95f), 0, .85f, 1, C(.04f, .09f, .13f));
            Lit("Lamp", null, 1, C(1, .8f, .5f), 0, .5f, 1, C(1f, .66f, .32f) * 3);
            Lit("Neon", null, 1, C(.1f, .9f, .8f), 0, .5f, 1, C(.03f, .85f, .70f) * 1.7f);
            NatureMaterials();
            Baked("Vehicle_Scout", C(.88f, .56f, .10f)); Baked("Vehicle_Warrior", C(.62f, .09f, .05f)); Baked("Vehicle_Juggernaut", C(.16f, .28f, .36f)); Baked("Crew", Color.white);
            Particle("FxSmoke", "P_Smoke", false); Particle("FxFire", "P_Fireball", false).SetColor("_BaseColor", new Color(1.9f, 1.45f, 1.2f, 1)); Particle("FxGlow", "P_Glow", true); Particle("FxFlash", "P_Flash", true); Particle("LightPool", "P_Glow", true).SetColor("_BaseColor", C(.50f, .31f, .13f));
        }

        static Material Particle(string name, string tex, bool additive)
        {
            string path = Mat + "RR_" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (!m) AssetDatabase.CreateAsset(m = new Material(shader), path);
            m.shader = shader;
            m.SetTexture("_BaseMap", Load<Texture2D>(Tex + tex + ".png"));
            m.SetColor("_BaseColor", additive ? new Color(2.2f, 2.2f, 2.2f, 1) : Color.white);
            m.SetFloat("_Surface", 1); m.SetFloat("_Blend", additive ? 2 : 0); m.SetFloat("_ZWrite", 0); m.SetFloat("_Cull", 0);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            m.SetFloat("_SrcBlendAlpha", 1); m.SetFloat("_DstBlendAlpha", additive ? 1 : 10);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = 3000;
            // fade where smoke meets the ground instead of cutting a hard line
            m.SetFloat("_SoftParticlesEnabled", 1); m.SetFloat("_SoftParticlesNearFadeDistance", 0); m.SetFloat("_SoftParticlesFarFadeDistance", additive ? .5f : 1.4f);
            m.SetVector("_SoftParticleFadeParams", new Vector4(0, 1 / (additive ? .5f : 1.4f), 0, 0)); m.EnableKeyword("_SOFTPARTICLES_ON");
            EditorUtility.SetDirty(m);
            Materials[name] = m;
            return m;
        }

        static void ImportModels()
        {
            foreach (var p in Directory.GetFiles(Mod, "*.fbx"))
            {
                var imp = (ModelImporter)AssetImporter.GetAtPath(p.Replace('\\', '/'));
                imp.importAnimation = imp.importCameras = imp.importLights = imp.importBlendShapes = false;
                imp.animationType = ModelImporterAnimationType.None;
                imp.isReadable = true;
                imp.importNormals = ModelImporterNormals.Import;
                imp.importTangents = ModelImporterTangents.CalculateMikk;
                imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                foreach (var kv in Materials) imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "RR_" + kv.Key), kv.Value);
                imp.SaveAndReimport();
            }
        }

        static void ImportAudio()
        {
            foreach (var p in Directory.GetFiles(Aud, "*.wav"))
            {
                var imp = (AudioImporter)AssetImporter.GetAtPath(p.Replace('\\', '/'));
                string n = Path.GetFileNameWithoutExtension(p);
                var s = imp.defaultSampleSettings;
                bool music = n.StartsWith("Music") || n is "WindLoop" or "StormLoop";
                s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = music ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.ADPCM;
                s.quality = .7f;
                imp.defaultSampleSettings = s;
                imp.SaveAndReimport();
            }
        }

        // ---------------------------------------------------------------- particles
        class P
        {
            public string Mat = "FxSmoke";
            public float Life = 1, Size = 1, Speed = 1, Rate, Gravity, Grow = 1, Cone = 25, Radius = .1f, Stretch, Drag;
            public int Burst, Max = 200;
            public bool Loop, World = true;
            public Color A = Color.white, B = new(1, 1, 1, 0);
            public ParticleSystemShapeType Shape = ParticleSystemShapeType.Cone;
        }

        static ParticleSystem Emit(GameObject go, P d)
        {
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop();
            var m = ps.main;
            m.duration = d.Loop ? 5 : Mathf.Max(.2f, d.Life); m.loop = d.Loop; m.playOnAwake = false;
            m.startLifetime = new ParticleSystem.MinMaxCurve(d.Life * .6f, d.Life); m.startSpeed = new ParticleSystem.MinMaxCurve(d.Speed * .35f, d.Speed);
            m.startSize = new ParticleSystem.MinMaxCurve(d.Size * .6f, d.Size); m.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2);
            m.gravityModifier = d.Gravity; m.maxParticles = d.Max; m.scalingMode = ParticleSystemScalingMode.Hierarchy;
            m.simulationSpace = d.World ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
            var e = ps.emission; e.rateOverTime = d.Rate;
            if (d.Burst > 0) e.SetBursts(new[] { new ParticleSystem.Burst(0, (short)d.Burst) });
            var s = ps.shape; s.shapeType = d.Shape; s.angle = d.Cone; s.radius = d.Radius;
            var c = ps.colorOverLifetime; c.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(d.A, 0), new GradientColorKey(d.B, 1) }, new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(d.A.a, .08f), new GradientAlphaKey(d.B.a, 1) });
            if (!d.Loop && d.Life < .3f) g.SetKeys(g.colorKeys, new[] { new GradientAlphaKey(d.A.a, 0), new GradientAlphaKey(d.B.a, 1) });
            c.color = g;
            var z = ps.sizeOverLifetime; z.enabled = true; z.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, 1 / Mathf.Max(1, d.Grow), 1, d.Grow < 1 ? d.Grow : 1)) { };
            if (d.Grow > 1) m.startSize = new ParticleSystem.MinMaxCurve(d.Size * .6f * d.Grow, d.Size * d.Grow);
            if (d.Drag > 0) { var l = ps.limitVelocityOverLifetime; l.enabled = true; l.dampen = d.Drag; l.limit = .4f; }
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Material(d.Mat); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (d.Mat is "FxSmoke" or "FxFire")
            {
                // rendered 8x8 sheets: the puff rolls and breaks up over its life
                var t = ps.textureSheetAnimation; t.enabled = true; t.numTilesX = t.numTilesY = 8;
                t.frameOverTime = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, d.Mat == "FxFire" ? .20f : .16f, 1, d.Mat == "FxFire" ? .74f : .97f));
                m.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2); m.startSizeMultiplier *= 1.25f;
                var o = ps.rotationOverLifetime; o.enabled = true; o.z = new ParticleSystem.MinMaxCurve(-.35f, .35f);
                r.sortMode = ParticleSystemSortMode.Distance; r.maxParticleSize = 2;
            }
            if (d.Stretch > 0) { r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = d.Stretch; r.velocityScale = .04f; }
            return ps;
        }

        static ParticleSystem Child(GameObject parent, string n, P d)
        {
            var g = new GameObject(n);
            g.transform.SetParent(parent.transform, false);
            return Emit(g, d);
        }

        static ParticleSystem SaveFx(string name, GameObject go)
        {
            var saved = PrefabUtility.SaveAsPrefabAsset(go, Pre + "Fx_" + name + ".prefab");
            Object.DestroyImmediate(go);
            return saved.GetComponent<ParticleSystem>();
        }

        static readonly Color Flame = new(1, 1, 1, .95f), FlameOut = new(.55f, .5f, .48f, 0), Fire = new(1, .62f, .22f, 1), Ember = new(.9f, .16f, .03f, 0), Dust = new(.74f, .55f, .38f, .5f), DustOut = new(.72f, .54f, .38f, 0), Soot = new(.10f, .085f, .075f, .75f), SootOut = new(.22f, .19f, .17f, 0);

        static void BuildEffects()
        {
            var ga = Asset<GameAssets>(Res + "GameAssets.asset");
            var fx = new ParticleSystem[Enum.GetValues(typeof(FxId)).Length];

            var g = new GameObject("Muzzle");
            Emit(g, new P { Mat = "FxFlash", Life = .06f, Size = .75f, Speed = .5f, Burst = 2, A = new Color(1, .75f, .4f), B = new Color(1, .4f, .1f, 0), World = false, Cone = 3, Radius = .01f });
            Child(g, "Smoke", new P { Life = .5f, Size = .22f, Grow = 3, Speed = 3, Burst = 2, A = new Color(.6f, .55f, .5f, .3f), B = new Color(.6f, .55f, .5f, 0), Cone = 8, Radius = .02f });
            fx[(int)FxId.Muzzle] = SaveFx("Muzzle", g);

            g = new GameObject("ImpactDust");
            Emit(g, new P { Life = .8f, Size = .4f, Grow = 3, Speed = 4, Burst = 6, A = Dust, B = DustOut, Cone = 28, Drag = .12f });
            fx[(int)FxId.ImpactDust] = SaveFx("ImpactDust", g);

            g = new GameObject("ImpactMetal");
            Emit(g, new P { Mat = "FxGlow", Life = .35f, Size = .09f, Speed = 13, Burst = 14, Gravity = 1.6f, A = Fire, B = Ember, Cone = 48, Stretch = 2.5f });
            Child(g, "Flash", new P { Mat = "FxFlash", Life = .06f, Size = .6f, Speed = 0, Burst = 1, A = Fire, B = Ember });
            fx[(int)FxId.ImpactMetal] = SaveFx("ImpactMetal", g);

            g = new GameObject("Explosion");
            Emit(g, new P { Mat = "FxFire", Life = 1.15f, Size = 3.4f, Grow = 2.4f, Speed = 9, Burst = 16, A = Flame, B = FlameOut, Shape = ParticleSystemShapeType.Hemisphere, Radius = .8f, Drag = .1f });
            Child(g, "Flash", new P { Mat = "FxFlash", Life = .12f, Size = 13, Speed = 0, Burst = 2, A = new Color(1, .85f, .55f), B = Ember });
            Child(g, "Smoke", new P { Life = 3.6f, Size = 2.6f, Grow = 3, Speed = 7, Burst = 26, Gravity = -.06f, A = Soot, B = SootOut, Shape = ParticleSystemShapeType.Hemisphere, Radius = 1, Drag = .09f });
            Child(g, "Sparks", new P { Mat = "FxGlow", Life = 1.5f, Size = .17f, Speed = 26, Burst = 50, Gravity = 1.8f, A = Fire, B = Ember, Shape = ParticleSystemShapeType.Hemisphere, Radius = .5f, Stretch = 2 });
            Child(g, "Dust", new P { Life = 2.2f, Size = 2.4f, Grow = 3, Speed = 13, Burst = 22, A = Dust, B = DustOut, Shape = ParticleSystemShapeType.Circle, Radius = 1.4f, Drag = .1f }).transform.localRotation = Quaternion.Euler(-90, 0, 0);
            fx[(int)FxId.Explosion] = SaveFx("Explosion", g);

            g = new GameObject("Emp");
            Emit(g, new P { Mat = "FxGlow", Life = .7f, Size = .8f, Speed = 55, Burst = 120, A = new Color(.6f, .35f, 1), B = new Color(.3f, .1f, 1, 0), Shape = ParticleSystemShapeType.Circle, Radius = 1, Stretch = 3 }).transform.localRotation = Quaternion.Euler(-90, 0, 0);
            Child(g, "Flash", new P { Mat = "FxGlow", Life = .3f, Size = 18, Speed = 0, Burst = 1, A = new Color(.6f, .3f, 1, .8f), B = new Color(.3f, .1f, 1, 0) });
            fx[(int)FxId.Emp] = SaveFx("Emp", g);

            g = new GameObject("PickupGet");
            Emit(g, new P { Mat = "FxGlow", Life = .7f, Size = .22f, Speed = 6, Burst = 24, A = new Color(1, .8f, .4f), B = new Color(1, .5f, .1f, 0), Shape = ParticleSystemShapeType.Sphere, Radius = .5f });
            fx[(int)FxId.PickupGet] = SaveFx("PickupGet", g);

            ga.Effects = fx;
            ga.Tracer = Materials["FxGlow"]; ga.Burnt = Materials["Burnt"];
            ga.Clips = Directory.GetFiles(Aud, "*.wav").Select(p => Load<AudioClip>(p.Replace('\\', '/'))).ToArray();
            EditorUtility.SetDirty(ga);
        }

        public static ParticleSystem StormSystem(Transform parent)
        {
            var g = new GameObject("Sandstorm");
            g.transform.SetParent(parent, false);
            var ps = Emit(g, new P { Life = 1.6f, Size = 5, Grow = 1.6f, Speed = 0, Rate = 130, Max = 500, Loop = true, A = new Color(1, 1, 1, .17f), B = new Color(1, 1, 1, 0), Shape = ParticleSystemShapeType.Box });
            var s = ps.shape; s.scale = new Vector3(46, 10, 46);
            var v = ps.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.World; v.x = 24; v.y = 0; v.z = 9;
            Child(g, "Grains", new P { Mat = "FxGlow", Life = .7f, Size = .06f, Speed = 0, Rate = 260, Max = 400, Loop = true, A = new Color(.62f, .62f, .62f, .5f), B = new Color(.6f, .6f, .6f, 0), Shape = ParticleSystemShapeType.Box, Stretch = 9 });
            var c = g.transform.GetChild(0).GetComponent<ParticleSystem>();
            var cs = c.shape; cs.scale = new Vector3(30, 8, 30);
            var cv = c.velocityOverLifetime; cv.enabled = true; cv.space = ParticleSystemSimulationSpace.World; cv.x = 34; cv.y = 0; cv.z = 12;
            return ps;
        }

        // ---------------------------------------------------------------- data
        static void BuildWeapons(GameConfig cfg)
        {
            WeaponSpec W(WeaponId id, string name, SeatRole seat, Action<WeaponSpec> set)
            {
                string path = Dat + "Weapon_" + id + ".asset";
                bool fresh = !File.Exists(path);
                var w = Asset<WeaponSpec>(path);
                w.Id = id; w.DisplayName = name; w.Seat = seat;
                if (fresh) set(w);      // keep later balance edits
                EditorUtility.SetDirty(w);
                return w;
            }
            cfg.Weapons = new[]
            {
                W(WeaponId.MachineGun, "Machine Gun", SeatRole.Gunner, w => { w.Damage = 11; w.CrewMultiplier = .3f; w.FireInterval = .095f; w.Spread = .7f; w.Range = 260; w.Magazine = 120; w.Reserve = 480; w.ReloadTime = 3; w.HeatPerShot = 3.4f; w.CoolPerSecond = 22; w.Sound = Clip("MachineGun"); w.Kick = .35f; }),
                W(WeaponId.RocketLauncher, "Rockets", SeatRole.Gunner, w => { w.Damage = 150; w.CrewMultiplier = .4f; w.FireInterval = .8f; w.Spread = 0; w.Range = 300; w.Magazine = 1; w.Reserve = 8; w.ReloadTime = 3.6f; w.ProjectileSpeed = 75; w.SplashRadius = 5; w.Sound = Clip("RocketLaunch"); w.Kick = 1.6f; }),
                W(WeaponId.AssaultRifle, "Assault Rifle", SeatRole.Shooter, w => { w.Damage = 10; w.VehicleMultiplier = .42f; w.FireInterval = .11f; w.Spread = .8f; w.Range = 200; w.Magazine = 30; w.Reserve = 210; w.ReloadTime = 1.9f; w.Sound = Clip("AssaultRifle"); w.Kick = .28f; }),
                W(WeaponId.Shotgun, "Shotgun", SeatRole.Shooter, w => { w.Damage = 8; w.VehicleMultiplier = .55f; w.FireInterval = .8f; w.Spread = 4.2f; w.Range = 55; w.Pellets = 9; w.Magazine = 6; w.Reserve = 42; w.ReloadTime = 2.6f; w.Sound = Clip("Shotgun"); w.Kick = 1.5f; }),
                W(WeaponId.SniperRifle, "Sniper Rifle", SeatRole.Shooter, w => { w.Damage = 60; w.VehicleMultiplier = .45f; w.FireInterval = 1.25f; w.Spread = .08f; w.Range = 400; w.Magazine = 5; w.Reserve = 30; w.ReloadTime = 2.9f; w.Sound = Clip("Sniper"); w.Kick = 1.9f; }),
            };
        }

        static void BuildProps()
        {
            var ga = Load<GameAssets>(Res + "GameAssets.asset");
            // rocket
            var r = new GameObject("Rocket");
            Object.Instantiate(Load<GameObject>(Mod + "Rocket.fbx"), r.transform).name = "Model";
            var trail = Child(r, "Trail", new P { Life = 1.1f, Size = .45f, Grow = 3, Speed = .6f, Rate = 90, Max = 150, Loop = true, A = new Color(.75f, .7f, .65f, .55f), B = new Color(.7f, .65f, .6f, 0) });
            var flame = Child(r, "Flame", new P { Mat = "FxGlow", Life = .12f, Size = .6f, Speed = 1, Rate = 60, Loop = true, A = Fire, B = Ember, World = false });
            foreach (var t in new[] { trail, flame }) { t.transform.localPosition = new Vector3(0, 0, -.45f); t.transform.localRotation = Quaternion.Euler(0, 180, 0); var m = t.main; m.playOnAwake = true; }
            Net(r).gameObject.AddComponent<Rocket>();
            ga.RocketPrefab = Save(r, "Rocket");
            // mine
            var mine = new GameObject("Mine");
            Object.Instantiate(Load<GameObject>(Mod + "Mine.fbx"), mine.transform).name = "Model";
            var sc = mine.AddComponent<SphereCollider>(); sc.isTrigger = true; sc.radius = 1.5f; sc.center = Vector3.up * .4f;
            mine.AddComponent<NetworkObject>(); mine.AddComponent<Mine>();
            ga.MinePrefab = Save(mine, "Mine");
            // pickup
            var pk = new GameObject("Pickup");
            var spin = new GameObject("Spinner").transform; spin.SetParent(pk.transform, false); spin.localPosition = Vector3.up * 1.35f;
            pk.AddComponent<NetworkObject>();
            var p = pk.AddComponent<Pickup>();
            p.Spinner = spin;
            foreach (PickupType t in Enum.GetValues(typeof(PickupType)))
            {
                var v = Object.Instantiate(Load<GameObject>(Mod + $"Pickup_{t}.fbx"), spin); v.name = t.ToString();
                p.Visuals[(int)t] = v;
            }
            var c = pk.AddComponent<SphereCollider>(); c.isTrigger = true; c.radius = 2.3f; c.center = Vector3.up;
            ga.PickupPrefab = Save(pk, "Pickup");
            // player session
            var s = new GameObject("PlayerSession");
            s.AddComponent<NetworkObject>(); s.AddComponent<PlayerSession>();
            Save(s, "PlayerSession");
            EditorUtility.SetDirty(ga);
        }

        static NetworkTransform Net(GameObject go)
        {
            go.AddComponent<NetworkObject>();
            var t = go.AddComponent<NetworkTransform>();
            t.SyncScaleX = t.SyncScaleY = t.SyncScaleZ = false;
            t.PositionThreshold = .01f; t.RotAngleThreshold = .1f;
            t.UseQuaternionSynchronization = true; t.UseQuaternionCompression = true;
            t.Interpolate = true;
            return t;
        }

        static GameObject Save(GameObject go, string name)
        {
            var saved = PrefabUtility.SaveAsPrefabAsset(go, Pre + name + ".prefab");
            Object.DestroyImmediate(go);
            return saved;
        }

        // ---------------------------------------------------------------- vehicles
        /// Same numbers as SPECS in ArtSource/build_vehicles.py.
        class Dims { public float Zf, Zr, W, Yb, Belt, Roof, Wzf, Wzr, Rf, Rr, Tw, CabR, CabF, Tz; }

        static readonly Dims[] DimsOf =
        {
            new() { Zf = 2.05f, Zr = -1.95f, W = .80f, Yb = .42f, Belt = .92f, Roof = 1.46f, Wzf = 1.36f, Wzr = -1.28f, Rf = .42f, Rr = .48f, Tw = .90f, CabR = -.62f, CabF = .62f, Tz = -.12f },
            new() { Zf = 2.45f, Zr = -2.35f, W = .95f, Yb = .44f, Belt = 1.02f, Roof = 1.58f, Wzf = 1.55f, Wzr = -1.50f, Rf = .46f, Rr = .53f, Tw = 1.03f, CabR = -.72f, CabF = .70f, Tz = -.14f },
            new() { Zf = 2.85f, Zr = -2.75f, W = 1.14f, Yb = .62f, Belt = 1.42f, Roof = 2.08f, Wzf = 1.80f, Wzr = -1.75f, Rf = .62f, Rr = .66f, Tw = 1.24f, CabR = -.70f, CabF = .86f, Tz = .02f },
        };

        class Visual
        {
            public Transform Model, Yaw, Gun, Legs, Upper, Driver, Gunner;
            public GameObject Armor;
            public Transform[] Wheels;
        }

        static void BuildVehicles(GameConfig cfg)
        {
            VehicleSpec V(VehicleClass c, string text, Action<VehicleSpec> set)
            {
                string path = Dat + "Vehicle_" + c + ".asset";
                bool fresh = !File.Exists(path);
                var v = Asset<VehicleSpec>(path);
                v.Class = c; v.Description = text; v.EngineLoop = Clip("Engine_" + c);
                if (fresh) set(v);
                return v;
            }
            cfg.Vehicles = new[]
            {
                V(VehicleClass.Scout, "Fast, fragile", v => { v.Mass = 1150; v.EngineTorque = 4700; v.TopSpeed = 49; v.BrakeForce = 4200; v.SteerAngle = 34; v.SteerAngleAtSpeed = 9; v.Grip = 2.2f; v.Health = 760; v.ArmorResistance = .15f; v.PartHealth = new float[] { 250, 170, 170, 200, 260, 190 }; v.TurretYawLimit = 135; v.TurretSpeed = 210; }),
                V(VehicleClass.Warrior, "Balanced", v => { v.Mass = 1550; v.EngineTorque = 6200; v.TopSpeed = 46; v.BrakeForce = 5400; v.Health = 1000; v.ArmorResistance = .28f; v.PartHealth = new float[] { 330, 210, 210, 270, 450, 250 }; }),
                V(VehicleClass.Juggernaut, "Slow, armored", v => { v.Mass = 2600; v.EngineTorque = 12000; v.TopSpeed = 42.5f; v.BrakeForce = 10500; v.SteerAngle = 30; v.SteerAngleAtSpeed = 8; v.Grip = 2.3f; v.Downforce = 40; v.Health = 1450; v.ArmorResistance = .42f; v.PartHealth = new float[] { 480, 320, 320, 380, 800, 340 }; v.TurretYawLimit = 115; v.TurretSpeed = 130; }),
            };
            foreach (var s in cfg.Vehicles) { BuildVehicle(s, DimsOf[(int)s.Class]); EditorUtility.SetDirty(s); }
        }

        static Transform Take(GameObject model, string name, Transform parent, Vector3? at = null)
        {
            var src = model.transform.Find(name);
            if (!src) throw new Exception($"{model.name} has no part {name}");
            var t = Object.Instantiate(src.gameObject, parent).transform;
            t.name = name;
            if (at is { } p) t.localPosition = p;
            return t;
        }

        static Visual BuildVisual(VehicleClass cls, Dims d, Transform root)
        {
            var car = Load<GameObject>(Mod + $"Vehicle_{cls}.fbx"); var crew = Load<GameObject>(Mod + "Crew.fbx");
            var m = new GameObject("Model").transform; m.SetParent(root, false);
            var v = new Visual { Model = m };
            Take(car, "Body", m);
            v.Armor = Take(car, "Armor", m).gameObject;
            v.Yaw = Take(car, "TurretYaw", m);
            v.Gun = Take(car, "TurretGun", m); v.Gun.SetParent(v.Yaw, true);
            v.Wheels = new[]
            {
                Take(car, "WheelF", m, new Vector3(-d.Tw, d.Rf, d.Wzf)), Take(car, "WheelF", m, new Vector3(d.Tw, d.Rf, d.Wzf)),
                Take(car, "WheelR", m, new Vector3(-d.Tw, d.Rr, d.Wzr)), Take(car, "WheelR", m, new Vector3(d.Tw, d.Rr, d.Wzr))
            };
            var bed = new Vector3(0, d.Yb + .28f, (d.Zr + d.CabR) / 2 + .05f);
            v.Driver = Take(crew, "Driver", m, new Vector3(-d.W * .42f, d.Yb + .40f, (d.CabR + d.CabF) / 2 - .10f));
            v.Gunner = Take(crew, "Gunner", v.Yaw, Vector3.zero);
            v.Legs = Take(crew, "ShooterLegs", m, bed);
            v.Upper = Take(crew, "ShooterUpper", m, bed + Vector3.up * .66f);
            return v;
        }

        static void Zone(Transform parent, TeamVehicle v, VehiclePart part, Vector3 center, Vector3 size)
        {
            var g = new GameObject("Hit_" + part) { layer = Layers.HitZone };
            g.transform.SetParent(parent, false);
            g.transform.localPosition = center;
            var b = g.AddComponent<BoxCollider>(); b.size = size; b.isTrigger = true;
            var z = g.AddComponent<HitZone>(); z.Part = part; z.Vehicle = v;
        }

        static void BuildVehicle(VehicleSpec spec, Dims d)
        {
            var root = new GameObject("Vehicle_" + spec.Class) { layer = Layers.Vehicle };
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = spec.Mass; rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.Continuous; rb.angularDamping = .35f; rb.linearDamping = .01f;
            Net(root);
            root.AddComponent<NetworkRigidbody>();
            var tv = root.AddComponent<TeamVehicle>(); tv.Spec = spec;
            var move = root.AddComponent<VehicleMovement>();
            root.AddComponent<VehicleHealth>(); root.AddComponent<VehicleNitro>();
            var weapons = root.AddComponent<VehicleWeapons>();
            root.AddComponent<VehicleCrew>(); root.AddComponent<VehicleItems>(); root.AddComponent<BotCrew>();
            var vis = root.AddComponent<VehicleVisuals>();
            var v = BuildVisual(spec.Class, d, root.transform);

            // solid shape: low friction so machines grind past each other
            var slick = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(Mat + "VehicleBody.physicMaterial");
            if (!slick)
            {
                slick = new PhysicsMaterial { dynamicFriction = .25f, staticFriction = .25f, bounciness = .1f, frictionCombine = PhysicsMaterialCombine.Minimum };
                AssetDatabase.CreateAsset(slick, Mat + "VehicleBody.physicMaterial");
            }
            void Solid(string n, Vector3 c, Vector3 s)
            {
                var g = new GameObject(n) { layer = Layers.Vehicle };
                g.transform.SetParent(root.transform, false); g.transform.localPosition = c;
                var b = g.AddComponent<BoxCollider>(); b.size = s; b.sharedMaterial = slick;
            }
            float yb = d.Yb + .06f;
            Solid("Collider_Body", new Vector3(0, (yb + d.Belt) / 2, (d.Zf + d.Zr) / 2), new Vector3(d.W * 2 + .1f, d.Belt - yb, d.Zf - d.Zr + .3f));
            Solid("Collider_Cab", new Vector3(0, (d.Belt + d.Roof) / 2, (d.CabF + d.CabR) / 2 - .1f), new Vector3(d.W * 1.5f, d.Roof - d.Belt + .1f, d.CabF - d.CabR));

            const float travel = .34f;
            var wheels = new GameObject("WheelColliders").transform; wheels.SetParent(root.transform, false);
            for (int i = 0; i < 4; i++)
            {
                var g = new GameObject("Wheel" + i) { layer = Layers.Vehicle };
                g.transform.SetParent(wheels, false);
                g.transform.localPosition = v.Wheels[i].localPosition + Vector3.up * travel * .5f;
                var w = g.AddComponent<WheelCollider>();
                w.radius = i < 2 ? d.Rf : d.Rr; w.mass = 32; w.suspensionDistance = travel; w.forceAppPointDistance = .12f; w.wheelDampingRate = .4f;
                float load = spec.Mass / 4;
                w.suspensionSpring = new JointSpring { spring = load * 85, damper = load * 9.5f, targetPosition = .5f };
                var f = w.forwardFriction; f.stiffness = 2.1f; w.forwardFriction = f;
                var s = w.sidewaysFriction; s.stiffness = spec.Grip; w.sidewaysFriction = s;
                move.Wheels[i] = w;
            }

            // hit zones
            var hz = new GameObject("HitZones").transform; hz.SetParent(root.transform, false);
            float hy = d.Belt - d.Yb;
            Zone(hz, tv, VehiclePart.Engine, new Vector3(0, d.Yb + hy * .62f, (d.CabF + d.Zf) / 2 + .1f), new Vector3(d.W * 1.7f, hy * 1.25f, d.Zf - d.CabF + .2f));
            Zone(hz, tv, VehiclePart.Armor, new Vector3(0, d.Yb + hy * .5f, (d.CabF + d.CabR) / 2), new Vector3(d.W * 2.1f, hy, d.CabF - d.CabR));
            Zone(hz, tv, VehiclePart.Armor, new Vector3(0, d.Yb + hy * .5f, (d.CabR + d.Zr) / 2 + .1f), new Vector3(d.W * 1.9f, hy, d.CabR - d.Zr - .2f));
            Zone(hz, tv, VehiclePart.FuelTank, new Vector3(0, d.Belt + .02f, d.Zr - .04f), new Vector3(d.W * 1.3f, .62f, .46f));
            for (int i = 0; i < 4; i++)
            {
                float r = i < 2 ? d.Rf : d.Rr;
                Zone(hz, tv, i < 2 ? VehiclePart.FrontTires : VehiclePart.RearTires, v.Wheels[i].localPosition + Vector3.right * (i % 2 == 0 ? -.06f : .06f), new Vector3(.42f, r * 1.9f, r * 1.9f));
            }
            Zone(hz, tv, VehiclePart.Driver, v.Driver.localPosition + new Vector3(0, .5f, 0), new Vector3(.52f, .75f, .5f));
            Zone(v.Yaw, tv, VehiclePart.Turret, new Vector3(0, .32f, .48f), new Vector3(.95f, .62f, .4f));
            Zone(v.Yaw, tv, VehiclePart.Gunner, new Vector3(0, .22f, -.1f), new Vector3(.6f, .8f, .5f));
            Zone(hz, tv, VehiclePart.Shooter, v.Legs.localPosition + Vector3.up * .8f, new Vector3(.62f, 1.6f, .62f));

            // seats and muzzles
            Transform Anchor(string n, Transform p, Vector3 at) { var t = new GameObject(n).transform; t.SetParent(p, false); t.localPosition = at; return t; }
            tv.SeatAnchors = new[]
            {
                Anchor("Seat_Driver", root.transform, v.Driver.localPosition + Vector3.up * .5f), Anchor("Seat_Gunner", root.transform, v.Yaw.localPosition),
                Anchor("Seat_Shooter", root.transform, v.Upper.localPosition)
            };
            weapons.TurretYaw = v.Yaw; weapons.TurretGun = v.Gun; weapons.ShooterUpper = v.Upper;
            weapons.GunnerMuzzle = Anchor("Muzzle", v.Gun, new Vector3(0, 0, 1.36f)); weapons.ShooterMuzzle = Anchor("Muzzle", v.Upper, new Vector3(.09f, .52f, 1.03f));

            // visuals
            vis.Wheels = v.Wheels; vis.Crew = new[] { v.Driver, v.Gunner, v.Upper }; vis.ShooterLegs = v.Legs.gameObject; vis.Armor = v.Armor; vis.SuspensionTravel = travel;
            ParticleSystem At(string n, Vector3 pos, Vector3 euler, P p) { var ps = Child(v.Model.gameObject, n, p); ps.transform.localPosition = pos; ps.transform.localRotation = Quaternion.Euler(euler); return ps; }
            for (int i = 0; i < 2; i++)
            {
                vis.WheelDust[i] = At("Dust" + i, new Vector3(i == 0 ? -d.Tw : d.Tw, .15f, d.Wzr - .2f), new Vector3(-20, 180, 0), new P { Life = 1.9f, Size = 1.0f, Grow = 3.6f, Speed = 3.2f, Rate = 0, Max = 160, Loop = true, Gravity = -.02f, A = new Color(.76f, .57f, .40f, .34f), B = DustOut, Cone = 22, Radius = .2f });
                var m = vis.WheelDust[i].main; m.playOnAwake = true;
            }
            vis.Smoke = At("Smoke", new Vector3(0, d.Belt + .3f, (d.CabF + d.Zf) / 2), new Vector3(-90, 0, 0), new P { Life = 2.4f, Size = .7f, Grow = 3.4f, Speed = 2, Rate = 15, Max = 90, Loop = true, Gravity = -.08f, A = Soot, B = SootOut, Cone = 12, Radius = .3f });
            vis.Fire = At("Fire", new Vector3(0, d.Belt + .1f, d.Zr + .2f), new Vector3(-90, 0, 0), new P { Mat = "FxFire", Life = .95f, Size = 1.0f, Grow = 1.8f, Speed = 2.8f, Rate = 26, Loop = true, A = Flame, B = FlameOut, Cone = 13, Radius = .42f });
            vis.NitroFlames = new[] { -1, 1 }.Select(s => At("Nitro", new Vector3(s * d.W * .6f, d.Yb + .12f, d.Zr - .15f), new Vector3(0, 180, 0), new P { Mat = "FxGlow", Life = .16f, Size = .55f, Speed = 14, Rate = 110, Loop = true, World = false, A = new Color(.35f, .65f, 1), B = new Color(.1f, .25f, 1, 0), Cone = 5, Radius = .05f, Grow = .3f })).ToArray();

            spec.Prefab = Save(root, "Vehicle_" + spec.Class);

            var show = new GameObject("Showcase_" + spec.Class);
            BuildVisual(spec.Class, d, show.transform);
            spec.ShowcasePrefab = Save(show, "Showcase_" + spec.Class);
        }
    }
}