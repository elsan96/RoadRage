using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Cinemachine;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Splines;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace RoadRage.EditorTools
{
    /// Generates the Main scene (systems, UI, network) and one scene per map: terrain carved around the race routes, roads,
    /// scenery, gates and light. What a map looks like comes from MapThemes, where its roads run from ArtSource/maps.txt.
    public static class WorldBuilder
    {
        public const string MainScene = ContentBuilder.Root + "Scenes/Main.unity";
        const string MapDir = ContentBuilder.Root + "Scenes/Maps/", MatDir = ContentBuilder.Root + "Materials/Maps/", VolDir = ContentBuilder.Root + "Data/Maps/", PropDir = ContentBuilder.Root + "Prefabs/Scenery/", ShotDir = ContentBuilder.Root + "Textures/Maps/";
        const float Size = 2300, MaxHeight = 300;
        const int Res = 2049;

        class Route
        {
            public string Name; public RouteKind Kind; public int Segment; public float Width, Weight, Flat, Blend, Wall, WallBlend;
            public Vector2[] Knots; public Vector3[] Path; public bool Dummy;
        }

        static MapTheme _t;
        static List<Route> _routes;
        static Terrain _terrain;
        static Transform _props;
        static Random _rnd;
        static float _ox, _oz;                      // shifts the noise so every map gets its own hills
        static readonly Dictionary<string, GameObject> _prefabs = new();
        static readonly List<Vector3> _taken = new();   // x, z, radius of large objects

        static float R(float a, float b) => a + (float)_rnd.NextDouble() * (b - a);
        static float Smooth(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3 - 2 * x); }

        static float Fbm(float x, float z, int oct, float freq)
        {
            float s = 0, a = .5f;
            x += _ox; z += _oz;
            for (int i = 0; i < oct; i++) { s += a * Mathf.PerlinNoise(x * freq + 31.7f * i + 100, z * freq + 17.3f * i + 100); freq *= 2.03f; a *= .5f; }
            return s;
        }

        static float Base(float x, float z) => _t.Low + _t.Hills * Fbm(x, z, 2, 1 / _t.HillSize);

        // ---------------------------------------------------------------- course
        static Route Make(string n, RouteKind k, int seg, float w, float weight, params Vector2[] pts) => new()
        {
            Name = n, Kind = k, Segment = seg, Width = w, Weight = weight, Knots = pts,
            Flat = k switch { RouteKind.Highway => 15, RouteKind.Canyon => 8, RouteKind.Industrial => 46, RouteKind.Settlement => 32, _ => 8 },
            Blend = k switch { RouteKind.Highway => 45, RouteKind.Canyon => 9, RouteKind.Industrial => 32, RouteKind.Settlement => 30, _ => 14 },
            Wall = k switch { RouteKind.Highway => 20, RouteKind.Canyon => 42, RouteKind.Industrial => 26, RouteKind.Settlement => 30, _ => 27 },
            WallBlend = k switch { RouteKind.Highway => 80, RouteKind.Canyon => 17, RouteKind.Industrial => 40, RouteKind.Settlement => 40, _ => 26 }
        };

        /// Flat ground behind the grid and past the finish; not part of the course
        static void AddRunoff(Vector2 start, Vector2 startDir, Vector2 finish, Vector2 finishDir)
        {
            foreach (var (a, b) in new[] { (start - startDir * 70, start), (finish, finish + finishDir * 130) })
            {
                var r = Make("Runoff", RouteKind.Highway, -1, 17, 0, a, b); r.Dummy = true;
                _routes.Add(r);
            }
        }

        static void WastelandRoutes()
        {
            Vector2 S = new(260, 250), C1 = new(500, 640), C2 = new(1250, 1250), C3 = new(1850, 1800), F = new(1800, 330);
            Vector2 dS = new Vector2(.42f, .91f).normalized, d1 = new Vector2(.55f, .83f).normalized, d2 = new Vector2(.7f, .7f).normalized, d3 = new Vector2(.97f, -.24f).normalized, dF = new Vector2(-.5f, -.87f).normalized;
            Vector2 V(float x, float z) => new(x, z);
            _routes = new List<Route>
            {
                Make("Starting Straight", RouteKind.Highway, 0, 17, 1, S, S + dS * 110, V(420, 530), C1 - d1 * 50, C1),
                Make("Main Highway", RouteKind.Highway, 1, 17, 1.5f, C1, C1 + d1 * 50, V(570, 930), V(720, 1180), V(960, 1235), V(1120, 1165), C2 - d2 * 60, C2),
                Make("Rocky Canyon", RouteKind.Canyon, 1, 11, 1, C1, C1 + d1 * 50, V(650, 755), V(800, 775), V(905, 880), V(985, 1005), V(1100, 1080), C2 - d2 * 60, C2),
                Make("Industrial Zone", RouteKind.Industrial, 1, 14, 1, C1, C1 + d1 * 50, V(660, 690), V(800, 560), V(1000, 460), V(1220, 480), V(1350, 640), V(1320, 860), V(1210, 1000), V(1165, 1105), C2 - d2 * 60, C2),
                Make("Mountain Pass", RouteKind.Settlement, 2, 14, 1.4f, C2, C2 + d2 * 50, V(1330, 1470), V(1290, 1660), V(1400, 1830), V(1610, 1870), C3 - d3 * 60, C3),
                Make("Dangerous Shortcut", RouteKind.Shortcut, 2, 11, .8f, C2, C2 + d2 * 50, V(1440, 1375), V(1530, 1520), V(1640, 1690), C3 - d3 * 60, C3),
                Make("Final Highway", RouteKind.Highway, 3, 17, 1, C3, C3 + d3 * 60, V(2030, 1660), V(2080, 1420), V(1980, 1180), V(2050, 930), V(2070, 700), V(1930, 500), F),
            };
            AddRunoff(S, dS, F, dF);
        }

        static void LayoutRoutes(MapLayout l)
        {
            var c = l.Points; int n = c.Length - 1;
            var along = Enumerable.Range(0, n).Select(i => (c[i + 1] - c[i]).normalized).ToArray();
            var dir = Enumerable.Range(0, n + 1).Select(i => i == 0 ? along[0] : i == n ? along[n - 1] : (along[i - 1] + along[i]).normalized).ToArray();
            _routes = new List<Route>();
            foreach (var r in l.Routes)
            {
                Vector2 a = c[r.Section], b = c[r.Section + 1], right = new(along[r.Section].y, -along[r.Section].x);
                var k = new List<Vector2> { a, a + dir[r.Section] * 50 };
                for (int i = 0; i < r.Offsets.Length; i++) k.Add(Vector2.Lerp(a, b, (i + 1f) / (r.Offsets.Length + 1)) + right * r.Offsets[i]);
                k.Add(b - dir[r.Section + 1] * 60); k.Add(b);
                float w = r.Kind switch { RouteKind.Highway => 17, RouteKind.Industrial or RouteKind.Settlement => 14, _ => 11 };
                _routes.Add(Make(r.Name, r.Kind, r.Section, w, r.Weight, k.ToArray()));
            }
            AddRunoff(c[0], dir[0], c[n], dir[n]);
        }

        static void SamplePaths(int soften)
        {
            foreach (var r in _routes)
            {
                var sp = new Spline(r.Knots.Select(k => new float3(k.x, 0, k.y)), TangentMode.AutoSmooth);
                int n = Mathf.CeilToInt(sp.GetLength() / 3);
                var raw = new Vector3[n + 1];
                for (int i = 0; i <= n; i++) raw[i] = sp.EvaluatePosition(i / (float)n);
                // Round off tight bends; the window closes at the ends so sections meet exactly
                for (int pass = 0; pass < soften; pass++)
                {
                    var o = (Vector3[])raw.Clone();
                    for (int i = 0; i <= n; i++)
                    {
                        int w = Mathf.Min(15, Mathf.Min(i, n - i));
                        var sum = Vector3.zero;
                        for (int k = -w; k <= w; k++) sum += o[i + k];
                        raw[i] = sum / (2 * w + 1);
                    }
                }
                for (int i = 0; i <= n; i++) raw[i].y = Base(raw[i].x, raw[i].z);
                var p = (Vector3[])raw.Clone();
                for (int i = 0; i <= n; i++)
                {
                    int w = Mathf.Min(26, Mathf.Min(i, n - i));
                    float sum = 0;
                    for (int k = -w; k <= w; k++) sum += raw[i + k].y;
                    p[i].y = sum / (2 * w + 1);
                }
                r.Path = p;
            }
        }

        /// Shortest way round, and a warning in the log for anything a car cannot follow.
        static float Measure()
        {
            float total = 0, bend = 999, climb = 0; string where = "", steep = "";
            foreach (var r in _routes.Where(q => !q.Dummy))
                for (int i = 8; i < r.Path.Length - 8; i++)
                {
                    Vector3 a = r.Path[i] - r.Path[i - 8], b = r.Path[i + 8] - r.Path[i];
                    float s = Mathf.Abs(b.y) / 24; if (s > climb) { climb = s; steep = r.Name; }
                    a.y = b.y = 0;
                    float t = Vector3.Angle(a, b) * Mathf.Deg2Rad, rad = t < .01f ? 999 : a.magnitude / t;
                    if (rad < bend) { bend = rad; where = r.Name; }
                }
            for (int s = 0; s < _t.Gates.Length; s++) total += _routes.Where(q => q.Segment == s).Min(Len);
            Debug.Log($"[Map] {_t.Title}: {total / 1000:0.0} km, tightest bend {bend:0} m ({where}), steepest {climb * 100:0} % ({steep}){(bend < 24 || climb > .24f ? "  CHECK" : "")}");
            return total;
        }

        static float RouteDistance(float x, float z, out Route best)
        {
            best = null; float d = float.MaxValue;
            foreach (var r in _routes)
                for (int i = 0; i < r.Path.Length; i += 2)
                {
                    float dx = r.Path[i].x - x, dz = r.Path[i].z - z, q = dx * dx + dz * dz;
                    if (q < d) { d = q; best = r; }
                }
            return Mathf.Sqrt(d);
        }

        // ---------------------------------------------------------------- terrain
        static void BuildTerrain()
        {
            const int N = Res;
            float cell = Size / (N - 1);
            float[] sumW = new float[N * N], sumH = new float[N * N], maxW = new float[N * N], wall = new float[N * N], dist = new float[N * N], road = new float[N * N], paved = new float[N * N], dirt = new float[N * N], yard = new float[N * N];
            Array.Fill(wall, 46f);
            const float reach = 135;
            int rc = Mathf.CeilToInt(reach / cell);
            foreach (var r in _routes)
            {
                Array.Fill(dist, float.MaxValue);
                int x0 = N, x1 = 0, z0 = N, z1 = 0;
                foreach (var p in r.Path)
                {
                    int cx = Mathf.RoundToInt(p.x / cell), cz = Mathf.RoundToInt(p.z / cell);
                    x0 = Mathf.Min(x0, Mathf.Max(0, cx - rc)); x1 = Mathf.Max(x1, Mathf.Min(N - 1, cx + rc)); z0 = Mathf.Min(z0, Mathf.Max(0, cz - rc)); z1 = Mathf.Max(z1, Mathf.Min(N - 1, cz + rc));
                }
                System.Threading.Tasks.Parallel.For(z0, z1 + 1, z =>
                {
                    // Distance to the line itself, not to its points, or slopes turn into stairs
                    for (int k = 0; k < r.Path.Length - 1; k++)
                    {
                        Vector3 p = r.Path[k], e = r.Path[k + 1] - p;
                        float dz = z * cell - p.z, el = e.x * e.x + e.z * e.z;
                        if (dz > reach || dz < -reach) continue;
                        int cx = Mathf.RoundToInt(p.x / cell), a = Mathf.Max(0, cx - rc), b = Mathf.Min(N - 1, cx + rc);
                        for (int x = a; x <= b; x++)
                        {
                            float dx = x * cell - p.x, u = Mathf.Clamp01((dx * e.x + dz * e.z) / el), qx = dx - u * e.x, qz = dz - u * e.z, q = qx * qx + qz * qz;
                            int i = z * N + x;
                            if (q < dist[i]) { dist[i] = q; road[i] = p.y + u * e.y; }
                        }
                    }
                    for (int x = x0; x <= x1; x++)
                    {
                        int i = z * N + x;
                        if (dist[i] > reach * reach) continue;
                        float d = Mathf.Sqrt(dist[i]);
                        float w = 1 - Smooth(r.Flat, r.Flat + r.Blend, d);
                        float k = w * w + 1e-6f;
                        sumW[i] += k; sumH[i] += k * road[i]; maxW[i] = Mathf.Max(maxW[i], w);
                        wall[i] = Mathf.Min(wall[i], Mathf.Lerp(r.Wall * Smooth(r.Flat * .8f, r.Flat + r.WallBlend, d), 46, Smooth(80, reach - 5, d)));
                        if (r.Kind == RouteKind.Highway) paved[i] = Mathf.Max(paved[i], 1 - Smooth(r.Width * .5f, r.Width * .5f + 6, d));
                        else dirt[i] = Mathf.Max(dirt[i], 1 - Smooth(r.Width * .32f, r.Width * .62f, d));
                        if (r.Kind is RouteKind.Industrial or RouteKind.Settlement) yard[i] = Mathf.Max(yard[i], 1 - Smooth(r.Flat * .6f, r.Flat * 1.1f, d));
                    }
                });
            }
            var h = new float[N, N];
            System.Threading.Tasks.Parallel.For(0, N, z =>
            {
                for (int x = 0; x < N; x++)
                {
                    int i = z * N + x;
                    float wx = x * cell, wz = z * cell;
                    float ridge = Fbm(wx, wz, 4, 1 / 95f), detail = Fbm(wx, wz, 3, 1 / 17f);
                    float w = wall[i] * _t.Cliffs;
                    // Terraced cliffs: strata steps where the wall is steep
                    float stepped = Mathf.Lerp(w, Mathf.Round(w / 7) * 7 + (detail - .45f) * 3, Mathf.Clamp01(w / 20) * _t.Terraces);
                    float wild = Base(wx, wz) + stepped * (.55f + ridge) + (ridge - .45f) * 9 + (detail - .45f) * 2.6f;
                    float edge = Mathf.Min(Mathf.Min(wx, wz), Mathf.Min(Size - wx, Size - wz));
                    wild += 52 * Mathf.Clamp(_t.Cliffs, .6f, 1.2f) * (1 - Smooth(15, 170, edge));
                    float y = wild;
                    if (sumW[i] > 1e-5f)
                    {
                        float bump = (detail - .45f) * .35f * (1 - paved[i]) * (dirt[i] > .3f ? .45f : 1);
                        y = Mathf.Lerp(wild, sumH[i] / sumW[i] + bump, maxW[i]);
                    }
                    h[z, x] = Mathf.Clamp01(y / MaxHeight);
                }
            });

            string path = MapDir + _t.Scene + "Terrain.asset";
            AssetDatabase.DeleteAsset(path);
            var data = new TerrainData { heightmapResolution = N, alphamapResolution = 1024, baseMapResolution = 1024 };
            data.size = new Vector3(Size, MaxHeight, Size);
            data.SetHeights(0, 0, h);
            AssetDatabase.CreateAsset(data, path);
            data.terrainLayers = Enumerable.Range(0, 4).Select(Layer).ToArray();

            const int A = 1024;
            var alpha = new float[A, A, 4];
            var norm = new Vector3[A * A];
            for (int z = 0; z < A; z++) for (int x = 0; x < A; x++) norm[z * A + x] = data.GetInterpolatedNormal((x + .5f) / A, (z + .5f) / A);
            System.Threading.Tasks.Parallel.For(0, A, z =>
            {
                for (int x = 0; x < A; x++)
                {
                    int i = Mathf.RoundToInt((z + .5f) / A * (N - 1)) * N + Mathf.RoundToInt((x + .5f) / A * (N - 1));
                    float wx = (x + .5f) / A * Size, wz = (z + .5f) / A * Size;
                    float n = Fbm(wx, wz, 3, 1 / 30f);
                    float rock = Smooth(.90f, .76f, norm[z * A + x].y + (n - .45f) * .12f);
                    float ds = Mathf.Clamp01(dirt[i] * (.65f + n * .7f)) * (1 - paved[i]);
                    float gravel = Mathf.Clamp01(Mathf.Max(paved[i] * .9f, yard[i] * Smooth(.36f, .52f, n)) + Smooth(.55f, .68f, n) * .5f * _t.Loose);
                    float sand = 1;
                    sand *= 1 - gravel; ds *= 1; sand *= 1 - ds; gravel *= 1 - ds;
                    float k = 1 - rock;
                    alpha[z, x, 0] = sand * k; alpha[z, x, 1] = ds * k; alpha[z, x, 2] = gravel * k; alpha[z, x, 3] = rock;
                    float t = alpha[z, x, 0] + alpha[z, x, 1] + alpha[z, x, 2] + rock;
                    for (int c = 0; c < 4; c++) alpha[z, x, c] /= t;
                }
            });
            data.SetAlphamaps(0, 0, alpha);

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = "Terrain";
            _terrain = go.GetComponent<Terrain>();
            var tm = AssetDatabase.LoadAssetAtPath<Material>(ContentBuilder.Root + "Materials/RR_Terrain.mat");
            var ts = ContentBuilder.Load<Shader>(ContentBuilder.Root + "Shaders/Terrain.shader");
            if (!tm) AssetDatabase.CreateAsset(tm = new Material(ts), ContentBuilder.Root + "Materials/RR_Terrain.mat");
            tm.shader = ts; tm.SetFloat("_TerrainMetres", Size);
            // Stones poke through sand instead of fading into it
            tm.SetFloat("_EnableHeightBlend", 1); tm.SetFloat("_HeightTransition", .18f);
            foreach (var k in new[] { "_TERRAIN_BLEND_HEIGHT", "_NORMALMAP", "_MASKMAP", "_TERRAIN_INSTANCED_PERPIXEL_NORMAL" }) tm.EnableKeyword(k);
            EditorUtility.SetDirty(tm);
            _terrain.materialTemplate = tm;
            _terrain.heightmapPixelError = 3; _terrain.basemapDistance = 1000; _terrain.drawInstanced = true;
            _terrain.shadowCastingMode = ShadowCastingMode.On;
            GroundCover(alpha, A);
        }

        static TerrainLayer Layer(int i)
        {
            string tex = _t.Layers[i], b = tex.Replace("Grey", ""), path = MatDir + _t.Scene + "_" + i + ".terrainlayer";
            var l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (!l) AssetDatabase.CreateAsset(l = new TerrainLayer(), path);
            l.diffuseTexture = ContentBuilder.Tex2D(tex); l.normalMapTexture = ContentBuilder.Tex2D(b + "_N"); l.maskMapTexture = ContentBuilder.Tex2D(b + "_M");
            float tile = b switch { "Rock" => 16, "Salt" => 14, "Snow" => 11, "Sand" or "Grass" => 9, "Ash" or "Mud" or "Concrete" => 8, "Dirt" => 5.5f, _ => 3.2f };
            l.tileSize = Vector2.one * tile; l.normalScale = 1; l.metallic = 0; l.smoothness = 0;
            var c = _t.Tints[i]; l.diffuseRemapMin = Vector4.zero; l.diffuseRemapMax = new Vector4(c.r, c.g, c.b, 1);
            l.maskMapRemapMin = Vector4.zero; l.maskMapRemapMax = Vector4.one;
            EditorUtility.SetDirty(l);
            return l;
        }
        static float Ground(float x, float z) => _terrain.SampleHeight(new Vector3(x, 0, z));

        // ---------------------------------------------------------------- roads
        static void BuildRoads(Transform root)
        {
            foreach (var r in _routes)
            {
                if (r.Kind != RouteKind.Highway) continue;
                var v = new List<Vector3>(); var uv = new List<Vector2>(); var asphalt = new List<int>(); var paint = new List<int>();
                float along = 0; int n = r.Path.Length;
                const int cols = 9;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) along += Vector3.Distance(r.Path[i], r.Path[i - 1]);
                    var f = Vector3.ProjectOnPlane(r.Path[Mathf.Min(i + 1, n - 1)] - r.Path[Mathf.Max(i - 1, 0)], Vector3.up).normalized;
                    var side = Vector3.Cross(Vector3.up, f);
                    for (int c = 0; c < cols; c++)
                    {
                        float t = c / (cols - 1f) * 2 - 1;
                        float half = r.Width * .5f + (c is 0 or cols - 1 ? (Mathf.PerlinNoise(along * .13f + c * 9, r.Segment * 7.7f) - .5f) * 2.4f : 0);
                        var p = r.Path[i] + side * (t * half);
                        p.y = Ground(p.x, p.z) + (c is 0 or cols - 1 ? -.05f : .055f);
                        v.Add(p); uv.Add(new Vector2(p.x, p.z));
                    }
                    if (i == 0) continue;
                    int a = (i - 1) * cols, b = i * cols;
                    for (int c = 0; c < cols - 1; c++) asphalt.AddRange(new[] { a + c, b + c, b + c + 1, a + c, b + c + 1, a + c + 1 });
                }
                void Strip(float off, float w, Func<int, bool> on)
                {
                    for (int i = 1; i < n; i++)
                    {
                        if (!on(i)) continue;
                        int s = v.Count;
                        for (int k = 0; k < 2; k++)
                        {
                            int j = i - 1 + k;
                            var f = Vector3.ProjectOnPlane(r.Path[Mathf.Min(j + 1, n - 1)] - r.Path[Mathf.Max(j - 1, 0)], Vector3.up).normalized;
                            var side = Vector3.Cross(Vector3.up, f);
                            foreach (float q in new[] { off - w / 2, off + w / 2 })
                            {
                                var p = r.Path[j] + side * q; p.y = Ground(p.x, p.z) + .075f;
                                v.Add(p); uv.Add(new Vector2(p.x, p.z));
                            }
                        }
                        paint.AddRange(new[] { s, s + 2, s + 3, s, s + 3, s + 1 });
                    }
                }
                Strip(0, .22f, i => i % 4 < 2 && Mathf.PerlinNoise(i * .11f, 3) > .3f);
                foreach (int s in new[] { -1, 1 }) Strip(s * (r.Width * .5f - 1.1f), .16f, i => Mathf.PerlinNoise(i * .17f, 9 + s) > .4f);
                var m = new Mesh { name = r.Name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(v); m.SetUVs(0, uv); m.subMeshCount = 2; m.SetTriangles(asphalt, 0); m.SetTriangles(paint, 1);
                m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
                var g = new GameObject("Road " + r.Name);
                g.transform.SetParent(root);
                g.AddComponent<MeshFilter>().sharedMesh = m;
                var mr = g.AddComponent<MeshRenderer>(); mr.sharedMaterials = new[] { Themed("Asphalt", _t.Road), ContentBuilder.Material("LinePaint") }; mr.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        // ---------------------------------------------------------------- props
        /// A copy of a shared material in this map's colour.
        static Material Themed(string name, Color tint)
        {
            var src = ContentBuilder.Material(name); string path = MatDir + _t.Scene + "_" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) AssetDatabase.CreateAsset(m = new Material(src), path);
            m.CopyPropertiesFromMaterial(src); m.SetColor("_BaseColor", tint);
            if (name == "Rock") m.SetTexture("_BaseMap", ContentBuilder.Tex2D(_t.Layers[3]));
            EditorUtility.SetDirty(m);
            return m;
        }

        /// Average colour of a picture, straight from the file.
        static Color Mean(string tex)
        {
            if (_means.TryGetValue(tex, out var c)) return c;
            string f = ContentBuilder.Root + "Textures/" + tex; f += File.Exists(f + ".jpg") ? ".jpg" : ".png";
            var t = new Texture2D(2, 2); t.LoadImage(File.ReadAllBytes(f));
            var px = t.GetPixels32(); Vector3 s = default; int n = 0;
            for (int i = 0; i < px.Length; i += 37) { var l = ((Color)px[i]).linear; s += new Vector3(l.r, l.g, l.b); n++; }
            Object.DestroyImmediate(t); s /= n;
            return _means[tex] = new Color(s.x, s.y, s.z);
        }
        static readonly Dictionary<string, Color> _means = new();

        /// Scanned scenery in this map's light: stones take the colour of its cliffs, plants its foliage tint, pines its snow.
        static Material Scanned(Material src)
        {
            string n = src.name.Substring(3), tex = n; Color tint = Color.white;
            if (n.StartsWith("N_Boulder") || n == "N_Moss")
            {
                Color at = Mean(n), to = Mean(_t.Layers[3]), k = _t.Tints[3].linear;
                float Q(float a, float b, float c) => Mathf.Clamp(Mathf.Lerp(1, b * c / Mathf.Max(a, .01f), .75f), .25f, 2.2f);
                tint = new Color(Q(at.r, to.r, k.r), Q(at.g, to.g, k.g), Q(at.b, to.b, k.b)).gamma;
            }
            else if (n.StartsWith("N_Grass")) tint = _t.GrassTint;
            else if (n is not ("N_Barrel" or "N_Barrier" or "N_Tyre")) tint = _t.Foliage;
            if (_t.Snowy && File.Exists(ContentBuilder.Root + "Textures/" + n + "_Snow.png")) tex = n + "_Snow";
            var m = Themed(n, tint); m.SetTexture("_BaseMap", ContentBuilder.Tex2D(tex)); m.enableInstancing = true; EditorUtility.SetDirty(m);
            return m;
        }

        /// Grass and pebbles over the open ground, thick near nothing but the camera.
        static void GroundCover(float[,,] alpha, int A)
        {
            var data = _terrain.terrainData; const int D = 1024;
            data.SetDetailResolution(D, 32); data.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            var kinds = new[] { ("GrassCover", _t.Grass), ("PebbleCover", _t.Pebbles) }.Where(q => q.Item2 > 0).ToArray();
            data.detailPrototypes = kinds.Select(q => new DetailPrototype
            {
                usePrototypeMesh = true, prototype = PropPrefab(q.Item1), renderMode = DetailRenderMode.VertexLit, useInstancing = true, healthyColor = Color.white, dryColor = Color.white,
                minWidth = .9f, maxWidth = 1.7f, minHeight = q.Item1 == "GrassCover" ? 1.1f : .75f, maxHeight = q.Item1 == "GrassCover" ? 2.1f : 1.4f, noiseSpread = .3f, alignToGround = 1, positionJitter = 1
            }).ToArray();
            for (int k = 0; k < kinds.Length; k++)
            {
                bool grass = kinds[k].Item1 == "GrassCover"; float share = kinds[k].Item2; var map = new int[D, D]; var dice = new Random(_t.Seed + k);
                for (int z = 0; z < D; z++) for (int x = 0; x < D; x++)
                {
                    int az = z * A / D, ax = x * A / D; float wx = (x + .5f) / D * Size, wz = (z + .5f) / D * Size;
                    float open = grass ? alpha[az, ax, 0] * (1 - alpha[az, ax, 3] * 1.5f) : Mathf.Clamp01(alpha[az, ax, 0] * .45f + alpha[az, ax, 2] + alpha[az, ax, 3] * .3f);
                    if (open < .25f) continue;
                    float p = open * share * Smooth(.30f, .58f, Fbm(wx + k * 300, wz, 3, 1 / 38f)) * 2.2f;
                    map[z, x] = Mathf.Min(5, (int)(p * (grass ? 2 : 1) + (float)dice.NextDouble()));
                }
                data.SetDetailLayer(0, 0, k, map);
            }
            _terrain.detailObjectDistance = 110; _terrain.detailObjectDensity = 1; EditorUtility.SetDirty(data);
        }

        static float Footprint(string n) => n switch { "ShipWreck" => 21, "Warehouse" => 13, "Ruin_A" => 8.5f, "Ruin_B" => 8.5f, "StorageTank" => 7, "RefineryTower" => 6, "Pumpjack" => 5, "Shack_A" or "Shack_B" or "WaterTower" => 4, "Container" => 3.5f, "NeonSign" or "Billboard" => 3, _ => 0 };

        static bool Free(float x, float z, float rad)
        {
            foreach (var t in _taken) if ((t.x - x) * (t.x - x) + (t.y - z) * (t.y - z) < (t.z + rad) * (t.z + rad)) return false;
            return true;
        }

        /// Scenery prefab with collider, culling and the map's rock and leaf colours.
        static GameObject PropPrefab(string name)
        {
            if (_prefabs.TryGetValue(name, out var done)) return done;
            var src = ContentBuilder.Load<GameObject>(ContentBuilder.Root + "Models/" + name + ".fbx");
            var g = (GameObject)PrefabUtility.InstantiatePrefab(src);
            Material rock = ContentBuilder.Material("Rock"), leaf = ContentBuilder.Material("Leaf");
            var rs = g.GetComponentsInChildren<Renderer>(); bool themed = false;
            foreach (var r in rs)
                if (r.sharedMaterials.Any(q => q && q.name.StartsWith("RR_N_"))) { r.sharedMaterials = r.sharedMaterials.Select(Scanned).ToArray(); themed = true; }
            if (name.EndsWith("Cover")) return _prefabs[name] = SaveProp(g, name, themed);
            var lods = g.GetComponent<LODGroup>();
            foreach (var r in rs)
            {
                var ms = r.sharedMaterials;
                if (!ms.Contains(rock) && !ms.Contains(leaf)) continue;
                for (int i = 0; i < ms.Length; i++) ms[i] = ms[i] == rock ? Themed("Rock", _t.Rock) : ms[i] == leaf ? Themed("Leaf", _t.Leaf * .55f) : ms[i];
                r.sharedMaterials = ms; themed = true;
            }
            if (name.StartsWith("Pine") || name is "BroadTree" or "DeadTree")
            {
                // only the trunk is solid
                var c = g.AddComponent<CapsuleCollider>(); c.radius = name == "DeadTree" ? .2f : .32f; c.height = name == "DeadTree" ? 4 : 6; c.center = Vector3.up * 2;
            }
            else if (name == "SpikeTrap")
            {
                var b = g.AddComponent<BoxCollider>(); b.isTrigger = true; b.center = Vector3.up * .5f; b.size = new Vector3(4.2f, 1, .6f);
                g.AddComponent<SpikeTrap>();
            }
            else if (name is not ("DryBush" or "GrassTuft" or "Fern" or "Shrub"))
                foreach (var mf in lods ? new[] { lods.GetLODs()[Mathf.Min(1, lods.lodCount - 1)].renderers[0].GetComponent<MeshFilter>() } : g.GetComponentsInChildren<MeshFilter>()) mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            float size = rs.Max(q => q.bounds.size.magnitude);
            if (lods)
            {
                // full detail close by, then the lighter versions, then nothing
                var at = lods.lodCount switch { 3 => name.StartsWith("Pine") || name == "BroadTree" ? new[] { .30f, .09f, .008f } : new[] { .16f, .05f, .010f }, 2 => new[] { .11f, .012f }, _ => new[] { .012f } };
                lods.SetLODs(lods.GetLODs().Select((q, i) => new LOD(at[i], q.renderers)).ToArray()); lods.fadeMode = LODFadeMode.CrossFade; lods.animateCrossFading = true; lods.RecalculateBounds();
            }
            else if (size < 18)
            {
                var lod = g.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(size < 3 ? .018f : .012f, rs) });
                lod.RecalculateBounds();
            }
            return _prefabs[name] = SaveProp(g, name, themed);
        }

        static GameObject SaveProp(GameObject g, string name, bool themed)
        {
            string dir = PropDir + (themed ? _t.Scene + "/" : ""); Directory.CreateDirectory(dir);
            var saved = PrefabUtility.SaveAsPrefabAsset(g, dir + name + ".prefab");
            Object.DestroyImmediate(g);
            return saved;
        }

        static GameObject Prop(string name, float x, float z, float yaw, float scale = 1, float sink = 0, bool tilt = false)
        {
            var g = (GameObject)PrefabUtility.InstantiatePrefab(PropPrefab(name), _props);
            var up = tilt ? _terrain.terrainData.GetInterpolatedNormal(x / Size, z / Size) : Vector3.up;
            g.transform.SetPositionAndRotation(new Vector3(x, Ground(x, z) - sink * scale, z), Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, yaw, 0));
            g.transform.localScale = Vector3.one * scale;
            float f = Footprint(name) * scale; if (f > 0) _taken.Add(new Vector3(x, z, f));
            return g;
        }

        /// Seats something wide on the lowest ground under it, so no edge hangs in the air.
        static float Lowest(float x, float z, float rad, out float highest)
        {
            float low = highest = Ground(x, z);
            for (int k = 0; k < 24; k++) foreach (float q in new[] { .5f, 1f }) { float h = Ground(x + Mathf.Cos(k * .2618f) * rad * q, z + Mathf.Sin(k * .2618f) * rad * q); low = Mathf.Min(low, h); highest = Mathf.Max(highest, h); }
            return low;
        }

        static (Vector3 p, Vector3 side, float yaw) On(Route r, float dist, float off)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(dist / 3), 1, r.Path.Length - 2);
            var f = Vector3.ProjectOnPlane(r.Path[i + 1] - r.Path[i - 1], Vector3.up).normalized;
            var side = Vector3.Cross(Vector3.up, f);
            return (r.Path[i] + side * off, side, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
        }

        static float Len(Route r) => (r.Path.Length - 1) * 3;

        /// Places beside a route unless another route or a large object is in the way.
        static GameObject Beside(string name, Route r, float dist, float off, float yaw, float scale = 1, float clear = 4, float sink = 0, bool tilt = false)
        {
            var (p, _, y) = On(r, dist, off);
            foreach (var o in _routes)
                for (int i = 0; i < o.Path.Length; i += 2)
                {
                    float need = o.Width * .5f + clear;
                    if (new Vector2(o.Path[i].x - p.x, o.Path[i].z - p.z).sqrMagnitude < need * need) return null;
                }
            float foot = Footprint(name) * scale;
            if (!Free(p.x, p.z, foot * .9f)) return null;
            var g = Prop(name, p.x, p.z, y + yaw, scale, sink, tilt);
            if (foot > 5) g.transform.position = new Vector3(p.x, Lowest(p.x, p.z, foot * .7f, out _) - .1f, p.z);
            return g;
        }

        /// Only the sun is a real light, so the glow on the ground under each lamp is a draped, additive sprite.
        static void LightPools()
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>(); const int n = 9;
            foreach (Transform l in _props)
            {
                if (!l.name.StartsWith("LampPost")) continue;
                var c = l.position + l.forward * 3; int s = v.Count;
                for (int z = 0; z < n; z++)
                    for (int x = 0; x < n; x++)
                    {
                        float u = x / (n - 1f), w = z / (n - 1f), px = c.x + (u - .5f) * 24, pz = c.z + (w - .5f) * 24;
                        v.Add(new Vector3(px, Ground(px, pz) + .12f, pz)); uv.Add(new Vector2(u, w));
                        if (x == 0 || z == 0) continue;
                        int d = s + z * n + x, a = d - n - 1, b = d - n, e = d - 1;
                        tri.AddRange(new[] { a, e, d, a, d, b });
                    }
            }
            var m = new Mesh { name = "Light Pools", indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(Enumerable.Repeat(Color.white, v.Count).ToArray()); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
            var g = new GameObject("Light Pools"); g.AddComponent<MeshFilter>().sharedMesh = m;
            var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = ContentBuilder.Material("LightPool"); r.shadowCastingMode = ShadowCastingMode.Off;
        }

        static void Roadside(string n, Route r, float d, float s)
        {
            switch (n)
            {
                case "Wreck": Beside(n, r, d, s * R(11.5f, 15), R(0, 360), 1, 2.6f, .16f, true); break;
                case "Barrier": Beside(n, r, d, s * 10.6f, R(-8, 8), 1, 1.4f); Beside(n, r, d + 4, s * 10.8f, R(-12, 12), 1, 1.4f); break;
                case "TireStack": Beside(n, r, d, s * R(11, 14), R(0, 360), 1.1f, 2); break;
                case "SkullPole": Beside(n, r, d, s * R(11, 13), s * -90 + R(-30, 30), 1.2f, 2); break;
                case "Billboard": Beside(n, r, d, s * R(20, 25), s > 0 ? 200 : 160, 1.1f, 9); break;
                case "NeonSign": Beside(n, r, d, R(13.5f, 16), 200, 1, 4.5f, .2f); break;      // its arrows point back to the road
                case "Container": Beside(n, r, d, s * R(15, 20), R(0, 360), 1, 5, .1f); break;
                case "IceSpike": Beside(n, r, d, s * R(12, 16), R(0, 360), R(.6f, 1.2f), 2.6f, .1f); break;
                case "Fern": for (int i = 0; i < 4; i++) Beside(n, r, d + R(-3, 3), s * R(10, 14), R(0, 360), R(1, 1.8f), 1, 0, true); break;
                default: Beside(n, r, d, s * R(11, 13), 0, 1, 2); Beside(n, r, d + 1.2f, s * R(11, 13), 0, 1, 2); break;
            }
        }

        static void BuildProps(RaceTrack track)
        {
            float Side() => _rnd.NextDouble() < .5 ? -1 : 1;
            string Pick(params string[] a) => a[_rnd.Next(a.Length)];
            var mines = new List<Transform>();

            // landmark overpasses over the open road
            if (_t.Viaducts)
            {
                var open = _routes.Where(q => !q.Dummy && q.Kind == RouteKind.Highway && q.Segment > 0).ToList();
                foreach (var (r, at) in new[] { (open[0], .36f), (open[^1], .52f) }) { var (p, _, y) = On(r, Len(r) * at, 0); Prop("Viaduct", p.x, p.z, y); }
            }

            foreach (var r in _routes.Where(q => !q.Dummy))
            {
                float len = Len(r);
                if (r.Kind == RouteKind.Highway)
                {
                    float s = 1;
                    for (float d = 30; d < len; d += _t.PostGap, s = -s)
                        if (_t.Posts == "LampPost") Beside(_t.Posts, r, d, s * _t.PostOffset, s * -90, 1, 2); else Beside(_t.Posts, r, d, _t.PostOffset, 90, 1, 12);
                    for (float d = 60; d < len - 30; d += R(38, 75)) Roadside(Pick(_t.Roadside), r, d, Side());
                }
                if (r.Kind == RouteKind.Industrial)
                {
                    int k = 0;
                    for (float d = 170; d < len - 170; d += 33, k++)
                    {
                        float s = k % 2 == 0 ? 1 : -1;
                        string n = _t.Industry[k % _t.Industry.Length];
                        if (n == "NeonSign") Roadside(n, r, d, s);
                        else Beside(n, r, d, s * (n == "Warehouse" ? 27 : n is "Container" or "Pumpjack" ? 17 : 23), n == "Warehouse" ? 0 : R(0, 360), 1, n == "Warehouse" ? 13 : 7);
                        if (_rnd.NextDouble() < .7) Beside(Pick("Container", "Barrel", "TireStack", "Barrier", "Wreck"), r, d + 14, -s * R(11, 16), R(0, 360), 1, 3.5f);
                        for (int b = 0; b < 3; b++) Beside("Barrel", r, d + R(-9, 9), s * R(9.5f, 12.5f), 0, 1, 2);
                    }
                }
                if (r.Kind == RouteKind.Settlement)
                {
                    bool ruins = _t.Homes[0].StartsWith("Ruin"); float s = 1;
                    for (float d = ruins ? 110 : 190; d < len - (ruins ? 90 : 130); d += ruins ? 11 : 17)
                    {
                        s = ruins ? -s : Side();
                        if (ruins) Beside(Pick(_t.Homes), r, d, s * R(18.5f, 25), s > 0 ? -90 : 90, 1, 9.5f);
                        else Beside(Pick(_t.Homes), r, d, s * R(13.5f, 26), s > 0 ? -90 + R(-20, 20) : 90 + R(-20, 20), R(.95f, 1.15f), 5.2f);
                        if (_rnd.NextDouble() < .5) Beside(Pick("Barrel", "TireStack", "SkullPole", "Wreck", "DeadTree"), r, d + 7, -s * R(10, 15), R(0, 360), 1, 2.8f);
                    }
                    Beside("WaterTower", r, len * .42f, 24, 0, 1.1f, 6); Beside("WaterTower", r, len * .7f, -25, 0, 1, 6);
                }
                if (r.Kind == RouteKind.Canyon)
                    for (float d = 80; d < len - 80; d += R(16, 30)) Beside(Pick(_t.Stones), r, d, Side() * R(7.8f, 10.5f), R(0, 360), R(1, 2.3f), 1.9f, .25f);
                if (r.Kind == RouteKind.Shortcut)
                {
                    for (float d = 80; d < len - 80; d += R(20, 34)) Beside(Pick(_t.Stones[0], _t.Stones[2], "Wreck", _t.Stones[3]), r, d, Side() * R(7.2f, 9), R(0, 360), 1.2f, 1.6f, .15f);
                    // hazards: spikes across half the track, a ramp, and buried mines (spawned per match)
                    float k = Mathf.Min(1, len / 760);
                    foreach (var (d, s) in new[] { (170f, 1f), (300f, -1f), (520f, 1f) }) { var (p, _, y) = On(r, d * k, s * 3.1f); Prop("SpikeTrap", p.x, p.z, y, 1, 0, true); }
                    var (rp, _, ry) = On(r, 400 * k, -1.6f);
                    Prop("Ramp", rp.x, rp.z, ry, .82f, .05f);
                    var spots = new GameObject("Mine Spots").transform; spots.SetParent(track.transform);
                    foreach (var (d, o) in new[] { (230f, -2.6f), (262f, 2.8f), (350f, 3.6f), (455f, 3.4f), (585f, -2.4f), (612f, 3f) })
                    {
                        var (p, _, _) = On(r, d * k, o);
                        var t = new GameObject("Mine Spot").transform; t.SetParent(spots); t.position = new Vector3(p.x, Ground(p.x, p.z), p.z); mines.Add(t);
                    }
                }
            }
            track.MineSpots = mines.ToArray();
            if (_t.Night) LightPools();

            // mesas on the high ground, landmarks nearer the road, then rocks and plants everywhere
            for (int i = 0, placed = 0; i < _t.MesaCount * 20 && placed < _t.MesaCount; i++)
            {
                string n = Pick(_t.Mesas);
                float s = R(.7f, 1.35f), rad = (n == "Mesa_C" ? 62 : n == "Mesa_A" ? 42 : 30) * s, x = R(60, Size - 60), z = R(60, Size - 60);
                float d = RouteDistance(x, z, out var near);
                if (d < near.Flat + rad + 6 || !Free(x, z, rad * .6f)) continue;
                Prop(n, x, z, R(0, 360), s).transform.position = new Vector3(x, Lowest(x, z, rad, out _) - 3 * s, z);
                _taken.Add(new Vector3(x, z, rad * .8f)); placed++;
            }
            foreach (var (n, count, clear) in _t.Landmarks)
                for (int i = 0, placed = 0; i < count * 250 && placed < count; i++)
                {
                    float x = R(90, Size - 90), z = R(90, Size - 90), rad = Footprint(n), d = RouteDistance(x, z, out var near);
                    if (d < near.Width * .5f + clear || d > 130 || !Free(x, z, rad + 2)) continue;
                    float low = Lowest(x, z, rad * .8f, out float high);
                    if (high - low > rad * .55f) continue;
                    var g = Prop(n, x, z, R(0, 360), R(.9f, 1.15f)); g.transform.position = new Vector3(x, low - .25f, z);
                    if (n == "ShipWreck") g.transform.rotation *= Quaternion.Euler(R(-3, 3), 0, R(-16, 16));
                    placed++;
                }
            for (int i = 0, placed = 0; i < 6000 && placed < _t.Rocks; i++)
            {
                float x = R(80, Size - 80), z = R(80, Size - 80), d = RouteDistance(x, z, out var near);
                if (d < near.Width * .5f + 7 || d > 120) continue;
                float s = R(.7f, 1 + Mathf.Clamp(d / 22, 0, 3.6f));
                if (d < near.Width * .5f + 4 + s * 1.7f || !Free(x, z, s)) continue;
                Prop(Pick(_t.Stones), x, z, R(0, 360), s, .25f, true); placed++;
            }
            foreach (var (n, count, min, max, nearest, farthest, solid) in _t.Scatter)
                for (int i = 0, placed = 0; i < count * 25 && placed < count; i++)
                {
                    float x = R(80, Size - 80), z = R(80, Size - 80), d = RouteDistance(x, z, out var near);
                    if (d < near.Width * .5f + nearest || d > farthest || !Free(x, z, solid ? 1 : .3f)) continue;
                    if (solid && _terrain.terrainData.GetSteepness(x / Size, z / Size) > 38) continue;
                    Prop(n, x, z, R(0, 360), R(min, max), solid ? .05f : 0, !solid); placed++;
                }
        }
        // ---------------------------------------------------------------- course objects
        static RaceTrack BuildCourse()
        {
            var root = new GameObject("Race Track");
            var track = root.AddComponent<RaceTrack>();
            track.MapName = _t.Title;
            var box = new Bounds(_routes[0].Path[0], Vector3.zero);
            foreach (var r in _routes.Where(q => !q.Dummy)) foreach (var p in r.Path) box.Encapsulate(p);
            box.Expand(120); track.MapBounds = box;
            var routes = new List<RaceRoute>();
            foreach (var r in _routes.Where(q => !q.Dummy))
            {
                var g = new GameObject("Route " + r.Name); g.transform.SetParent(root.transform);
                var c = g.AddComponent<SplineContainer>();
                // One knot about every 24 m, sitting on the finished ground
                var knots = new List<float3>();
                for (int i = 0; i < r.Path.Length; i += 8) knots.Add(new float3(r.Path[i].x, Ground(r.Path[i].x, r.Path[i].z), r.Path[i].z));
                var e = r.Path[^1]; if ((r.Path.Length - 1) % 8 != 0) knots.Add(new float3(e.x, Ground(e.x, e.z), e.z));
                c.Spline = new Spline(knots, TangentMode.AutoSmooth);
                var rr = g.AddComponent<RaceRoute>();
                rr.DisplayName = r.Name; rr.Kind = r.Kind; rr.Segment = r.Segment; rr.Width = r.Width; rr.BotWeight = r.Weight;
                rr.SetPoints(r.Path.Select(p => new Vector3(p.x, Ground(p.x, p.z), p.z)).ToArray());
                routes.Add(rr);
            }
            track.Routes = routes.ToArray();

            var names = _t.Gates;
            var cps = new List<Checkpoint>();
            for (int i = 0; i < names.Length; i++)
            {
                var r = _routes.First(q => q.Segment == i);
                var p = r.Path[^1]; var f = Vector3.ProjectOnPlane(p - r.Path[^6], Vector3.up).normalized;
                float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                var g = new GameObject("Checkpoint " + i + " " + names[i]); g.transform.SetParent(root.transform);
                g.transform.SetPositionAndRotation(new Vector3(p.x, Ground(p.x, p.z), p.z), Quaternion.Euler(0, yaw, 0));
                var cp = g.AddComponent<Checkpoint>(); cp.Index = i; cp.DisplayName = names[i];
                var b = g.AddComponent<BoxCollider>(); b.isTrigger = true; b.size = new Vector3(44, 18, 8); b.center = Vector3.up * 7;
                cps.Add(cp);
                // the arch faces the cars that are coming
                Prop(i == names.Length - 1 ? "FinishGate" : "CheckpointGate", p.x, p.z, yaw + 180);
            }
            track.Checkpoints = cps.ToArray();

            var grid = new List<Transform>();
            for (int i = 0; i < 8; i++)
            {
                var (p, _, yaw) = On(_routes[0], 58 - i / 2 * 11 - i % 2 * 4, i % 2 == 0 ? -3.6f : 3.6f);
                var t = new GameObject("Grid " + (i + 1)).transform; t.SetParent(root.transform);
                t.SetPositionAndRotation(new Vector3(p.x, Ground(p.x, p.z), p.z), Quaternion.Euler(0, yaw, 0));
                grid.Add(t);
            }
            track.Grid = grid.ToArray();
            return track;
        }

        static void BuildPickups(RaceTrack track)
        {
            var spots = new List<PickupSpot>();
            foreach (var r in _routes.Where(q => !q.Dummy))
            {
                var (gap, kinds) = r.Kind switch
                {
                    RouteKind.Highway => (290f, new[] { PickupType.Nitro, PickupType.Nitro, PickupType.Ammo }),
                    RouteKind.Canyon => (190f, new[] { PickupType.Mine, PickupType.Nitro, PickupType.Armor }),
                    RouteKind.Industrial => (115f, new[] { PickupType.Repair, PickupType.Armor, PickupType.Ammo, PickupType.EMP, PickupType.Mine }),
                    RouteKind.Settlement => (170f, new[] { PickupType.Repair, PickupType.Ammo, PickupType.EMP }),
                    _ => (210f, new[] { PickupType.Nitro, PickupType.EMP })
                };
                for (float d = r.Segment == 0 ? 260 : 130; d < Len(r) - 60; d += gap)
                    foreach (int s in new[] { -1, 1 })
                    {
                        var (p, _, _) = On(r, d + (s > 0 ? 8 : 0), s * r.Width * .24f);
                        spots.Add(new PickupSpot { Position = new Vector3(p.x, Ground(p.x, p.z), p.z), Possible = kinds });
                    }
            }
            // Fixed healing spots on every road, in turn: a repair kit for the machine, then a medkit for the crew
            foreach (var r in _routes.Where(q => !q.Dummy))
            {
                float first = r.Segment == 0 ? 340 : 95, gap = Mathf.Min(300, Mathf.Max(40, (Len(r) - first - 70) * .5f));
                int k = 0;
                for (float d = first; d < Len(r) - 60 || k < 2; d += gap, k++)
                {
                    int side = (k / 2 + r.Segment) % 2 == 0 ? 1 : -1; float at = d; var spot = Vector3.zero;
                    for (int t = 0; t < 5; t++, at += 12)
                    {
                        var (p, _, _) = On(r, Mathf.Min(at, Len(r) - 30), side * r.Width * .2f);
                        spot = new Vector3(p.x, Ground(p.x, p.z), p.z);
                        if (spots.All(o => (o.Position - spot).sqrMagnitude > 100)) break;
                    }
                    spots.Add(new PickupSpot { Position = spot, Possible = new[] { k % 2 == 0 ? PickupType.Repair : PickupType.Medkit } });
                }
            }
            track.Pickups = spots.ToArray();
        }

        // ---------------------------------------------------------------- light and look of one map
        static MapInfo BuildLook()
        {
            var info = new GameObject("Map Info").AddComponent<MapInfo>();
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional; sun.color = _t.Sun; sun.intensity = _t.SunPower; sun.shadows = LightShadows.Soft; sun.shadowStrength = .92f;
            sun.transform.rotation = Quaternion.Euler(_t.SunPitch, _t.SunYaw, 0);
            var (u, up, horizon) = MapThemes.Skies[_t.Sky];
            if (up > 0) sun.transform.rotation = Quaternion.Euler(up, _t.SunYaw, 0);
            string sky = MatDir + _t.Scene + "_Sky.mat";
            var shader = ContentBuilder.Load<Shader>(ContentBuilder.Root + "Shaders/Sky.shader");
            var m = AssetDatabase.LoadAssetAtPath<Material>(sky);
            if (!m) AssetDatabase.CreateAsset(m = new Material(shader), sky);
            m.shader = shader;
            m.SetTexture("_Tex", ContentBuilder.Load<Cubemap>(ContentBuilder.Root + "Textures/Skies/" + _t.Sky + ".hdr"));
            // as bright as the fog at the horizon, and part of the way to its colour
            float Lum(Color c) => c.r * .2126f + c.g * .7152f + c.b * .0722f;
            Color fog = _t.Fog.linear, land = _t.Dust.linear; float k = Lum(fog) / Lum(horizon);
            float Ch(float f, float h) => Mathf.Lerp(k, f / h, _t.SkyColour) * _t.SkyPower;
            m.SetColor("_Tint", new Color(Ch(fog.r, horizon.r), Ch(fog.g, horizon.g), Ch(fog.b, horizon.b), 1));
            m.SetColor("_Haze", new Color(fog.r, fog.g, fog.b, .9f)); m.SetColor("_Ground", land * Mathf.Lerp(.25f, .75f, Lum(fog) * 2));
            m.SetFloat("_Rotation", Mathf.Repeat(_t.SunYaw + 180 - (u * 360 - 90), 360));
            EditorUtility.SetDirty(m);            info.Sun = sun; info.Sky = m;
            info.AmbientSky = _t.AmbSky; info.AmbientEquator = _t.AmbSide; info.AmbientGround = _t.AmbGround; info.Fog = _t.Fog; info.FogDensity = _t.FogDensity;
            info.StormName = _t.Storm; info.StormFog = _t.StormFog; info.StormTint = _t.StormTint; info.StormDensity = _t.StormDensity; info.Dust = _t.Dust;
            info.Apply();

            string path = VolDir + _t.Scene + "_Volume.asset";
            AssetDatabase.DeleteAsset(path);
            var prof = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(prof, path);
            void Add<T>(Action<T> set) where T : VolumeComponent { var c = prof.Add<T>(true); c.name = typeof(T).Name; set(c); AssetDatabase.AddObjectToAsset(c, prof); }
            Add<Tonemapping>(c => c.mode.Override(TonemappingMode.ACES));
            Add<Bloom>(c => { c.intensity.Override(.35f); c.threshold.Override(1.15f); c.scatter.Override(.7f); c.highQualityFiltering.Override(true); });
            Add<ColorAdjustments>(c => { c.postExposure.Override(_t.Exposure); c.contrast.Override(_t.Contrast); c.saturation.Override(_t.Saturation); c.colorFilter.Override(Color.white); });
            Add<WhiteBalance>(c => c.temperature.Override(_t.Temperature));
            Add<Vignette>(c => { c.intensity.Override(.18f); c.smoothness.Override(.45f); });
            EditorUtility.SetDirty(prof);
            var vol = new GameObject("Post Processing").AddComponent<Volume>(); vol.isGlobal = true; vol.sharedProfile = prof;

            // the three machines on show in the menu
            var showroom = new GameObject("Showroom").transform;
            var (sp, _, sy) = On(_routes[0], 150, 0);
            showroom.SetPositionAndRotation(new Vector3(sp.x, Ground(sp.x, sp.z), sp.z), Quaternion.Euler(0, sy, 0));
            for (int i = 0; i < 3; i++)
            {
                var s = (GameObject)PrefabUtility.InstantiatePrefab(GameConfig.I.Vehicles[i].ShowcasePrefab, showroom);
                var w = showroom.TransformPoint(new Vector3((i - 1) * 4.3f, 0, i == 1 ? .8f : -.8f)); w.y = Ground(w.x, w.z) + .07f;
                s.transform.SetPositionAndRotation(w, Quaternion.Euler(0, sy + (i - 1) * 14, 0));
            }
            info.Showroom = showroom;
            return info;
        }

        /// Renders the open scene to a picture file.
        public static void Photo(string path, Vector3 from, Vector3 to, int w, int h)
        {
            ShaderUtil.allowAsyncCompilation = false;
            var go = new GameObject("Photo"); var cam = go.AddComponent<Camera>();
            cam.farClipPlane = 2400; cam.nearClipPlane = .12f; cam.fieldOfView = 55;
            var cd = cam.GetUniversalAdditionalCameraData(); cd.renderPostProcessing = true; cd.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            go.transform.SetPositionAndRotation(from, Quaternion.LookRotation(to - from));
            var rt = new RenderTexture(w * 2, h * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var small = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt; cam.Render(); cam.Render();
            Graphics.Blit(rt, small);
            var old = RenderTexture.active; RenderTexture.active = small;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = old; cam.targetTexture = null;
            File.WriteAllBytes(path, tex.EncodeToJPG(92));
            foreach (var o in new Object[] { go, rt, small, tex }) Object.DestroyImmediate(o);
        }
        static void SetupRendering()
        {
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            rp.shadowDistance = 170; rp.shadowCascadeCount = 4; rp.supportsHDR = true; rp.msaaSampleCount = 4; rp.supportsCameraDepthTexture = true;
            // One sun and no baked light: dropping the rest removes hundreds of shader variants from the build
            var so = new SerializedObject(rp);
            foreach (var n in new[] { "m_AdditionalLightsRenderingMode", "m_AdditionalLightShadowsSupported", "m_MixedLightingSupported", "m_SupportsLightCookies", "m_SupportsLightLayers", "m_ReflectionProbeBlending", "m_ReflectionProbeBoxProjection", "m_ReflectionProbeAtlas", "m_EnableLODCrossFade", "m_SupportDataDrivenLensFlare", "m_SupportScreenSpaceLensFlare", "m_SupportsTerrainHoles" })
            {
                var p = so.FindProperty(n);
                if (p == null) continue;
                if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = false; else p.intValue = 0;
            }
            so.FindProperty("m_MainLightShadowmapResolution").intValue = 4096;
            so.ApplyModifiedPropertiesWithoutUndo();
            // contact shadows under and between things
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Settings/PC_Renderer.asset").Where(o => o && o.name == "ScreenSpaceAmbientOcclusion"))
            {
                var ao = new SerializedObject(o); var q = ao.FindProperty("m_Settings");
                q.FindPropertyRelative("Intensity").floatValue = 1.6f; q.FindPropertyRelative("Radius").floatValue = .55f; q.FindPropertyRelative("Samples").intValue = 1; q.FindPropertyRelative("DirectLightingStrength").floatValue = .3f;
                ao.ApplyModifiedPropertiesWithoutUndo();
            }
            var rs = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableRendererData>("Assets/Settings/PC_Renderer.asset"));
            rs.FindProperty("m_RenderingMode").intValue = 0;     // plain Forward
            rs.ApplyModifiedPropertiesWithoutUndo();
            var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = qs.FindProperty("m_QualitySettings");
            for (int i = levels.arraySize - 1; i >= 0; i--) if (levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == "Mobile") levels.DeleteArrayElementAtIndex(i);
            qs.FindProperty("m_CurrentQuality").intValue = 0;
            var def = qs.FindProperty("m_PerPlatformDefaultQuality");
            for (int i = 0; i < def.arraySize; i++) def.GetArrayElementAtIndex(i).FindPropertyRelative("second").intValue = 0;
            qs.ApplyModifiedPropertiesWithoutUndo();
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            EditorUtility.SetDirty(rp);
        }

        // ---------------------------------------------------------------- camera, UI, network
        static void BuildSystems()
        {
            var cam = new GameObject("Main Camera") { tag = "MainCamera" };
            var cc = cam.AddComponent<Camera>(); cc.farClipPlane = 2400; cc.nearClipPlane = .12f;
            cam.AddComponent<AudioListener>();
            var cd = cc.GetUniversalAdditionalCameraData(); cd.renderPostProcessing = true; cd.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            var brain = cam.AddComponent<CinemachineBrain>(); brain.UpdateMethod = CinemachineBrain.UpdateMethods.LateUpdate;

            var rigGo = new GameObject("Seat Camera"); var rig = rigGo.AddComponent<SeatCameraRig>();
            rig.Pivot = new GameObject("Pivot").transform; rig.Pivot.SetParent(rigGo.transform);
            var vc = new GameObject("View"); vc.transform.SetParent(rigGo.transform);
            rig.View = vc.AddComponent<CinemachineCamera>(); rig.View.Follow = rig.Pivot;
            rig.View.Lens.FarClipPlane = 2400; rig.View.Lens.NearClipPlane = .12f; rig.View.Lens.FieldOfView = 60;
            rig.Follow = vc.AddComponent<CinemachineThirdPersonFollow>();
            rig.Follow.Damping = new Vector3(.02f, .06f, .05f); rig.Follow.VerticalArmLength = .3f; rig.Follow.CameraSide = 1; rig.Follow.CameraDistance = 7;
            var ob = rig.Follow.AvoidObstacles; ob.Enabled = true; ob.CollisionFilter = Layers.Solid; ob.CameraRadius = .25f; ob.DampingIntoCollision = .05f; ob.DampingFromCollision = .5f; rig.Follow.AvoidObstacles = ob;
            var li = vc.AddComponent<CinemachineImpulseListener>(); li.Gain = 1; li.ChannelMask = 1;

            var fx = new GameObject("Fx"); var f = fx.AddComponent<Fx>();
            var imp = fx.AddComponent<CinemachineImpulseSource>();
            imp.ImpulseDefinition.ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Explosion; imp.ImpulseDefinition.ImpulseDuration = .4f; imp.ImpulseDefinition.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Dissipating; imp.ImpulseDefinition.DissipationDistance = 70; imp.ImpulseDefinition.ImpulseChannel = 1;
            var so = new SerializedObject(f); so.FindProperty("impulse").objectReferenceValue = imp; so.ApplyModifiedPropertiesWithoutUndo();

            var atGo = new GameObject("Atmosphere"); var at = atGo.AddComponent<Atmosphere>();
            at.Storm = ContentBuilder.StormSystem(atGo.transform);
            new GameObject("Local Input").AddComponent<LocalInput>();

            // UI Toolkit
            var ps = ContentBuilder.Asset<PanelSettings>(ContentBuilder.Root + "UI/PanelSettings.asset");
            ps.themeStyleSheet = ContentBuilder.Load<ThemeStyleSheet>(ContentBuilder.Root + "UI/Theme.tss");
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize; ps.referenceResolution = new Vector2Int(1920, 1080); ps.match = .5f;
            EditorUtility.SetDirty(ps);
            var ui = new GameObject("Game UI"); var doc = ui.AddComponent<UIDocument>();
            doc.panelSettings = ps; doc.visualTreeAsset = ContentBuilder.Load<VisualTreeAsset>(ContentBuilder.Root + "UI/GameUI.uxml");
            ui.AddComponent<UI.GameUI>();

            // Netcode
            var list = ContentBuilder.Asset<NetworkPrefabsList>(ContentBuilder.Root + "Data/NetworkPrefabs.asset");
            foreach (var old in list.PrefabList.ToArray()) list.Remove(old);
            var ga = ContentBuilder.Load<GameAssets>(ContentBuilder.Root + "Resources/GameAssets.asset");
            foreach (var p in GameConfig.I.Vehicles.Select(v => v.Prefab).Concat(new[] { ga.RocketPrefab, ga.MinePrefab, ga.PickupPrefab, ContentBuilder.Prefab("PlayerSession") })) list.Add(new NetworkPrefab { Prefab = p });
            EditorUtility.SetDirty(list);
            var net = new GameObject("Network"); var nm = net.AddComponent<NetworkManager>(); var utp = net.AddComponent<UnityTransport>();
            nm.NetworkConfig ??= new NetworkConfig();
            nm.NetworkConfig.NetworkTransport = utp; nm.NetworkConfig.PlayerPrefab = ContentBuilder.Prefab("PlayerSession"); nm.NetworkConfig.TickRate = 30; nm.NetworkConfig.ConnectionApproval = true; nm.NetworkConfig.EnableSceneManagement = true;
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists = new List<NetworkPrefabsList> { list };
            net.AddComponent<ConnectionManager>();
            new GameObject("Rooms").AddComponent<Rooms>();
            new GameObject("Map Loader").AddComponent<MapLoader>();
            var match = new GameObject("Match Manager"); match.AddComponent<NetworkObject>(); match.AddComponent<MatchManager>();
        }

        static void BuildMap(int index)
        {
            _t = MapThemes.All[index];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _rnd = new Random(_t.Seed); _prefabs.Clear(); _taken.Clear();
            _ox = index * 1371.3f; _oz = index * 877.7f;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (index == 0) { WastelandRoutes(); SamplePaths(0); }
            else { LayoutRoutes(MapThemes.Layouts()[_t.Scene]); SamplePaths(4); }
            float length = Measure();
            BuildTerrain();
            _props = new GameObject("Scenery").transform;
            BuildRoads(new GameObject("Roads").transform);
            var track = BuildCourse();
            BuildProps(track);
            BuildPickups(track);
            BuildLook();

            string shot = ShotDir + _t.Scene + ".jpg";
            // from the side of the cars that is in the sun
            var way = On(_routes[0], 153, 0).p - On(_routes[0], 147, 0).p; float at = Vector3.Dot(way, Quaternion.Euler(0, _t.SunYaw, 0) * Vector3.forward) > 0 ? -1 : 1;
            var (p, _, _) = On(_routes[0], 150 + at * 12.5f, 5.5f); var (q, _, _) = On(_routes[0], 150 - at * 12, -1);
            Photo(shot, new Vector3(p.x, Ground(p.x, p.z) + 2.1f, p.z), new Vector3(q.x, Ground(q.x, q.z) + 2.3f, q.z), 640, 360);
            AssetDatabase.ImportAsset(shot);
            EditorSceneManager.SaveScene(scene, MapDir + _t.Scene + ".unity");

            var cat = ContentBuilder.Asset<MapCatalog>(ContentBuilder.Root + "Resources/MapCatalog.asset");
            if (cat.Maps.Length != MapThemes.All.Length) Array.Resize(ref cat.Maps, MapThemes.All.Length);
            cat.Maps[index] = new MapEntry { Scene = _t.Scene, Title = _t.Title, Blurb = _t.Blurb, Length = length, Preview = ContentBuilder.Load<Texture2D>(shot) };
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Map] {_t.Scene} built in {clock.Elapsed.TotalSeconds:0} s, {_props.childCount} objects");
            EditorUtility.UnloadUnusedAssetsImmediate();
        }

        static void BuildMain()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Tells the player build which fog shaders to keep; MapInfo sets the real values
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared; RenderSettings.ambientMode = AmbientMode.Trilight; RenderSettings.skybox = null;
            BuildSystems();
            EditorSceneManager.SaveScene(scene, MainScene);
            // In-scene network ids come from the saved scene, so give each object a second pass
            scene = EditorSceneManager.OpenScene(MainScene);
            var validate = typeof(NetworkObject).GetMethod("OnValidate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            foreach (var go in scene.GetRootGameObjects())
                foreach (var no in go.GetComponentsInChildren<NetworkObject>(true)) { validate?.Invoke(no, null); EditorUtility.SetDirty(no); }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// Builds the Main scene and the named maps (all of them when none are named).
        public static void Build(params string[] only)
        {
            foreach (var d in new[] { MapDir, MatDir, VolDir, PropDir, ShotDir }) Directory.CreateDirectory(d);
            AssetDatabase.Refresh();
            SetupRendering();
            for (int i = 0; i < MapThemes.All.Length; i++) if (only.Length == 0 || only.Contains(MapThemes.All[i].Scene)) BuildMap(i);
            BuildMain();
            EditorBuildSettings.scenes = new[] { MainScene }.Concat(MapThemes.All.Select(t => MapDir + t.Scene + ".unity")).Where(File.Exists).Select(s => new EditorBuildSettingsScene(s, true)).ToArray();
            AssetDatabase.SaveAssets();
        }
    }
}