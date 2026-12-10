using System;
using System.Collections.Generic;
using CommsTablet.Core.Spot;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Map
{
    /// <summary>
    /// Each switch's clearance point along each of its legs, and which side
    /// each leg leaves to (#202), from the track geometry: the game's switches
    /// carry no clearance or fouling point. Worked out once a switch, for the
    /// network it was read from. It only reads.
    /// </summary>
    internal static class SwitchGeometry
    {
        internal sealed class Info
        {
            /// <summary>Each leg's fouling length from the points, in meters.</summary>
            internal double[] Fouling;
            /// <summary>Whether each leg's length came from the legs parting, else <see cref="SwitchClearance.Fallback"/>.</summary>
            internal bool[] Measured;
            /// <summary>Each leg's side seen from the stem: "left", "right", "straight".</summary>
            internal string[] Sides;
        }

        /// <summary>How far along a leg its side is judged.</summary>
        private const double SideAt = 15;

        private static readonly Dictionary<int, Info> known = new Dictionary<int, Info>();
        private static TrackNetwork readFrom;

        internal static void Forget()
        {
            known.Clear();
            readFrom = null;
        }

        internal static Info Of(TrackNetwork network, int junction)
        {
            if (network != readFrom)
            {
                known.Clear();
                readFrom = network;
            }
            if (known.TryGetValue(junction, out var info))
                return info;
            info = Work(network, junction);
            known[junction] = info;
            return info;
        }

        private static Info Work(TrackNetwork network, int junction)
        {
            var j = network.Graph.Junction(junction);
            var n = j.Branches.Length;
            var info = new Info { Fouling = new double[n], Measured = new bool[n], Sides = new string[n] };
            var legs = new List<MapPoint>[n];
            for (var b = 0; b < n; b++)
                legs[b] = Walk(network, j.Branches[b].Track, j.Branches[b].End, SwitchClearance.Longest + 20);
            for (var b = 0; b < n; b++)
            {
                var others = new List<IReadOnlyList<MapPoint>>();
                for (var o = 0; o < n; o++)
                    if (o != b)
                        others.Add(legs[o]);
                var leg = Trim(legs[b], SwitchClearance.Longest);
                var f = SwitchClearance.FoulingPoint(leg, others);
                info.Measured[b] = !double.IsNaN(f);
                info.Fouling[b] = double.IsNaN(f) ? SwitchClearance.Fallback : f;
            }
            var stem = Walk(network, j.StemTrack, j.StemEnd, SideAt);
            if (stem.Count >= 2)
            {
                var at = stem[0];
                var back = stem[stem.Count - 1];
                var into = new MapPoint(at.X - back.X, at.Z - back.Z);
                var ends = new List<MapPoint>(n);
                for (var b = 0; b < n; b++)
                {
                    var leg = Trim(legs[b], SideAt);
                    ends.Add(leg.Count > 0 ? leg[leg.Count - 1] : at);
                }
                info.Sides = SwitchClearance.Sides(at, into, ends);
            }
            return info;
        }

        /// <summary>The points of the track from one end inward, on across plain joints, for <paramref name="length"/> meters.</summary>
        private static List<MapPoint> Walk(TrackNetwork network, int track, TrackEnd from, double length)
        {
            var points = new List<MapPoint>();
            var run = 0.0;
            for (var guard = 0; guard < 16 && track >= 0; guard++)
            {
                var rail = network.Tracks[track];
                var set = rail != null ? rail.GetKinkedPointSet() : null;
                if (set == null || set.points == null || set.points.Length < 2)
                    break;
                var p = set.points;
                var forward = from == TrackEnd.Start;
                for (var k = 0; k < p.Length; k++)
                {
                    var q = p[forward ? k : p.Length - 1 - k].position;
                    var m = new MapPoint(q.x, q.z);
                    if (points.Count > 0)
                    {
                        var d = points[points.Count - 1].DistanceTo(m);
                        if (d < 1e-4)
                            continue;
                        run += d;
                    }
                    points.Add(m);
                    if (run >= length)
                        return points;
                }
                // On only across a plain joint: a switch is another switch's business.
                var links = network.Graph.Links(track, from.Other());
                if (links.Length != 1 || links[0].NeedsJunction)
                    break;
                track = links[0].Track;
                from = links[0].End;
            }
            return points;
        }

        private static List<MapPoint> Trim(List<MapPoint> line, double length)
        {
            var run = 0.0;
            for (var i = 1; i < line.Count; i++)
            {
                run += line[i - 1].DistanceTo(line[i]);
                if (run >= length)
                    return line.GetRange(0, i + 1);
            }
            return line;
        }
    }
}
