using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Ahead
{
    /// <summary>One route assessment for the chart, the count and SET SWITCHES.
    /// Routed paths already model the lie left by each previous traversal.</summary>
    public sealed class RouteSwitches
    {
        public readonly List<AheadSwitch> ToSet = new List<AheadSwitch>();
        public int Count { get; }
        public AheadSwitch? First { get; }

        public RouteSwitches(AheadPath route)
        {
            var seen = new HashSet<int>();
            foreach (var s in route.Switches)
            {
                if (s.Distance < route.RouteStart)
                    continue;
                var firstPass = s.RouteLeg == 0 && seen.Add(s.Junction);
                if (s.Lined)
                    continue;
                if (First == null)
                    First = s;
                Count++;
                if (firstPass)
                    ToSet.Add(s);
            }
        }
    }

    public enum DrivingAction
    {
        Follow, Slow, SetSwitch, StandingCars, Reverse, Stop, TrackEnd,
    }

    /// <summary>The first action from the leading coupler. At the same distance
    /// a standing car takes priority, followed by a switch and then a stop.</summary>
    public readonly struct DrivingAdvice
    {
        public readonly DrivingAction Action;
        public readonly double Meters;
        public readonly int Kmh;
        public readonly AheadSwitch Switch;

        private DrivingAdvice(DrivingAction action, double meters, int kmh = 0, AheadSwitch change = default)
        {
            Action = action;
            Meters = meters;
            Kmh = kmh;
            Switch = change;
        }

        public static DrivingAdvice Next(AheadPath path, double nose, RouteSwitches switches,
            IReadOnlyList<AheadWaypoint> waypoints, double? obstruction)
        {
            var next = new DrivingAdvice(DrivingAction.Follow, double.PositiveInfinity);
            if (path.Stops.Count > 0)
            {
                var stop = path.Stops[0];
                next = new DrivingAdvice(stop.Kind == AheadStopKind.Reversal ? DrivingAction.Reverse : DrivingAction.Stop,
                    stop.Distance - nose);
            }
            else if (path.End == AheadEnd.DeadEnd)
                next = new DrivingAdvice(DrivingAction.TrackEnd, path.Length - nose);
            foreach (var w in waypoints)
                if (w.Kind == WaypointKind.LowerLimit && w.Distance > nose && w.Distance - nose < next.Meters)
                    next = new DrivingAdvice(DrivingAction.Slow, w.Distance - nose, w.Kmh);
            if (switches?.First is AheadSwitch first && first.RouteLeg == 0 && first.Distance >= nose && first.Distance - nose <= next.Meters)
                next = new DrivingAdvice(DrivingAction.SetSwitch, first.Distance - nose, change: first);
            return obstruction.HasValue && obstruction.Value <= next.Meters
                ? new DrivingAdvice(DrivingAction.StandingCars, obstruction.Value) : next;
        }
    }

    /// <summary>Distance along the actual direction of travel, including any reversals.
    /// The span dictionary is a snapshot shared with the route search.</summary>
    public static class RouteSpace
    {
        public static double? FirstCar(AheadPath path, double nose,
            IReadOnlyDictionary<int, List<(double Low, double High)>> standing)
        {
            foreach (var leg in path.Legs)
            {
                if (leg.End <= nose || !standing.TryGetValue(leg.Track, out var cars))
                    continue;
                var from = Math.Max(nose, leg.Start);
                var gap = Gap(cars, leg.OffsetAt(from), leg.RunsForward);
                if (gap <= leg.End - from)
                    return from - nose + gap;
            }
            return null;
        }

        /// <summary>
        /// Whether a car stands on the way still to run that did not stand
        /// there in the <paramref name="before"/> snapshot (the one the route
        /// was searched with). A car that only shifted still overlaps where it
        /// stood, so slack taken up is not a new car.
        /// </summary>
        public static bool NewCars(AheadPath path, double nose,
            IReadOnlyDictionary<int, List<(double Low, double High)>> standing,
            IReadOnlyDictionary<int, List<(double Low, double High)>> before)
        {
            if (ReferenceEquals(standing, before))
                return false;
            foreach (var leg in path.Legs)
            {
                if (leg.End <= nose || !standing.TryGetValue(leg.Track, out var cars))
                    continue;
                var from = leg.OffsetAt(Math.Max(nose, leg.Start));
                var low = Math.Min(from, leg.To);
                var high = Math.Max(from, leg.To);
                List<(double Low, double High)> known = null;
                before?.TryGetValue(leg.Track, out known);
                foreach (var car in cars)
                {
                    if (car.High < low || car.Low > high)
                        continue;
                    if (known == null || !known.Exists(k => k.Low <= car.High && k.High >= car.Low))
                        return true;
                }
            }
            return false;
        }

        /// <summary>Room from the entrance to the first standing car or far end,
        /// less the train length. Negative means the whole train will not fit.</summary>
        public static double? Spare(AheadPath path, int destination, double length, double trainLength,
            IReadOnlyDictionary<int, List<(double Low, double High)>> standing)
        {
            if (path.End != AheadEnd.Destination || path.Legs.Count == 0)
                return null;
            var last = path.Legs[path.Legs.Count - 1];
            if (last.Track != destination)
                return null;
            if (standing.TryGetValue(destination, out var cars))
                length = Math.Min(length, Gap(cars, last.RunsForward ? 0 : length, last.RunsForward));
            return length - trainLength;
        }

        private static double Gap(List<(double Low, double High)> cars, double offset, bool forward)
        {
            var gap = double.PositiveInfinity;
            foreach (var (low, high) in cars)
            {
                if (forward ? high < offset : low > offset)
                    continue;
                gap = Math.Min(gap, forward ? low - offset : offset - high);
            }
            return Math.Max(0, gap);
        }
    }
}
