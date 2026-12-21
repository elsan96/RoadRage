using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;

namespace RoadRage
{
    /// One way to get from a checkpoint to the next. Edit the Spline, then use "Rebake" in the context menu.
    [RequireComponent(typeof(SplineContainer))]
    public class RaceRoute : MonoBehaviour
    {
        public string DisplayName;
        public RouteKind Kind;
        [Tooltip("0 = start to first checkpoint, 1 = first to second, ...")]
        public int Segment;
        public float Width = 12;
        [Tooltip("How often bots pick this route")]
        public float BotWeight = 1;

        [HideInInspector] public Vector3[] Points;
        [HideInInspector] public float[] Distances;

        public float Length => Distances[^1];

        void Awake() { if (Points == null || Points.Length < 2) Rebake(); }

        [ContextMenu("Rebake")]
        public void Rebake()
        {
            var c = GetComponent<SplineContainer>();
            int n = Mathf.Max(8, Mathf.CeilToInt(c.CalculateLength() / 4));
            var pts = new List<Vector3>(n + 1);
            for (int i = 0; i <= n; i++) pts.Add(c.EvaluatePosition(i / (float)n));
            SetPoints(pts.ToArray());
        }

        public void SetPoints(Vector3[] pts)
        {
            Points = pts;
            Distances = new float[pts.Length];
            for (int i = 1; i < pts.Length; i++) Distances[i] = Distances[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
        }

        public int Nearest(Vector3 p, out float sqr)
        {
            int best = 0; sqr = float.MaxValue;
            for (int i = 0; i < Points.Length; i++)
            {
                float dx = Points[i].x - p.x, dz = Points[i].z - p.z, d = dx * dx + dz * dz;
                if (d < sqr) { sqr = d; best = i; }
            }
            return best;
        }

        /// Position at a distance from the route's start (extrapolated past the end).
        public Vector3 At(float dist)
        {
            if (dist >= Length) return Points[^1] + (Points[^1] - Points[^2]).normalized * (dist - Length);
            int lo = 0, hi = Distances.Length - 1;
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (Distances[m] <= dist) lo = m; else hi = m; }
            return Vector3.Lerp(Points[lo], Points[hi], Mathf.InverseLerp(Distances[lo], Distances[hi], dist));
        }

        public Vector3 Direction(int i)
        {
            i = Mathf.Clamp(i, 1, Points.Length - 1);
            return (Points[i] - Points[i - 1]).normalized;
        }
    }
}