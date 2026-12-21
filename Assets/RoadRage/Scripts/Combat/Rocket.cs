using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    public class Rocket : NetworkBehaviour
    {
        TeamVehicle _owner;
        WeaponSpec _spec;
        Vector3 _velocity;
        float _dieAt;

        public void Launch(TeamVehicle owner, WeaponSpec spec, Vector3 velocity)
        {
            _owner = owner; _spec = spec; _velocity = velocity; _dieAt = Time.time + 4;
        }

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || !_owner) return;
            _velocity += Physics.gravity * (.18f * Time.fixedDeltaTime);
            var step = _velocity * Time.fixedDeltaTime;
            if (_owner.Weapons.Trace(transform.position, step.normalized, step.magnitude + .3f, out var hit))
            {
                Detonate(hit.point - step.normalized * .2f, hit.collider.GetComponent<HitZone>());
                return;
            }
            transform.SetPositionAndRotation(transform.position + step, Quaternion.LookRotation(_velocity));
            if (Time.time > _dieAt) Detonate(transform.position, null);
        }

        void Detonate(Vector3 pos, HitZone direct)
        {
            if (direct && direct.Vehicle.Team.Value != _owner.Team.Value)
                direct.Vehicle.Health.Damage(direct.Part, _spec.Damage * (direct.Part >= VehiclePart.Driver ? _spec.CrewMultiplier : _spec.VehicleMultiplier), _owner);
            Combat.Explode(pos, _spec.SplashRadius, _spec.Damage * .55f, _owner, false);
            NetworkObject.Despawn();
        }
    }
}