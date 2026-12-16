using System;
using System.Collections.Generic;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Core.Ahead
{
    /// <summary>
    /// Which leg of each switch the line runs on over (#299). A map gives one
    /// turnout limit to every leg of a switch, the line's own included: taken
    /// literally, the main would drop to 10 mph at every siding. The leg
    /// between the fastest tracks, or the straighter of two alike, is the
    /// line's, whatever the map names it; AI Engineer goes by the same rule
    /// (its PostedSpeed), so the two agree. Engine-free.
    /// </summary>
    public static class RunningLegs
    {
        /// <summary>The longest track at a switch taken for one of its legs, in meters.</summary>
        private const double LongestLeg = 80;
        /// <summary>Switches one right after another followed to reach plain track.</summary>
        private const int MostSwitches = 8;

        /// <param name="graph">The network.</param>
        /// <param name="posted">Each track's limits from the map, or null.</param>
        /// <param name="turn">How far a track turns from end to end, in radians.</param>
        public static bool[] Find(TrackGraph graph, IReadOnlyList<PostedLimits> posted, Func<int, double> turn)
        {
            var isLeg = new bool[graph.TrackCount];
            for (var j = 0; j < graph.JunctionCount; j++)
                foreach (var (track, _) in graph.Junction(j).Branches)
                    isLeg[track] = posted[track] != null && graph.Length(track) <= LongestLeg;

            var running = new bool[graph.TrackCount];
            for (var j = 0; j < graph.JunctionCount; j++)
            {
                var junction = graph.Junction(j);
                var stem = Reached(graph, posted, isLeg, junction.StemTrack, junction.StemEnd, MostSwitches);
                var best = -1;
                double bestSpeed = 0, bestTurn = 0;
                foreach (var (track, end) in junction.Branches)
                {
                    if (!isLeg[track])
                        continue;
                    var speed = Math.Min(stem, Beyond(graph, posted, isLeg, track, end.Other(), MostSwitches));
                    if (best >= 0 && speed < bestSpeed)
                        continue;
                    var turns = Math.Abs(turn(track));
                    if (best >= 0 && speed == bestSpeed && turns >= bestTurn)
                        continue;
                    best = track;
                    bestSpeed = speed;
                    bestTurn = turns;
                }
                if (best >= 0)
                    running[best] = true;
            }
            return running;
        }

        /// <summary>The fastest plain track's limit past this end of a track; 0 at a dead end or where the map gives none.</summary>
        private static double Beyond(TrackGraph graph, IReadOnlyList<PostedLimits> posted, bool[] isLeg, int track, TrackEnd end, int depth)
        {
            var best = 0.0;
            if (depth > 0)
                foreach (var link in graph.Links(track, end))
                    best = Math.Max(best, Reached(graph, posted, isLeg, link.Track, link.End, depth - 1));
            return best;
        }

        private static double Reached(TrackGraph graph, IReadOnlyList<PostedLimits> posted, bool[] isLeg, int track, TrackEnd end, int depth)
        {
            if (isLeg[track])
                return Beyond(graph, posted, isLeg, track, end.Other(), depth);
            var limits = posted[track];
            if (limits == null)
                return 0;
            var at = graph.OffsetOf(track, end);
            return Math.Min(limits.ForwardLimits.LimitAt(at), limits.BackwardLimits.LimitAt(at));
        }
    }
}
