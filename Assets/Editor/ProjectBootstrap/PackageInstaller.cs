using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace ProjectBootstrap
{
    /// Installs the Unity packages ROAD RAGE is built on. Run headless, without -quit.
    public static class PackageInstaller
    {
        static readonly string[] PackagesToAdd =
        {
            "com.unity.netcode.gameobjects",
            "com.unity.multiplayer.playmode",
            "com.unity.cinemachine",
            "com.unity.splines",
            "com.unity.test-framework",
        };

        static AddAndRemoveRequest _request;
        static double _deadline;

        public static void Install()
        {
            _request = Client.AddAndRemove(PackagesToAdd, new[] { "com.unity.analytics", "com.unity.purchasing", "com.unity.xr.legacyinputhelpers", "com.unity.ai.navigation", "com.unity.2d.sprite", "com.unity.2d.tilemap", "com.unity.multiplayer.center" });
            _deadline = EditorApplication.timeSinceStartup + 600;
            EditorApplication.update += Poll;
        }

        static void Poll()
        {
            if (!_request.IsCompleted)
            {
                if (EditorApplication.timeSinceStartup > _deadline) EditorApplication.Exit(2);
                return;
            }
            EditorApplication.update -= Poll;
            if (_request.Status == StatusCode.Success)
            {
                Debug.Log("[PackageInstaller] " + string.Join(", ", _request.Result.Select(p => p.name + "@" + p.version)));
                EditorApplication.Exit(0);
            }
            else
            {
                Debug.LogError("[PackageInstaller] " + _request.Error?.message);
                EditorApplication.Exit(1);
            }
        }
    }
}

