using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;

namespace CommsTablet.Core.Spot
{
    /// <summary>A stretch of a track where a waybill's cars are spotted, in meters along the track.</summary>
    public readonly struct SpotStretch
    {
        public readonly int Track;
        public readonly double From, To;

        public SpotStretch(int track, double from, double to)
        {
            Track = track;
            From = Math.Min(from, to);
            To = Math.Max(from, to);
        }
    }

    /// <summary>A stretch along the line through the train, in meters out of the train's first end: the train lies on [-length, 0].</summary>
    public readonly struct SpotZone
    {
        public readonly double Lo, Hi;

        public SpotZone(double lo, double hi)
        {
            Lo = lo;
            Hi = hi;
        }

        /// <summary>How far the zone lies from a train of this length, 0 where they overlap.</summary>
        public double Away(double trainLength) => Lo > 0 ? Lo : Hi < -trainLength ? -trainLength - Hi : 0;

        /// <summary>The same zone measured out of the train's last end.</summary>
        public SpotZone FromLast(double trainLength) => new SpotZone(-trainLength - Hi, -trainLength - Lo);
    }

    /// <summary>
    /// Where a MurphyOps waybill's cars are spotted (#298): a destination is
    /// one or more stretches of track, often over two tracks end to end, and
    /// a car is on it once either bogie stands within one. Engine-free.
    /// </summary>
    public static class WaybillSpot
    {
        /// <summary>Stretches this close are one spot: the two sides of a joint between tracks.</summary>
        public const double Joint = 10;

        /// <summary>
        /// The spot's zones along the line through the train:
        /// <paramref name="outward"/> runs out of its first end,
        /// <paramref name="inward"/> from that end back along the train and on.
        /// In order, those touching or a joint apart made one.
        /// </summary>
        public static List<SpotZone> Zones(AheadPath outward, AheadPath inward, IReadOnlyList<SpotStretch> spots)
        {
            var found = new List<SpotZone>();
            Along(outward, true, spots, found);
            Along(inward, false, spots, found);
            found.Sort((a, b) => a.Lo.CompareTo(b.Lo));
            var merged = new List<SpotZone>();
            foreach (var z in found)
            {
                var last = merged.Count - 1;
                if (last >= 0 && z.Lo - merged[last].Hi <= Joint)
                    merged[last] = new SpotZone(merged[last].Lo, Math.Max(merged[last].Hi, z.Hi));
                else
                    merged.Add(z);
            }
            return merged;
        }

        private static void Along(AheadPath path, bool outward, IReadOnlyList<SpotStretch> spots, List<SpotZone> into)
        {
            foreach (var leg in path.Legs)
            {
                var low = Math.Min(leg.From, leg.To);
                var high = Math.Max(leg.From, leg.To);
                foreach (var s in spots)
                {
                    if (s.Track != leg.Track)
                        continue;
                    var a = Math.Max(low, s.From);
                    var b = Math.Min(high, s.To);
                    if (b < a)
                        continue;
                    var d1 = leg.Start + Math.Abs(a - leg.From);
                    var d2 = leg.Start + Math.Abs(b - leg.From);
                    var lo = Math.Min(d1, d2);
                    var hi = Math.Max(d1, d2);
                    into.Add(outward ? new SpotZone(lo, hi) : new SpotZone(-hi, -lo));
                }
            }
        }

        /// <summary>
        /// How much farther toward the measured end the cars must go for each
        /// to have a bogie on the spot, and how far they may go before one has
        /// none (or the train meets <paramref name="stop"/>). Each car's
        /// bogies are given as distances back from the measured end, the
        /// nearer first; the zone is in distances out of that end. All are on
        /// while More is 0 or less and Room 0 or more; with More over Room
        /// they do not fit the spot together.
        /// </summary>
        public static (double More, double Room) Moves(SpotZone zone, double stop, IReadOnlyList<(double Near, double Far)> bogies)
        {
            var more = double.NegativeInfinity;
            var room = double.IsNaN(stop) ? double.PositiveInfinity : stop;
            foreach (var (near, far) in bogies)
            {
                more = Math.Max(more, zone.Lo + near);
                room = Math.Min(room, zone.Hi + far);
            }
            return (more, room);
        }
    }
}
