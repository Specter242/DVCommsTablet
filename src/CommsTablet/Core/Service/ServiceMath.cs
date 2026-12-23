using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Service
{
    /// <summary>A resource the SERVICE tab shows, in the order it shows them.</summary>
    public enum Supply
    {
        Water,
        Coal,
        Fuel,
        Sand,
        Oil,
        Battery,
    }

    /// <summary>What a pit stop serves a loco with, in the order SERVICE lists them (#200).</summary>
    public enum Refill
    {
        Water,
        Coal,
        Fuel,
        Charge,
        Sand,
        Repair,
    }

    public static class Refills
    {
        public static string Name(Refill r)
        {
            switch (r)
            {
                case Refill.Water: return "Water";
                case Refill.Coal: return "Coal";
                case Refill.Fuel: return "Fuel";
                case Refill.Charge: return "Charge";
                case Refill.Sand: return "Sand";
                default: return "Repair";
            }
        }

        /// <summary>The way there: "lined", "1 switch to throw", "3 switches to throw".</summary>
        public static string Way(int throws) => throws <= 0 ? "lined" : throws == 1 ? "1 switch to throw" : $"{throws} switches to throw";
    }

    /// <summary>How much a warning wants doing: soon, or now.</summary>
    public enum Urgency
    {
        Watch,
        Act,
    }

    /// <summary>One line the SERVICE tab warns with, and the status strip takes the worst of.</summary>
    public readonly struct ServiceWarning
    {
        public readonly Urgency Urgency;
        public readonly string Text;

        public ServiceWarning(Urgency urgency, string text)
        {
            Urgency = urgency;
            Text = text;
        }

        public override string ToString() => $"{Urgency}: {Text}";
    }

    /// <summary>
    /// How fast a resource goes, from its level over the last minute or so:
    /// a level sampled every few seconds with the distance run since the
    /// first sample (#200, "range at the current rate"). A refill (the level
    /// rising) starts it over. Engine-free.
    /// </summary>
    public sealed class UseRate
    {
        /// <summary>How far back the rate is taken, in seconds.</summary>
        public const double Window = 60;
        /// <summary>The least time between two samples kept, in seconds.</summary>
        public const double Step = 2;
        /// <summary>The least of the window that must be sampled for a rate, in seconds.</summary>
        public const double Least = 20;
        /// <summary>
        /// The longest time between two samples, in seconds: past it the page
        /// was not read, and the distance run meanwhile is not known (#488).
        /// </summary>
        public const double MaxGap = 10;
        /// <summary>The least distance run for a rate by distance, in meters.</summary>
        public const double LeastRun = 200;

        private readonly List<(double Time, double Amount, double Run)> samples = new List<(double, double, double)>();

        public int Count => samples.Count;

        /// <summary>Takes a sample: the time (s), the amount left (any unit), and the distance run so far (m).</summary>
        public void Add(double time, double amount, double run)
        {
            if (samples.Count > 0)
            {
                var last = samples[samples.Count - 1];
                // A refill, time run backward (a reload), or a gap: start over.
                if (amount > last.Amount + 1e-6 * Math.Max(1, Math.Abs(last.Amount)) || time < last.Time || time - last.Time > MaxGap)
                    samples.Clear();
                else if (time - last.Time < Step)
                    return;
            }
            samples.Add((time, amount, run));
            while (samples.Count > 2 && samples[samples.Count - 1].Time - samples[1].Time >= Window)
                samples.RemoveAt(0);
        }

        public void Clear() => samples.Clear();

        /// <summary>Whether it has been sampled long enough to tell: until then "not used" is not known either.</summary>
        public bool Known => samples.Count >= 2 && samples[samples.Count - 1].Time - samples[0].Time >= Least;

        /// <summary>The amount used a second over the window; NaN with too short a window.</summary>
        public double PerSecond
        {
            get
            {
                if (samples.Count < 2)
                    return double.NaN;
                var a = samples[0];
                var b = samples[samples.Count - 1];
                var dt = b.Time - a.Time;
                return dt >= Least ? Math.Max(0, (a.Amount - b.Amount) / dt) : double.NaN;
            }
        }

        /// <summary>The amount used a meter run over the window; NaN without enough run.</summary>
        public double PerMeter
        {
            get
            {
                if (samples.Count < 2)
                    return double.NaN;
                var a = samples[0];
                var b = samples[samples.Count - 1];
                var run = b.Run - a.Run;
                return run >= LeastRun && b.Time - a.Time >= Least ? Math.Max(0, (a.Amount - b.Amount) / run) : double.NaN;
            }
        }

        /// <summary>Seconds until <paramref name="left"/> is used at this rate; NaN when not being used.</summary>
        public double SecondsLeft(double left)
        {
            var r = PerSecond;
            return r > 1e-9 ? left / r : double.NaN;
        }

        /// <summary>Meters until <paramref name="left"/> is used at this rate; NaN when not known.</summary>
        public double MetersLeft(double left)
        {
            var r = PerMeter;
            return r > 1e-12 ? left / r : double.NaN;
        }
    }

    /// <summary>
    /// The SERVICE tab's thresholds and its words (#200): what is low, what is
    /// worn, and how a time or distance left is put. Engine-free.
    /// </summary>
    public static class ServiceRules
    {
        /// <summary>A supply under this share is watched, under the second acted on.</summary>
        public const double LowLevel = 0.20, VeryLow = 0.10;
        /// <summary>Water or fuel with less than this many seconds left at the current rate is watched, under the second acted on.</summary>
        public const double LowTime = 10 * 60, VeryLowTime = 5 * 60;
        /// <summary>A part under this health is watched, under the second acted on (stock locos lose power under 30 %).</summary>
        public const double Worn = 0.50, BadlyWorn = 0.30;
        /// <summary>The lubricator or oiling points under this share are watched, under the second acted on.</summary>
        public const double LowOil = 0.30, VeryLowOil = 0.10;
        /// <summary>The crown sheet's normalized temperature from which the boiler is watched, and acted on.</summary>
        public const double CrownWarm = 0.5, CrownHot = 0.8;

        public static string Name(Supply s)
        {
            switch (s)
            {
                case Supply.Water: return "Water";
                case Supply.Coal: return "Coal";
                case Supply.Fuel: return "Fuel";
                case Supply.Sand: return "Sand";
                case Supply.Oil: return "Oil";
                default: return "Battery";
            }
        }

        /// <summary>Whether a supply's time and distance left are worth giving: what the engine runs on.</summary>
        public static bool HasRange(Supply s) => s == Supply.Water || s == Supply.Coal || s == Supply.Fuel || s == Supply.Battery;

        /// <summary>
        /// A supply's warning, or null: under 10 % or 5 minutes acts, under
        /// 20 % or 10 minutes watches. Sand and oil only by level.
        /// </summary>
        public static ServiceWarning? Level(Supply s, double normalized, double secondsLeft, string name = null)
        {
            if (double.IsNaN(normalized))
                return null;
            name = name ?? Name(s);
            var timed = HasRange(s) && !double.IsNaN(secondsLeft);
            if (normalized <= 0.001)
                return new ServiceWarning(Urgency.Act, $"{name} is empty");
            if (normalized < VeryLow || (timed && secondsLeft < VeryLowTime))
                return new ServiceWarning(Urgency.Act, $"{name} {Percent(normalized)}" + (timed ? $", {Duration(secondsLeft)} left" : ""));
            if (normalized < LowLevel || (timed && secondsLeft < LowTime))
                return new ServiceWarning(Urgency.Watch, $"{name} {Percent(normalized)}" + (timed ? $", {Duration(secondsLeft)} left" : ""));
            return null;
        }

        /// <summary>A part's warning, or null: under 30 % acts, under 50 % watches.</summary>
        public static ServiceWarning? Part(string name, double health)
        {
            if (double.IsNaN(health))
                return null;
            if (health < BadlyWorn)
                return new ServiceWarning(Urgency.Act, $"{name} {Percent(health)}: repair it");
            if (health < Worn)
                return new ServiceWarning(Urgency.Watch, $"{name} {Percent(health)}");
            return null;
        }

        /// <summary>An oil level's warning (the lubricator, the oiling points), or null.</summary>
        public static ServiceWarning? Oiling(string name, double normalized)
        {
            if (double.IsNaN(normalized))
                return null;
            if (normalized < VeryLowOil)
                return new ServiceWarning(Urgency.Act, $"{name} {Percent(normalized)}: oil it");
            if (normalized < LowOil)
                return new ServiceWarning(Urgency.Watch, $"{name} {Percent(normalized)}");
            return null;
        }

        /// <summary>The worst of the warnings: the first that acts, else the first that watches; null with none.</summary>
        public static ServiceWarning? Worst(IReadOnlyList<ServiceWarning> warnings)
        {
            ServiceWarning? watch = null;
            foreach (var w in warnings)
            {
                if (w.Urgency == Urgency.Act)
                    return w;
                if (watch == null)
                    watch = w;
            }
            return watch;
        }

        public static string Percent(double normalized) => $"{Math.Round(Math.Max(0, normalized) * 100):F0} %";

        /// <summary>A time left: "45 s", "18 min", "2 h 10 min"; "—" when unknown.</summary>
        public static string Duration(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
                return "—";
            if (seconds < 90)
                return $"{Math.Round(seconds):F0} s";
            var minutes = Math.Round(seconds / 60);
            if (minutes < 120)
                return $"{minutes:F0} min";
            var h = Math.Floor(minutes / 60);
            var m = minutes - h * 60;
            return m >= 1 ? $"{h:F0} h {m:F0} min" : $"{h:F0} h";
        }

        /// <summary>A distance left: "800 m", "22 km", or "2,600 ft", "14 mi" (#352); "—" when unknown.</summary>
        public static string Distance(double meters, bool us = false)
        {
            if (double.IsNaN(meters) || double.IsInfinity(meters) || meters < 0)
                return "—";
#if IMPERIAL_UNITS
            if (us)
            {
                var miles = meters / Units.UnitFormat.MetersPerMile;
                if (miles < 0.5)
                    return $"{Math.Round(meters / Units.UnitFormat.MetersPerFoot / 100) * 100:F0} ft";
                return miles < 10 ? FormattableString.Invariant($"{miles:F1} mi") : $"{Math.Round(miles):F0} mi";
            }
#endif
            if (meters < 1000)
                return $"{Math.Round(meters / 50) * 50:F0} m";
            return meters < 10000 ? FormattableString.Invariant($"{meters / 1000:F1} km") : $"{Math.Round(meters / 1000):F0} km";
        }

        /// <summary>A health or level's color band: 0 good, 1 watch, 2 act.</summary>
        public static int Band(double normalized, double watchUnder, double actUnder) =>
            double.IsNaN(normalized) ? 0 : normalized < actUnder ? 2 : normalized < watchUnder ? 1 : 0;
    }

    /// <summary>
    /// What the pit stop would charge (#200): a supply's missing units at its
    /// unit price, and a part's missing percent at its price per percent, as
    /// the game's own pit stop counts them (SimulatedCarPitStopParameters).
    /// </summary>
    public static class PitStopCost
    {
        /// <summary>A supply topped up: capacity less amount, at a unit price.</summary>
        public static double TopUp(double amount, double capacity, double unitPrice) =>
            capacity > amount && unitPrice > 0 ? (capacity - amount) * unitPrice : 0;

        /// <summary>A part repaired to 100 %: its missing percent at the price per percent.</summary>
        public static double Repair(double health, double pricePerPercent) =>
            !double.IsNaN(health) && health < 1 && pricePerPercent > 0 ? (1 - Math.Max(0, health)) * 100 * pricePerPercent : 0;

        /// <summary>"$1,240", whole dollars.</summary>
        public static string Money(double dollars) => "$" + Math.Round(dollars).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);
    }
}
