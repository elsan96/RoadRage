using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    public class VehicleNitro : NetworkBehaviour
    {
        public readonly NetworkVariable<float> Amount = new(50);
        public readonly NetworkVariable<bool> Active = new();

        TeamVehicle _v;
        float _energy = 50, _readyAt;

        void Awake() => _v = GetComponent<TeamVehicle>();

        public void Add(float amount) => _energy = Mathf.Min(GameConfig.I.NitroCapacity, _energy + amount);

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            var cfg = GameConfig.I;
            bool want = _v.CanAct && _v.Crew.InputFor(SeatRole.Driver).Has(SeatButtons.Nitro) && !_v.Items.EmpActive && !_v.Health.IsCritical;
            if (Active.Value)
            {
                _energy -= cfg.NitroPerSecond * Time.fixedDeltaTime;
                if (!want || _energy <= 0)
                {
                    _energy = Mathf.Max(0, _energy);
                    Active.Value = false;
                    _readyAt = Time.time + cfg.NitroCooldown;
                }
            }
            else
            {
                if (_v.CanAct && _v.Movement.Drifting.Value) Add(cfg.NitroDriftGain * Time.fixedDeltaTime);
                if (want && _energy > 5 && Time.time >= _readyAt) Active.Value = true;
            }
            if (Mathf.Abs(Amount.Value - _energy) > .8f || _energy <= 0 && Amount.Value > 0) Amount.Value = _energy;
        }
    }
}