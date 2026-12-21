using UnityEngine;

namespace RoadRage
{
    /// A shootable volume that maps to one vehicle part or crew member.
    public class HitZone : MonoBehaviour
    {
        public VehiclePart Part;
        public TeamVehicle Vehicle;
    }
}