using UnityEngine;
using UnityEngine.InputSystem;

namespace RoadRage
{
    /// Reads the local player's devices (Input System) and sends their seat's input to the server.
    [DefaultExecutionOrder(-300)]
    public class LocalInput : MonoBehaviour
    {
        public static Vector2 Look { get; private set; }
        public static bool Zoom { get; private set; }
        public static bool Blocked;
        public static InputAction Pause { get; private set; }

        InputActionMap _map;
        InputAction _move, _look, _lookPad, _fire, _zoom, _handbrake, _nitro, _reload, _revive, _swap, _w1, _w2, _emp, _mine, _reset;
        bool _second;
        float _nextSend, _empUntil, _mineUntil;

        void Awake()
        {
            _map = new InputActionMap("Seat");
            _move = _map.AddAction("Move", InputActionType.Value);
            _move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            _move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow").With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            _move.AddCompositeBinding("2DVector(mode=2)").With("Up", "<Gamepad>/rightTrigger").With("Down", "<Gamepad>/leftTrigger").With("Left", "<Gamepad>/leftStick/left").With("Right", "<Gamepad>/leftStick/right");
            _look = _map.AddAction("Look", InputActionType.PassThrough, "<Mouse>/delta");
            _lookPad = _map.AddAction("LookPad", InputActionType.Value, "<Gamepad>/rightStick");
            _fire = Button("Fire", "<Mouse>/leftButton", "<Gamepad>/rightShoulder");
            _zoom = Button("Zoom", "<Mouse>/rightButton", "<Gamepad>/leftShoulder");
            _handbrake = Button("Handbrake", "<Keyboard>/space", "<Gamepad>/buttonSouth");
            _nitro = Button("Nitro", "<Keyboard>/leftShift", "<Gamepad>/buttonEast");
            _reload = Button("Reload", "<Keyboard>/r", "<Gamepad>/buttonWest");
            _revive = Button("Revive", "<Keyboard>/f", "<Gamepad>/buttonNorth");
            _swap = Button("Swap", "<Keyboard>/tab", "<Gamepad>/dpad/up");
            _w1 = Button("Weapon1", "<Keyboard>/1", null); _w2 = Button("Weapon2", "<Keyboard>/2", null);
            _emp = Button("EMP", "<Keyboard>/q", "<Gamepad>/dpad/left");
            _mine = Button("Mine", "<Keyboard>/e", "<Gamepad>/dpad/right");
            _reset = Button("Reset", "<Keyboard>/backspace", "<Gamepad>/select");
            Pause = Button("Pause", "<Keyboard>/escape", "<Gamepad>/start");
            _map.Enable();
        }

        readonly bool _autopilot = ConnectionManager.Has("-autopilot");
        int _section;
        float _nextReport;

        /// Follows the road centre and fires ahead, using only what a client can see.
        void Autopilot(TeamVehicle v, ref SeatInput i)
        {
            foreach (var row in MatchManager.I.Standings) if (row.Team == v.Team.Value) _section = Mathf.Min(row.NextCheckpoint, RaceTrack.I.FinishIndex);
            var r = RaceTrack.I.NearestRoute(v.transform.position, _section, out int at);
            var l = v.transform.InverseTransformPoint(r.At(r.Distances[at] + 10 + v.ForwardSpeed * .6f));
            float angle = Mathf.Atan2(l.x, l.z) * Mathf.Rad2Deg;
            i.Steer = Mathf.Clamp(angle / 17, -1, 1);
            i.Throttle = v.ForwardSpeed > (Mathf.Abs(angle) > 12 ? 15 : 30) ? 0 : 1;
            i.AimPoint = v.transform.position + v.transform.forward * 80 + Vector3.up * 2;
            i.Set(SeatButtons.Fire, true);
            if (Time.unscaledTime < _nextReport) return;
            _nextReport = Time.unscaledTime + 5;
            Debug.Log($"[Client] team {v.Team.Value} {PlayerSession.Local.Role}, {MatchManager.I.RaceTime:0}s, checkpoint {_section}, {v.Velocity.magnitude * 3.6f:0} km/h, hull {v.Health.Hull.Value:0.00}, ammo {v.Weapons.Gunner.Value.Magazine}/{v.Weapons.Shooter.Value.Magazine}, {TeamVehicle.All.Count} vehicles");
        }

        InputAction Button(string id, string key, string pad)
        {
            var a = _map.AddAction(id, InputActionType.Button, key);
            if (pad != null) a.AddBinding(pad);
            return a;
        }

        void OnDestroy() => _map.Dispose();

        void Update()
        {
            var me = PlayerSession.Local;
            var match = MatchManager.I;
            bool inRace = me && RaceTrack.I && match && match.IsSpawned && match.Phase.Value is >= MatchPhase.Countdown and < MatchPhase.Results;
            bool active = inRace && !Blocked && Application.isFocused;
            var wantedLock = active ? CursorLockMode.Locked : CursorLockMode.None;
            if (Cursor.lockState != wantedLock) { Cursor.lockState = wantedLock; Cursor.visible = !active; }

            Look = active ? _look.ReadValue<Vector2>() + _lookPad.ReadValue<Vector2>() * (Time.deltaTime * 1500) : Vector2.zero;
            Zoom = active && _zoom.IsPressed();
            if (!inRace) { _second = false; return; }
            if (active)
            {
                if (_swap.WasPressedThisFrame()) _second = !_second;
                if (_w1.WasPressedThisFrame()) _second = false;
                if (_w2.WasPressedThisFrame()) _second = true;
                // Held briefly so a single lost packet cannot swallow the press
                if (_emp.WasPressedThisFrame()) _empUntil = Time.unscaledTime + .15f;
                if (_mine.WasPressedThisFrame()) _mineUntil = Time.unscaledTime + .15f;
            }
            if (Time.unscaledTime < _nextSend) return;
            _nextSend = Time.unscaledTime + 1 / 40f;

            var i = new SeatInput { AimPoint = SeatCameraRig.I.AimPoint };
            if (active)
            {
                var m = _move.ReadValue<Vector2>();
                i.Steer = Mathf.Clamp(m.x, -1, 1); i.Throttle = Mathf.Clamp(m.y, -1, 1);
                i.Set(SeatButtons.Fire, _fire.IsPressed());
                i.Set(SeatButtons.Handbrake, _handbrake.IsPressed());
                i.Set(SeatButtons.Nitro, _nitro.IsPressed());
                i.Set(SeatButtons.Reload, _reload.IsPressed());
                i.Set(SeatButtons.Revive, _revive.IsPressed());
                i.Set(SeatButtons.ResetVehicle, _reset.IsPressed());
                i.Set(SeatButtons.UseEmp, Time.unscaledTime < _empUntil);
                i.Set(SeatButtons.DropMine, Time.unscaledTime < _mineUntil);
            }
            i.Set(SeatButtons.SecondWeapon, _second);
            if (_autopilot && me.Vehicle) Autopilot(me.Vehicle, ref i);
            me.SubmitInputRpc(i);
        }
    }
}