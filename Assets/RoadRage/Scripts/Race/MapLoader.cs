using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoadRage
{
    /// Keeps exactly one map loaded beside the Main scene. Every machine loads maps for itself;
    /// the server only says which one (MatchManager.Map).
    public class MapLoader : MonoBehaviour
    {
        public static MapLoader I { get; private set; }

        /// Map whose scene is up, or -1 while loading.
        public int Loaded { get; private set; } = -1;
        public bool Ready => Loaded >= 0 && Loaded == _wanted;

        int _wanted = -1;
        bool _busy;
        Scene _scene;

        public static int Preferred
        {
            get => MapCatalog.Wrap(PlayerPrefs.GetInt("rr.map", 0));
            set => PlayerPrefs.SetInt("rr.map", MapCatalog.Wrap(value));
        }

        void Awake() => I = this;
        void OnDestroy() { if (I == this) I = null; }
        void Start() { if (_wanted < 0) Load(Preferred); }

        public void Load(int map)
        {
            _wanted = MapCatalog.Wrap(map);
            if (!_busy && Loaded != _wanted) StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            _busy = true;
            while (Loaded != _wanted)
            {
                int target = _wanted;
                Loaded = -1;
                if (_scene.isLoaded) yield return SceneManager.UnloadSceneAsync(_scene, UnloadSceneOptions.UnloadAllEmbeddedSceneObjects);
                string name = MapCatalog.Get(target).Scene;
                yield return SceneManager.LoadSceneAsync(name, LoadSceneMode.Additive);
                _scene = SceneManager.GetSceneByName(name);
                yield return Resources.UnloadUnusedAssets();
                Loaded = target;
                Debug.Log($"[Map] {MapCatalog.Get(target).Title}");
            }
            _busy = false;
        }
    }
}