using System;
using UnityEngine;

namespace RoadRage
{
    [Serializable]
    public class MapEntry
    {
        public string Scene, Title, Blurb;
        public float Length;
        public Texture2D Preview;
    }

    /// Every playable map, in menu order (Resources/MapCatalog). Filled in by the world builder.
    public class MapCatalog : ScriptableObject
    {
        static MapCatalog _i;
        public static MapCatalog I => _i ? _i : _i = Resources.Load<MapCatalog>("MapCatalog");

        public MapEntry[] Maps = new MapEntry[0];

        public static int Count => I.Maps.Length;
        public static int Wrap(int i) => (i % Count + Count) % Count;
        public static MapEntry Get(int i) => I.Maps[Wrap(i)];
    }
}