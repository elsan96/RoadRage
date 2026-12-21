using UnityEngine;

namespace RoadRage
{
    /// Music, wind, menu dressing, and the sandstorm of the Critical Race phase.
    public class Atmosphere : MonoBehaviour
    {
        public ParticleSystem Storm;
        public Light Sun;
        public GameObject[] MenuOnly;
        public Color StormFog = new(.62f, .40f, .24f);
        public float StormDensity = .0095f;

        AudioSource _music, _wind, _storm;
        Color _fog, _sunColor;
        float _density, _sun, _k;

        public static float MusicVolume
        {
            get => PlayerPrefs.GetFloat("rr.music", .5f);
            set => PlayerPrefs.SetFloat("rr.music", value);
        }

        void Awake()
        {
            _fog = RenderSettings.fogColor; _density = RenderSettings.fogDensity;
            DynamicGI.UpdateEnvironment();
            _sun = Sun.intensity; _sunColor = Sun.color;
            _music = Loop("MusicMenu"); _wind = Loop("WindLoop"); _storm = Loop("StormLoop");
            _wind.volume = .18f; _storm.volume = 0;
            AudioListener.volume = PlayerPrefs.GetFloat("rr.volume", .8f);
            MatchManager.PhaseChanged += OnPhase;
        }

        void OnDestroy() => MatchManager.PhaseChanged -= OnPhase;

        AudioSource Loop(string clip)
        {
            var a = gameObject.AddComponent<AudioSource>();
            a.clip = GameAssets.I.Clip(clip); a.loop = true; a.spatialBlend = 0; a.Play();
            return a;
        }

        void OnPhase(MatchPhase p)
        {
            bool menu = p < MatchPhase.Countdown;
            foreach (var g in MenuOnly) g.SetActive(menu);
            var want = GameAssets.I.Clip(p is MatchPhase.Racing or MatchPhase.CriticalRace or MatchPhase.Finished ? "MusicRace" : "MusicMenu");
            if (_music.clip != want) { _music.clip = want; _music.Play(); }
        }

        void Update()
        {
            var m = MatchManager.I;
            bool storm = m && m.IsSpawned && m.Phase.Value is MatchPhase.CriticalRace or MatchPhase.Finished;
            _k = Mathf.MoveTowards(_k, storm ? 1 : 0, Time.deltaTime / 9);
            RenderSettings.fogDensity = Mathf.Lerp(_density, StormDensity, _k);
            RenderSettings.fogColor = Color.Lerp(_fog, StormFog, _k);
            Sun.intensity = Mathf.Lerp(_sun, _sun * .55f, _k);
            Sun.color = Color.Lerp(_sunColor, StormFog, _k * .5f);
            _storm.volume = _k * .5f;
            _music.volume = MusicVolume * .55f;
            if (_k > .05f && !Storm.isEmitting) Storm.Play(); else if (_k <= .05f && Storm.isEmitting) Storm.Stop();
            var cam = Camera.main;
            if (cam) Storm.transform.position = cam.transform.position + Vector3.up * 3;
        }
    }
}