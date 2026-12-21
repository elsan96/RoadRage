using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace RoadRage.EditorTools
{
    /// ROAD RAGE menu, also callable headless with -executeMethod.
    public static class RoadRageMenu
    {
        [MenuItem("ROAD RAGE/Rebuild Content (materials, prefabs)")]
        public static void RebuildContent() => ContentBuilder.Build();

        [MenuItem("ROAD RAGE/Rebuild All Maps")]
        public static void RebuildWorld()
        {
            if (!Application.isBatchMode && !EditorUtility.DisplayDialog("Rebuild maps", "This regenerates the Main scene and all 12 maps and discards manual edits in them.", "Rebuild", "Cancel")) return;
            WorldBuilder.Build();
        }

        public static void RebuildAll()
        {
            PlayerSettings.companyName = "GearFight"; PlayerSettings.productName = "ROAD RAGE"; PlayerSettings.bundleVersion = "0.3.0";
            PlayerSettings.runInBackground = true; PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow; PlayerSettings.resizableWindow = true; PlayerSettings.colorSpace = ColorSpace.Linear;
            ContentBuilder.Build();
            WorldBuilder.Build();
        }

        /// Headless: -executeMethod ...RebuildSome -maps Frostbite,Ashfall
        public static void RebuildSome()
        {
            var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, "-maps");
            WorldBuilder.Build(a[i + 1].Split(','));
        }

        [MenuItem("ROAD RAGE/Build Windows Game")]
        public static void BuildWindows()
        {
            string dir = Path.GetFullPath("Builds/Windows");
            Directory.CreateDirectory(dir);
            var r = BuildPipeline.BuildPlayer(EditorBuildSettings.scenes.Select(s => s.path).ToArray(), dir + "/RoadRage.exe", BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log($"[Build] {r.summary.result} {r.summary.totalSize / 1048576} MB, {r.summary.totalErrors} errors");
            if (r.summary.result != BuildResult.Succeeded) { if (Application.isBatchMode) EditorApplication.Exit(1); throw new Exception("Build failed"); }
        }
    }
}