using System;
using System.Collections.Generic;
using System.Globalization;

namespace CommsTablet.Core.Units
{
#if IMPERIAL_UNITS
    /// <summary>The tablet's units setting (#352; owner, 2026-12-14: "auto should be the default").</summary>
    public enum UnitsChoice
    {
        /// <summary>On the Murphy Branch, follow Murphy Imperial while it converts the game; metric otherwise.</summary>
        Auto,
        Metric,
        Imperial,
    }

    /// <summary>
    /// Which of the tablet's readings are shown in US units, in the three
    /// groups Murphy Imperial converts on its own: speeds, lengths and
    /// distances, and pressures, temperatures and weights.
    /// </summary>
    public readonly struct UnitSet : IEquatable<UnitSet>
    {
        public readonly bool Speed, Lengths, Weights;

        public UnitSet(bool speed, bool lengths, bool weights)
        {
            Speed = speed;
            Lengths = lengths;
            Weights = weights;
        }

        public static readonly UnitSet Metric = new UnitSet(false, false, false);
        public static readonly UnitSet Imperial = new UnitSet(true, true, true);

        /// <summary>
        /// The setting, with Murphy Imperial's groups as it reports them (all false without it).
        /// Auto follows them only on the Murphy Branch (<paramref name="murphyBranch"/>); on the
        /// stock map and any other it is metric (owner, 2026-12-16, of Imperial units: "this
        /// should not be default on stock map"). Imperial converts everywhere.
        /// </summary>
        public static UnitSet Resolve(UnitsChoice choice, bool murphyBranch, bool speed, bool lengths, bool weights) =>
            choice == UnitsChoice.Metric ? Metric
            : choice == UnitsChoice.Imperial ? Imperial
            : murphyBranch ? new UnitSet(speed, lengths, weights) : Metric;

        /// <summary>Whether a Mapify map's name is the Murphy Branch's ("MurphyBranchPoCRailroader"); null is the stock map.</summary>
        public static bool IsMurphyBranch(string mapName) =>
            !string.IsNullOrEmpty(mapName) && mapName.IndexOf("Murphy", StringComparison.OrdinalIgnoreCase) >= 0;

        public bool Equals(UnitSet other) => Speed == other.Speed && Lengths == other.Lengths && Weights == other.Weights;
        public override bool Equals(object obj) => obj is UnitSet u && Equals(u);
        public override int GetHashCode() => (Speed ? 1 : 0) | (Lengths ? 2 : 0) | (Weights ? 4 : 0);
        public override string ToString() => $"speed {(Speed ? "mph" : "km/h")}, lengths {(Lengths ? "ft/mi" : "m/km")}, weights {(Weights ? "T/psi/°F" : "t/bar/°C")}";
    }
#endif

    /// <summary>
    /// The tablet's readings: metric, and in private and test builds US units
    /// when <c>us</c> is asked for (#352). The public release is metric only,
    /// its text as in 0.1.14; without IMPERIAL_UNITS every <c>us</c> is
    /// ignored. US conversions match the cab's: short tons ("T"), feet,
    /// miles, psi, °F, mph.
    /// </summary>
    public static class UnitFormat
    {
#if IMPERIAL_UNITS
        public const double KmhPerMph = 1.609344;
        public const double MetersPerFoot = 0.3048;
        public const double MetersPerMile = 1609.344;
        public const double KgPerShortTon = 907.18474;
        public const double KgPerPound = 0.45359237;
        public const double PsiPerBar = 14.503773773;

        private static int Round(double x) => (int)Math.Round(x, MidpointRounding.AwayFromZero);
#endif

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // ---- Speed ----

        public static string SpeedUnit(bool us) =>
#if IMPERIAL_UNITS
            us ? "mph" :
#endif
            "km/h";

        /// <summary>A speed in whole km/h (or mph).</summary>
        public static int Speed(double kmh, bool us) =>
#if IMPERIAL_UNITS
            us ? Round(kmh / KmhPerMph) :
#endif
            (int)Math.Round(kmh, MidpointRounding.AwayFromZero);

        public static string SpeedText(double kmh, bool us) => $"{Speed(kmh, us)} {SpeedUnit(us)}";

 public static int Limit(int kmh, bool us)
        {
#if IMPERIAL_UNITS
            if (us && kmh > 0)
                return Math.Max(5, Round(kmh / KmhPerMph / 5) * 5);
#endif
            return kmh;
        }

        public static string LimitText(int kmh, bool us) => $"{Limit(kmh, us)} {SpeedUnit(us)}";

        // ---- Distance and length ----

        /// <summary>
        /// A distance ahead: to the meter (or foot) when near, in tens on
        /// the way, then in tenths of a kilometer (or a mile).
        /// </summary>
        public static string Distance(double meters, bool us)
        {
            meters = Math.Max(0, meters);
#if IMPERIAL_UNITS
            if (us)
            {
                var feet = meters / MetersPerFoot;
                return feet < 160 ? $"{feet:F0} ft"
                    : feet < 1000 ? $"{Math.Round(feet / 10) * 10:F0} ft"
                    : Tenths(meters / MetersPerMile) + " mi";
            }
#endif
            return meters < 50 ? $"{meters:F0} m"
                : meters < 950 ? $"{Math.Round(meters / 10) * 10:F0} m"
                : Tenths(meters / 1000) + " km";
        }

        /// <summary>A length to the meter (or foot): a train, a spare, a car's distance away.</summary>
        public static string Length(double meters, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{meters / MetersPerFoot:F0} ft" :
#endif
            $"{meters:F0} m";

        /// <summary>A length that may run long: under a kilometer (or a mile) in meters (or feet), past it in kilometers (or miles).</summary>
        public static string LongLength(double meters, bool us, string longFormat = "F1")
        {
#if IMPERIAL_UNITS
            if (us)
                return meters >= MetersPerMile * 0.95 ? (meters / MetersPerMile).ToString(longFormat, Invariant) + " mi" : $"{meters / MetersPerFoot:F0} ft";
#endif
            return meters >= 950 ? (meters / 1000).ToString(longFormat, Invariant) + " km" : $"{meters:F0} m";
        }

        /// <summary>A length counted in tens (a stretch of grade, a train's spare), in its unit.</summary>
        public static string Tens(double meters, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{Math.Round(meters / MetersPerFoot / 10) * 10:F0} ft" :
#endif
            $"{Math.Round(meters / 10) * 10:F0} m";

        /// <summary>A whole number of meters (or feet), rounded up: a shortfall.</summary>
        public static string Short(double meters, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{Math.Ceiling(meters / MetersPerFoot):F0} ft" :
#endif
            $"{Math.Ceiling(meters):F0} m";

        /// <summary>A whole number of meters (or feet), rounded down: room to spare.</summary>
        public static string Spare(double meters, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{Math.Floor(meters / MetersPerFoot):F0} ft" :
#endif
            $"{Math.Floor(meters):F0} m";

        /// <summary>A reach out to service stops ("none within 5 km").</summary>
        public static string Reach(double meters, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{meters / MetersPerMile:F0} mi" :
#endif
            $"{meters / 1000:F0} km";

        private static string Tenths(double x) => x.ToString("F1", Invariant);

        // ---- Weight, pressure, temperature ----

        /// <summary>A train's or a cut's weight: metric tonnes (or short tons), to a tenth under ten.</summary>
        public static string Mass(double kg, bool us)
        {
            var t = kg / 1000.0;
            var unit = "t";
#if IMPERIAL_UNITS
            if (us)
            {
                t = kg / KgPerShortTon;
                unit = "T";
            }
#endif
            return t < 10 ? $"{t.ToString("F1", Invariant)} {unit}" : $"{t:F0} {unit}";
        }

        /// <summary>A small weight (the grate's clinker): kilograms (or pounds).</summary>
        public static string SmallMass(double kg, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{kg / KgPerPound:F0} lb" :
#endif
            $"{kg:F0} kg";

        public static string PressureUnit(bool us) =>
#if IMPERIAL_UNITS
            us ? "psi" :
#endif
            "bar";

        /// <summary>A gauge pressure: bar to a tenth (or psi whole).</summary>
        public static string Pressure(double bar, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{bar * PsiPerBar:F0}" :
#endif
            bar.ToString("F1", Invariant);

        public static string Temperature(double celsius, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{celsius * 9 / 5 + 32:F0} °F" :
#endif
            $"{celsius:F0} °C";

        // ---- Track Ahead's chart ----

        /// <summary>The chart's spans: 2, 5 and 10 km (or 1, 3 and 6 miles).</summary>
        public static double RangeMeters(int index, bool us) =>
#if IMPERIAL_UNITS
            us ? new[] { 1, 3, 6 }[index] * MetersPerMile :
#endif
            new[] { 2000, 5000, 10000 }[index];

        public static string RangeLabel(int index, bool us) =>
#if IMPERIAL_UNITS
            us ? new[] { "1", "3", "6" }[index] :
#endif
            new[] { "2", "5", "10" }[index];

        public static string RangeUnit(bool us) =>
#if IMPERIAL_UNITS
            us ? "mi" :
#endif
            "km";

        public const int RangeCount = 3;

        /// <summary>The axis's step for a span: 500, 1000 and 2000 m (or a quarter, a half and a whole mile).</summary>
        public static double TickMeters(int index, bool us) =>
#if IMPERIAL_UNITS
            us ? new[] { 0.25, 0.5, 1.0 }[index] * MetersPerMile :
#endif
            new[] { 500.0, 1000.0, 2000.0 }[index];

        /// <summary>An axis label: "0", the whole units with their unit ("2 km"), the rest bare ("0.5").</summary>
        public static string TickLabel(int step, int index, bool us)
        {
            if (step == 0)
                return "0";
#if IMPERIAL_UNITS
            if (us)
            {
                var miles = step * new[] { 0.25, 0.5, 1.0 }[index];
                var whole = Math.Floor(miles + 1e-9);
                var part = miles - whole;
                if (part < 1e-6)
                    return $"{whole:F0} mi";
                var fraction = Math.Abs(part - 0.25) < 1e-6 ? "¼" : Math.Abs(part - 0.5) < 1e-6 ? "½" : "¾";
                return whole > 0 ? $"{whole:F0}{fraction}" : fraction;
            }
#endif
            var m = step * TickMeters(index, false);
            return Math.Abs(m % 1000) < 1e-6 ? $"{m / 1000:F0} km" : (m / 1000).ToString("F1", Invariant);
        }

        /// <summary>
        /// Elevation rules between two heights (meters): every 5 m or more,
        /// about two to a chart (or every 10 ft or more); their heights in meters.
        /// </summary>
        public static IEnumerable<double> Rules(double low, double high, bool us)
        {
#if IMPERIAL_UNITS
            if (us)
            {
                double lowFt = low / MetersPerFoot, highFt = high / MetersPerFoot;
                var stepFt = Math.Max(10, Math.Ceiling((highFt - lowFt) / 2 / 10) * 10);
                for (var f = Math.Ceiling(lowFt / stepFt) * stepFt; f <= highFt; f += stepFt)
                    yield return f * MetersPerFoot;
                yield break;
            }
#endif
            var step = Math.Max(5, Math.Ceiling((high - low) / 2 / 5) * 5);
            for (var m = Math.Ceiling(low / step) * step; m <= high; m += step)
                yield return m;
        }

        /// <summary>A rule's height label.</summary>
        public static string Elevation(double meters, bool us) =>
#if IMPERIAL_UNITS
            us ? $"{Math.Round(meters / MetersPerFoot):F0} ft" :
#endif
            $"{meters:F0} m";
    }
}
