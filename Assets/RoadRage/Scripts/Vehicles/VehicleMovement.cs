using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    /// Server-side driving on Unity's WheelColliders: engine, brakes, steering, drift, air control and recovery.
    public class VehicleMovement : NetworkBehaviour
    {
        [Tooltip("Front left, front right, rear left, rear right")]
        public WheelCollider[] Wheels = new WheelCollider[4];

        public readonly NetworkVariable<float> SteerAngle = new();
        public readonly NetworkVariable<bool> Drifting = new();
        public readonly NetworkVariable<bool> Braking = new();

        public int GroundedWheels { get; private set; }
        public float DistanceToTrack { get; private set; }

        TeamVehicle _v;
        float _steer, _flipped, _resetHeld, _nextTrackCheck, _lastReset = -10;
        bool _drifting;

        void Awake() => _v = GetComponent<TeamVehicle>();

        public override void OnNetworkSpawn()
        {
            foreach (var w in Wheels) w.enabled = IsServer;
            if (!IsServer) return;
            var s = _v.Spec;
            _v.Body.mass = s.Mass;
            _v.Body.centerOfMass = new Vector3(0, Wheels[0].radius * .62f, .06f);
            foreach (var w in Wheels) w.ConfigureVehicleSubsteps(6, 14, 18);
        }

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            var body = _v.Body;
            var spec = _v.Spec;
            var cfg = GameConfig.I;
            var health = _v.Health;

            if (health.IsDestroyed) { Coast(3000); return; }
            if (!MatchManager.I || !MatchManager.I.RaceIsLive) { Coast(spec.BrakeForce); return; }

            var input = _v.Crew.InputFor(SeatRole.Driver);
            float speed = Vector3.Dot(body.linearVelocity, transform.forward);
            float abs = Mathf.Abs(speed);

            GroundedWheels = 0;
            foreach (var w in Wheels) if (w.isGrounded) GroundedWheels++;
            if (Time.time > _nextTrackCheck)
            {
                _nextTrackCheck = Time.time + .25f;
                DistanceToTrack = RaceTrack.I ? RaceTrack.I.DistanceToTrack(transform.position) : 0;
            }

            // Steering narrows with speed. Damage costs speed, never steering or grip.
            float maxAngle = Mathf.Lerp(spec.SteerAngle, spec.SteerAngleAtSpeed, Mathf.InverseLerp(4, spec.TopSpeed * .8f, abs));
            bool handbrake = input.Has(SeatButtons.Handbrake);
            if (handbrake) maxAngle = Mathf.Min(maxAngle * 1.8f, spec.SteerAngle);
            _steer = Mathf.MoveTowards(_steer, Mathf.Clamp(input.Steer, -1, 1) * maxAngle, 95 * Time.fixedDeltaTime);
            Wheels[0].steerAngle = Wheels[1].steerAngle = _steer;
            if (Mathf.Abs(SteerAngle.Value - _steer) > .7f) SteerAngle.Value = _steer;

            // Engine
            float engine = health.Broken(VehiclePart.Engine) ? cfg.BrokenEngineSpeed : 1;
            float tires = (health.Broken(VehiclePart.FrontTires) ? cfg.BrokenTiresSpeed : 1) * (health.Broken(VehiclePart.RearTires) ? cfg.BrokenTiresSpeed : 1);
            if (_v.Items.EmpActive) engine *= .55f;
            if (health.IsCritical) engine *= .3f;
            bool nitro = _v.Nitro.Active.Value;
            float top = spec.TopSpeed * engine * tires * (nitro ? 1.28f : 1);
            float throttle = Mathf.Clamp(input.Throttle, -1, 1);
            bool wantsReverse = throttle < 0 && speed < 1.5f;
            bool brake = throttle < 0 && !wantsReverse || throttle > 0 && speed < -1.5f;
            float limit = wantsReverse ? 11 : top;
            float torque = brake ? 0 : throttle * spec.EngineTorque * engine * Mathf.Clamp01(1.08f - Mathf.Pow(abs / limit, 3));
            for (int i = 0; i < 4; i++)
            {
                bool rear = i > 1;
                var w = Wheels[i];
                w.motorTorque = torque * (rear ? .32f : .18f);
                w.brakeTorque = brake ? spec.BrakeForce * Mathf.Abs(throttle) * (rear ? .4f : .6f) : 0;
                if (handbrake && rear) w.brakeTorque = spec.BrakeForce * .55f;
                if (throttle == 0 && !handbrake) w.brakeTorque = 90;
                float grip = spec.Grip;
                if (rear && handbrake) grip = spec.DriftGrip;
                else if (rear && _drifting) grip = Mathf.Lerp(spec.DriftGrip, spec.Grip, .45f);
                SetGrip(w, grip);
            }
            if (Braking.Value != (brake || handbrake)) Braking.Value = brake || handbrake;

            if (nitro && GroundedWheels > 0 && speed < top) body.AddForce(transform.forward * cfg.NitroAcceleration, ForceMode.Acceleration);
            if (GroundedWheels > 1)
            {
                body.AddForce(-transform.up * (spec.Downforce * abs));
                // Soft sand off the racing line
                float sand = Mathf.InverseLerp(12, 40, DistanceToTrack);
                body.AddForce(-body.linearVelocity * (sand * .16f), ForceMode.Acceleration);
                AntiRoll(0, 1); AntiRoll(2, 3);
            }
            else if (GroundedWheels == 0)
            {
                var air = transform.right * (throttle * .5f) + transform.up * (input.Steer * .6f) - transform.forward * (input.Steer * .5f);
                body.AddTorque(air * spec.AirControl, ForceMode.Acceleration);
                // Self-righting nudge so jumps are landable
                body.AddTorque(Vector3.Cross(transform.up, Vector3.up) * 2.4f - body.angularVelocity * .5f, ForceMode.Acceleration);
            }

            var flat = Vector3.ProjectOnPlane(body.linearVelocity, transform.up);
            bool drift = GroundedWheels > 2 && speed > 9 && Vector3.Angle(flat, transform.forward) > 13;
            if (Drifting.Value != drift) Drifting.Value = drift;
            // Only a drift the driver starts keeps the tail loose; a hit or a hard turn does not
            _drifting = drift && (_drifting || handbrake);

            Recover(input, abs);
        }

        void Coast(float brake)
        {
            foreach (var w in Wheels) { w.motorTorque = 0; w.brakeTorque = brake; }
        }

        static void SetGrip(WheelCollider w, float grip)
        {
            var f = w.sidewaysFriction;
            f.stiffness = Mathf.MoveTowards(f.stiffness, grip, 7 * Time.fixedDeltaTime);
            w.sidewaysFriction = f;
        }

        void AntiRoll(int l, int r)
        {
            float a = Travel(Wheels[l]), b = Travel(Wheels[r]);
            float force = (a - b) * _v.Spec.Mass * 7;
            if (Wheels[l].isGrounded) _v.Body.AddForceAtPosition(Wheels[l].transform.up * -force, Wheels[l].transform.position);
            if (Wheels[r].isGrounded) _v.Body.AddForceAtPosition(Wheels[r].transform.up * force, Wheels[r].transform.position);
        }

        static float Travel(WheelCollider w) =>
            w.GetGroundHit(out var hit) ? (-w.transform.InverseTransformPoint(hit.point).y - w.radius) / w.suspensionDistance : 1;

        void Recover(in SeatInput input, float speed)
        {
            _flipped = transform.up.y < .35f && speed < 4 ? _flipped + Time.fixedDeltaTime : 0;
            _resetHeld = input.Has(SeatButtons.ResetVehicle) ? _resetHeld + Time.fixedDeltaTime : 0;
            bool lost = DistanceToTrack > 260 || transform.position.y < -20;
            if ((_flipped > 2.5f || _resetHeld > 1.2f || lost) && Time.time > _lastReset + 5) ResetToTrack();
        }

        /// Puts the vehicle back on the nearest road of its current section. Never moves it forward.
        public void ResetToTrack()
        {
            _lastReset = Time.time; _flipped = _resetHeld = 0;
            if (!RaceTrack.I) return;
            RaceTrack.I.RecoveryPose(transform.position, _v.NextCheckpoint, out var pos, out var rot);
            Teleport(pos + Vector3.up * .6f, rot);
        }

        public void Teleport(Vector3 pos, Quaternion rot)
        {
            _v.Body.linearVelocity = _v.Body.angularVelocity = Vector3.zero;
            _v.Body.position = pos; _v.Body.rotation = rot;
            GetComponent<Unity.Netcode.Components.NetworkTransform>().Teleport(pos, rot, transform.localScale);
        }
    }
}