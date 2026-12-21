using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// One connected person: name, team, fixed seat, loadout, and the channel for their input.
    public class PlayerSession : NetworkBehaviour
    {
        public static readonly List<PlayerSession> All = new();
        public static PlayerSession Local { get; private set; }

        public readonly NetworkVariable<FixedString32Bytes> PlayerName = new();
        public readonly NetworkVariable<int> Team = new(-1);
        public readonly NetworkVariable<int> Seat = new(-1);
        public readonly NetworkVariable<int> VehicleChoice = new((int)VehicleClass.Warrior);
        public readonly NetworkVariable<int> WeaponChoice = new((int)WeaponId.AssaultRifle);
        public readonly NetworkVariable<bool> Ready = new();
        /// Reported by each player so the race can wait for everyone's map.
        public readonly NetworkVariable<int> LoadedMap = new(-1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        public TeamVehicle Vehicle => Team.Value >= 0 ? TeamVehicle.OfTeam(Team.Value) : null;
        public SeatRole Role => (SeatRole)Mathf.Max(0, Seat.Value);

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (IsOwner)
            {
                Local = this;
                if (!IsServer) ConnectionManager.I.OnLocalSession(this);
            }
            if (IsServer) ConnectionManager.I.OnSessionSpawned(this);
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (Local == this) Local = null;
            if (IsServer) ConnectionManager.I.OnSessionLeft(this);
        }

        void Update()
        {
            if (IsSpawned && IsOwner && MapLoader.I && LoadedMap.Value != MapLoader.I.Loaded) LoadedMap.Value = MapLoader.I.Loaded;
        }

        public static PlayerSession At(int team, SeatRole seat)
        {
            foreach (var s in All) if (s.Team.Value == team && s.Seat.Value == (int)seat) return s;
            return null;
        }

        static bool InLobby => MatchManager.I && MatchManager.I.Phase.Value == MatchPhase.Lobby;
        static bool CanEditLoadout => MatchManager.I && MatchManager.I.Phase.Value is MatchPhase.Lobby or MatchPhase.Preparation;

        public bool TrySeat(int team, SeatRole seat)
        {
            if (team < 0 || team >= GameConfig.I.Teams || (int)seat > 2 || At(team, seat)) return false;
            Team.Value = team; Seat.Value = (int)seat;
            return true;
        }

        public void AssignFreeSeat()
        {
            for (int t = 0; t < GameConfig.I.Teams; t++)
                for (int s = 0; s < 3; s++)
                    if (TrySeat(t, (SeatRole)s)) return;
        }

        // ---- requests, all validated here on the server ----
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void RequestSeatRpc(int team, SeatRole seat) { if (InLobby) TrySeat(team, seat); }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void RequestLoadoutRpc(VehicleClass vehicle, WeaponId weapon)
        {
            if (!CanEditLoadout || (int)vehicle >= GameConfig.I.Vehicles.Length) return;
            if (weapon is not (WeaponId.AssaultRifle or WeaponId.Shotgun or WeaponId.SniperRifle)) return;
            VehicleChoice.Value = (int)vehicle;
            WeaponChoice.Value = (int)weapon;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void SetReadyRpc(bool ready)
        {
            if (!InLobby) return;
            if (ready && Team.Value < 0) AssignFreeSeat();
            Ready.Value = ready;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void StartMatchRpc() { if (OwnerClientId == NetworkManager.ServerClientId) MatchManager.I.BeginPreparation(); }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner, Delivery = RpcDelivery.Unreliable)]
        public void SubmitInputRpc(SeatInput input)
        {
            // Each player only ever drives the seat the server gave them
            if (Seat.Value < 0 || !float.IsFinite(input.Steer + input.Throttle + input.AimPoint.sqrMagnitude)) return;
            var v = Vehicle;
            if (!v) return;
            input.Steer = Mathf.Clamp(input.Steer, -1, 1);
            input.Throttle = Mathf.Clamp(input.Throttle, -1, 1);
            v.Crew.SetHumanInput(Role, input);
        }
    }
}