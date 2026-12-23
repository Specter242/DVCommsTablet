using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Ahead
{
    /// <summary>
    /// How long the front of a train takes to reach points ahead, if it runs
    /// at track speed (decision 21): it accelerates and brakes at set rates,
    /// brakes in time for each lower limit, and speeds up only once its rear
    /// has cleared a limit. Given the train's pull (#499), it speeds up no
    /// faster than that allows on the grade under its whole length, slows on a
    /// climb it cannot hold its speed on, and stalls where it cannot go on.
    /// </summary>
    public sealed class RunEstimate
    {
        public const double DefaultAcceleration = 0.2, DefaultBraking = 0.35;

        /// <summary>Spacing of the points the run is worked out at, in meters.</summary>
        private const double Step = 10;

        /// <summary>The least speed a stretch is timed at, so a stop on the way cannot take forever.</summary>
        private const double SlowestTimed = 0.5;

        /// <summary>Below this, in m/s, a train slowing on a climb has stalled.</summary>
        private const double Stalled = 0.5;

        /// <summary>A slow train on a climb is followed this closely, in meters: its pull changes fast with its speed.</summary>
        private const double FineStep = 1, FineBelow = 8;

        private readonly double[] distances;
        private readonly double[] seconds;
        private readonly double[] speeds;
        private readonly bool[] held;

        private RunEstimate(double[] distances, double[] speeds, double[] seconds, bool[] held, double? stallsAt)
        {
            this.distances = distances;
            this.speeds = speeds;
            this.seconds = seconds;
            this.held = held;
            StallsAt = stallsAt;
        }

        /// <summary>Where the train's front comes to a stand on a climb; the times past it have no end.</summary>
        public double? StallsAt { get; }

        /// <summary>Works out the run of a train whose front is at <paramref name="nose"/> on the profile's path, going at <paramref name="speedNow"/> m/s.</summary>
        /// <param name="pull">What the train can pull; without it, it always speeds up at the set rate.</param>
        /// <param name="sand">Whether it sands the rails where it has to.</param>
        /// <param name="spare">How much more than nothing it must have in hand on a climb, as a grade (0.001 is 1 m in a km).</param>
        public static RunEstimate Compute(AheadProfile profile, double nose, double trainLength, double speedNow,
            double acceleration = DefaultAcceleration, double braking = DefaultBraking, TrainPull pull = null, bool sand = false, double spare = 0)
        {
            var end = profile.Path.Length;
            var steps = Math.Max(2, (int)Math.Ceiling((end - nose) / Step) + 1);
            // Only intermediate stops need extra samples. Most paths are already in order.
            var stops = profile.Path.Stops;
            var count = steps;
            for (var i = 0; i < stops.Count; i++)
            {
                if (stops[i].Distance > nose && stops[i].Distance < end)
                    count++;
            }
            var d = new double[count];
            for (var i = 0; i < steps; i++)
                d[i] = Math.Min(end, nose + i * Step);
            var next = steps;
            for (var i = 0; i < stops.Count; i++)
            {
                var at = stops[i].Distance;
                if (at > nose && at < end)
                    d[next++] = at;
            }
            if (count > steps)
                Array.Sort(d);
            var v = new double[count];
            for (var i = 0; i < count; i++)
            {
                // The whole train is under a limit while any of it is: from its rear to its front.
                v[i] = profile.LowestKmh(Math.Max(0, d[i] - trainLength), d[i]) / 3.6;
            }
            // The track ending is a stop, as is a route's end; a path that merely reaches its length runs on past it.
            if (profile.Path.End != AheadEnd.Horizon)
                v[count - 1] = 0;
            for (var i = 0; i < stops.Count; i++)
            {
                var at = stops[i].Distance;
                if (at > nose && at < end)
                    v[Array.BinarySearch(d, at)] = 0;
            }
            for (var i = count - 2; i >= 0; i--)
                v[i] = Math.Min(v[i], Math.Sqrt(v[i + 1] * v[i + 1] + 2 * braking * (d[i + 1] - d[i])));
            v[0] = Math.Max(0, speedNow);
            var t = new double[count];
            var held = new bool[count];
            double? stallsAt = null;
            for (var i = 1; i < count; i++)
            {
                var gap = d[i] - d[i - 1];
                if (stallsAt.HasValue)
                {
                    v[i] = 0;
                    t[i] = double.PositiveInfinity;
                    continue;
                }
                var free = Math.Sqrt(v[i - 1] * v[i - 1] + 2 * acceleration * gap);
                if (pull != null && gap > 0)
                {
                    var can = Pulled(pull, v[i - 1], gap, Rise(profile, (d[i] + d[i - 1]) / 2, trainLength) + spare, acceleration, sand);
                    // Slower than the driver would have it: the climb sets the speed, not a limit or a stop ahead.
                    held[i] = can < v[i] && can < v[i - 1] + 0.01 && can < free;
                    if (can < Stalled && can <= v[i - 1] && v[i] >= Stalled)
                    {
                        stallsAt = d[i - 1];
                        v[i] = 0;
                        t[i] = double.PositiveInfinity;
                        continue;
                    }
                    free = Math.Min(free, can);
                }
                v[i] = Math.Min(v[i], free);
                t[i] = t[i - 1] + (gap > 0 ? gap / Math.Max(SlowestTimed, (v[i] + v[i - 1]) / 2) : 0);
            }
            return new RunEstimate(d, v, t, held, stallsAt);
        }

        // The speed a gap farther on, pulling as hard as the driver would and the train can.
        private static double Pulled(TrainPull pull, double speed, double gap, double rise, double acceleration, bool sand)
        {
            for (var left = gap; left > 0;)
            {
                var step = speed < FineBelow ? Math.Min(FineStep, left) : left;
                var square = speed * speed + 2 * Math.Min(acceleration, pull.Acceleration(speed, rise, sand)) * step;
                if (square <= 0)
                    return 0;
                speed = Math.Sqrt(square);
                left -= step;
            }
            return speed;
        }

        // The grade the whole train is on, as rise over run.
        private static double Rise(AheadProfile profile, double front, double trainLength)
        {
            // Its own length, however short: right after a reversal the path behind the front is not the track behind the train.
            var length = Math.Min(front, Math.Max(1, trainLength));
            return length > 0 ? (profile.HeightAt(front) - profile.HeightAt(Behind(profile.Path, front, length))) / length : 0;
        }

        /// <summary>
        /// Where on the path the train's rear stands while its front is at
        /// <paramref name="front"/>. The path runs on from a reversal at the
        /// end that then leads, where the rear was: until the train has run its
        /// own length from there, its rear is still on the way it came by.
        /// </summary>
        public static double Behind(AheadPath path, double front, double trainLength)
        {
            var at = front - trainLength;
            var stops = path.Stops;
            for (var i = stops.Count - 1; i >= 0; i--)
            {
                var turn = stops[i].Distance;
                if (stops[i].Kind != AheadStopKind.Reversal || turn >= front)
                    continue;
                if (at >= turn)
                    break;
                at = 2 * turn - trainLength - at;
            }
            return Math.Max(0, at);
        }

        /// <summary>
        /// The slowest the train is held to by a climb between two distances,
        /// in m/s; null where it keeps the speed its driver would.
        /// </summary>
        public double? SlowestHeld(double from, double to)
        {
            double? slowest = null;
            for (var i = 0; i < distances.Length && distances[i] <= to; i++)
            {
                if (distances[i] >= from && held[i] && !(speeds[i] >= slowest))
                    slowest = speeds[i];
            }
            return slowest;
        }

        /// <summary>
        /// Whether the train makes the climbs ahead: run without sand, which
        /// is what the times are for, and with it if that stalls. What was
        /// <paramref name="told"/> last is held until the train has a little
        /// in hand: with the sand too, if it was told that it stalls.
        /// </summary>
        public static HillCheck Hills(RunEstimate plain, Func<bool, double, RunEstimate> again, HillCall told)
        {
            var run = plain;
            if (!run.StallsAt.HasValue && told != HillCall.Clear)
                run = again(false, HillCheck.Held);
            if (!run.StallsAt.HasValue)
                return default;
            var sanded = again(true, told == HillCall.Stalls ? HillCheck.Held : 0);
            return sanded.StallsAt.HasValue ? new HillCheck(HillCall.Stalls, sanded.StallsAt.Value, run.StallsAt.Value)
                : new HillCheck(HillCall.NeedsSand, run.StallsAt.Value, run.StallsAt.Value);
        }

        /// <summary>Seconds until the front of the train reaches a distance along the path.</summary>
        public double SecondsTo(double distance) => Read(seconds, distance);

        /// <summary>The train's speed there, in m/s.</summary>
        public double SpeedAt(double distance) => Read(speeds, distance);

        private double Read(double[] values, double distance)
        {
            var i = Array.BinarySearch(distances, distance);
            if (i >= 0)
                return values[i];
            i = ~i;
            if (i <= 0)
                return values[0];
            if (i >= distances.Length)
                return values[values.Length - 1];
            if (double.IsInfinity(values[i]))
                return values[i];
            var t = (distance - distances[i - 1]) / (distances[i] - distances[i - 1]);
            return values[i - 1] + t * (values[i] - values[i - 1]);
        }
    }

    /// <summary>The kinds of thing the app lists ahead.</summary>
    public enum WaypointKind : byte
    {
        Switch,
        LowerLimit,
        Grade,
        Yard,
        TrackEnd,
        Reversal,
        Destination,
        Signal,
    }

    /// <summary>Something ahead worth naming, at a distance along the path.</summary>
    public readonly struct AheadWaypoint
    {
        public readonly WaypointKind Kind;
        public readonly double Distance;

        /// <summary>The switch, for <see cref="WaypointKind.Switch"/>; its index among the path's, else -1.</summary>
        public readonly int SwitchIndex;

        /// <summary>The limit, in km/h, for <see cref="WaypointKind.LowerLimit"/>.</summary>
        public readonly int Kmh;

        /// <summary>The grade in percent and its length, for <see cref="WaypointKind.Grade"/>.</summary>
        public readonly double Percent, Length;

        /// <summary>The yard, for <see cref="WaypointKind.Yard"/>.</summary>
        public readonly string Yard;

        public AheadWaypoint(WaypointKind kind, double distance, int switchIndex = -1, int kmh = 0, double percent = 0, double length = 0, string yard = null)
        {
            Kind = kind;
            Distance = distance;
            SwitchIndex = switchIndex;
            Kmh = kmh;
            Percent = percent;
            Length = length;
            Yard = yard;
        }
    }

    /// <summary>Picks what to list ahead of the train: the nearest of each kind, nearest first.</summary>
    public static class AheadWaypoints
    {
        /// <summary>A grade worth calling out, and how long it must last.</summary>
        public const double SteepPercent = 1.5, SteepLength = 150;

        /// <summary>
        /// The waypoints to give the rows there are, in order of distance: first
        /// what the driver must act on (a route's end, its next reversal, a switch
        /// to throw, as <paramref name="urgent"/> says), then the nearest of the rest.
        /// </summary>
        public static List<AheadWaypoint> Shortlist(IReadOnlyList<AheadWaypoint> all, int rows, Func<AheadWaypoint, bool> urgent)
        {
            var kept = new List<AheadWaypoint>();
            foreach (var w in all)
            {
                if (kept.Count < rows && urgent(w))
                    kept.Add(w);
            }
            foreach (var w in all)
            {
                if (kept.Count < rows && !urgent(w))
                    kept.Add(w);
            }
            kept.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            return kept;
        }

        /// <param name="profile">The way ahead.</param>
        /// <param name="nose">The front of the train, along the path.</param>
        /// <param name="shapes">The tracks, for their yards.</param>
        /// <param name="notable">Which switch to name besides the next one (one set off the main line, say).</param>
        public static List<AheadWaypoint> Pick(AheadProfile profile, double nose, Func<int, TrackShape> shapes, Func<AheadSwitch, bool> notable, AheadPath fullPath = null)
        {
            var found = new List<AheadWaypoint>();
            var path = profile.Path;

            // Switches and stops are known before the distant grade samples arrive.
            var line = fullPath ?? path;
            var next = -1;
            var marked = -1;
            for (var i = 0; i < line.Switches.Count; i++)
            {
                var s = line.Switches[i];
                if (s.Distance < nose || (s.Meeting != SwitchMeeting.Facing && s.Lined))
                    continue;
                if (next < 0)
                    next = i;
                if (notable(s))
                {
                    marked = i;
                    break;
                }
            }
            if (next >= 0)
                found.Add(new AheadWaypoint(WaypointKind.Switch, line.Switches[next].Distance, next));
            if (marked >= 0 && marked != next)
                found.Add(new AheadWaypoint(WaypointKind.Switch, line.Switches[marked].Distance, marked));

            if (profile.NextDrop(nose) is LimitRun drop)
                found.Add(new AheadWaypoint(WaypointKind.LowerLimit, drop.From, kmh: drop.Kmh));

            foreach (var run in profile.Grades)
            {
                if (run.From > nose && Math.Abs(run.Percent) >= SteepPercent && run.Length >= SteepLength)
                {
                    found.Add(new AheadWaypoint(WaypointKind.Grade, run.From, percent: run.Percent, length: run.Length));
                    break;
                }
            }

            var yardNow = shapes(path.LegAt(nose).Track).Yard;
            foreach (var leg in path.Legs)
            {
                if (leg.Start <= nose)
                    continue;
                var yard = shapes(leg.Track).Yard;
                if (yard != null && yard != yardNow)
                {
                    found.Add(new AheadWaypoint(WaypointKind.Yard, leg.Start, yard: yard));
                    break;
                }
            }

            if (path.End == AheadEnd.DeadEnd)
                found.Add(new AheadWaypoint(WaypointKind.TrackEnd, path.Length));
            foreach (var stop in line.Stops)
            {
                if (stop.Kind == AheadStopKind.Reversal && stop.Distance > nose)
                {
                    found.Add(new AheadWaypoint(WaypointKind.Reversal, stop.Distance));
                    break;
                }
            }
            // A route's end is listed even when the part read so far stops short of it.
            if (line.RouteStart > 0 || line.Stops.Count > 0)
                found.Add(new AheadWaypoint(WaypointKind.Destination, line.WholeLength));
            found.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            return found;
        }
    }
}
