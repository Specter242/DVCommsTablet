using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Spot;
using CommsTablet.Core.Tracks;
using DV.ThingTypes;
using UnityEngine;

namespace CommsTablet.Map
{
    /// <summary>A pit stop on the track network: where along which track, what it sells, and its station.</summary>
    internal sealed class ServiceStop
    {
        internal int Track;
        internal double Low, High;
        internal readonly HashSet<ResourceType> Sells = new HashSet<ResourceType>();
        internal string Name;
    }

    /// <summary>
    /// The game's pit stops placed on the track network (#200, "next water or
    /// fuel stop"): water and fuel are sold only there (each
    /// <c>PitStopStation</c>'s resource modules). Each is placed by its
    /// trigger's middle on the nearest track, its length along it; the next
    /// one selling a supply is the first met along the switches as they lie
    /// from the train's end (<see cref="Approach.FirstCar"/>, the pit stop
    /// standing in for a car). The game loads a pit stop only near the player,
    /// so a table recorded from the game places the rest. It only reads.
    /// </summary>
    internal static class ServiceStops
    {
        /// <summary>How far ahead a stop is looked for.</summary>
        internal const double Reach = 25000;
        /// <summary>A pit stop farther than this from any track is not placed.</summary>
        private const float Nearest = 25f;

        private static readonly List<ServiceStop> stops = new List<ServiceStop>();
        private static readonly Dictionary<int, List<CarSpan>> spans = new Dictionary<int, List<CarSpan>>();
        /// <summary>Every pit stop known: the table, and those seen loaded, by where they stand.</summary>
        private static readonly Dictionary<(int, int), PitStopTable.Entry> known = new Dictionary<(int, int), PitStopTable.Entry>();
        private static TrackNetwork placedOn;
        private static int placedCount = -1;
        private static float checkedAt = float.NegativeInfinity;

        internal static IReadOnlyList<ServiceStop> All => stops;

        /// <summary>Each pit stop's stretch of track, by track, its index into <see cref="All"/>.</summary>
        internal static IReadOnlyDictionary<int, List<CarSpan>> Spans => spans;

        internal static void Forget()
        {
            stops.Clear();
            spans.Clear();
            known.Clear();
            placedOn = null;
            placedCount = -1;
            checkedAt = float.NegativeInfinity;
        }

        private static (int, int) Key(Vector3 at) => (Mathf.RoundToInt(at.x / 20f), Mathf.RoundToInt(at.z / 20f));

        /// <summary>
        /// Places the pit stops when the network changed or one not known
        /// before was seen (looked at every ten seconds). The game loads a
        /// pit stop only near the player, so those in the table recorded from
        /// the game stand in for the rest, and any seen loaded is kept.
        /// </summary>
        internal static void Refresh(TrackNetwork network)
        {
            if (network == null)
                return;
            if (network == placedOn && Time.unscaledTime - checkedAt < 10f)
                return;
            checkedAt = Time.unscaledTime;
            if (known.Count == 0)
                foreach (var e in PitStopTable.All)
                    known[Key(e.Middle)] = e;
            foreach (var station in UnityEngine.Object.FindObjectsOfType<PitStopStation>())
            {
                var seen = Seen(station);
                if (seen != null)
                    known[Key(seen.Value.Middle)] = seen.Value;
            }
            if (network == placedOn && known.Count == placedCount)
                return;
            placedOn = network;
            placedCount = known.Count;
            stops.Clear();
            spans.Clear();
            foreach (var entry in known.Values)
            {
                var stop = Place(network, entry);
                if (stop == null)
                    continue;
                var index = stops.Count;
                stops.Add(stop);
                if (!spans.TryGetValue(stop.Track, out var list))
                    spans[stop.Track] = list = new List<CarSpan>();
                list.Add(new CarSpan(stop.Low, stop.High, index));
            }
        }

        /// <summary>A loaded pit stop as the table records one: its trigger's middle (without the origin shift), half its length, what it sells.</summary>
        internal static PitStopTable.Entry? Seen(PitStopStation station)
        {
            if (station == null || station.pitstop == null)
                return null;
            var sells = new List<ResourceType>();
            var modules = station.locoResourceModules != null ? station.locoResourceModules.resourceModules : null;
            if (modules != null)
                foreach (var m in modules)
                    if (m != null && !sells.Contains(m.resourceType))
                        sells.Add(m.resourceType);
            if (sells.Count == 0)
                return null;
            var bounds = new Bounds(station.pitstop.transform.position, Vector3.one);
            var any = false;
            foreach (var c in station.pitstop.GetComponents<Collider>())
            {
                if (c == null || !c.isTrigger)
                    continue;
                if (!any)
                    bounds = c.bounds;
                else
                    bounds.Encapsulate(c.bounds);
                any = true;
            }
            var half = Math.Max(10f, Math.Max(bounds.extents.x, bounds.extents.z));
            return new PitStopTable.Entry(bounds.center - WorldMover.currentMove, half, sells.ToArray());
        }

        private static ServiceStop Place(TrackNetwork network, PitStopTable.Entry entry)
        {
            var stop = new ServiceStop();
            foreach (var r in entry.Sells)
                stop.Sells.Add(r);
            if (!NearestTrack(network, entry.Middle, out var track, out var offset))
                return null;
            stop.Track = track;
            var length = network.Graph.Length(track);
            stop.Low = Math.Max(0, offset - entry.Half);
            stop.High = Math.Min(length, offset + entry.Half);
            stop.Name = StationNear(entry.Middle);
            return stop;
        }

        /// <summary>The track point nearest a place (world coordinates without the origin shift), and its offset along its track.</summary>
        private static bool NearestTrack(TrackNetwork network, Vector3 at, out int track, out double offset)
        {
            track = -1;
            offset = 0;
            var best = Nearest * Nearest;
            for (var t = 0; t < network.Tracks.Length; t++)
            {
                var rail = network.Tracks[t];
                var set = rail != null ? rail.GetKinkedPointSet() : null;
                if (set == null || set.points == null)
                    continue;
                var points = set.points;
                // A track whose start is farther than its own length (and the margin) cannot reach the place.
                var p0 = points[0].position;
                var reach = set.span + Nearest;
                var sx = (float)p0.x - at.x;
                var sz = (float)p0.z - at.z;
                if (sx * sx + sz * sz > reach * reach)
                    continue;
                for (var i = 0; i < points.Length; i++)
                {
                    var p = points[i].position;
                    var dx = (float)p.x - at.x;
                    var dz = (float)p.z - at.z;
                    var d = dx * dx + dz * dz;
                    if (d < best)
                    {
                        best = d;
                        track = t;
                        offset = points[i].span;
                    }
                }
            }
            return track >= 0;
        }

        private static string StationNear(Vector3 at)
        {
            string name = null;
            var best = float.PositiveInfinity;
            var all = StationController.allStations;
            if (all == null)
                return null;
            foreach (var s in all)
            {
                if (s == null || s.stationInfo == null)
                    continue;
                var d = (s.transform.position - WorldMover.currentMove - at).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    name = s.stationInfo.YardID;
                }
            }
            return best < 2000f * 2000f ? name : null;
        }

        /// <summary>The first pit stop along a path that sells one of <paramref name="wanted"/>, and how far; null with none in reach.</summary>
        internal static ServiceStop Next(AheadPath path, ICollection<ResourceType> wanted, out double distance)
        {
            distance = double.PositiveInfinity;
            if (path == null || stops.Count == 0)
                return null;
            // The first that sells one: those that don't are passed over by hiding them one by one.
            var hidden = new List<(int Track, CarSpan Span)>();
            try
            {
                while (Approach.FirstCar(path, spans, out var d, out var index))
                {
                    var stop = stops[index];
                    foreach (var w in wanted)
                        if (stop.Sells.Contains(w))
                        {
                            distance = d;
                            return stop;
                        }
                    var list = spans[stop.Track];
                    var at = list.FindIndex(s => s.Car == index);
                    hidden.Add((stop.Track, list[at]));
                    list.RemoveAt(at);
                }
                return null;
            }
            finally
            {
                foreach (var (track, span) in hidden)
                    spans[track].Add(span);
            }
        }
    }
}
