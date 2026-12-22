using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// The three fixed seats: who controls them, their health, and the downed / revive rules.
    public class VehicleCrew : NetworkBehaviour
    {
        public readonly NetworkList<CrewNet> Members = new();

        TeamVehicle _v;
        readonly SeatInput[] _human = new SeatInput[3], _bot = new SeatInput[3];
        readonly float[] _health = new float[3], _downHealth = new float[3], _progress = new float[3], _hurtAt = new float[3];

        void Awake() => _v = GetComponent<TeamVehicle>();

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            for (int i = 0; i < 3; i++)
            {
                _health[i] = GameConfig.I.CrewHealth;
                _hurtAt[i] = -99;
                Members.Add(new CrewNet { Health = 100, State = CrewState.Active });
            }
        }

        public CrewNet Get(SeatRole seat) => (int)seat < Members.Count ? Members[(int)seat] : default;
        public bool IsActive(SeatRole seat) => Get(seat).State == CrewState.Active && Members.Count == 3;
        public PlayerSession Occupant(SeatRole seat) => PlayerSession.At(_v.Team.Value, seat);

        // ---- input ----
        public void SetHumanInput(SeatRole seat, in SeatInput input) => _human[(int)seat] = input;
        public void SetBotInput(SeatRole seat, in SeatInput input) => _bot[(int)seat] = input;

        /// The input the server should act on for a seat right now.
        public SeatInput InputFor(SeatRole seat)
        {
            if (!_v.CanAct) return default;
            int i = (int)seat;
            var state = Get(seat).State;
            if (seat == SeatRole.Driver && state == CrewState.Dead)
            {
                // The seat cannot be taken over, so the machine limps on along the road
                var limp = _bot[i];
                limp.Throttle *= GameConfig.I.DeadDriverThrottle;
                limp.Set(SeatButtons.Nitro, false);
                return limp;
            }
            if (state != CrewState.Active) return default;
            var input = RawInput(seat);
            if (input.Has(SeatButtons.Revive) && FindDowned(seat) >= 0)
                return new SeatInput { AimPoint = input.AimPoint, Buttons = SeatButtons.Revive };   // both hands are busy
            return input;
        }

        SeatInput RawInput(SeatRole seat) => Occupant(seat) ? _human[(int)seat] : _bot[(int)seat];

        // ---- damage and revive ----
        public void Damage(SeatRole seat, float amount, TeamVehicle attacker)
        {
            int i = (int)seat;
            if (!IsServer || Members.Count < 3) return;
            var m = Members[i];
            if (m.State is CrewState.Dead or CrewState.Eliminated) return;
            var cfg = GameConfig.I;
            _hurtAt[i] = Time.time;
            if (m.State == CrewState.Active)
            {
                _health[i] -= amount;
                if (_health[i] <= 0)
                {
                    _progress[i] = 0;
                    if (m.RevivesUsed >= cfg.RevivesPerPlayer) { Kill(i, ref m, attacker); }
                    else
                    {
                        _downHealth[i] = cfg.DownedHealth;
                        m.State = CrewState.Downed;
                        m.BleedOutAt = (float)NetworkManager.ServerTime.Time + cfg.DownedDuration;
                        MatchManager.I.CrewEventRpc(_v.Team.Value, seat, CrewState.Downed);
                    }
                }
            }
            else
            {
                _downHealth[i] -= amount;
                if (_downHealth[i] <= 0) Kill(i, ref m, attacker);
            }
            m.Health = (byte)Mathf.CeilToInt(Mathf.Clamp(_health[i], 0, cfg.CrewHealth) / cfg.CrewHealth * 100);
            Members[i] = m;
            CheckAbandoned();
        }

        /// Medkit: everyone still on their feet gets health back. Downed players need a revive.
        public void Heal(float fraction)
        {
            float full = GameConfig.I.CrewHealth;
            for (int i = 0; i < Members.Count; i++)
            {
                var m = Members[i];
                if (m.State != CrewState.Active) continue;
                _health[i] = Mathf.Min(full, _health[i] + full * fraction);
                m.Health = (byte)Mathf.CeilToInt(_health[i] / full * 100);
                Members[i] = m;
            }
        }

        void Kill(int i, ref CrewNet m, TeamVehicle attacker)
        {
            m.State = CrewState.Dead; m.ReviveProgress = 0; m.Health = 0;
            MatchManager.I.CrewEventRpc(_v.Team.Value, (SeatRole)i, CrewState.Dead);
        }

        void CheckAbandoned()
        {
            foreach (var m in Members) if (m.State != CrewState.Dead) return;
            _v.Health.Abandon();
        }

        public void EliminateAll()
        {
            for (int i = 0; i < Members.Count; i++)
            {
                var m = Members[i];
                m.State = CrewState.Eliminated; m.Health = 0;
                Members[i] = m;
            }
        }

        /// The nearest downed team mate this seat could revive, or -1.
        public int FindDowned(SeatRole reviver)
        {
            int best = -1;
            float bestDist = GameConfig.I.ReviveRange;
            for (int i = 0; i < Members.Count; i++)
            {
                if (i == (int)reviver || Members[i].State is not (CrewState.Downed or CrewState.Reviving)) continue;
                float d = Vector3.Distance(_v.SeatAnchors[i].position, _v.SeatAnchors[(int)reviver].position);
                if (d <= bestDist) { best = i; bestDist = d; }
            }
            return best;
        }

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || !_v.CanAct || Members.Count < 3) return;
            var cfg = GameConfig.I;
            float now = (float)NetworkManager.ServerTime.Time;
            for (int i = 0; i < 3; i++)
            {
                var m = Members[i];
                if (m.State is not (CrewState.Downed or CrewState.Reviving)) continue;

                bool helped = false;
                for (int r = 0; r < 3 && !helped; r++)
                    helped = r != i && Members[r].State == CrewState.Active && Time.time - _hurtAt[r] > .5f
                             && RawInput((SeatRole)r).Has(SeatButtons.Revive) && FindDowned((SeatRole)r) == i;

                if (helped)
                {
                    m.State = CrewState.Reviving;
                    _progress[i] += Time.fixedDeltaTime / cfg.ReviveDuration;
                    m.BleedOutAt += Time.fixedDeltaTime;       // no bleeding while being treated
                    if (_progress[i] >= 1)
                    {
                        _health[i] = cfg.CrewHealth * cfg.ReviveHealth;
                        m = new CrewNet { State = CrewState.Active, Health = (byte)(cfg.ReviveHealth * 100), RevivesUsed = (byte)(m.RevivesUsed + 1) };
                        MatchManager.I.CrewEventRpc(_v.Team.Value, (SeatRole)i, CrewState.Active);
                    }
                }
                else
                {
                    m.State = CrewState.Downed;
                    _progress[i] = 0;
                    if (now >= m.BleedOutAt) Kill(i, ref m, null);
                }
                if (m.State != CrewState.Active) m.ReviveProgress = (byte)(Mathf.RoundToInt(Mathf.Clamp01(_progress[i]) * 20) * 5);
                if (!m.Equals(Members[i])) Members[i] = m;
                if (m.State == CrewState.Dead) CheckAbandoned();
            }
        }
    }
}