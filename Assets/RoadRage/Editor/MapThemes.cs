using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RoadRage.EditorTools
{
    /// Everything that makes one map look different from the next.
    public class MapTheme
    {
        public string Scene, Title, Blurb; public int Seed;
        public string[] Gates;                                              // one name per checkpoint, the last is the finish
        // ground: open land, driven tracks, loose stones, cliffs
        public string[] Layers = { "Sand", "Dirt", "Gravel", "Rock" };
        public Color[] Tints = { Color.white, Color.white, Color.white, Color.white };
        public float Loose = 1;                                             // share of the loose layer in the open
        public float Low = 14, Hills = 46, HillSize = 620, Cliffs = 1, Terraces = .55f;
        public Color Rock = new(1.05f, .95f, .88f), Leaf = Color.white, Road = new(1.9f, 1.8f, 1.68f);
        // sky and light. Sky is a photo from Textures/Skies; SkyPower brightens it against the fog
        public string Sky = "kloofendal_48d_partly_cloudy"; public float SkyPower = 1, SkyColour = .45f;
        public Color SkyTint = new(.55f, .50f, .46f), SkyGround = new(.72f, .60f, .48f); public float Air = 1, SkyExposure = 1.45f, SunSize = .05f;
        public Color Sun = new(1, .90f, .76f); public float SunPower = 3.1f, SunPitch = 36, SunYaw = -62;
        public Color AmbSky = new(.80f, .84f, .95f), AmbSide = new(.78f, .68f, .60f), AmbGround = new(.46f, .35f, .27f);
        public Color Fog = new(.86f, .73f, .60f); public float FogDensity = .0012f;
        public float Exposure = .45f, Contrast = 8, Saturation = -14, Temperature = -6;
        // weather of the last section, and wheel dust
        public string Storm = "SANDSTORM"; public Color StormFog = new(.62f, .40f, .24f), StormTint = new(.80f, .58f, .38f), Dust = new(.76f, .57f, .40f); public float StormDensity = .0095f;
        // scenery
        public string[] Mesas = { "Mesa_A", "Mesa_B", "Mesa_C" }; public int MesaCount = 46, Rocks = 420;
        public string[] Stones = { "Rock_A", "Rock_B", "Rock_C", "Rock_D" };
        public Color Foliage = Color.white; public bool Snowy;
        /// strewn over open ground: share of the ground with grass and with pebbles, and the grass colour
        public float Grass = .10f, Pebbles = .30f; public Color GrassTint = new(1.35f, 1.05f, .62f);
        public string[] Homes = { "Shack_A", "Shack_B" };
        public string[] Industry = { "Warehouse", "StorageTank", "RefineryTower", "Pumpjack", "StorageTank", "Container", "WaterTower", "RefineryTower", "Warehouse", "Pumpjack" };
        public string[] Roadside = { "Wreck", "Barrier", "TireStack", "SkullPole", "Billboard", "Container", "Barrel" };
        public string Posts = "Pylon"; public float PostGap = 95, PostOffset = 27;
        public bool Viaducts = true, Night;
        /// name, count, smallest, largest, closest to the road edge, farthest, solid
        public (string name, int count, float min, float max, float near, float far, bool solid)[] Scatter = { ("DryBush", 560, .8f, 1.9f, 1.5f, 75, false), ("DeadTree", 60, .8f, 1.4f, 6, 75, true) };
        /// big one-off objects placed in the open: name, count, clearance
        public (string name, int count, float clear)[] Landmarks = Array.Empty<(string, int, float)>();
    }

    public class MapRoute { public int Section; public RouteKind Kind; public string Name; public float Weight; public float[] Offsets; }
    public class MapLayout { public Vector2[] Points; public List<MapRoute> Routes = new(); }

    public static class MapThemes
    {
        static Color C(float r, float g, float b) => new(r, g, b);
        static Color[] T(params Color[] c) => c;

        /// Where the sun stands in each sky photo (u across the picture, degrees up; 0 = no clear sun) and its colour at the horizon.
        public static readonly Dictionary<string, (float u, float up, Color horizon)> Skies = new()
        {
            ["belfast_sunset"] = (.605f, 0, C(.703f, .629f, .742f)), ["industrial_sunset"] = (.601f, 0, C(.734f, .887f, .996f)), ["kloofendal_43d_clear"] = (.600f, 43, C(.359f, .453f, .617f)),
            ["kloofendal_48d_partly_cloudy"] = (.595f, 48, C(.369f, .396f, .479f)), ["kloofendal_misty_morning"] = (.620f, 0, C(.816f, .812f, .863f)), ["kloofendal_overcast"] = (.582f, 0, C(.730f, .777f, .883f)),
            ["kloppenheim_06"] = (.613f, 0, C(.840f, .867f, .824f)), ["overcast_soil"] = (.467f, 0, C(.719f, .691f, .672f)), ["qwantani_late_afternoon"] = (.600f, 19, C(.488f, .527f, .609f)),
            ["qwantani_night"] = (.783f, 0, C(.559f, .477f, .406f)), ["qwantani_noon"] = (.600f, 50, C(.223f, .262f, .326f)), ["snow_field"] = (.620f, 17, C(.578f, .582f, .570f)), ["wasteland_clouds"] = (.600f, 0, C(1.211f, 1.375f, 1.258f)),
        };

        public static readonly MapTheme[] All =
        {
            new() { Scene = "Wasteland", Title = "The Wasteland", Blurb = "Where it all began. Highway, canyon or refinery: pick your poison.", Seed = 20261221, Gates = new[] { "The Junction", "Central Checkpoint", "Eagle's Gate", "Finish" } },
            new()
            {
                Scene = "Frostbite", Snowy = true, Grass = 0, Pebbles = .05f, Sky = "snow_field", Title = "Frostbite Pass", Blurb = "Glaciers, pine woods and a blizzard waiting at the end.", Seed = 102, Gates = new[] { "Snow Line", "Glacier Gate", "The Icefall", "Finish" },
                Layers = new[] { "Snow", "Snow", "Snow", "RockGrey" }, Tints = T(C(.92f, .94f, .97f), C(.60f, .64f, .70f), C(.66f, .69f, .74f), C(.80f, .90f, 1.05f)), Loose = .35f, Low = 18, Hills = 92, HillSize = 520, Cliffs = 1.35f, Terraces = .2f,
                Rock = C(.85f, .95f, 1.08f), Leaf = C(.34f, .52f, .46f), Road = C(2.3f, 2.4f, 2.55f), SkyTint = C(.50f, .52f, .55f), SkyGround = C(.72f, .78f, .84f), Air = 1.0f, SkyExposure = 1.75f, Sun = C(1f, .95f, .88f), SunPower = 2.2f, SunPitch = 27, SunYaw = 40,
                AmbSky = C(.98f, 1.06f, 1.18f), AmbSide = C(.94f, .98f, 1.06f), AmbGround = C(.80f, .84f, .90f), Fog = C(.74f, .81f, .89f), FogDensity = .0014f, Exposure = .30f, Contrast = 12, Saturation = -6, Temperature = -10,
                Storm = "BLIZZARD", StormFog = C(.78f, .84f, .91f), StormTint = C(1, 1, 1), Dust = C(.93f, .96f, 1f), StormDensity = .011f, Mesas = new[] { "Mesa_B", "Mesa_A" }, MesaCount = 26, Rocks = 300, Viaducts = false,
                Roadside = new[] { "Wreck", "Barrier", "IceSpike", "Barrel", "Container", "IceSpike" }, Scatter = new[] { ("Pine_A", 620, .8f, 1.5f, 6f, 75f, true), ("Pine_B", 480, .7f, 1.4f, 4f, 55f, true), ("IceSpike", 70, .6f, 1.6f, 7f, 90f, true) }
            },
            new()
            {
                Scene = "SaltFlats", Grass = 0, Pebbles = .10f, Sky = "qwantani_noon", Title = "White Salt", Blurb = "Flat, blinding and flat out. The fastest map there is.", Seed = 103, Gates = new[] { "Salt Gate", "Mirage Point", "Shore Camp", "Speed Trap", "Finish" },
                Layers = new[] { "Salt", "Salt", "Salt", "RockGrey" }, Tints = T(C(.80f, .79f, .77f), C(.56f, .53f, .49f), C(.62f, .60f, .57f), C(1.5f, 1.4f, 1.28f)), Loose = .12f, Low = 22, Hills = 14, HillSize = 900, Cliffs = .34f, Terraces = .7f,
                Rock = C(1.6f, 1.5f, 1.38f), SkyTint = C(.5f, .52f, .55f), SkyGround = C(.90f, .88f, .85f), Air = .95f, SkyExposure = 1.6f, Sun = C(1, .96f, .88f), SunPower = 2.3f, SunPitch = 58, SunYaw = 20,
                AmbSky = C(.72f, .82f, 1), AmbSide = C(.78f, .80f, .84f), AmbGround = C(.68f, .66f, .62f), Fog = C(.86f, .89f, .93f), FogDensity = .0009f, Exposure = -.2f, Contrast = 14, Saturation = -4, Temperature = -4,
                Storm = "SALT STORM", StormFog = C(.88f, .86f, .82f), StormTint = C(1, .98f, .94f), Dust = C(.96f, .94f, .90f), MesaCount = 12, Rocks = 130, Viaducts = false, Scatter = new[] { ("DryBush", 160, .6f, 1.2f, 2f, 70f, false) }, Landmarks = new[] { ("ShipWreck", 3, 26f), ("Pumpjack", 6, 14f) }
            },
            new()
            {
                Scene = "Ashfall", Grass = 0, Pebbles = .45f, Foliage = C(.45f, .42f, .40f), Sky = "belfast_sunset", SkyColour = .9f, Title = "Ashfall", Blurb = "A live volcano, black sand and a red sky.", Seed = 104, Gates = new[] { "Cinder Gate", "Crater Lip", "Obsidian Gate", "The Vent", "Finish" },
                Layers = new[] { "Ash", "GravelGrey", "Ash", "RockGrey" }, Tints = T(C(2.1f, 1.95f, 1.9f), C(.42f, .38f, .37f), C(3.0f, 2.3f, 2.0f), C(.42f, .36f, .35f)), Low = 16, Hills = 74, HillSize = 480, Cliffs = 1.25f, Terraces = .3f,
                Rock = C(.42f, .36f, .35f), Leaf = C(.3f, .25f, .2f), SkyTint = C(.05f, .62f, .80f), SkyGround = C(.42f, .18f, .11f), Air = 2.3f, SkyExposure = 1.1f, Sun = C(1, .58f, .34f), SunPower = 2.9f, SunPitch = 17, SunYaw = -120,
                AmbSky = C(.86f, .62f, .56f), AmbSide = C(.80f, .50f, .40f), AmbGround = C(.44f, .28f, .23f), Fog = C(.48f, .25f, .18f), FogDensity = .0016f, Exposure = 1.0f, Contrast = 12, Saturation = -10, Temperature = 2,
                Storm = "ASH STORM", StormFog = C(.22f, .13f, .11f), StormTint = C(.42f, .36f, .34f), Dust = C(.26f, .235f, .225f), Mesas = new[] { "Mesa_B", "Mesa_A" }, MesaCount = 38, Rocks = 560, Viaducts = false, Roadside = new[] { "Wreck", "SkullPole", "Barrier", "TireStack", "Barrel" }, Scatter = new[] { ("DeadTree", 190, .7f, 1.5f, 5f, 110f, true) }
            },
            new()
            {
                Scene = "RedMesa", Grass = .12f, Sky = "kloofendal_43d_clear", Title = "Red Mesa", Blurb = "Tight canyon racing between towers of red stone.", Seed = 105, Gates = new[] { "Mesa Gate", "Twin Towers", "Hawk's Turn", "Finish" },
                Layers = new[] { "Dirt", "Sand", "Gravel", "Rock" }, Tints = T(C(1.7f, 1.15f, .92f), C(1.05f, .76f, .60f), C(1.15f, .88f, .74f), C(1.15f, .86f, .74f)), Low = 16, Hills = 40, HillSize = 560, Cliffs = 1.4f, Terraces = .9f,
                Rock = C(1.18f, .86f, .74f), SkyTint = C(.50f, .50f, .52f), SkyGround = C(.72f, .50f, .38f), Air = 1.05f, SkyExposure = 1.55f, Sun = C(1, .87f, .70f), SunPitch = 42, SunYaw = 65,
                Fog = C(.86f, .64f, .50f), FogDensity = .0010f, AmbSky = C(.72f, .82f, 1), Exposure = .35f, Contrast = 10, Saturation = -2, Temperature = -2, Dust = C(.80f, .46f, .30f), StormFog = C(.62f, .31f, .18f), StormTint = C(.84f, .48f, .30f), MesaCount = 95, Rocks = 460, Viaducts = false,
                Scatter = new[] { ("DryBush", 420, .7f, 1.6f, 1.5f, 75f, false), ("DeadTree", 30, .8f, 1.3f, 6f, 70f, true) }
            },
            new()
            {
                Scene = "RustHarbor", Stones = new[] { "Rock_E", "Rock_F", "Rock_G", "Rock_H" }, Grass = .35f, GrassTint = C(1.05f, .95f, .60f), Sky = "overcast_soil", Title = "Rust Harbor", Blurb = "The sea left. The ships stayed.", Seed = 106, Gates = new[] { "Dry Dock", "Container Gate", "Breakwater", "Crane Row", "Finish" },
                Layers = new[] { "Mud", "DirtGrey", "GravelGrey", "RockGrey" }, Tints = T(C(1.7f, 1.7f, 1.6f), C(1.0f, .92f, .82f), C(.95f, .95f, .93f), C(.85f, .90f, .88f)), Low = 14, Hills = 18, HillSize = 700, Cliffs = .62f, Terraces = .5f,
                Rock = C(.85f, .90f, .88f), Leaf = C(.75f, .8f, .5f), SkyTint = C(.48f, .54f, .56f), SkyGround = C(.56f, .60f, .60f), Air = 1.6f, SkyExposure = 1.35f, Sun = C(1, .92f, .80f), SunPower = 2.2f, SunPitch = 30, SunYaw = 150,
                AmbSky = C(.70f, .80f, .88f), AmbSide = C(.62f, .68f, .70f), AmbGround = C(.38f, .38f, .35f), Fog = C(.64f, .70f, .71f), FogDensity = .0021f, Exposure = .4f, Contrast = 10, Saturation = -12, Temperature = -8,
                Storm = "SEA FOG", StormFog = C(.62f, .68f, .70f), StormTint = C(.8f, .85f, .87f), Dust = C(.50f, .45f, .38f), StormDensity = .012f, MesaCount = 8, Rocks = 240, Posts = "LampPost", PostGap = 62, PostOffset = 11.5f,
                Industry = new[] { "Container", "Warehouse", "Container", "StorageTank", "Container", "Warehouse", "Container", "WaterTower" }, Roadside = new[] { "Container", "Container", "Barrier", "Wreck", "Barrel", "Billboard", "TireStack" },
                Scatter = new[] { ("GrassTuft", 520, .8f, 1.8f, 1.5f, 60f, false) }, Landmarks = new[] { ("ShipWreck", 16, 27f) }
            },
            new()
            {
                Scene = "DeadForest", Stones = new[] { "Rock_E", "Rock_F", "Rock_G", "Rock_H" }, Grass = .35f, GrassTint = C(.95f, .85f, .55f), Foliage = C(.85f, .85f, .75f), Sky = "kloofendal_misty_morning", Title = "Dead Forest", Blurb = "Nothing grows here now. Mind the trees.", Seed = 107, Gates = new[] { "Tree Line", "Woodcutters' Gate", "Black Pine Gate", "Finish" },
                Layers = new[] { "Grass", "Mud", "DirtGrey", "RockGrey" }, Tints = T(C(1.5f, .92f, .80f), C(1.3f, 1.2f, 1.1f), C(.95f, .80f, .62f), C(.72f, .78f, .72f)), Loose = 1.3f, Low = 18, Hills = 60, HillSize = 520, Cliffs = .9f, Terraces = .15f,
                Rock = C(.62f, .70f, .68f), Leaf = C(.42f, .40f, .24f), SkyTint = C(.46f, .50f, .50f), SkyGround = C(.52f, .55f, .52f), Air = 1.8f, SkyExposure = 1.2f, Sun = C(1, .90f, .74f), SunPower = 2.0f, SunPitch = 24, SunYaw = -20,
                AmbSky = C(.62f, .70f, .72f), AmbSide = C(.52f, .57f, .55f), AmbGround = C(.32f, .31f, .26f), Fog = C(.56f, .61f, .59f), FogDensity = .0030f, Exposure = .5f, Contrast = 12, Saturation = -16, Temperature = -4,
                Storm = "NIGHT FOG", StormFog = C(.40f, .45f, .45f), StormTint = C(.62f, .66f, .64f), Dust = C(.42f, .36f, .28f), StormDensity = .0125f, MesaCount = 8, Rocks = 260, Viaducts = false, Roadside = new[] { "Wreck", "SkullPole", "Barrel", "TireStack", "Barrier" },
                Scatter = new[] { ("DeadTree", 1150, 1f, 2.4f, 4.5f, 62f, true), ("Pine_B", 220, .9f, 1.6f, 6f, 75f, true), ("DryBush", 260, .7f, 1.5f, 1.5f, 60f, false), ("Log", 60, .8f, 1.4f, 5f, 60f, true), ("Stump", 70, .8f, 1.5f, 5f, 60f, true) }
            },
            new()
            {
                Scene = "Midnight", Grass = .08f, GrassTint = C(.62f, .54f, .36f), Sky = "qwantani_night", SkyPower = 3, SkyColour = .8f, Title = "Midnight Refinery", Blurb = "The only lights left burning in the world. Race under them.", Seed = 108, Gates = new[] { "Shift Gate", "Tank Farm", "Cracking Plant", "Flare Gate", "Finish" },
                Night = true, Layers = new[] { "DirtGrey", "GravelGrey", "GravelGrey", "RockGrey" }, Tints = T(C(.95f, .95f, 1f), C(.80f, .80f, .84f), C(.72f, .74f, .80f), C(.75f, .78f, .86f)), Low = 16, Hills = 26, HillSize = 680, Cliffs = .8f, Terraces = .6f,
                Rock = C(.60f, .64f, .76f), SkyTint = C(.20f, .28f, .50f), SkyGround = C(.05f, .06f, .10f), Air = .55f, SkyExposure = .30f, SunSize = .035f, Sun = C(.62f, .75f, 1), SunPower = 1.5f, SunPitch = 40, SunYaw = -35,
                AmbSky = C(.24f, .31f, .50f), AmbSide = C(.22f, .25f, .36f), AmbGround = C(.13f, .13f, .17f), Fog = C(.085f, .11f, .18f), FogDensity = .0019f, Exposure = 1.0f, Contrast = 10, Saturation = 2, Temperature = -4,
                Storm = "BLACK RAIN", StormFog = C(.05f, .065f, .10f), StormTint = C(.40f, .48f, .62f), Dust = C(.24f, .25f, .30f), MesaCount = 16, Rocks = 260, Posts = "LampPost", PostGap = 44, PostOffset = 11.5f,
                Industry = new[] { "RefineryTower", "StorageTank", "NeonSign", "RefineryTower", "Warehouse", "StorageTank", "RefineryTower", "NeonSign", "StorageTank" }, Roadside = new[] { "NeonSign", "Barrier", "Wreck", "Container", "Barrel", "NeonSign" },
                Scatter = new[] { ("DryBush", 260, .7f, 1.5f, 1.5f, 60f, false) }, Landmarks = new[] { ("RefineryTower", 14, 16f), ("StorageTank", 10, 16f) }
            },
            new()
            {
                Scene = "Emerald", Stones = new[] { "Rock_E", "Rock_F", "Rock_G", "Rock_H" }, Grass = 1, Pebbles = .12f, GrassTint = C(.85f, 1f, .52f), Foliage = C(.74f, .80f, .62f), Sky = "kloppenheim_06", Title = "Emerald Overgrowth", Blurb = "A century without people. The green won.", Seed = 109, Gates = new[] { "Vine Gate", "Causeway", "Waterfall Bend", "Lost Village", "Finish" },
                Layers = new[] { "Grass", "Dirt", "Grass", "RockGrey" }, Tints = T(C(1.05f, .95f, .95f), C(1.05f, 1f, .9f), C(1.5f, 1.1f, .85f), C(.72f, .80f, .62f)), Low = 18, Hills = 70, HillSize = 560, Cliffs = 1.05f, Terraces = .25f,
                Rock = C(.74f, .82f, .64f), Leaf = C(.50f, .74f, .26f), Road = C(1.6f, 1.7f, 1.5f), SkyTint = C(.48f, .52f, .55f), SkyGround = C(.62f, .68f, .62f), Air = 1.1f, SkyExposure = 1.6f, Sun = C(1, .95f, .82f), SunPower = 2.7f, SunPitch = 47, SunYaw = -100,
                AmbSky = C(.66f, .80f, .94f), AmbSide = C(.58f, .68f, .58f), AmbGround = C(.30f, .36f, .22f), Fog = C(.68f, .79f, .77f), FogDensity = .0013f, Exposure = .3f, Contrast = 8, Saturation = 2, Temperature = 2,
                Storm = "MONSOON", StormFog = C(.42f, .51f, .49f), StormTint = C(.72f, .80f, .82f), Dust = C(.52f, .44f, .32f), MesaCount = 14, Rocks = 260, Roadside = new[] { "Wreck", "Barrier", "Fern", "Container", "Billboard" },
                Scatter = new[] { ("BroadTree", 760, .8f, 1.7f, 6.5f, 80f, true), ("Fern", 520, .8f, 1.7f, 1.2f, 50f, false), ("GrassTuft", 620, .9f, 2f, 1f, 45f, false), ("Shrub", 420, .9f, 1.9f, 1.5f, 60f, false), ("Log", 46, .8f, 1.3f, 5f, 60f, true), ("Stump", 40, .8f, 1.4f, 5f, 60f, true) }, Landmarks = new[] { ("Ruin_A", 10, 16f) }
            },
            new()
            {
                Scene = "SunkenCity", Stones = new[] { "Rock_E", "Rock_F", "Rock_G", "Rock_H" }, Grass = .40f, GrassTint = C(1f, 1f, .60f), Sky = "industrial_sunset", Title = "Sunken City", Blurb = "Broken towers, blind corners, no traffic lights.", Seed = 110, Gates = new[] { "City Limits", "Old Quarter", "Market Gate", "Riverside", "Finish" },
                Layers = new[] { "DirtGrey", "GravelGrey", "Concrete", "RockGrey" }, Tints = T(C(1.25f, 1.15f, 1.05f), C(.90f, .88f, .86f), C(.66f, .64f, .62f), C(.95f, .92f, .88f)), Loose = 1.8f, Low = 16, Hills = 20, HillSize = 760, Cliffs = .6f, Terraces = .7f,
                Rock = C(.95f, .92f, .88f), Leaf = C(.70f, .75f, .42f), SkyTint = C(.75f, .50f, .40f), SkyGround = C(.62f, .54f, .50f), Air = 1.6f, SkyExposure = 1.35f, Sun = C(1, .76f, .52f), SunPower = 2.9f, SunPitch = 19, SunYaw = -60,
                AmbSky = C(.68f, .70f, .84f), AmbSide = C(.68f, .58f, .55f), AmbGround = C(.38f, .33f, .30f), Fog = C(.74f, .62f, .55f), FogDensity = .0018f, Exposure = .45f, Contrast = 12, Saturation = -10, Temperature = 4,
                Storm = "DUST WALL", StormFog = C(.50f, .40f, .33f), StormTint = C(.70f, .60f, .52f), Dust = C(.62f, .56f, .50f), MesaCount = 0, Rocks = 200, Homes = new[] { "Ruin_A", "Ruin_B" }, Posts = "LampPost", PostGap = 58, PostOffset = 11.5f,
                Roadside = new[] { "Wreck", "Barrier", "Billboard", "Barrel", "Container", "Barrier" }, Scatter = new[] { ("GrassTuft", 420, .8f, 1.8f, 1.2f, 60f, false), ("DeadTree", 70, .8f, 1.5f, 6f, 80f, true) }, Landmarks = new[] { ("Ruin_A", 85, 17f), ("Ruin_B", 95, 17f) }
            },
            new()
            {
                Scene = "ToxicMarsh", Stones = new[] { "Rock_E", "Rock_F", "Rock_G", "Rock_H" }, Grass = .60f, GrassTint = C(1.15f, 1.15f, .45f), Foliage = C(1f, 1f, .7f), Sky = "kloofendal_overcast", SkyColour = .8f, Title = "Toxic Marsh", Blurb = "Green fog, black mud. Keep the windows shut.", Seed = 111, Gates = new[] { "Quarantine", "Levee Gate", "Waste Plant", "The Drain", "Finish" },
                Layers = new[] { "Mud", "DirtGrey", "Grass", "RockGrey" }, Tints = T(C(1.5f, 1.7f, 1.0f), C(.85f, .88f, .55f), C(1.7f, 1.15f, .55f), C(.78f, .86f, .55f)), Loose = 1.5f, Low = 14, Hills = 16, HillSize = 480, Cliffs = .6f, Terraces = .1f,
                Rock = C(.78f, .86f, .55f), Leaf = C(.75f, .80f, .25f), SkyTint = C(.38f, .22f, .85f), SkyGround = C(.46f, .50f, .28f), Air = 1.9f, SkyExposure = 1.15f, Sun = C(.98f, .98f, .68f), SunPower = 2.1f, SunPitch = 33, SunYaw = 110,
                AmbSky = C(.62f, .72f, .52f), AmbSide = C(.55f, .60f, .38f), AmbGround = C(.30f, .33f, .19f), Fog = C(.55f, .61f, .36f), FogDensity = .0027f, Exposure = .5f, Contrast = 10, Saturation = -4, Temperature = 4,
                Storm = "TOXIC CLOUD", StormFog = C(.40f, .50f, .16f), StormTint = C(.66f, .80f, .30f), Dust = C(.38f, .38f, .22f), StormDensity = .012f, MesaCount = 4, Rocks = 200, Roadside = new[] { "Barrel", "Barrel", "Wreck", "SkullPole", "Barrier", "Container" },
                Scatter = new[] { ("DeadTree", 560, .9f, 2f, 4.5f, 60f, true), ("GrassTuft", 900, 1f, 2.4f, 1f, 55f, false) }, Landmarks = new[] { ("StorageTank", 8, 16f), ("ShipWreck", 2, 27f) }
            },
            new()
            {
                Scene = "DuneSea", Grass = .05f, Pebbles = .10f, Sky = "wasteland_clouds", Title = "Dune Sea", Blurb = "Golden hour on endless sand, with bones for signposts.", Seed = 112, Gates = new[] { "Caravan Gate", "Crescent Gate", "Oasis Gate", "Finish" },
                Layers = new[] { "Sand", "Sand", "Sand", "Rock" }, Tints = T(C(1.12f, 1.05f, .92f), C(.84f, .74f, .62f), C(1.0f, .90f, .76f), C(1.15f, 1.08f, .98f)), Low = 14, Hills = 84, HillSize = 330, Cliffs = .55f, Terraces = 0,
                Rock = C(1.2f, 1.1f, .98f), SkyTint = C(.80f, .48f, .32f), SkyGround = C(.86f, .66f, .46f), Air = 1.6f, SkyExposure = 1.4f, SunSize = .07f, Sun = C(1, .72f, .44f), SunPower = 3.2f, SunPitch = 14, SunYaw = 30,
                AmbSky = C(.72f, .70f, .88f), AmbSide = C(.80f, .62f, .50f), AmbGround = C(.48f, .34f, .24f), Fog = C(.92f, .69f, .47f), FogDensity = .0011f, Exposure = .4f, Contrast = 8, Saturation = -2, Temperature = 4,
                Dust = C(.86f, .64f, .42f), StormFog = C(.72f, .46f, .24f), StormTint = C(.92f, .68f, .42f), MesaCount = 6, Rocks = 110, Viaducts = false, Roadside = new[] { "SkullPole", "Wreck", "SkullPole", "TireStack", "Barrel" },
                Scatter = new[] { ("DryBush", 260, .7f, 1.5f, 1.5f, 70f, false), ("SkullPole", 60, .9f, 1.8f, 3f, 60f, false) }, Landmarks = new[] { ("Ruin_B", 5, 18f), ("Pumpjack", 5, 14f) }
            },
        };

        /// Reads ArtSource/maps.txt (the format is described there).
        public static Dictionary<string, MapLayout> Layouts()
        {
            var all = new Dictionary<string, MapLayout>(); MapLayout cur = null;
            float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);
            string[] Words(string s) => s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var raw in File.ReadAllLines("ArtSource/maps.txt"))
            {
                var l = raw.Trim();
                if (l == "" || l[0] == '#') continue;
                if (l.StartsWith("map:"))
                {
                    var p = l[4..].Split('|');
                    all[p[0].Trim()] = cur = new MapLayout { Points = Words(p[1]).Select(w => w.Split(',')).Select(q => new Vector2(Num(q[0]), Num(q[1]))).ToArray() };
                    continue;
                }
                var m = Regex.Match(l, "^(\\d) (\\w) \"(.*)\" (\\S+) : (.*)$");
                if (!m.Success || cur == null) throw new FormatException("ArtSource/maps.txt: " + l);
                cur.Routes.Add(new MapRoute
                {
                    Section = int.Parse(m.Groups[1].Value), Name = m.Groups[3].Value, Weight = Num(m.Groups[4].Value), Offsets = Words(m.Groups[5].Value).Select(Num).ToArray(),
                    Kind = m.Groups[2].Value switch { "H" => RouteKind.Highway, "C" => RouteKind.Canyon, "I" => RouteKind.Industrial, "S" => RouteKind.Settlement, _ => RouteKind.Shortcut }
                });
            }
            return all;
        }
    }
}