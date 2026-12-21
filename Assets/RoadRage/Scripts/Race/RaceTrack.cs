using System.Collections.Generic;
using UnityEngine;

namespace RoadRage
{
    /// Where a pickup crate stands and what it may hold.
    [System.Serializable]
    public class PickupSpot { public Vector3 Position; public PickupType[] Possible; }

    /// Checkpoints, the routes between them, and the start grid.
    public class RaceTrack : MonoBehaviour
    {
        public static RaceTrack I { get; private set; }

        public string MapName = "The Wasteland";
        [Tooltip("In order; the last one is the finish line")]
        public Checkpoint[] Checkpoints;
        public RaceRoute[] Routes;
        public Transform[] Grid;
        [Tooltip("Buried mines are laid here at the start of every race")]
        public Transform[] MineSpots = new Transform[0];
        public PickupSpot[] Pickups = new PickupSpot[0];
        public Bounds MapBounds;

        public int FinishIndex => Checkpoints.Length - 1;

        void Awake() => I = this;
        void OnDestroy() { if (I == this) I = null; }

        public List<RaceRoute> RoutesFor(int segment)
        {
            var list = new List<RaceRoute>();
            foreach (var r in Routes) if (r.Segment == segment) list.Add(r);
            return list;
        }

        public RaceRoute NearestRoute(Vector3 p, int segment, out int index)
        {
            RaceRoute best = null; index = 0;
            float d = float.MaxValue;
            foreach (var r in Routes)
            {
                if (r.Segment != segment) continue;
                int i = r.Nearest(p, out float s);
                if (s < d) { d = s; best = r; index = i; }
            }
            return best;
        }

        /// Checkpoints passed plus the fraction of the current section covered.
        public float Progress(Vector3 p, int nextCheckpoint)
        {
            if (nextCheckpoint > FinishIndex) return Checkpoints.Length;
            var r = NearestRoute(p, nextCheckpoint, out int i);
            return nextCheckpoint + (r ? Mathf.Min(.999f, r.Distances[i] / r.Length) : 0);
        }

        public float DistanceToTrack(Vector3 p)
        {
            float d = float.MaxValue;
            foreach (var r in Routes) { r.Nearest(p, out float s); d = Mathf.Min(d, Mathf.Sqrt(s) - r.Width * .5f); }
            return Mathf.Max(0, d);
        }

        public void RecoveryPose(Vector3 p, int segment, out Vector3 pos, out Quaternion rot)
        {
            var r = NearestRoute(p, Mathf.Clamp(segment, 0, FinishIndex), out int i);
            // A little behind, so a reset can never gain ground
            i = Mathf.Max(0, i - 2);
            pos = r.Points[i];
            foreach (var v in TeamVehicle.All)
                if ((v.transform.position - pos).sqrMagnitude < 36 && (v.transform.position - p).sqrMagnitude > .1f)
                    pos += Vector3.Cross(Vector3.up, r.Direction(i + 1)) * Mathf.Min(3.4f, r.Width * .3f);
            if (Physics.Raycast(pos + Vector3.up * 12, Vector3.down, out var hit, 40, Layers.Solid)) pos = hit.point;
            rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(r.Direction(i + 1), Vector3.up));
        }
    }
}