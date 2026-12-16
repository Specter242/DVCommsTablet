using System;
using System.Collections.Generic;
using System.Diagnostics;
using CommsTablet.Core.Booklet;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Map
{
    /// <summary>
    /// The game's track network as the engine-free graph the station
    /// booklet's pages are matched to (<see cref="Core.Booklet.Booklet"/>):
    /// tracks and switches indexed both ways. AI Engineer's <c>Network</c>
    /// (c6e6207, src/AIEngineer/Game/Network.cs) stripped to the graph:
    /// tracks, plain joints, turntable bridges left unjoined, and switches,
    /// with what the router prices (yards, passing sidings, and double
    /// track, as at 71bf1ac); its speed curves, nearest-track grid, and
    /// export are left out. Built once per loaded world (<see cref="MapWorld"/>).
    /// </summary>
    internal sealed class TrackNetwork
    {
        private readonly Dictionary<RailTrack, int> trackIndex = new Dictionary<RailTrack, int>();
        private readonly Dictionary<Junction, int> junctionIndex = new Dictionary<Junction, int>();

        private TrackNetwork() { }

        public TrackGraph Graph { get; private set; }

        public RailTrack[] Tracks { get; private set; }

        public Junction[] Junctions { get; private set; }

        private TrackShapes shapes;

        /// <summary>The tracks' heights, grades, and limits, each read the first time it is wanted.</summary>
        public TrackShapes Shapes => shapes ?? (shapes = new TrackShapes(this));

        public bool TryGetTrack(RailTrack track, out int index) => trackIndex.TryGetValue(track, out index);

        public bool TryGetJunction(Junction junction, out int index) => junctionIndex.TryGetValue(junction, out index);

        public static TrackNetwork Build()
        {
            var watch = Stopwatch.StartNew();
            var network = new TrackNetwork();
            var tracks = RailTrackRegistryBase.RailTracks;
            var junctions = RailTrackRegistryBase.Junctions;
            var builder = new TrackGraphBuilder();
            var usable = new List<RailTrack>(tracks.Length);
            var yardNumbers = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var track in tracks)
            {
                if (track == null)
                    continue;
                var set = track.GetKinkedPointSet();
                if (set == null || set.points == null || set.points.Length < 2 || !(set.span > 0.01))
                    continue;
                var first = set.points[0].position;
                var last = set.points[set.points.Length - 1].position;
                var index = builder.AddTrack(set.span, new MapPoint(first.x, first.z), new MapPoint(last.x, last.z));
                network.trackIndex[track] = index;
                var role = LinePreference.RoleOf(track.name);
                builder.SetLine(index, role, CourseOf(set.points));
                // Double Track names its passing loops so that the game takes every siding for one yard's: they are the line, not a yard.
                if (role == LineRole.None && TryReadYard(track, out var yard, out var carTrack))
                {
                    if (!yardNumbers.TryGetValue(yard, out var number))
                        yardNumbers[yard] = number = yardNumbers.Count;
                    builder.SetYard(index, number, carTrack);
                }
                usable.Add(track);
            }

            // A turntable's bridge rejoins whichever tracks it is turned to, so
            // the graph built now would go stale: bridges are left unjoined, as
            // dead ends both ways.
            var bridges = new HashSet<RailTrack>();
            foreach (var turntable in UnityEngine.Object.FindObjectsOfType<TurntableRailTrack>())
            {
                if (turntable != null && turntable.Track != null)
                    bridges.Add(turntable.Track);
            }

            // Plain joints: each track end tied straight to another's.
            foreach (var track in usable)
            {
                if (bridges.Contains(track))
                    continue;
                var index = network.trackIndex[track];
                if (track.inJunction == null && track.inBranch?.track != null && !bridges.Contains(track.inBranch.track)
                    && network.trackIndex.TryGetValue(track.inBranch.track, out var other))
                    builder.Join(index, TrackEnd.Start, other, track.inBranch.first ? TrackEnd.Start : TrackEnd.End);
                if (track.outJunction == null && track.outBranch?.track != null && !bridges.Contains(track.outBranch.track)
                    && network.trackIndex.TryGetValue(track.outBranch.track, out other))
                    builder.Join(index, TrackEnd.End, other, track.outBranch.first ? TrackEnd.Start : TrackEnd.End);
            }

            // Switches: the stem to each branch, in the game's branch order.
            var usableJunctions = new List<Junction>();
            foreach (var junction in junctions)
            {
                if (junction == null || junction.inBranch?.track == null || junction.outBranches == null || junction.outBranches.Count == 0)
                    continue;
                if (!network.trackIndex.TryGetValue(junction.inBranch.track, out var stem))
                    continue;
                var branches = new (int, TrackEnd)[junction.outBranches.Count];
                var ok = true;
                for (var b = 0; b < branches.Length; b++)
                {
                    var branch = junction.outBranches[b];
                    if (branch?.track == null || !network.trackIndex.TryGetValue(branch.track, out var bt))
                    {
                        ok = false;
                        break;
                    }
                    branches[b] = (bt, branch.first ? TrackEnd.Start : TrackEnd.End);
                }
                if (!ok)
                    continue;
                var pos = junction.position - WorldMover.currentMove;
                var j = builder.AddJunction(stem, junction.inBranch.first ? TrackEnd.Start : TrackEnd.End, branches, new MapPoint(pos.x, pos.z));
                network.junctionIndex[junction] = j;
                usableJunctions.Add(junction);
            }

            network.Graph = builder.Build();
            network.Tracks = usable.ToArray();
            int passing = 0, doubled = 0;
            for (var t = 0; t < usable.Count; t++)
            {
                passing += network.Graph.Preference.SidingShare(t) > 0 ? 1 : 0;
                doubled += network.Graph.Preference.IsDouble(t) ? 1 : 0;
            }
            network.Junctions = usableJunctions.ToArray();
            Main.Mod?.Logger.Log($"Map: track network of {usable.Count} tracks, {usableJunctions.Count} switches, {bridges.Count} turntables left out, {passing} tracks of passing sidings, {doubled} of double track, built in {watch.ElapsedMilliseconds} ms");
            return network;
        }

        /// <summary>A track's course for <see cref="LinePreference"/>: every tenth point (5 m), and the last.</summary>
        private static MapPoint[] CourseOf(DV.PointSet.EquiPointSet.Point[] points)
        {
            const int step = 10;
            var last = points.Length - 1;
            var course = new MapPoint[(last + step - 1) / step + 1];
            for (var i = 0; i < course.Length; i++)
            {
                var p = points[Math.Min(i * step, last)].position;
                course[i] = new MapPoint(p.x, p.z);
            }
            return course;
        }

        /// <summary>The yard a track is in, by its name or the game's logic track, and whether cars are set out on it.</summary>
        private static bool TryReadYard(RailTrack track, out string yard, out bool carTrack)
        {
            if (YardTrackName.TryReadStation(track.name, out yard, out carTrack))
                return true;
            try
            {
                var id = track.LogicTrack()?.ID;
                if (id == null || id.IsGeneric() || string.IsNullOrEmpty(id.yardId))
                    return false;
                yard = id.yardId;
                var parts = id.FullID.Split('-');
                carTrack = parts[parts.Length - 1] != YardTrackName.MainLineKind;
                return true;
            }
            catch (Exception)
            {
                // A custom map's odd track may have no logic track.
                return false;
            }
        }
    }
}
