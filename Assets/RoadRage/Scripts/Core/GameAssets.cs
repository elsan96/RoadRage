using System;
using System.Collections.Generic;
using UnityEngine;

namespace RoadRage
{
    public enum FxId { Muzzle, ImpactDust, ImpactMetal, Explosion, Emp, PickupGet }

    /// Shared prefabs and sounds (Resources/GameAssets), filled in by the project builder.
    public class GameAssets : ScriptableObject
    {
        static GameAssets _i;
        public static GameAssets I => _i ? _i : _i = Resources.Load<GameAssets>("GameAssets");

        public ParticleSystem[] Effects;
        public Material Tracer, Burnt;
        public GameObject RocketPrefab, MinePrefab, PickupPrefab;
        public AudioClip[] Clips;

        Dictionary<string, AudioClip> _byName;

        public AudioClip Clip(string clip)
        {
            if (_byName == null)
            {
                _byName = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
                foreach (var c in Clips) if (c) _byName[c.name] = c;
            }
            return _byName.TryGetValue(clip, out var found) ? found : null;
        }
    }
}