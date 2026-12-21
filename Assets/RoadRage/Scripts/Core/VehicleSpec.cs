using UnityEngine;

namespace RoadRage
{
    [CreateAssetMenu(menuName = "ROAD RAGE/Vehicle Spec")]
    public class VehicleSpec : ScriptableObject
    {
        public VehicleClass Class;
        public string Description;
        public GameObject Prefab, ShowcasePrefab;

        [Header("Handling")]
        public float Mass = 1500;
        public float EngineTorque = 5200, TopSpeed = 45, BrakeForce = 5200, SteerAngle = 32, SteerAngleAtSpeed = 9;
        public float Grip = 2.1f, DriftGrip = .75f, Downforce = 28, AirControl = 2.2f;

        [Header("Health")]
        public float Health = 1000;
        [Range(0, .8f)] public float ArmorResistance = .3f;
        [Tooltip("Engine, front tires, rear tires, turret, armor, fuel tank")]
        public float[] PartHealth = { 320, 200, 200, 260, 450, 240 };

        [Header("Turret")]
        public float TurretYawLimit = 125;
        public float TurretSpeed = 170;

        [Header("Sound")]
        public AudioClip EngineLoop;
    }
}