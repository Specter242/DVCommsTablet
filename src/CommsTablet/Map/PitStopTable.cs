using DV.ThingTypes;
using UnityEngine;

namespace CommsTablet.Map
{
    /// <summary>
    /// Where the game's pit stops stand and what each sells, recorded from
    /// the game by the self-test's "pitstops" survey (each station visited so
    /// its pit stops load). The game loads a pit stop only near the player,
    /// so SERVICE's next stop needs these for the rest (#200).
    /// </summary>
    internal static class PitStopTable
    {
        internal readonly struct Entry
        {
            /// <summary>The trigger's middle, in world coordinates without the origin shift.</summary>
            internal readonly Vector3 Middle;
            /// <summary>Half its length along the track, in meters.</summary>
            internal readonly float Half;
            internal readonly ResourceType[] Sells;

            internal Entry(Vector3 middle, float half, ResourceType[] sells)
            {
                Middle = middle;
                Half = half;
                Sells = sells;
            }
        }

        /// <summary>Recorded 2026-12-08 from game build 20251481: 29 pit stops at the 22 stations (water and coal towers count).</summary>
        internal static readonly Entry[] All =
        {
            new Entry(new Vector3(1192.8f, 147.9f, 2427.8f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand }),
            new Entry(new Vector3(1209.4f, 148.6f, 2362.1f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(1216.4f, 148.6f, 2333.8f), 10.0f, new[] { ResourceType.Coal }),
            new Entry(new Vector3(1845.1f, 123.1f, 5618.7f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand, ResourceType.Fuel, ResourceType.ElectricCharge }),
            new Entry(new Vector3(1920.4f, 123.8f, 5698.5f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(2185.5f, 146.6f, 8997.2f), 10.0f, new[] { ResourceType.Coal }),
            new Entry(new Vector3(2189.8f, 146.4f, 8982.7f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(2241.1f, 160.2f, 10649.9f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand, ResourceType.Fuel, ResourceType.ElectricCharge }),
            new Entry(new Vector3(2278.2f, 160.8f, 10594.8f), 10.0f, new[] { ResourceType.Coal }),
            new Entry(new Vector3(2279.6f, 160.7f, 10572.7f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(2299.5f, 160.7f, 10772.1f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(4711.0f, 123.8f, 6325.5f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand, ResourceType.Fuel }),
            new Entry(new Vector3(4715.3f, 124.4f, 6292.2f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(5326.1f, 176.2f, 3663.8f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(5764.4f, 146.4f, 8757.9f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(6040.4f, 125.3f, 6645.8f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(8435.4f, 157.8f, 3301.8f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(8438.2f, 157.8f, 3323.0f), 10.0f, new[] { ResourceType.Coal }),
            new Entry(new Vector3(10050.6f, 136.1f, 1370.9f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(10249.2f, 136.2f, 1468.0f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(10255.3f, 136.2f, 1456.6f), 10.0f, new[] { ResourceType.Coal }),
            new Entry(new Vector3(10258.1f, 135.5f, 1473.4f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand, ResourceType.Fuel, ResourceType.ElectricCharge }),
            new Entry(new Vector3(11543.2f, 123.0f, 11623.9f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand, ResourceType.Fuel }),
            new Entry(new Vector3(12595.7f, 216.7f, 14742.4f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(12724.6f, 114.5f, 3592.4f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(12780.9f, 114.0f, 3579.2f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand, ResourceType.Fuel, ResourceType.ElectricCharge }),
            new Entry(new Vector3(15614.1f, 205.1f, 11534.5f), 10.0f, new[] { ResourceType.ElectricalPowertrain_DMG, ResourceType.MechanicalPowertrain_DMG, ResourceType.Wheels_DMG, ResourceType.Car_DMG, ResourceType.Oil, ResourceType.Sand, ResourceType.Fuel }),
            new Entry(new Vector3(15617.1f, 205.7f, 11512.0f), 10.0f, new[] { ResourceType.Water }),
            new Entry(new Vector3(15620.4f, 205.7f, 11487.7f), 10.0f, new[] { ResourceType.Coal }),
        };
    }
}
