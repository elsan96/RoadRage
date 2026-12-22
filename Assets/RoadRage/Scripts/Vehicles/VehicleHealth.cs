using System;
using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Vehicle health plus independent part health, fire, and the critical > explosion > elimination sequence.
    public class VehicleHealth : NetworkBehaviour
    {
        public const int PartCount = 6;

        public struct PartsNet : INetworkSerializeByMemcpy, IEquatable<PartsNet>
        {
            public byte Engine, Front, Rear, Turret, Armor, Fuel;

            public byte this[int i]
            {
                readonly get => i switch { 0 => Engine, 1 => Front, 2 => Rear, 3 => Turret, 4 => Armor, _ => Fuel };
                set
                {
                    switch (i) { case 0: Engine = value; break; case 1: Front = value; break; case 2: Rear = value; break;
                        case 3: Turret = value; break; case 4: Armor = value; break; default: Fuel = value; break; }
                }
            }

            public bool Equals(PartsNet o) => Engine == o.Engine && Front == o.Front && Rear == o.Rear && Turret == o.Turret && Armor == o.Armor && Fuel == o.Fuel;
        }

        static readonly float[] ToHull = { .75f, .25f, .25f, .4f, .8f, 1.25f };

        public readonly NetworkVariable<float> Hull = new(1);
        public readonly NetworkVariable<PartsNet> Parts = new(new PartsNet { Engine = 100, Front = 100, Rear = 100, Turret = 100, Armor = 100, Fuel = 100 });
        public readonly NetworkVariable<bool> Critical = new();
        public readonly NetworkVariable<bool> Destroyed = new();
        public readonly NetworkVariable<bool> Burning = new();
        public readonly NetworkVariable<bool> ArmorBoost = new();

        public bool IsCritical => Critical.Value;
        public bool IsDestroyed => Destroyed.Value;
        public float HullPoints => _hull;

        TeamVehicle _v, _lastAttacker;
        HitZone[] _zones;
        readonly float[] _parts = new float[PartCount];
        float _hull, _boostUntil, _explodeAt, _lastAttackAt, _nextRam;

        void Awake() => _v = GetComponent<TeamVehicle>();

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            _hull = _v.Spec.Health;
            for (int i = 0; i < PartCount; i++) _parts[i] = _v.Spec.PartHealth[i];
        }

        /// World centre of a part, for aiming.
        public Vector3 PartPosition(VehiclePart part)
        {
            _zones ??= GetComponentsInChildren<HitZone>(true);
            foreach (var z in _zones) if (z.Part == part) return z.GetComponent<Collider>().bounds.center;
            return transform.position + Vector3.up;
        }

        public bool Broken(VehiclePart part) => Parts.Value[(int)part] == 0;

        /// Applies one hit to a part. Crew hits go to VehicleCrew instead.
        public void Damage(VehiclePart part, float amount, TeamVehicle attacker)
        {
            if (!IsServer || IsDestroyed || amount <= 0) return;
            if (attacker && attacker != _v)
            {
                if (attacker.Team.Value == _v.Team.Value) return;       // friendly fire is off
                _lastAttacker = attacker; _lastAttackAt = Time.time;
            }
            if (part >= VehiclePart.Driver) { _v.Crew.Damage((SeatRole)(part - VehiclePart.Driver), amount, attacker); return; }

            float resist = _v.Spec.ArmorResistance * (_parts[(int)VehiclePart.Armor] > 0 ? 1 : .2f);
            if (Time.time < _boostUntil) resist = 1 - (1 - resist) * (1 - GameConfig.I.ArmorBoostResistance);
            amount *= 1 - resist;

            int i = (int)part;
            bool wasWhole = _parts[i] > 0;
            _parts[i] = Mathf.Max(0, _parts[i] - amount);
            if (wasWhole && _parts[i] <= 0) MatchManager.I.PartBrokenRpc(_v.Team.Value, part);
            HitHull(amount * ToHull[i]);
            if (!Burning.Value && !IsCritical && (_hull < _v.Spec.Health * GameConfig.I.BurnBelow || _parts[(int)VehiclePart.FuelTank] <= 0))
            {
                Burning.Value = true;
                MatchManager.I.FireRpc(_v.Team.Value);
            }
            Publish();
        }

        void HitHull(float amount)
        {
            if (IsCritical) return;
            _hull -= amount;
            if (_hull > 0) return;
            _hull = 0;
            Critical.Value = true;
            _explodeAt = Time.time + GameConfig.I.CriticalDuration;
        }

        /// Mends hull and parts and puts the fire out.
        public void Repair(float fraction)
        {
            if (IsCritical || IsDestroyed) return;
            Burning.Value = false;
            _hull = Mathf.Min(_v.Spec.Health, _hull + _v.Spec.Health * fraction);
            for (int i = 0; i < PartCount; i++) _parts[i] = Mathf.Min(_v.Spec.PartHealth[i], _parts[i] + _v.Spec.PartHealth[i] * (fraction + .15f));
            Publish();
        }

        public void Boost(float seconds) => _boostUntil = Time.time + seconds;

        /// Nobody left on board: the machine is lost.
        public void Abandon() => HitHull(float.MaxValue);

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || IsDestroyed) return;
            bool boosted = Time.time < _boostUntil;
            if (ArmorBoost.Value != boosted) ArmorBoost.Value = boosted;
            if (!_v.CanAct) return;
            if (Burning.Value && !IsCritical)
            {
                HitHull(_v.Spec.Health * GameConfig.I.BurnPerSecond * (_parts[(int)VehiclePart.FuelTank] <= 0 ? 2 : 1) * Time.fixedDeltaTime);
                Publish();
            }
            if (IsCritical && Time.time >= _explodeAt) Explode();
        }

        void Explode()
        {
            var cfg = GameConfig.I;
            Destroyed.Value = true;
            _v.Crew.EliminateAll();
            _v.Body.AddForce(Vector3.up * 5.5f, ForceMode.VelocityChange);
            _v.Body.AddTorque(UnityEngine.Random.onUnitSphere * 2.5f, ForceMode.VelocityChange);
            Combat.Explode(transform.position + Vector3.up, cfg.ExplosionRadius, cfg.ExplosionDamage, _v, true);
            var killer = _lastAttacker && (Burning.Value || Time.time - _lastAttackAt < 12) ? _lastAttacker : null;
            if (killer) killer.Kills++;
            MatchManager.I.OnVehicleDestroyed(_v, killer);
        }

        void OnCollisionEnter(Collision c)
        {
            if (!IsSpawned || !IsServer || !_v.CanAct || Time.time < _nextRam || c.contactCount == 0) return;
            var contact = c.GetContact(0);
            float hit = Mathf.Abs(Vector3.Dot(c.relativeVelocity, contact.normal));
            var cfg = GameConfig.I;
            if (hit < cfg.RamMinSpeed || contact.normal.y > .75f) return;
            _nextRam = Time.time + .35f;
            var other = c.rigidbody ? c.rigidbody.GetComponent<TeamVehicle>() : null;
            var local = transform.InverseTransformPoint(contact.point);
            bool nose = local.z > 1.2f;
            float dmg = (hit - cfg.RamMinSpeed) * cfg.RamDamagePerSpeed;
            // Spiked noses win rams; heavier machines win more
            dmg *= other ? Mathf.Clamp(other.Spec.Mass / _v.Spec.Mass, .5f, 2) * (nose ? .45f : 1.25f) : .55f;
            Damage(nose ? VehiclePart.Engine : local.z < -1.4f ? VehiclePart.FuelTank : VehiclePart.Armor, dmg, other);
            MatchManager.I.CrashFxRpc(contact.point, Mathf.Clamp01(hit / 25));
        }

        void Publish()
        {
            Hull.Value = Mathf.Ceil(_hull / _v.Spec.Health * 200) / 200;
            var p = new PartsNet();
            for (int i = 0; i < PartCount; i++) p[i] = (byte)Mathf.CeilToInt(_parts[i] / _v.Spec.PartHealth[i] * 100);
            Parts.Value = p;
        }
    }
}