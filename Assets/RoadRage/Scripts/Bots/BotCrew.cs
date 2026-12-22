using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Server-side stand-ins for every seat without a person in it.
    public class BotCrew : NetworkBehaviour
    {
        TeamVehicle _v;
        float _skill, _lane, _lanePhase;

        // driver
        RaceRoute _route, _next, _progressRoute;
        float _stuck, _reverseUntil, _avoid, _nextScan;
        int _stuckCount;
        float _bestAt, _bestTime, _resetUntil;
        bool _wantNitro;
        Pickup _heal;

        // gunners
        readonly TeamVehicle[] _target = new TeamVehicle[3];
        readonly float[] _nextPick = new float[3], _burstEnd = new float[3], _burstNext = new float[3];
        readonly Vector3[] _error = new Vector3[3];
        readonly VehiclePart[] _aimPart = new VehiclePart[3];
        float _useItemAt;

        void Awake() => _v = GetComponent<TeamVehicle>();

        public override void OnNetworkSpawn()
        {
            enabled = IsServer;
            _skill = Mathf.Clamp01(GameConfig.I.BotSkill + Random.Range(-.18f, .18f));
            _lane = Random.Range(-1f, 1f);
            _lanePhase = Random.value * 10;
        }

        void FixedUpdate()
        {
            if (!_v.CanAct || !RaceTrack.I) return;
            for (int i = 0; i < 3; i++)
            {
                var seat = (SeatRole)i;
                bool driverDead = seat == SeatRole.Driver && _v.Crew.Get(seat).State == CrewState.Dead;
                if (_v.Crew.Occupant(seat) && !driverDead) continue;
                var input = new SeatInput();
                if (seat == SeatRole.Driver) Drive(ref input); else Shoot(seat, ref input);
                if (ShouldRevive(seat)) input.Set(SeatButtons.Revive, true);
                _v.Crew.SetBotInput(seat, input);
            }
        }

        bool ShouldRevive(SeatRole seat)
        {
            if (!_v.Crew.IsActive(seat) || _v.Crew.FindDowned(seat) < 0) return false;
            if (seat == SeatRole.Shooter) return true;
            // The gunner helps only if the shooter cannot, the driver only if nobody else can
            if (seat == SeatRole.Gunner) return !_v.Crew.IsActive(SeatRole.Shooter);
            return !_v.Crew.IsActive(SeatRole.Shooter) && !_v.Crew.IsActive(SeatRole.Gunner);
        }

        // ---------------------------------------------------------------- driving
        void PickRoutes()
        {
            int seg = Mathf.Min(_v.NextCheckpoint, RaceTrack.I.FinishIndex);
            if (_route && _route.Segment == seg) return;
            _route = _next && _next.Segment == seg ? _next : Choose(seg);
            _next = seg < RaceTrack.I.FinishIndex ? Choose(seg + 1) : null;
        }

        RaceRoute Choose(int seg)
        {
            var list = RaceTrack.I.RoutesFor(seg);
            float total = 0;
            foreach (var r in list) total += Weight(r);
            float pick = Random.value * total;
            foreach (var r in list) if ((pick -= Weight(r)) <= 0) return r;
            return list[^1];
        }

        float Weight(RaceRoute r)
        {
            float w = r.BotWeight;
            if (r.Kind == RouteKind.Industrial && _v.Health.Hull.Value < .5f) w *= 4;       // go looking for repairs
            if (r.Kind == RouteKind.Canyon && _v.Spec.Class == VehicleClass.Juggernaut) w *= .3f;
            if (r.Kind == RouteKind.Canyon && _v.Spec.Class == VehicleClass.Scout) w *= 2;
            return w;
        }

        Vector3 PathPoint(float dist)
        {
            if (dist > _route.Length && _next) return _next.At(dist - _route.Length);
            return _route.At(dist);
        }

        void Drive(ref SeatInput o)
        {
            PickRoutes();
            var pos = transform.position;
            int near = _route.Nearest(pos, out _);
            float at = _route.Distances[near];
            float speed = _v.ForwardSpeed, abs = Mathf.Abs(speed);

            // Hold a lane, drift slowly across it, dodge what is ahead
            float look = 9 + abs * .62f;
            var target = PathPoint(at + look);
            var ahead = PathPoint(at + look + 6) - target;
            var right = Vector3.Cross(Vector3.up, ahead).normalized;
            if (Time.time > _nextScan) { _nextScan = Time.time + .12f; Scan(abs); }
            float room = Mathf.Max(0, _route.Width * .5f - 2.6f);
            float lane = Mathf.Clamp((_lane + Mathf.Sin(Time.time * .21f + _lanePhase) * .4f) * room * .7f + _avoid, -room - 1.5f, room + 1.5f);
            target += right * lane;

            if (_heal && _heal.Available.Value && transform.InverseTransformPoint(_heal.transform.position).z is > 3 and var gap && gap < look + 12) target = _heal.transform.position;

            var local = transform.InverseTransformPoint(target);
            float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            o.Steer = Mathf.Clamp(angle / 17, -1, 1);

            // Corner speed from how much the road turns ahead
            float worst = 0;
            var d0 = (PathPoint(at + 6) - PathPoint(at)).normalized;
            for (float s = 12; s < 24 + abs * 1.7f; s += 12)
            {
                var d1 = (PathPoint(at + s + 6) - PathPoint(at + s)).normalized;
                worst = Mathf.Max(worst, Vector3.Angle(d0, d1) / s);
                d0 = Vector3.Slerp(d0, d1, .5f);
            }
            float curve = worst * Mathf.Deg2Rad;
            float grip = Mathf.Lerp(8.5f, 12.5f, _skill);
            float want = Mathf.Min(_v.Spec.TopSpeed * Mathf.Lerp(.84f, 1.02f, _skill), Mathf.Sqrt(grip / Mathf.Max(.0025f, curve)));
            if (Mathf.Abs(angle) > 35) want = Mathf.Min(want, 13);
            o.Throttle = abs > want + 3 ? -Mathf.Clamp01((abs - want) / 9) : abs > want ? 0 : 1;

            float energy = _v.Nitro.Amount.Value;
            if (energy > 65) _wantNitro = true;
            if (energy < 12) _wantNitro = false;
            o.Set(SeatButtons.Nitro, _wantNitro && Mathf.Abs(angle) < 9 && want > 34 && abs > 14);

            // Getting unstuck: reverse first, then ask for a reset
            _stuck = abs < 2 && MatchManager.I.RaceTime > 3 ? _stuck + Time.fixedDeltaTime : Mathf.Max(0, _stuck - Time.fixedDeltaTime * 2);
            if (abs > 12) _stuckCount = 0;
            if (_stuck > 1.6f && Time.time > _reverseUntil) { _stuck = 0; _stuckCount++; _reverseUntil = Time.time + 1.7f; }
            if (Time.time < _reverseUntil)
            {
                o.Throttle = -1; o.Steer = -o.Steer;
                if (_stuckCount > 2) { o.Throttle = 0; o.Set(SeatButtons.ResetVehicle, true); }
            }
            // No headway for a while, whatever the reason: go back to the road
            if (_progressRoute != _route || at > _bestAt + 6 || MatchManager.I.RaceTime < 3) { _progressRoute = _route; _bestAt = at; _bestTime = Time.time; }
            if (Time.time > _bestTime + 9) { _bestTime = Time.time; _bestAt = at; _resetUntil = Time.time + 1.5f; _lane = Random.Range(-1f, 1f); }
            if (Time.time < _resetUntil) { o.Throttle = 0; o.Set(SeatButtons.ResetVehicle, true); }
            o.AimPoint = target;
        }

        /// The nearest item ahead that this machine or its crew needs.
        void FindHeal(float speed)
        {
            _heal = null;
            bool car = _v.Health.Burning.Value || _v.Health.Hull.Value < .7f, crew = false;
            for (int i = 0; i < 3; i++) crew |= _v.Crew.IsActive((SeatRole)i) && _v.Crew.Get((SeatRole)i).Health < 60;
            if (!car && !crew) return;
            float best = 25 + speed * 1.2f;
            foreach (var p in Pickup.All)
            {
                if (!p.Available.Value || !(car && p.Type.Value == PickupType.Repair || crew && p.Type.Value == PickupType.Medkit)) continue;
                var l = transform.InverseTransformPoint(p.transform.position);
                if (l.z < 5 || l.z > best || Mathf.Abs(l.x) > l.z * .35f || Mathf.Abs(l.y) > 6) continue;
                best = l.z; _heal = p;
            }
        }

        void Scan(float speed)
        {
            FindHeal(speed);
            float push = 0;
            foreach (var other in TeamVehicle.All)
            {
                if (other == _v) continue;
                var l = transform.InverseTransformPoint(other.transform.position);
                if (l.z < 1 || l.z > 9 + speed * .45f || Mathf.Abs(l.x) > 2.9f) continue;
                bool ram = _v.Spec.Class == VehicleClass.Juggernaut && !other.Health.IsDestroyed;
                if (!ram) push = l.x > 0 ? -3.6f : 3.6f;
            }
            var from = transform.position + Vector3.up * 1.1f;
            float reach = 8 + speed * .75f;
            if (Physics.SphereCast(from, 1.05f, transform.forward, out var hit, reach, Layers.Solid) && hit.normal.y < .6f)
            {
                float l = Clear(from, -14, reach), r = Clear(from, 14, reach);
                push = r > l ? 4.5f : -4.5f;
            }
            _avoid = Mathf.MoveTowards(_avoid, push, push == 0 ? .35f : 1.6f);
        }

        float Clear(Vector3 from, float angle, float reach) =>
            Physics.SphereCast(from, .9f, Quaternion.AngleAxis(angle, transform.up) * transform.forward, out var h, reach, Layers.Solid) && h.normal.y < .6f ? h.distance : reach;

        // ---------------------------------------------------------------- shooting
        void Shoot(SeatRole seat, ref SeatInput o)
        {
            int i = (int)seat;
            var pivot = seat == SeatRole.Gunner ? _v.Weapons.TurretGun : _v.Weapons.ShooterUpper;
            var weapon = seat == SeatRole.Gunner ? _v.Weapons.Gunner.Value : _v.Weapons.Shooter.Value;
            if (Time.time > _nextPick[i])
            {
                _nextPick[i] = Time.time + Random.Range(.5f, 1.1f);
                _target[i] = PickTarget(seat, pivot);
                _aimPart[i] = PickPart(seat, weapon.Weapon);
                _error[i] = Random.insideUnitSphere;
            }
            var t = _target[i];
            if (!t || t.Health.IsDestroyed) { o.AimPoint = pivot.position + transform.forward * 40; UseItems(seat, ref o); return; }

            // Bots leave people who are already down alone; it gives a crew the chance to revive them
            if (_aimPart[i] >= VehiclePart.Driver && !t.Crew.IsActive((SeatRole)(_aimPart[i] - VehiclePart.Driver))) _aimPart[i] = VehiclePart.Armor;

            var rocket = seat == SeatRole.Gunner && _v.Weapons.Gunner.Value is { Weapon: WeaponId.RocketLauncher };
            float dist = Vector3.Distance(t.transform.position, pivot.position);
            bool useRocket = seat == SeatRole.Gunner && dist is > 14 and < 60 && (Mathf.FloorToInt(Time.time / 5 + _lanePhase) & 1) == 0;
            o.Set(SeatButtons.SecondWeapon, useRocket);

            var aim = t.Health.PartPosition(_aimPart[i]);
            if (rocket) aim += (t.Velocity - _v.Velocity * .5f) * (dist / 75);
            float sloppy = GameConfig.I.BotAimError * (1.35f - _skill) * (dist / 45);
            var wobble = new Vector3(Mathf.PerlinNoise(Time.time * 1.7f, _lanePhase) - .5f, 0, Mathf.PerlinNoise(_lanePhase, Time.time * 1.7f) - .5f);
            o.AimPoint = aim + _error[i] * (sloppy * .5f) + wobble * sloppy;

            bool onTarget = seat == SeatRole.Shooter ||
                            Vector2.Distance(_v.Weapons.ClampTurret(_v.Weapons.LocalAngles(pivot, o.AimPoint)), _v.Weapons.TurretAim.Value) < 5
                            && Mathf.Abs(_v.Weapons.LocalAngles(pivot, o.AimPoint).x) < _v.Spec.TurretYawLimit;
            if (Time.time > _burstNext[i]) { _burstEnd[i] = Time.time + Random.Range(.7f, 1.6f); _burstNext[i] = _burstEnd[i] + Random.Range(.5f, 1.4f); }
            // A few quiet seconds off the line, so the grid can spread out first
            o.Set(SeatButtons.Fire, onTarget && MatchManager.I.RaceTime > 7 && Time.time < _burstEnd[i] && weapon.Heat < 88);
            UseItems(seat, ref o);
        }

        void UseItems(SeatRole seat, ref SeatInput o)
        {
            if (seat != SeatRole.Shooter || Time.time < _useItemAt) return;
            foreach (var other in TeamVehicle.All)
            {
                if (other == _v || other.Health.IsDestroyed) continue;
                var l = transform.InverseTransformPoint(other.transform.position);
                if (_v.Items.Mines.Value > 0 && l.z is < -7 and > -32 && Mathf.Abs(l.x) < 7) { o.Set(SeatButtons.DropMine, true); _useItemAt = Time.time + 3; return; }
                if (_v.Items.Emps.Value > 0 && l.magnitude < GameConfig.I.EmpRadius * .7f) { o.Set(SeatButtons.UseEmp, true); _useItemAt = Time.time + 4; return; }
            }
        }

        TeamVehicle PickTarget(SeatRole seat, Transform pivot)
        {
            TeamVehicle best = null;
            float score = float.MaxValue;
            foreach (var o in TeamVehicle.All)
            {
                if (o == _v || o.Health.IsDestroyed || o.Health.IsCritical) continue;
                var p = o.transform.position + Vector3.up;
                float d = Vector3.Distance(p, pivot.position);
                if (d > GameConfig.I.BotRange) continue;
                if (seat == SeatRole.Gunner && Mathf.Abs(_v.Weapons.LocalAngles(pivot, p).x) > _v.Spec.TurretYawLimit) continue;
                if (Physics.Linecast(pivot.position, p, Layers.Solid)) continue;
                float s = d * (.6f + o.Health.Hull.Value * .6f) + (o == _target[(int)seat] ? -12 : 0);
                if (s < score) { score = s; best = o; }
            }
            return best;
        }

        static VehiclePart PickPart(SeatRole seat, WeaponId weapon)
        {
            float r = Random.value;
            if (seat == SeatRole.Shooter && weapon != WeaponId.Shotgun)
                return r < .35f ? VehiclePart.Gunner : r < .6f ? VehiclePart.Shooter : r < .7f ? VehiclePart.Driver : r < .85f ? VehiclePart.RearTires : VehiclePart.FuelTank;
            return r < .45f ? VehiclePart.Armor : r < .6f ? VehiclePart.Engine : r < .72f ? VehiclePart.FuelTank : r < .84f ? VehiclePart.Turret : VehiclePart.RearTires;
        }
    }
}