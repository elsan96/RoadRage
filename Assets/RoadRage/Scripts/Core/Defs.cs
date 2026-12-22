using System;
using Unity.Netcode;
using UnityEngine;

namespace RoadRage
{
    public enum SeatRole : byte { Driver, Gunner, Shooter }
    public enum CrewState : byte { Active, Downed, Reviving, Dead, Eliminated }
    public enum VehicleClass : byte { Scout, Warrior, Juggernaut }
    public enum PickupType : byte { Nitro, Repair, Ammo, Armor, EMP, Mine, Medkit }
    public enum WeaponId : byte { MachineGun, RocketLauncher, AssaultRifle, Shotgun, SniperRifle }
    public enum RouteKind : byte { Highway, Canyon, Industrial, Settlement, Shortcut }
    public enum MatchPhase : byte { Lobby, Preparation, Countdown, Racing, CriticalRace, Finished, Results }

    /// The first six have their own health; the last three are the people on board.
    public enum VehiclePart : byte { Engine, FrontTires, RearTires, Turret, Armor, FuelTank, Driver, Gunner, Shooter }

    [Flags]
    public enum SeatButtons : ushort
    {
        None = 0, Fire = 1, Handbrake = 2, Nitro = 4, Reload = 8, Revive = 16,
        SecondWeapon = 32, UseEmp = 64, DropMine = 128, ResetVehicle = 256
    }

    /// What one seat asks for. The server decides what actually happens.
    public struct SeatInput : INetworkSerializable
    {
        public float Steer, Throttle;
        public Vector3 AimPoint;
        public SeatButtons Buttons;

        public readonly bool Has(SeatButtons b) => (Buttons & b) != 0;
        public void Set(SeatButtons b, bool on) => Buttons = on ? Buttons | b : Buttons & ~b;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Steer);
            s.SerializeValue(ref Throttle);
            s.SerializeValue(ref AimPoint);
            s.SerializeValue(ref Buttons);
        }
    }

    public struct CrewNet : INetworkSerializeByMemcpy, IEquatable<CrewNet>
    {
        public byte Health, RevivesUsed, ReviveProgress;
        public CrewState State;
        public float BleedOutAt;

        public bool Equals(CrewNet o) => Health == o.Health && RevivesUsed == o.RevivesUsed && ReviveProgress == o.ReviveProgress
                                         && State == o.State && BleedOutAt.Equals(o.BleedOutAt);
    }

    public struct WeaponNet : INetworkSerializeByMemcpy, IEquatable<WeaponNet>
    {
        public WeaponId Weapon;
        public short Magazine, Reserve;
        public byte Heat;
        public bool Reloading, Overheated;

        public bool Equals(WeaponNet o) => Weapon == o.Weapon && Magazine == o.Magazine && Reserve == o.Reserve && Heat == o.Heat
                                           && Reloading == o.Reloading && Overheated == o.Overheated;
    }

    public struct TeamNet : INetworkSerializeByMemcpy, IEquatable<TeamNet>
    {
        public byte Team, NextCheckpoint, Place, Kills;
        public VehicleClass Class;
        public bool Eliminated, Finished;
        public float Progress;
        public ulong VehicleId;

        public bool Equals(TeamNet o) => Team == o.Team && NextCheckpoint == o.NextCheckpoint && Place == o.Place && Kills == o.Kills
                                         && Class == o.Class && Eliminated == o.Eliminated && Finished == o.Finished
                                         && Progress.Equals(o.Progress) && VehicleId == o.VehicleId;
    }

    public static class Layers
    {
        public const int Vehicle = 8, HitZone = 9;
        public static readonly int Solid = LayerMask.GetMask("Default");
        public static readonly int Shootable = Solid | 1 << HitZone;
        public static readonly int VehicleMask = 1 << Vehicle;
    }

    public static class Teams
    {
        public static readonly string[] Names =
        {
            "RUST KINGS", "SAND VIPERS", "IRON HOUNDS", "BONE CREW", "BLACK ROTORS", "DUST DEVILS", "SCRAP SAINTS", "NIGHT CROWS"
        };

        public static readonly Color[] Colors =
        {
            Hex(0xD9541E), Hex(0x6E8F3A), Hex(0x3F7FA6), Hex(0xD8C79A), Hex(0x4A4A52), Hex(0xD9A021), Hex(0x8E2F2B), Hex(0x6B4A8C)
        };

        public static string Hud(int team, string text) => $"<color=#{ColorUtility.ToHtmlStringRGB(Color.Lerp(Colors[team], Color.white, Mathf.Lerp(.62f, .25f, (Colors[team].maxColorComponent - .3f) / .5f)))}>{text}</color>";

        static Color Hex(int v) => new((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f);
    }
}