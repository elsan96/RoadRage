using UnityEngine;

namespace RoadRage
{
    /// Everything about a vehicle that is only looks and sound, derived locally from replicated state.
    public class VehicleVisuals : MonoBehaviour
    {
        public Transform[] Wheels = new Transform[4];
        public Transform[] Crew = new Transform[3];
        public GameObject ShooterLegs, Armor;
        public ParticleSystem[] WheelDust = new ParticleSystem[2], NitroFlames;
        public ParticleSystem Smoke, Fire;
        public float SuspensionTravel = .3f;

        TeamVehicle _v;
        AudioSource _engine, _skid, _nitro;
        Vector3[] _wheelRest;
        Quaternion[] _crewRest;
        Vector3[] _crewPos;
        float[] _spin, _drop;
        float _steer, _rpm = .3f;
        Vector2 _turret, _shooter;
        bool _burnt;
        Material _paint;

        void Awake()
        {
            _v = GetComponent<TeamVehicle>();
            _wheelRest = new Vector3[4]; _spin = new float[4]; _drop = new float[4];
            for (int i = 0; i < 4; i++) _wheelRest[i] = Wheels[i].localPosition;
            _crewRest = new Quaternion[3]; _crewPos = new Vector3[3];
            for (int i = 0; i < 3; i++) { _crewRest[i] = Crew[i].localRotation; _crewPos[i] = Crew[i].localPosition; }
            _engine = Loop(_v.Spec.EngineLoop, 150, .5f);
            _skid = Loop(GameAssets.I.Clip("SkidLoop"), 80, 0);
            _nitro = Loop(GameAssets.I.Clip("NitroLoop"), 140, 0);
        }

        AudioSource Loop(AudioClip clip, float range, float volume)
        {
            var a = gameObject.AddComponent<AudioSource>();
            a.clip = clip; a.loop = true; a.spatialBlend = 1; a.volume = volume; a.dopplerLevel = .35f;
            a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 5; a.maxDistance = range;
            a.time = clip ? Random.value * clip.length * .9f : 0;
            a.Play();
            return a;
        }

        void Start()
        {
            int team = Mathf.Max(0, _v.Team.Value);
            if (MapInfo.I) foreach (var d in WheelDust) MapInfo.I.TintDust(d, .34f);
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = r.sharedMaterials; bool mine = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (!mats[i] || !mats[i].name.StartsWith("RR_Vehicle_")) continue;
                    if (!_paint) { _paint = new Material(mats[i]); _paint.SetColor("_BaseColor", Teams.Colors[team]); }
                    mats[i] = _paint; mine = true;
                }
                if (mine) r.sharedMaterials = mats;
            }
        }

        void OnDestroy() { if (_paint) Destroy(_paint); }

        void LateUpdate()
        {
            if (!_v.IsSpawned) return;
            float dt = Time.deltaTime;
            bool dead = _v.Health.IsDestroyed;
            if (dead && !_burnt) Burn();
            WheelsAndDust(dt, dead);
            Aim(dt);
            CrewPoses(dt);
            Sounds(dt, dead);

            var parts = _v.Health.Parts.Value;
            if (Armor.activeSelf != (parts.Armor > 0)) Armor.SetActive(parts.Armor > 0);
            Toggle(Smoke, dead || _v.Health.Burning.Value || parts.Engine == 0);
            Toggle(Fire, dead || _v.Health.IsCritical || _v.Health.Burning.Value);
            foreach (var f in NitroFlames) Toggle(f, _v.Nitro.Active.Value && !dead);
        }

        void WheelsAndDust(float dt, bool dead)
        {
            float speed = _v.ForwardSpeed;
            _steer = Mathf.Lerp(_steer, _v.Movement.SteerAngle.Value, 1 - Mathf.Exp(-14 * dt));
            bool ground = false;
            for (int i = 0; i < 4; i++)
            {
                float radius = _v.Movement.Wheels[i].radius;
                var rest = transform.TransformPoint(_wheelRest[i]);
                float drop = SuspensionTravel * .6f;
                if (Physics.Raycast(rest + transform.up * .5f, -transform.up, out var hit, .5f + radius + drop, Layers.Solid))
                {
                    drop = hit.distance - .5f - radius;
                    if (i > 1) ground = true;
                }
                _drop[i] = Mathf.Lerp(_drop[i], Mathf.Clamp(drop, -SuspensionTravel * .6f, SuspensionTravel * .6f), 1 - Mathf.Exp(-22 * dt));
                bool locked = i > 1 && _v.Movement.Braking.Value && _v.Movement.Drifting.Value;
                if (!locked) _spin[i] = (_spin[i] + speed / radius * Mathf.Rad2Deg * dt) % 360;
                bool flat = _v.Health.Broken(i < 2 ? VehiclePart.FrontTires : VehiclePart.RearTires);
                Wheels[i].SetLocalPositionAndRotation(_wheelRest[i] + Vector3.down * _drop[i],
                    Quaternion.Euler(0, i < 2 ? _steer : 0, flat ? (i % 2 == 0 ? 8 : -8) : 0) * Quaternion.Euler(_spin[i], 0, 0));
            }
            float k = ground && !dead ? Mathf.Clamp01((Mathf.Abs(speed) - 3) / 28) : 0;
            foreach (var d in WheelDust)
            {
                var e = d.emission;
                e.rateOverTimeMultiplier = k * (_v.Movement.Drifting.Value ? 60 : 26);
            }
        }

        void Aim(float dt)
        {
            var w = _v.Weapons;
            var turret = w.TurretAim.Value; var shooter = w.ShooterAim.Value;
            var me = PlayerSession.Local;
            float follow = 1 - Mathf.Exp(-16 * dt);
            // The local player's own weapon answers the mouse at once; the server still decides the hits
            if (me && me.Team.Value == _v.Team.Value && _v.CanAct && !_v.Items.EmpActive && _v.Crew.IsActive(me.Role))
            {
                if (me.Role == SeatRole.Gunner)
                {
                    var want = w.ClampTurret(w.LocalAngles(w.TurretGun, SeatCameraRig.I.AimPoint));
                    float step = _v.Spec.TurretSpeed * dt;
                    turret = _turret = new Vector2(Mathf.MoveTowards(_turret.x, want.x, step), Mathf.MoveTowards(_turret.y, want.y, step));
                }
                else if (me.Role == SeatRole.Shooter) shooter = w.LocalAngles(w.ShooterUpper, SeatCameraRig.I.AimPoint);
            }
            _turret = Vector2.Lerp(_turret, turret, follow);
            _shooter = new Vector2(Mathf.LerpAngle(_shooter.x, shooter.x, follow), Mathf.Lerp(_shooter.y, shooter.y, follow));
            w.TurretYaw.localRotation = Quaternion.Euler(0, _turret.x, 0);
            w.TurretGun.localRotation = Quaternion.Euler(-_turret.y, 0, 0);
            ShooterLegs.transform.localRotation = Quaternion.Euler(0, _shooter.x * .6f, 0);
        }

        void CrewPoses(float dt)
        {
            for (int i = 0; i < 3; i++)
            {
                bool up = _v.Crew.IsActive((SeatRole)i);
                var rot = _crewRest[i]; var pos = _crewPos[i];
                if (i == (int)SeatRole.Shooter) rot = Quaternion.Euler(up ? -_shooter.y * .6f : 0, _shooter.x, 0);
                if (!up)
                {
                    rot *= Quaternion.Euler(i == 0 ? 38 : 62, 0, i == 1 ? 24 : -20);
                    pos += Vector3.down * (i == 0 ? .05f : .28f);
                }
                float k = 1 - Mathf.Exp(-(up ? 18 : 7) * dt);
                Crew[i].SetLocalPositionAndRotation(Vector3.Lerp(Crew[i].localPosition, pos, k), Quaternion.Slerp(Crew[i].localRotation, rot, k));
            }
        }

        void Sounds(float dt, bool dead)
        {
            float speed = Mathf.Abs(_v.ForwardSpeed), top = _v.Spec.TopSpeed;
            // Four pretend gears give the loop a rise and fall
            float g = Mathf.Clamp01(speed / top) * 4;
            float want = speed < 1 ? .15f : .35f + .65f * (g - Mathf.Floor(Mathf.Min(g, 3.999f)));
            _rpm = Mathf.Lerp(_rpm, want, 1 - Mathf.Exp(-6 * dt));
            _engine.pitch = .55f + _rpm * .95f + (_v.Nitro.Active.Value ? .25f : 0);
            _engine.volume = dead ? 0 : .32f + _rpm * .3f;
            _skid.volume = Mathf.MoveTowards(_skid.volume, !dead && _v.Movement.Drifting.Value ? .35f : 0, dt * 2.5f);
            _nitro.volume = Mathf.MoveTowards(_nitro.volume, !dead && _v.Nitro.Active.Value ? .7f : 0, dt * 4);
        }

        void Burn()
        {
            _burnt = true;
            if (_paint) _paint.SetFloat("_Char", 1);
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                var m = r.sharedMaterials;
                for (int i = 0; i < m.Length; i++) if (m[i] != _paint) m[i] = GameAssets.I.Burnt;
                r.sharedMaterials = m;
            }
            foreach (var c in Crew) c.gameObject.SetActive(false);
            ShooterLegs.SetActive(false);
        }

        static void Toggle(ParticleSystem p, bool on)
        {
            if (on && !p.isEmitting) p.Play(true);
            else if (!on && p.isEmitting) p.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }
}