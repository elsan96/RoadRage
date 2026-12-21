using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Dropped by a shooter, or placed on the map as a hazard (no owner).
    public class Mine : NetworkBehaviour
    {
        [System.NonSerialized] public TeamVehicle Owner;
        float _armedAt;

        public override void OnNetworkSpawn() => _armedAt = Time.time + .8f;

        void OnTriggerEnter(Collider other) => Touch(other);
        void OnTriggerStay(Collider other) => Touch(other);

        void Touch(Collider other)
        {
            if (!IsSpawned || !IsServer || Time.time < _armedAt || other.isTrigger) return;
            var v = TeamVehicle.From(other);
            if (!v || v == Owner || v.Health.IsDestroyed || !v.CanAct) return;
            _armedAt = float.MaxValue;
            var cfg = GameConfig.I;
            Combat.Explode(transform.position, cfg.MineRadius, cfg.MineDamage, Owner, false);
            NetworkObject.Despawn();
        }
    }
}