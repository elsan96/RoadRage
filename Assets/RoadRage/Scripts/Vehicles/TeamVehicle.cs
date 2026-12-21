using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Root of a team's machine. Each system (movement, health, nitro, weapons, crew) is its own component.
    [RequireComponent(typeof(Rigidbody))]
    public class TeamVehicle : NetworkBehaviour
    {
        public static readonly List<TeamVehicle> All = new();

        public VehicleSpec Spec;
        public Transform[] SeatAnchors = new Transform[3];

        public readonly NetworkVariable<int> Team = new(-1);

        public Rigidbody Body { get; private set; }
        public VehicleMovement Movement { get; private set; }
        public VehicleHealth Health { get; private set; }
        public VehicleNitro Nitro { get; private set; }
        public VehicleWeapons Weapons { get; private set; }
        public VehicleCrew Crew { get; private set; }
        public VehicleItems Items { get; private set; }

        /// World velocity on every peer (clients have a kinematic body, so it is estimated there).
        public Vector3 Velocity { get; private set; }
        public float ForwardSpeed => Vector3.Dot(Velocity, transform.forward);
        public bool CanAct => MatchManager.I && MatchManager.I.RaceIsLive && !Health.IsDestroyed;

        // Server-side race record
        [System.NonSerialized] public int NextCheckpoint, Kills;

        Vector3 _lastPos;

        void Awake()
        {
            Body = GetComponent<Rigidbody>();
            Movement = GetComponent<VehicleMovement>();
            Health = GetComponent<VehicleHealth>();
            Nitro = GetComponent<VehicleNitro>();
            Weapons = GetComponent<VehicleWeapons>();
            Crew = GetComponent<VehicleCrew>();
            Items = GetComponent<VehicleItems>();
        }

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            _lastPos = transform.position;
        }

        public override void OnNetworkDespawn() => All.Remove(this);

        void Update()
        {
            if (!IsSpawned) return;
            if (IsServer) { Velocity = Body.linearVelocity; return; }
            if (Time.deltaTime <= 0) return;
            var v = (transform.position - _lastPos) / Time.deltaTime;
            _lastPos = transform.position;
            if (v.sqrMagnitude < 150 * 150) Velocity = Vector3.Lerp(Velocity, v, 1 - Mathf.Exp(-10 * Time.deltaTime));
        }

        public static TeamVehicle OfTeam(int team)
        {
            foreach (var v in All) if (v.Team.Value == team) return v;
            return null;
        }

        public static TeamVehicle From(Collider c)
        {
            if (c.TryGetComponent(out HitZone z)) return z.Vehicle;
            return c.attachedRigidbody ? c.attachedRigidbody.GetComponent<TeamVehicle>() : null;
        }
    }
}