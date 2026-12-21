using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Server-side turret and personal weapons: aiming limits, ammo, reload, overheat and hit resolution.
    public class VehicleWeapons : NetworkBehaviour
    {
        public Transform TurretYaw, TurretGun, GunnerMuzzle, ShooterUpper, ShooterMuzzle;

        public readonly NetworkVariable<Vector2> TurretAim = new();
        public readonly NetworkVariable<Vector2> ShooterAim = new();
        public readonly NetworkVariable<WeaponNet> Gunner = new();
        public readonly NetworkVariable<WeaponNet> Shooter = new();

        class Slot
        {
            public WeaponSpec Spec;
            public int Mag, Reserve;
            public float Heat, NextShot, ReloadDone;
            public bool Reloading, Overheated;
        }

        TeamVehicle _v;
        Slot[] _gunner, _shooter;
        static readonly RaycastHit[] Hits = new RaycastHit[24];

        void Awake() => _v = GetComponent<TeamVehicle>();

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            _gunner = new[] { New(WeaponId.MachineGun), New(WeaponId.RocketLauncher) };
            SetPersonalWeapon(WeaponId.AssaultRifle);
        }

        public void SetPersonalWeapon(WeaponId id) => _shooter = new[] { New(id) };

        static Slot New(WeaponId id)
        {
            var s = GameConfig.I.Weapon(id);
            return new Slot { Spec = s, Mag = s.Magazine, Reserve = s.Reserve };
        }

        public void Resupply()
        {
            foreach (var s in _gunner) s.Reserve = Mathf.Min(s.Spec.Reserve, s.Reserve + Mathf.CeilToInt(s.Spec.Reserve * .6f));
            foreach (var s in _shooter) s.Reserve = Mathf.Min(s.Spec.Reserve, s.Reserve + Mathf.CeilToInt(s.Spec.Reserve * .6f));
        }

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            var g = _v.Crew.InputFor(SeatRole.Gunner);
            var s = _v.Crew.InputFor(SeatRole.Shooter);
            if (_v.CanAct)
            {
                if (_v.Crew.IsActive(SeatRole.Gunner) && !_v.Items.EmpActive) AimTurret(g.AimPoint);
                if (_v.Crew.IsActive(SeatRole.Shooter)) AimShooter(s.AimPoint);
            }
            Tick(_gunner, g.Has(SeatButtons.SecondWeapon) ? 1 : 0, g, SeatRole.Gunner, Gunner);
            Tick(_shooter, 0, s, SeatRole.Shooter, Shooter);
        }

        /// Local yaw/pitch from a pivot to a world point.
        public Vector2 LocalAngles(Transform pivot, Vector3 point)
        {
            var d = transform.InverseTransformDirection(point - pivot.position);
            return new Vector2(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg);
        }

        public Vector2 ClampTurret(Vector2 a) => new(Mathf.Clamp(a.x, -_v.Spec.TurretYawLimit, _v.Spec.TurretYawLimit), Mathf.Clamp(a.y, -14, 38));

        void AimTurret(Vector3 point)
        {
            var want = ClampTurret(LocalAngles(TurretGun, point));
            var cur = TurretAim.Value;
            float step = _v.Spec.TurretSpeed * (_v.Health.Broken(VehiclePart.Turret) ? .4f : 1) * Time.fixedDeltaTime;
            // Plain MoveTowards, not MoveTowardsAngle: the ring has a hard stop at the rear
            TurretAim.Value = new Vector2(Mathf.MoveTowards(cur.x, want.x, step), Mathf.MoveTowards(cur.y, want.y, step));
        }

        void AimShooter(Vector3 point)
        {
            var want = LocalAngles(ShooterUpper, point);
            var cur = ShooterAim.Value;
            ShooterAim.Value = new Vector2(Mathf.MoveTowardsAngle(cur.x, want.x, 420 * Time.fixedDeltaTime), Mathf.Clamp(want.y, -35, 50));
        }

        void Tick(Slot[] slots, int index, in SeatInput input, SeatRole seat, NetworkVariable<WeaponNet> net)
        {
            index = Mathf.Min(index, slots.Length - 1);
            float now = Time.time;
            foreach (var q in slots)
            {
                q.Heat = Mathf.Max(0, q.Heat - q.Spec.CoolPerSecond * Time.fixedDeltaTime);
                if (q.Overheated && q.Heat < 25) q.Overheated = false;
                if (q.Reloading && now >= q.ReloadDone)
                {
                    int n = Mathf.Min(q.Spec.Magazine - q.Mag, q.Reserve);
                    q.Mag += n; q.Reserve -= n; q.Reloading = false;
                }
            }
            var w = slots[index];
            bool wantReload = input.Has(SeatButtons.Reload) && w.Mag < w.Spec.Magazine || w.Mag <= 0;
            if (wantReload && !w.Reloading && w.Reserve > 0) { w.Reloading = true; w.ReloadDone = now + w.Spec.ReloadTime; }

            bool jammed = seat == SeatRole.Gunner && _v.Items.EmpActive;
            if (input.Has(SeatButtons.Fire) && _v.CanAct && !jammed && !w.Reloading && !w.Overheated && w.Mag > 0 && now >= w.NextShot)
            {
                float slow = seat == SeatRole.Gunner && _v.Health.Broken(VehiclePart.Turret) ? 1 / GameConfig.I.BrokenTurret : 1;
                w.NextShot = now + w.Spec.FireInterval * slow;
                w.Mag--;
                w.Heat += w.Spec.HeatPerShot;
                if (w.Spec.HeatPerShot > 0 && w.Heat >= 100) { w.Overheated = true; w.Heat = 100; }
                Fire(w.Spec, seat, input.AimPoint, slow);
            }
            var state = new WeaponNet
            {
                Weapon = w.Spec.Id, Magazine = (short)w.Mag, Reserve = (short)w.Reserve, Heat = (byte)w.Heat,
                Reloading = w.Reloading, Overheated = w.Overheated
            };
            if (!state.Equals(net.Value)) net.Value = state;
        }

        public Transform Muzzle(SeatRole seat) => seat == SeatRole.Gunner ? GunnerMuzzle : ShooterMuzzle;

        /// Where a seat's weapon really points, from the authoritative angles rather than the smoothed visuals.
        Vector3 BarrelDirection(SeatRole seat)
        {
            var a = seat == SeatRole.Gunner ? TurretAim.Value : ShooterAim.Value;
            return transform.rotation * (Quaternion.Euler(-a.y, a.x, 0) * Vector3.forward);
        }

        void Fire(WeaponSpec spec, SeatRole seat, Vector3 aimPoint, float sloppy)
        {
            var pivot = seat == SeatRole.Gunner ? TurretGun : ShooterUpper;
            var barrel = BarrelDirection(seat);
            var from = pivot.position + barrel * (seat == SeatRole.Gunner ? 1.3f : 1.0f) + (seat == SeatRole.Shooter ? transform.up * .5f : Vector3.zero);
            var dir = (aimPoint - from).normalized;
            if (Vector3.Angle(dir, barrel) > 7) dir = barrel;       // still traversing: shoot where the barrel points

            if (spec.ProjectileSpeed > 0)
            {
                var go = Instantiate(GameAssets.I.RocketPrefab, from, Quaternion.LookRotation(dir));
                go.GetComponent<Rocket>().Launch(_v, spec, dir * spec.ProjectileSpeed + _v.Body.linearVelocity * .5f);
                go.GetComponent<NetworkObject>().Spawn(true);
                ShotRpc(seat, spec.Id, from + dir * 2, 0);
                return;
            }
            bool hitVehicle = false, hitCrew = false;
            for (int p = 0; p < spec.Pellets; p++)
            {
                var d = Quaternion.LookRotation(dir) * Quaternion.Euler(Random.insideUnitCircle * (spec.Spread * sloppy)) * Vector3.forward;
                byte kind = 0;
                var end = from + d * spec.Range;
                if (Trace(from, d, spec.Range, out var hit))
                {
                    end = hit.point;
                    kind = 1;
                    if (hit.collider.TryGetComponent(out HitZone z))
                    {
                        kind = 2;
                        bool crew = z.Part >= VehiclePart.Driver;
                        if (z.Vehicle.Team.Value != _v.Team.Value && !z.Vehicle.Health.IsDestroyed)
                        {
                            z.Vehicle.Health.Damage(z.Part, spec.Damage * (crew ? spec.CrewMultiplier : spec.VehicleMultiplier), _v);
                            hitVehicle = true; hitCrew |= crew;
                        }
                    }
                }
                if (p < 4) ShotRpc(seat, spec.Id, end, kind);
            }
            if (hitVehicle && _v.Crew.Occupant(seat) is { } session) HitConfirmRpc(hitCrew, RpcTarget.Single(session.OwnerClientId, RpcTargetUse.Temp));
        }

        /// First thing hit that is not part of this vehicle.
        public bool Trace(Vector3 from, Vector3 dir, float range, out RaycastHit best)
        {
            int n = Physics.RaycastNonAlloc(from, dir, Hits, range, Layers.Shootable, QueryTriggerInteraction.Collide);
            best = default;
            float d = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.distance >= d) continue;
                if (h.collider.TryGetComponent(out HitZone z)) { if (z.Vehicle == _v) continue; }
                else if (h.collider.isTrigger) continue;
                best = h; d = h.distance;
            }
            return d < float.MaxValue;
        }

        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
        void ShotRpc(SeatRole seat, WeaponId weapon, Vector3 end, byte hitKind)
        {
            var spec = GameConfig.I.Weapon(weapon);
            var muzzle = Muzzle(seat);
            Fx.Shot(muzzle, end, spec, hitKind);
            var local = PlayerSession.Local;
            if (local && local.Team.Value == _v.Team.Value && local.Seat.Value == (int)seat) SeatCameraRig.I.Kick(spec.Kick);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void HitConfirmRpc(bool crew, RpcParams _ = default) => UI.GameUI.I.ShowHitMarker(crew);
    }
}