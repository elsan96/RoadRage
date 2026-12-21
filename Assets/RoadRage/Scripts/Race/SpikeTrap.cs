using System.Collections.Generic;
using UnityEngine;

namespace RoadRage
{
    /// Map hazard: shreds the tires of anything that drives over it.
    public class SpikeTrap : MonoBehaviour
    {
        public float TireDamage = 95;
        readonly Dictionary<TeamVehicle, float> _next = new();

        void OnTriggerEnter(Collider other)
        {
            if (!MatchManager.I || !MatchManager.I.IsServer || other.isTrigger) return;
            var v = TeamVehicle.From(other);
            if (!v || _next.TryGetValue(v, out float t) && Time.time < t) return;
            _next[v] = Time.time + 2;
            v.Health.Damage(VehiclePart.FrontTires, TireDamage, null);
            v.Health.Damage(VehiclePart.RearTires, TireDamage, null);
        }
    }
}