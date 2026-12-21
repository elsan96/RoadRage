using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace RoadRage
{
    /// Pooled particles, tracers, one-shot sounds and camera shake. Presentation only, never replicated.
    public class Fx : MonoBehaviour
    {
        static Fx _i;

        [SerializeField] CinemachineImpulseSource impulse;

        class Tracer { public LineRenderer Line; public float Until; }

        readonly Dictionary<FxId, List<ParticleSystem>> _pool = new();
        readonly List<Tracer> _tracers = new();
        readonly List<AudioSource> _voices = new();
        int _nextVoice;

        void Awake()
        {
            _i = this;
            for (int i = 0; i < 40; i++)
            {
                var a = new GameObject("Voice").AddComponent<AudioSource>();
                a.transform.SetParent(transform);
                a.playOnAwake = false; a.rolloffMode = AudioRolloffMode.Linear; a.dopplerLevel = 0;
                _voices.Add(a);
            }
        }

        void OnDestroy() { if (_i == this) _i = null; }

        void Update()
        {
            foreach (var t in _tracers) if (t.Line.enabled && Time.time > t.Until) t.Line.enabled = false;
        }

        public static ParticleSystem Play(FxId id, Vector3 pos, float scale = 1, Quaternion? rot = null)
        {
            if (!_i) return null;
            if (!_i._pool.TryGetValue(id, out var list)) _i._pool[id] = list = new List<ParticleSystem>();
            ParticleSystem ps = null;
            foreach (var p in list) if (!p.IsAlive(true)) { ps = p; break; }
            if (!ps)
            {
                if (list.Count > 60) ps = list[Random.Range(0, list.Count)];
                else list.Add(ps = Instantiate(GameAssets.I.Effects[(int)id], _i.transform));
            }
            ps.transform.SetPositionAndRotation(pos, rot ?? Quaternion.identity);
            ps.transform.localScale = Vector3.one * scale;
            ps.Clear(true); ps.Play(true);
            return ps;
        }

        public static void Sound(string clip, Vector3 pos, float volume = 1, float range = 160) => Sound(GameAssets.I.Clip(clip), pos, volume, range);

        public static void Sound(AudioClip clip, Vector3 pos, float volume = 1, float range = 160)
        {
            if (!_i || !clip) return;
            var cam = Camera.main;
            if (cam && (cam.transform.position - pos).sqrMagnitude > range * range) return;
            var a = _i.Voice();
            a.transform.position = pos;
            a.spatialBlend = 1; a.minDistance = 8; a.maxDistance = range;
            a.pitch = Random.Range(.93f, 1.07f); a.volume = volume; a.clip = clip; a.Play();
        }

        public static void Sound2D(string clip, float volume = 1, float pitch = 1)
        {
            if (!_i) return;
            var a = _i.Voice();
            a.spatialBlend = 0; a.pitch = pitch; a.volume = volume; a.clip = GameAssets.I.Clip(clip); a.Play();
        }

        AudioSource Voice()
        {
            for (int k = 0; k < _voices.Count; k++)
            {
                _nextVoice = (_nextVoice + 1) % _voices.Count;
                if (!_voices[_nextVoice].isPlaying) break;
            }
            return _voices[_nextVoice];
        }

        public static void Shake(Vector3 pos, float force)
        {
            if (_i && _i.impulse) _i.impulse.GenerateImpulseAt(pos, Random.onUnitSphere * force);
        }

        /// Muzzle flash, tracer, impact and sound for one bullet (or the launch of a rocket).
        public static void Shot(Transform muzzle, Vector3 end, WeaponSpec spec, byte hitKind)
        {
            if (!_i) return;
            var from = muzzle.position;
            var dir = end - from;
            Play(FxId.Muzzle, from, spec.Seat == SeatRole.Gunner ? 1.25f : .8f, dir.sqrMagnitude > .01f ? Quaternion.LookRotation(dir) : muzzle.rotation);
            Sound(spec.Sound, from, .75f, 230);
            if (spec.ProjectileSpeed > 0) return;
            if (hitKind > 0) Play(hitKind == 2 ? FxId.ImpactMetal : FxId.ImpactDust, end, 1, Quaternion.LookRotation(-dir));
            if (hitKind == 2) Sound("HitMetal", end, .5f, 90);
            _i.AddTracer(from, end);
        }

        void AddTracer(Vector3 a, Vector3 b)
        {
            Tracer t = null;
            foreach (var x in _tracers) if (!x.Line.enabled) { t = x; break; }
            if (t == null)
            {
                if (_tracers.Count >= 80) return;
                var l = new GameObject("Tracer").AddComponent<LineRenderer>();
                l.transform.SetParent(transform);
                l.sharedMaterial = GameAssets.I.Tracer; l.positionCount = 2;
                l.startWidth = .015f; l.endWidth = .07f;
                l.startColor = new Color(1, .55f, .2f, 0); l.endColor = new Color(1, .8f, .45f, .9f);
                l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _tracers.Add(t = new Tracer { Line = l });
            }
            var d = b - a;
            float len = d.magnitude, seg = Mathf.Min(len, 26);
            float s = Random.Range(0, Mathf.Max(0, len - seg));
            t.Line.SetPosition(0, a + d.normalized * s); t.Line.SetPosition(1, a + d.normalized * (s + seg));
            t.Line.enabled = true; t.Until = Time.time + .045f;
        }
    }
}