using CommsTablet.Core.Units;

namespace CommsTablet
{
#if IMPERIAL_UNITS
    /// <summary>
    /// The units the tablet shows now: the setting (<see cref="TabletSettings.Units"/>),
    /// and in Auto, Murphy Imperial's groups (#352).
    /// </summary>
    internal static class TabletUnits
    {
        internal static UnitsChoice Choice => Main.Settings?.Units ?? UnitsChoice.Auto;

        internal static UnitSet Now
        {
            get
            {
                var choice = Choice;
                if (choice != UnitsChoice.Auto)
                    return UnitSet.Resolve(choice, false, false, false, false);
                // Murphy Imperial first: without it Auto is metric, and the map is not read.
                var speed = ImperialLink.Speed;
                var lengths = ImperialLink.Lengths;
                var weights = ImperialLink.Weights;
                return speed || lengths || weights
                    ? UnitSet.Resolve(choice, MapLink.OnMurphyBranch, speed, lengths, weights)
                    : UnitSet.Metric;
            }
        }

        internal static bool Speed => Now.Speed;
        internal static bool Lengths => Now.Lengths;
        internal static bool Weights => Now.Weights;
    }
#else
    /// <summary>
    /// The units the tablet shows: metric. The public release has no units
    /// setting; its speeds, limits, lengths, weights, pressures and
    /// temperatures read as in 0.1.14.
    /// </summary>
    internal static class TabletUnits
    {
        internal const bool Speed = false, Lengths = false, Weights = false;
    }
#endif
}
