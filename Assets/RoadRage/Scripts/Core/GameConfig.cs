using UnityEngine;

namespace RoadRage
{
    /// Every balance number from the design document in one asset (Resources/GameConfig).
    [CreateAssetMenu(menuName = "ROAD RAGE/Game Config")]
    public class GameConfig : ScriptableObject
    {
        static GameConfig _i;
        public static GameConfig I => _i ? _i : _i = Resources.Load<GameConfig>("GameConfig");

        [Header("Match")]
        [Range(1, 8)] public int Teams = 8;
        public float PreparationTime = 12, CountdownTime = 5, FinishedTime = 6, ResultsTime = 25;
        [Tooltip("A disconnected player can take their seat back for this long.")]
        public float ReconnectWindow = 120;

        [Header("Crew: revive")]
        public float CrewHealth = 100;
        public float DownedDuration = 25, ReviveDuration = 5, ReviveRange = 2.5f;
        [Range(0, 1)] public float ReviveHealth = .3f;
        public int RevivesPerPlayer = 1;
        [Tooltip("Damage a downed player can still take before dying.")]
        public float DownedHealth = 45;
        [Tooltip("Share of throttle left when the driver is permanently dead.")]
        [Range(0, 1)] public float DeadDriverThrottle = .55f;

        [Header("Nitro")]
        public float NitroCapacity = 100;
        public float NitroPerSecond = 25, NitroCooldown = 3, NitroDriftGain = 16, NitroPickup = 60, NitroAcceleration = 9;

        [Header("Damage")]
        public float CriticalDuration = 3.5f;
        public float BrokenEngineSpeed = .6f, BrokenTurret = .4f;
        [Tooltip("Top speed left per shredded pair of tires. Damage never touches steering or grip.")]
        public float BrokenTiresSpeed = .92f;
        [Range(0, 1)] public float ArmorBoostResistance = .35f;
        [Tooltip("The machine catches fire below this share of its health, or when the fuel tank breaks.")]
        [Range(0, 1)] public float BurnBelow = .6f;
        [Tooltip("Share of full health lost every second while burning; twice that with a broken fuel tank.")]
        public float BurnPerSecond = .01f;
        public float ExplosionRadius = 11, ExplosionDamage = 190;
        public float RamMinSpeed = 7, RamDamagePerSpeed = 9;

        [Header("Pickups")]
        public float PickupRespawn = 16;
        public float RepairAmount = .35f, MedkitAmount = .5f, ArmorBoostTime = 12;
        public int MaxEmp = 2, MaxMines = 3;
        public float EmpRadius = 38, EmpTime = 4.5f, MineDamage = 210, MineRadius = 6;

        [Header("Bots")]
        [Range(0, 1)] public float BotSkill = .6f;
        public float BotAimError = 3.7f, BotRange = 105;

        [Header("Content")]
        public VehicleSpec[] Vehicles;
        public WeaponSpec[] Weapons;

        public WeaponSpec Weapon(WeaponId id) => Weapons[(int)id];
        public VehicleSpec Vehicle(VehicleClass c) => Vehicles[(int)c];
    }
}