using Unity.Cinemachine;
using UnityEngine;

namespace RoadRage
{
    /// Third-person camera for whichever seat the local player has. Runs before the Cinemachine brain.
    [DefaultExecutionOrder(-200)]
    public class SeatCameraRig : MonoBehaviour
    {
        public static SeatCameraRig I { get; private set; }

        public CinemachineCamera View;
        public CinemachineThirdPersonFollow Follow;
        public Transform Pivot;

        /// World point under the crosshair.
        public Vector3 AimPoint { get; private set; }
        public TeamVehicle Watched { get; private set; }
        public bool Spectating { get; private set; }

        public static float Sensitivity
        {
            get => PlayerPrefs.GetFloat("rr.sens", 1);
            set => PlayerPrefs.SetFloat("rr.sens", value);
        }

        float _yaw, _pitch = 12, _fov = 60, _dist = 7, _idle, _kick, _nextSpectate;
        bool _wasDriver;

        void Awake() => I = this;
        void OnDestroy() { if (I == this) I = null; }

        public void Kick(float amount) => _kick = Mathf.Min(_kick + amount, 3);

        /// Point the view along the vehicle, for example when a race begins.
        public void Align(TeamVehicle v) { _yaw = v.transform.eulerAngles.y; _pitch = 8; }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            var match = MatchManager.I;
            var me = PlayerSession.Local;
            bool racing = match && match.IsSpawned && match.Phase.Value >= MatchPhase.Countdown;
            var mine = racing && me ? me.Vehicle : null;
            Spectating = racing && (!mine || mine.Health.IsDestroyed || me.Seat.Value >= 0 && mine.Crew.Get(me.Role).State == CrewState.Dead);

            if (!racing) { Watched = null; Menu(dt); return; }
            if (!Spectating) Watched = mine;
            else if (mine && !mine.Health.IsDestroyed) Watched = mine;
            else if (!Watched || Watched.Health.IsDestroyed && Time.time > _nextSpectate) { Watched = Leader(); _nextSpectate = Time.time + 3; }
            if (!Watched) { Menu(dt); return; }

            var look = Spectating ? Vector2.zero : LocalInput.Look * (.075f * Sensitivity * (LocalInput.Zoom ? .5f : 1));
            _yaw += look.x; _pitch -= look.y;
            _idle = look.sqrMagnitude > .001f ? 0 : _idle + dt;
            var role = me && !Spectating ? me.Role : SeatRole.Driver;
            if (role == SeatRole.Driver) Driver(dt); else Gunner(role, dt);

            _kick = Mathf.MoveTowards(_kick, 0, dt * 9);
            View.Lens.FieldOfView = _fov;
            Follow.CameraDistance = _dist;
            UpdateAim();
        }

        void Driver(float dt)
        {
            var t = Watched.transform;
            float speed = Watched.Velocity.magnitude;
            var heading = speed > 5 && Watched.ForwardSpeed > 0 ? Vector3.Slerp(t.forward, Watched.Velocity.normalized, .45f) : t.forward;
            float yaw = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
            // The mouse looks around freely; the view settles behind the car again
            float pull = _idle > .9f || Spectating ? 4.2f : .35f;
            _yaw = Mathf.LerpAngle(_yaw, yaw, 1 - Mathf.Exp(-pull * dt));
            float slope = Mathf.Asin(Mathf.Clamp(t.forward.y, -1, 1)) * Mathf.Rad2Deg;
            _pitch = Mathf.Lerp(Mathf.Clamp(_pitch, -15, 55), 9 - slope * .6f, 1 - Mathf.Exp(-pull * .8f * dt));
            Pivot.SetPositionAndRotation(t.position + Vector3.up * 1.7f, Quaternion.Euler(_pitch, _yaw, 0));
            bool nitro = Watched.Nitro.Active.Value;
            _fov = Mathf.Lerp(_fov, 58 + Mathf.Clamp01(speed / 50) * 12 + (nitro ? 9 : 0), 1 - Mathf.Exp(-4 * dt));
            _dist = Mathf.Lerp(_dist, (Watched.Spec.Class == VehicleClass.Juggernaut ? 8.6f : 7.2f) + (nitro ? .9f : 0), 1 - Mathf.Exp(-4 * dt));
            Follow.ShoulderOffset = Vector3.Lerp(Follow.ShoulderOffset, new Vector3(0, .35f, 0), 1 - Mathf.Exp(-6 * dt));
        }

        void Gunner(SeatRole role, float dt)
        {
            _pitch = Mathf.Clamp(_pitch, -34, 40);
            var anchor = Watched.SeatAnchors[(int)role].position + Vector3.up * (role == SeatRole.Gunner ? .75f : 1.45f);
            Pivot.SetPositionAndRotation(anchor, Quaternion.Euler(_pitch - _kick * .5f, _yaw, 0));
            bool zoom = LocalInput.Zoom;
            bool sniper = role == SeatRole.Shooter && Watched.Weapons.Shooter.Value.Weapon == WeaponId.SniperRifle;
            _fov = Mathf.Lerp(_fov, zoom ? sniper ? 16 : 36 : 62, 1 - Mathf.Exp(-12 * dt));
            _dist = Mathf.Lerp(_dist, zoom ? 1.7f : role == SeatRole.Gunner ? 3.9f : 3.1f, 1 - Mathf.Exp(-10 * dt));
            Follow.ShoulderOffset = Vector3.Lerp(Follow.ShoulderOffset, new Vector3(.75f, .32f, 0), 1 - Mathf.Exp(-6 * dt));
        }

        void Menu(float dt)
        {
            _yaw += dt * 5;
            if (!MapInfo.I) return;
            Pivot.SetPositionAndRotation(MapInfo.I.Showroom.position + Vector3.up * 1.1f, Quaternion.Euler(7, _yaw, 0));
            Follow.ShoulderOffset = Vector3.zero;
            View.Lens.FieldOfView = _fov = 48;
            Follow.CameraDistance = _dist = 9.5f;
            _kick = 0;
        }

        static TeamVehicle Leader()
        {
            TeamVehicle best = null; int place = 99;
            foreach (var r in MatchManager.I.Standings)
                if (!r.Eliminated && r.Place < place && TeamVehicle.OfTeam(r.Team) is { } v) { best = v; place = r.Place; }
            return best;
        }

        void UpdateAim()
        {
            var cam = Camera.main;
            if (!cam) return;
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            // Start past our own vehicle so nothing between camera and seat catches the aim
            float skip = Vector3.Distance(cam.transform.position, Pivot.position) + .5f;
            AimPoint = Watched.Weapons.Trace(ray.GetPoint(skip), ray.direction, 400, out var hit) ? hit.point : ray.GetPoint(400);
        }
    }
}