using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Match authority: Lobby > Preparation > Countdown > Racing > (Critical Race) > Finished > Results.
    public class MatchManager : NetworkBehaviour
    {
        public static MatchManager I { get; private set; }

        public readonly NetworkVariable<MatchPhase> Phase = new();
        public readonly NetworkVariable<double> PhaseEndsAt = new();
        public readonly NetworkVariable<double> RaceStartedAt = new();
        public readonly NetworkVariable<int> Winner = new(-1);
        public readonly NetworkVariable<bool> HostStarts = new();
        public readonly NetworkVariable<int> Map = new();
        public readonly NetworkVariable<Unity.Collections.FixedString32Bytes> RoomCode = new();
        public readonly NetworkVariable<bool> RoomPublic = new();
        public readonly NetworkList<TeamNet> Standings = new();

        public static event Action<MatchPhase> PhaseChanged;

        public bool RaceIsLive => IsSpawned && Phase.Value is MatchPhase.Racing or MatchPhase.CriticalRace;
        public float PhaseTimeLeft => (float)Math.Max(0, PhaseEndsAt.Value - NetworkManager.ServerTime.Time);
        public float RaceTime => (float)Math.Max(0, NetworkManager.ServerTime.Time - RaceStartedAt.Value);

        /// Dedicated servers wait for this many ready players.
        [NonSerialized] public int MinPlayers = 1;

        readonly Dictionary<int, float> _finishTimes = new();
        float _nextRanking;

        void Awake() => I = this;
        public override void OnDestroy() { if (I == this) I = null; base.OnDestroy(); }

        public override void OnNetworkSpawn()
        {
            Phase.OnValueChanged += OnPhase;
            Map.OnValueChanged += OnMap;
            if (IsServer)
            {
                HostStarts.Value = IsHost; Phase.Value = MatchPhase.Lobby;
                Map.Value = MapCatalog.Wrap(int.TryParse(ConnectionManager.Arg("-map"), out int m) ? m : MapLoader.Preferred);
                RoomCode.Value = Rooms.I.Code; RoomPublic.Value = Rooms.I.IsPublic;
            }
            MapLoader.I.Load(Map.Value);
            PhaseChanged?.Invoke(Phase.Value);
        }

        public override void OnNetworkDespawn()
        {
            Phase.OnValueChanged -= OnPhase; Map.OnValueChanged -= OnMap;
            PhaseChanged?.Invoke(MatchPhase.Lobby);
        }

        static void OnMap(int _, int map) => MapLoader.I.Load(map);

        public void ChooseMap(int map)
        {
            if (IsServer && Phase.Value == MatchPhase.Lobby) Map.Value = MapCatalog.Wrap(map);
        }

        /// The countdown waits for slow computers, but not forever.
        bool MapsReady()
        {
            if (!MapLoader.I.Ready || MapLoader.I.Loaded != Map.Value) return false;
            if (NetworkManager.ServerTime.Time > PhaseEndsAt.Value + 25) return true;
            foreach (var s in PlayerSession.All) if (s.LoadedMap.Value != Map.Value) return false;
            return true;
        }

        void OnPhase(MatchPhase _, MatchPhase now)
        {
            Debug.Log($"[Match] {now}");
            PhaseChanged?.Invoke(now);
        }

        void SetPhase(MatchPhase p, float duration = 0)
        {
            PhaseEndsAt.Value = NetworkManager.ServerTime.Time + duration;
            Phase.Value = p;
        }

        // ---- flow (server) ----
        public void BeginPreparation(bool skipLoadout = false)
        {
            if (!IsServer || Phase.Value != MatchPhase.Lobby) return;
            foreach (var s in PlayerSession.All) if (s.Team.Value < 0) s.AssignFreeSeat();
            SetPhase(MatchPhase.Preparation, skipLoadout ? 0 : GameConfig.I.PreparationTime);
        }

        void BeginCountdown()
        {
            Winner.Value = -1;
            _finishTimes.Clear();
            Standings.Clear();
            var cfg = GameConfig.I;
            for (int t = 0; t < cfg.Teams; t++)
            {
                var crew = PlayerSession.All.Where(s => s.Team.Value == t).OrderBy(s => s.Seat.Value).ToList();
                var cls = crew.Count > 0 ? (VehicleClass)crew[0].VehicleChoice.Value : (VehicleClass)UnityEngine.Random.Range(0, cfg.Vehicles.Length);
                var slot = RaceTrack.I.Grid[t];
                var go = Instantiate(cfg.Vehicle(cls).Prefab, slot.position + Vector3.up * .15f, slot.rotation);
                var v = go.GetComponent<TeamVehicle>();
                v.Team.Value = t;
                go.GetComponent<NetworkObject>().Spawn(true);
                var shooter = crew.FirstOrDefault(s => s.Seat.Value == (int)SeatRole.Shooter);
                v.Weapons.SetPersonalWeapon(shooter ? (WeaponId)shooter.WeaponChoice.Value : (WeaponId)UnityEngine.Random.Range(2, 5));
                Standings.Add(new TeamNet { Team = (byte)t, Class = cls, VehicleId = v.NetworkObjectId, Place = (byte)(t + 1) });
            }
            foreach (var spot in RaceTrack.I.MineSpots)
                Instantiate(GameAssets.I.MinePrefab, spot.position, spot.rotation).GetComponent<NetworkObject>().Spawn(true);
            foreach (var spot in RaceTrack.I.Pickups)
            {
                var p = Instantiate(GameAssets.I.PickupPrefab, spot.Position, Quaternion.identity);
                p.GetComponent<Pickup>().Possible = spot.Possible;
                p.GetComponent<NetworkObject>().Spawn(true);
            }
            SetPhase(MatchPhase.Countdown, cfg.CountdownTime);
        }

        void Update()
        {
            if (!IsSpawned || !IsServer) return;
            switch (Phase.Value)
            {
                case MatchPhase.Lobby:
                    var all = PlayerSession.All;
                    if (!IsHost && all.Count >= Mathf.Max(1, MinPlayers) && all.All(s => s.Ready.Value)) BeginPreparation();
                    break;
                case MatchPhase.Preparation when PhaseTimeLeft <= 0 && MapsReady():
                    BeginCountdown();
                    break;
                case MatchPhase.Countdown when PhaseTimeLeft <= 0:
                    RaceStartedAt.Value = NetworkManager.ServerTime.Time;
                    SetPhase(MatchPhase.Racing);
                    break;
                case MatchPhase.Racing or MatchPhase.CriticalRace:
                    if (Time.time < _nextRanking) break;
                    _nextRanking = Time.time + .25f;
                    Rank();
                    CheckLastTeamStanding();
                    break;
                case MatchPhase.Finished when PhaseTimeLeft <= 0:
                    SetPhase(MatchPhase.Results, GameConfig.I.ResultsTime);
                    break;
                case MatchPhase.Results when PhaseTimeLeft <= 0:
                    ReturnToLobby();
                    break;
            }
        }

        void Rank()
        {
            var rows = new List<TeamNet>();
            foreach (var row in Standings)
            {
                var r = row;
                var v = TeamVehicle.OfTeam(r.Team);
                if (v)
                {
                    r.Kills = (byte)v.Kills;
                    r.NextCheckpoint = (byte)v.NextCheckpoint;
                    if (!r.Eliminated && !r.Finished) r.Progress = RaceTrack.I.Progress(v.transform.position, v.NextCheckpoint);
                }
                rows.Add(r);
            }
            var order = rows.OrderByDescending(r => r.Finished).ThenBy(r => r.Finished ? _finishTimes[r.Team] : 0)
                .ThenBy(r => r.Eliminated).ThenByDescending(r => r.Progress).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                var r = order[i];
                r.Place = (byte)(i + 1);
                int at = rows.FindIndex(x => x.Team == r.Team);
                if (!Standings[at].Equals(r)) Standings[at] = r;
            }
        }

        void CheckLastTeamStanding()
        {
            if (Standings.Count < 2) return;
            int alive = 0, last = -1;
            foreach (var r in Standings) if (!r.Eliminated) { alive++; last = r.Team; }
            if (alive <= 1) Finish(last);
        }

        public void OnCheckpoint(TeamVehicle v, int index)
        {
            if (!IsServer || !RaceIsLive || v.Health.IsDestroyed || index != v.NextCheckpoint) return;
            // Winner validation: every earlier checkpoint is registered, the machine still runs, somebody is on board
            v.NextCheckpoint = index + 1;
            CheckpointRpc(v.Team.Value, index);
            Debug.Log($"[Match] {Teams.Names[v.Team.Value]} passed checkpoint {index} at {RaceTime:0.0}s");
            if (index == RaceTrack.I.FinishIndex)
            {
                for (int i = 0; i < Standings.Count; i++)
                {
                    var r = Standings[i];
                    if (r.Team != v.Team.Value) continue;
                    r.Finished = true; r.Progress = index + 1;
                    Standings[i] = r;
                }
                _finishTimes[v.Team.Value] = RaceTime;
                Finish(v.Team.Value);
            }
            else if (index == RaceTrack.I.FinishIndex - 1 && Phase.Value == MatchPhase.Racing)
            {
                SetPhase(MatchPhase.CriticalRace);
            }
        }

        void Finish(int team)
        {
            Winner.Value = team;
            Rank();
            Debug.Log($"[Match] Winner: {(team >= 0 ? Teams.Names[team] : "none")} in {RaceTime:0.0}s");
            SetPhase(MatchPhase.Finished, GameConfig.I.FinishedTime);
        }

        public void OnVehicleDestroyed(TeamVehicle v, TeamVehicle killer)
        {
            for (int i = 0; i < Standings.Count; i++)
            {
                var r = Standings[i];
                if (r.Team != v.Team.Value) continue;
                r.Eliminated = true;
                Standings[i] = r;
            }
            Debug.Log($"[Match] {Teams.Names[v.Team.Value]} destroyed at {RaceTime:0.0}s by {(killer ? Teams.Names[killer.Team.Value] : "the road")}");
            EliminatedRpc(v.Team.Value, killer ? killer.Team.Value : -1);
        }

        public void ReturnToLobby()
        {
            if (!IsServer) return;
            foreach (var v in TeamVehicle.All.ToArray()) v.NetworkObject.Despawn();
            foreach (var o in NetworkManager.SpawnManager.SpawnedObjectsList.ToArray())
                if (!o.InScenePlaced && (o.GetComponent<Mine>() || o.GetComponent<Rocket>() || o.GetComponent<Pickup>())) o.Despawn();
            Standings.Clear();
            foreach (var s in PlayerSession.All) s.Ready.Value = false;
            SetPhase(MatchPhase.Lobby);
            // Dedicated servers go round the maps
            if (!IsHost && !ConnectionManager.Has("-map")) Map.Value = MapCatalog.Wrap(Map.Value + 1);
        }

        // ---- events shown on every client ----
        [Rpc(SendTo.ClientsAndHost)]
        public void CheckpointRpc(int team, int index) => UI.GameUI.I.OnCheckpoint(team, index);

        [Rpc(SendTo.ClientsAndHost)]
        public void EliminatedRpc(int team, int killer) => UI.GameUI.I.OnEliminated(team, killer);

        [Rpc(SendTo.ClientsAndHost)]
        public void CrewEventRpc(int team, SeatRole seat, CrewState state) => UI.GameUI.I.OnCrewEvent(team, seat, state);

        [Rpc(SendTo.ClientsAndHost)]
        public void PartBrokenRpc(int team, VehiclePart part) => UI.GameUI.I.OnPartBroken(team, part);

        [Rpc(SendTo.ClientsAndHost)]
        public void FireRpc(int team) => UI.GameUI.I.OnFire(team);

        [Rpc(SendTo.ClientsAndHost)]
        public void PickupRpc(int team, PickupType type, Vector3 pos)
        {
            Fx.Play(FxId.PickupGet, pos + Vector3.up * 1.3f);
            Fx.Sound("PickupGet", pos, .8f);
            UI.GameUI.I.OnPickup(team, type);
        }

        [Rpc(SendTo.ClientsAndHost)]
        public void ExplosionFxRpc(Vector3 pos, bool big)
        {
            Fx.Play(FxId.Explosion, pos, big ? 1.7f : 1);
            Fx.Sound(big ? "Explosion" : "ExplosionSmall", pos, 1, big ? 420 : 260);
            Fx.Shake(pos, big ? 2.4f : 1.2f);
        }

        [Rpc(SendTo.ClientsAndHost)]
        public void EmpFxRpc(Vector3 pos)
        {
            Fx.Play(FxId.Emp, pos + Vector3.up);
            Fx.Sound("EMP", pos, 1, 200);
        }

        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
        public void CrashFxRpc(Vector3 pos, float strength)
        {
            Fx.Play(FxId.ImpactMetal, pos, 1 + strength);
            Fx.Sound("CrashMetal", pos, .4f + strength * .6f, 120);
            Fx.Shake(pos, strength * 1.3f);
        }
    }
}