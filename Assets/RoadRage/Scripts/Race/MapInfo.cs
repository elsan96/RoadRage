using UnityEngine;
using UnityEngine.Rendering;

namespace RoadRage
{
    /// The look of one map. Maps load next to the Main scene, so lighting is applied from here.
    public class MapInfo : MonoBehaviour
    {
        public static MapInfo I { get; private set; }

        public Light Sun;
        public Transform Showroom;
        public Material Sky;
        public Color AmbientSky, AmbientEquator, AmbientGround, Fog;
        public float FogDensity = .0012f;
        [Header("Final section weather")]
        public string StormName = "SANDSTORM";
        public Color StormFog = new(.62f, .40f, .24f), StormTint = new(.80f, .58f, .38f);
        public float StormDensity = .0095f;
        [Header("Dust behind the wheels")]
        public Color Dust = new(.76f, .57f, .40f);

        void Awake() { I = this; Apply(); }

        public void Apply()
        {
            RenderSettings.skybox = Sky; RenderSettings.sun = Sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = AmbientSky; RenderSettings.ambientEquatorColor = AmbientEquator; RenderSettings.ambientGroundColor = AmbientGround;
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared; RenderSettings.fogColor = Fog; RenderSettings.fogDensity = FogDensity;
            // everything shiny mirrors this sky
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox; RenderSettings.defaultReflectionResolution = 256; RenderSettings.reflectionIntensity = 1;
            DynamicGI.UpdateEnvironment();
        }

        void OnDestroy() { if (I == this) I = null; }

        public void TintDust(ParticleSystem ps, float alpha)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Dust, 0), new GradientColorKey(Dust, 1) }, new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(alpha, .08f), new GradientAlphaKey(0, 1) });
            var c = ps.colorOverLifetime; c.color = g;
        }
    }
}