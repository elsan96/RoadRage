using UnityEngine;

namespace RoadRage
{
    /// Music, wind, menu dressing, and the sandstorm of the Critical Race phase.
    public class Atmosphere : MonoBehaviour
    {
        public ParticleSystem Storm;

        AudioSource _music, _wind, _storm;
        MapInfo _map;
        Material _sky; Color _tint;
        Color _sunColor;
        float _sun, _k;
        bool _menu = true;

        public static float MusicVolume
        {
            get => PlayerPrefs.GetFloat("rr.music", .5f);
            set => PlayerPrefs.SetFloat("rr.music", value);
        }

        void Awake()
        {
            _music = Loop("MusicMenu"); _wind = Loop("WindLoop"); _storm = Loop("StormLoop");
            _wind.volume = .18f; _storm.volume = 0;
            AudioListener.volume = PlayerPrefs.GetFloat("rr.volume", .8f);
            MatchManager.PhaseChanged += OnPhase;
        }

        void OnDestroy() { MatchManager.PhaseChanged -= OnPhase; if (_sky) Destroy(_sky); }

        AudioSource Loop(string clip)
        {
            var a = gameObject.AddComponent<AudioSource>();
            a.clip = GameAssets.I.Clip(clip); a.loop = true; a.spatialBlend = 0; a.Play();
            return a;
        }

        void OnPhase(MatchPhase p)
        {
            _menu = p < MatchPhase.Countdown;
            if (MapInfo.I) MapInfo.I.Showroom.gameObject.SetActive(_menu);
            var want = GameAssets.I.Clip(p is MatchPhase.Racing or MatchPhase.CriticalRace or MatchPhase.Finished ? "MusicRace" : "MusicMenu");
            if (_music.clip != want) { _music.clip = want; _music.Play(); }
        }

        void Update()
        {
            _music.volume = MusicVolume * .55f;
            if (_map != MapInfo.I)
            {
                _map = MapInfo.I; _k = 0;
                if (_map)
                {
                    if (_sky) Destroy(_sky);
                    RenderSettings.skybox = _sky = new Material(_map.Sky); _tint = _sky.GetColor("_Tint");
                    _sun = _map.Sun.intensity; _sunColor = _map.Sun.color;
                    _map.Showroom.gameObject.SetActive(_menu);
                    foreach (var ps in Storm.GetComponentsInChildren<ParticleSystem>()) { var main = ps.main; main.startColor = _map.StormTint; }
                }
            }
            if (!_map) return;
            var m = MatchManager.I;
            bool storm = m && m.IsSpawned && m.Phase.Value is MatchPhase.CriticalRace or MatchPhase.Finished;
            _k = Mathf.MoveTowards(_k, storm ? 1 : 0, Time.deltaTime / 9);
            RenderSettings.fogDensity = Mathf.Lerp(_map.FogDensity, _map.StormDensity, _k);
            RenderSettings.fogColor = Color.Lerp(_map.Fog, _map.StormFog, _k);
            // the storm climbs up the sky as well
            var haze = RenderSettings.fogColor.linear; haze.a = Mathf.Lerp(.9f, 1, _k);
            _sky.SetColor("_Haze", haze); _sky.SetColor("_Tint", _tint * Mathf.Lerp(1, .45f, _k)); _sky.SetFloat("_HazeHeight", Mathf.Lerp(.16f, .6f, _k));
            _map.Sun.intensity = Mathf.Lerp(_sun, _sun * .55f, _k);
            _map.Sun.color = Color.Lerp(_sunColor, _map.StormFog, _k * .5f);
            _storm.volume = _k * .5f;
            if (_k > .05f && !Storm.isEmitting) Storm.Play(); else if (_k <= .05f && Storm.isEmitting) Storm.Stop();
            var cam = Camera.main;
            if (cam) Storm.transform.position = cam.transform.position + Vector3.up * 3;
        }
    }
}