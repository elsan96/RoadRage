using UnityEngine;

namespace RoadRage
{
    /// Trigger volume across the road. Only the server's reading counts, and only in order.
    public class Checkpoint : MonoBehaviour
    {
        public int Index;
        public string DisplayName;

        void OnTriggerEnter(Collider other)
        {
            if (!MatchManager.I || !MatchManager.I.IsServer || other.isTrigger) return;
            var v = TeamVehicle.From(other);
            if (v) MatchManager.I.OnCheckpoint(v, Index);
        }
    }
}