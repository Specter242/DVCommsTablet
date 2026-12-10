using System;
using System.Collections.Generic;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Core.Spot
{
    /// <summary>How a train stands to a switch's fouling zone.</summary>
    public enum ClearState
    {
        /// <summary>Not yet on it: the zone lies ahead the way the train moves.</summary>
        Ahead,
        /// <summary>Some of the train stands between the points and the clearance point.</summary>
        Fouling,
        /// <summary>The whole train is past it: a car on the other leg can pass.</summary>
        Clear,
    }

    /// <summary>A switch's state for the train, and the distance that goes with it.</summary>
    public readonly struct ClearCall
    {
        public readonly ClearState State;
        /// <summary>Ahead: until the train's leading end reaches the zone. Fouling: until its trailing end leaves it. Clear: how far the trailing end is past it. In meters.</summary>
        public readonly double Distance;

        public ClearCall(ClearState state, double distance)
        {
            State = state;
            Distance = distance;
        }

        public override string ToString() => $"{State} {Distance:F1}";
    }

 public static class SwitchClearance
    {
        /// <summary>The centerline spacing at the clearance point: 13 feet, the usual clearance-point spacing.</summary>
        public const double Spacing = 4.0;
        /// <summary>How far along a leg the clearance point is looked for.</summary>
        public const double Longest = 80;
        /// <summary>The fouling length used when the legs never part by <see cref="Spacing"/> within <see cref="Longest"/>.</summary>
        public const double Fallback = 40;
        /// <summary>Overlaps shorter than this are not fouling.</summary>
        private const double Slack = 0.05;

        /// <summary>
        /// A switch's fouling zone in a path's own coordinate: met at
        /// <paramref name="distance"/> along the path, at its points
        /// (<paramref name="facing"/>, the zone after it) or from a branch (the
        /// zone before it). A path running forward counts its distance as is,
        /// one running backward as its negative.
        /// </summary>
        public static (double Lo, double Hi) Zone(double distance, bool facing, double fouling, bool forward)
        {
            var a = facing ? distance : distance - fouling;
            var b = facing ? distance + fouling : distance;
            return forward ? (a, b) : (-b, -a);
        }

        /// <summary>
        /// How a train standing on [-<paramref name="trainLength"/>, 0] stands
        /// to a zone [<paramref name="lo"/>, <paramref name="hi"/>], moving
        /// toward 0 (<paramref name="towardZero"/>) or away from it.
        /// </summary>
        public static ClearCall Call(double lo, double hi, double trainLength, bool towardZero)
        {
            var rear = -trainLength;
            if (lo < -Slack && hi > rear + Slack)
                return new ClearCall(ClearState.Fouling, towardZero ? hi - rear : -lo);
            if (towardZero)
                return lo >= -Slack ? new ClearCall(ClearState.Ahead, Math.Max(0, lo)) : new ClearCall(ClearState.Clear, Math.Max(0, rear - hi));
            return hi <= rear + Slack ? new ClearCall(ClearState.Ahead, Math.Max(0, rear - hi)) : new ClearCall(ClearState.Clear, Math.Max(0, lo));
        }

        /// <summary>
        /// How a standing train on [-<paramref name="trainLength"/>, 0] stands to
        /// a zone: fouling, the shorter way out of it; otherwise in the clear,
        /// by the gap from its nearer end.
        /// </summary>
        public static ClearCall CallStanding(double lo, double hi, double trainLength)
        {
            var rear = -trainLength;
            if (lo < -Slack && hi > rear + Slack)
                return new ClearCall(ClearState.Fouling, Math.Min(hi - rear, -lo));
            return new ClearCall(ClearState.Clear, lo >= -Slack ? Math.Max(0, lo) : Math.Max(0, rear - hi));
        }

        /// <summary>
        /// How far along <paramref name="leg"/> (points from the switch outward)
        /// its centerline first stands <paramref name="spacing"/> from every
        /// other leg's; NaN when it never does along the points given.
        /// </summary>
        public static double FoulingPoint(IReadOnlyList<MapPoint> leg, IReadOnlyList<IReadOnlyList<MapPoint>> others, double spacing = Spacing, double step = 0.5)
        {
            if (leg == null || leg.Count < 2 || others == null || others.Count == 0)
                return double.NaN;
            var along = 0.0;
            var prevAlong = 0.0;
            var prevGap = Gap(leg[0], others);
            if (prevGap >= spacing)
                return 0;
            for (var i = 1; i < leg.Count; i++)
            {
                var a = leg[i - 1];
                var b = leg[i];
                var length = a.DistanceTo(b);
                if (length < 1e-6)
                    continue;
                var steps = Math.Max(1, (int)Math.Ceiling(length / step));
                for (var k = 1; k <= steps; k++)
                {
                    var t = (double)k / steps;
                    var p = new MapPoint(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
                    var here = along + length * t;
                    var gap = Gap(p, others);
                    if (gap >= spacing)
                        return gap - prevGap > 1e-9 ? prevAlong + (here - prevAlong) * (spacing - prevGap) / (gap - prevGap) : here;
                    prevAlong = here;
                    prevGap = gap;
                }
                along += length;
            }
            return double.NaN;
        }

        /// <summary>The distance from a point to the nearest of some polylines.</summary>
        public static double Gap(MapPoint p, IReadOnlyList<IReadOnlyList<MapPoint>> lines)
        {
            var best = double.PositiveInfinity;
            foreach (var line in lines)
            {
                if (line == null)
                    continue;
                if (line.Count == 1)
                    best = Math.Min(best, p.DistanceTo(line[0]));
                for (var i = 1; i < line.Count; i++)
                    best = Math.Min(best, ToSegment(p, line[i - 1], line[i]));
            }
            return best;
        }

        private static double ToSegment(MapPoint p, MapPoint a, MapPoint b)
        {
            var dx = b.X - a.X;
            var dz = b.Z - a.Z;
            var len2 = dx * dx + dz * dz;
            if (len2 < 1e-12)
                return p.DistanceTo(a);
            var t = Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Z - a.Z) * dz) / len2));
            return p.DistanceTo(new MapPoint(a.X + dx * t, a.Z + dz * t));
        }

        /// <summary>
        /// Which side each leg leaves to, looking from the stem toward the
        /// legs: "left", "right", and "straight" for a three-way's middle.
        /// <paramref name="into"/> is the stem's heading into the switch; each
        /// leg is given by a point a little way along it from <paramref name="at"/>.
        /// </summary>
        public static string[] Sides(MapPoint at, MapPoint into, IReadOnlyList<MapPoint> legs)
        {
            var n = legs.Count;
            var sides = new string[n];
            if (n < 2)
                return sides;
            var turn = new double[n];
            for (var i = 0; i < n; i++)
            {
                var dx = legs[i].X - at.X;
                var dz = legs[i].Z - at.Z;
                // The angle to the leg from the stem's heading, counterclockwise (left, seen from above) positive.
                turn[i] = Math.Atan2(into.X * dz - into.Z * dx, into.X * dx + into.Z * dz);
            }
            var order = new int[n];
            for (var i = 0; i < n; i++)
                order[i] = i;
            Array.Sort(order, (a, b) => turn[b].CompareTo(turn[a]));
            sides[order[0]] = "left";
            sides[order[n - 1]] = "right";
            for (var i = 1; i < n - 1; i++)
                sides[order[i]] = "straight";
            return sides;
        }

        /// <summary>A clearance call in words: "1½ cars to clear", "in the clear", "in 3 cars".</summary>
        public static string Words(ClearCall call)
        {
            switch (call.State)
            {
                case ClearState.Fouling:
                    return $"{CarLengths.Call(call.Distance, "under ¼ car")} to clear";
                case ClearState.Clear:
                    return "in the clear";
                default:
                    return $"in {CarLengths.Call(call.Distance, "under ¼ car")}";
            }
        }
    }
}
