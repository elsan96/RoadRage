using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Pickup effects and the tactical items the shooter carries (EMP and mines).
    public class VehicleItems : NetworkBehaviour
    {
        public readonly NetworkVariable<byte> Emps = new();
        public readonly NetworkVariable<byte> Mines = new();
        public readonly NetworkVariable<bool> Emped = new();

        public bool EmpActive => Emped.Value;

        TeamVehicle _v;
        float _empedUntil;
        SeatButtons _last;

        void Awake() => _v = GetComponent<TeamVehicle>();

        public void Collect(PickupType type)
        {
            var cfg = GameConfig.I;
            switch (type)
            {
                case PickupType.Nitro: _v.Nitro.Add(cfg.NitroPickup); break;
                case PickupType.Repair: _v.Health.Repair(cfg.RepairAmount); break;
                case PickupType.Medkit: _v.Crew.Heal(cfg.MedkitAmount); break;
                case PickupType.Ammo: _v.Weapons.Resupply(); break;
                case PickupType.Armor: _v.Health.Boost(cfg.ArmorBoostTime); break;
                case PickupType.EMP: Emps.Value = (byte)Mathf.Min(cfg.MaxEmp, Emps.Value + 1); break;
                case PickupType.Mine: Mines.Value = (byte)Mathf.Min(cfg.MaxMines, Mines.Value + 1); break;
            }
        }

        public void ApplyEmp(float seconds) => _empedUntil = Time.time + seconds;

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            bool emped = Time.time < _empedUntil;
            if (Emped.Value != emped) Emped.Value = emped;

            var b = _v.Crew.InputFor(SeatRole.Shooter).Buttons;
            var pressed = b & ~_last;
            _last = b;
            if (!_v.CanAct) return;
            if ((pressed & SeatButtons.UseEmp) != 0 && Emps.Value > 0)
            {
                Emps.Value--;
                var cfg = GameConfig.I;
                foreach (var o in TeamVehicle.All)
                    if (o != _v && !o.Health.IsDestroyed && Vector3.Distance(o.transform.position, transform.position) < cfg.EmpRadius)
                        o.Items.ApplyEmp(cfg.EmpTime);
                MatchManager.I.EmpFxRpc(transform.position);
            }
            if ((pressed & SeatButtons.DropMine) != 0 && Mines.Value > 0)
            {
                Mines.Value--;
                var pos = transform.position - transform.forward * 4.2f + Vector3.up * 2;
                if (Physics.Raycast(pos, Vector3.down, out var hit, 8, Layers.Solid)) pos = hit.point;
                var mine = Instantiate(GameAssets.I.MinePrefab, pos, Quaternion.FromToRotation(Vector3.up, hit.collider ? hit.normal : Vector3.up));
                mine.GetComponent<Mine>().Owner = _v;
                mine.GetComponent<NetworkObject>().Spawn(true);
            }
        }
    }
}