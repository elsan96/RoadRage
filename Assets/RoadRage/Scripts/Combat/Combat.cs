using UnityEngine;

namespace RoadRage
{
    /// Server-only area damage shared by rockets, mines and vehicle explosions.
    public static class Combat
    {
        public static void Explode(Vector3 pos, float radius, float damage, TeamVehicle owner, bool big, bool hurtsOwner = false)
        {
            foreach (var v in TeamVehicle.All)
            {
                if (v.Health.IsDestroyed || v == owner && !hurtsOwner) continue;
                var near = v.Body.ClosestPointOnBounds(pos);
                float d = Vector3.Distance(near, pos);
                if (d > radius) continue;
                float k = 1 - d / radius * .8f;
                var local = v.transform.InverseTransformPoint(pos);
                var part = local.y > 1.6f ? VehiclePart.Turret
                    : local.z > 1.6f ? VehiclePart.FrontTires
                    : local.z < -1.5f ? (Mathf.Abs(local.x) < .6f ? VehiclePart.FuelTank : VehiclePart.RearTires)
                    : VehiclePart.Armor;
                var attacker = v == owner ? null : owner;
                v.Health.Damage(part, damage * k, attacker);
                for (int s = 0; s < 3; s++) v.Crew.Damage((SeatRole)s, damage * k * .11f, attacker);
                // A shove through the centre: blasts move a machine but never spin it
                v.Body.AddForce((v.transform.position + Vector3.up * 1.5f - pos).normalized * (k * damage * .022f), ForceMode.VelocityChange);
            }
            MatchManager.I.ExplosionFxRpc(pos, big);
        }
    }
}