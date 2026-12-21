using UnityEngine;

namespace RoadRage
{
    [CreateAssetMenu(menuName = "ROAD RAGE/Weapon Spec")]
    public class WeaponSpec : ScriptableObject
    {
        public WeaponId Id;
        public string DisplayName;
        public SeatRole Seat;
        public float Damage = 10;
        [Tooltip("Multiplier against vehicle parts / against crew")]
        public float VehicleMultiplier = 1, CrewMultiplier = 1;
        public float FireInterval = .1f, Spread = 1, Range = 200, ReloadTime = 2;
        public int Pellets = 1, Magazine = 30, Reserve = 120;
        [Header("Overheat (0 = none)")]
        public float HeatPerShot;
        public float CoolPerSecond = 28;
        [Header("Projectile (0 = hitscan)")]
        public float ProjectileSpeed;
        public float SplashRadius;
        [Header("Feel")]
        public AudioClip Sound;
        public float Kick = .3f;
    }
}