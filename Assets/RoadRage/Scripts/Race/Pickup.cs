using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Fixed spot, changing contents: teams can learn where to go but not exactly what they get.
    public class Pickup : NetworkBehaviour
    {
        public static readonly List<Pickup> All = new();

        [Tooltip("What this spot can offer (server only); one is picked each time it refills")]
        public PickupType[] Possible = { PickupType.Nitro };
        public GameObject[] Visuals = new GameObject[7];
        public Transform Spinner;

        public readonly NetworkVariable<PickupType> Type = new();
        public readonly NetworkVariable<bool> Available = new();

        float _respawnAt;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            Type.OnValueChanged += (_, _) => Refresh();
            Available.OnValueChanged += (_, _) => Refresh();
            if (IsServer) Refill();
            Refresh();
        }

        public override void OnNetworkDespawn() => All.Remove(this);

        public void Refill()
        {
            Type.Value = Possible[Random.Range(0, Possible.Length)];
            Available.Value = true;
        }

        void Refresh()
        {
            for (int i = 0; i < Visuals.Length; i++) Visuals[i].SetActive(Available.Value && i == (int)Type.Value);
        }

        void Update()
        {
            Spinner.SetLocalPositionAndRotation(Vector3.up * (1.35f + Mathf.Sin(Time.time * 2 + transform.position.x) * .14f), Quaternion.Euler(0, Time.time * 70, 0));
            if (IsSpawned && IsServer && !Available.Value && Time.time >= _respawnAt) Refill();
        }

        void OnTriggerEnter(Collider other)
        {
            if (!IsSpawned || !IsServer || !Available.Value || other.isTrigger) return;
            var v = TeamVehicle.From(other);
            if (!v || !v.CanAct) return;
            Available.Value = false;
            _respawnAt = Time.time + GameConfig.I.PickupRespawn * Random.Range(.8f, 1.3f);
            v.Items.Collect(Type.Value);
            MatchManager.I.PickupRpc(v.Team.Value, Type.Value, transform.position);
        }
    }
}