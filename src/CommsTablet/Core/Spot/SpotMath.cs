using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;

namespace CommsTablet.Core.Spot
{
 public static class CarLengths
    {
        /// <summary>One car length: a 40-foot boxcar, whatever the cars really are.</summary>
        public const double Meters = 40 * 0.3048;

        /// <summary>Under this many car lengths a distance is called as none left.</summary>
        public const double Least = 0.125;

        /// <summary>The distance in car lengths, rounded to the step the call uses: whole cars, halves, or quarters; 0 under an eighth.</summary>
        public static double Rounded(double meters)
        {
            var cars = Math.Abs(meters) / Meters;
            double step;
            if (cars < Least)
                return 0;
            if (cars >= 2.75)
                step = 1;
            else if (cars >= 0.875)
                step = 0.5;
            else
                step = 0.25;
            return Math.Round(cars / step, MidpointRounding.AwayFromZero) * step;
        }

        /// <summary>
        /// The call for a distance: "12 cars", "2½ cars", "1 car", "¾ car";
        /// <paramref name="none"/> when it rounds to nothing. A negative
        /// distance is called by its size.
        /// </summary>
        public static string Call(double meters, string none)
        {
            var cars = Rounded(meters);
            if (cars <= 0)
                return none;
            var whole = Math.Floor(cars);
            var part = cars - whole;
            string fraction = part >= 0.7 ? "¾" : part >= 0.45 ? "½" : part >= 0.2 ? "¼" : "";
            if (whole == 0)
                return fraction + " car";
            var number = whole.ToString("F0") + fraction;
            return number + (cars == 1 ? " car" : " cars");
        }
    }

    /// <summary>A car's extent along a track, by offset, as the network places it.</summary>
    public readonly struct CarSpan
    {
        public readonly double Low, High;
        /// <summary>The caller's index for the car.</summary>
        public readonly int Car;

        public CarSpan(double low, double high, int car)
        {
            Low = Math.Min(low, high);
            High = Math.Max(low, high);
            Car = car;
        }
    }

    /// <summary>What lies ahead of a train's end along a path: the first car's coupler, or the track's end.</summary>
    public static class Approach
    {
        /// <summary>
        /// The first car the path meets: the distance along the path to its
        /// near coupler, and which car; false when none lies within the path.
        /// A car already touching the path's start is at 0.
        /// </summary>
        public static bool FirstCar(AheadPath path, IReadOnlyDictionary<int, List<CarSpan>> spans, out double distance, out int car)
        {
            distance = double.PositiveInfinity;
            car = -1;
            foreach (var leg in path.Legs)
            {
                if (!spans.TryGetValue(leg.Track, out var onTrack))
                    continue;
                var low = Math.Min(leg.From, leg.To);
                var high = Math.Max(leg.From, leg.To);
                foreach (var span in onTrack)
                {
                    if (span.High < low || span.Low > high)
                        continue;
                    var along = leg.RunsForward ? span.Low - leg.From : leg.From - span.High;
                    var at = leg.Start + Math.Max(0, along);
                    if (at < distance)
                    {
                        distance = at;
                        car = span.Car;
                    }
                }
                // Legs run in order: the first leg with a car ahead holds the nearest.
                if (car >= 0)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Where a track lies along a path from a train's end, and how far the
    /// train must still move to bring its cars onto it. Distances run along
    /// the path from the end's coupler (0), ahead positive; a point of the
    /// train <c>b</c> meters back from its end stands at <c>-b</c>.
    /// </summary>
    public readonly struct SpotLine
    {
        /// <summary>Where the track starts and ends along the path.</summary>
        public readonly double Entry, Exit;
        /// <summary>Whether the track's far end is a dead end (a buffer stop).</summary>
        public readonly bool Buffer;

        public SpotLine(double entry, double exit, bool buffer)
        {
            Entry = entry;
            Exit = exit;
            Buffer = buffer;
        }

        public double Length => Exit - Entry;

        /// <summary>
        /// Finds the track on the path; false if the path does not reach it.
        /// When the train's end already stands on it, its entry lies behind
        /// the end, at a negative distance.
        /// </summary>
        public static bool Find(AheadPath path, int track, Func<int, double> trackLength, out SpotLine line)
        {
            line = default;
            var legs = path.Legs;
            for (var i = 0; i < legs.Count; i++)
            {
                var leg = legs[i];
                if (leg.Track != track)
                    continue;
                var entry = leg.Start;
                if (i == 0)
                {
                    // The end stands on it: its entry is the end behind, back along the track.
                    entry = -(leg.RunsForward ? leg.From : trackLength(track) - leg.From);
                }
                line = new SpotLine(entry, leg.End, i == legs.Count - 1 && path.End == AheadEnd.DeadEnd);
                return true;
            }
            return false;
        }

        /// <summary>
        /// How much farther the train must move for the bogie farthest back
        /// (<paramref name="farthestBack"/> meters behind the end) to be on the
        /// track; 0 or less once it is.
        /// </summary>
        public double More(double farthestBack) => Entry + farthestBack;

        /// <summary>
        /// How much farther the train may move: to the buffer for the end's
        /// coupler, or, on a track that runs on, until the bogie nearest the
        /// end (<paramref name="nearestBack"/> meters behind it) leaves it.
        /// Negative once past it.
        /// </summary>
        public double Room(double nearestBack) => Buffer ? Exit : Exit + nearestBack;
    }
}
