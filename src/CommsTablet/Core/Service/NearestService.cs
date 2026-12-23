using System;
using System.Collections.Generic;
using CommsTablet.Core.Spot;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Core.Service
{
    /// <summary>The way to a service point found by <see cref="NearestService"/>.</summary>
    public readonly struct ServiceWay
    {
        /// <summary>The target's index (the caller's, from its <see cref="CarSpan.Car"/>).</summary>
        public readonly int Target;
        /// <summary>Along the track from the start, in meters.</summary>
        public readonly double Distance;
        /// <summary>The switches met at their points on the way that lie for another leg: to be thrown.</summary>
        public readonly int Throws;
        /// <summary>Which start it was found from (the caller's order).</summary>
        public readonly int Start;

        public ServiceWay(int target, double distance, int throws, int start)
        {
            Target = target;
            Distance = distance;
            Throws = throws;
            Start = start;
        }

        public bool Lined => Throws == 0;

        public override string ToString() => $"#{Target} {Distance:F0} m, {Throws} to throw, from {Start}";
    }

 public static class NearestService
    {
        private struct State
        {
            internal int Track;
            internal TrackDirection Direction;
            internal double Offset, Distance;
            internal int Throws, Start;
            internal bool IsStart;
        }

        /// <summary>
        /// Every target within <paramref name="reach"/>, its nearest way, into
        /// <paramref name="best"/> by its index.
        /// </summary>
        public static void Search(TrackGraph graph, IReadOnlyList<(TrackPosition At, TrackDirection Outward)> starts,
            IReadOnlyDictionary<int, List<CarSpan>> targets, Func<int, int> selectedBranch, double reach, Dictionary<int, ServiceWay> best)
        {
            best.Clear();
            var settled = new Dictionary<(int, TrackDirection), double>();
            var heap = new List<State>();
            for (var i = 0; i < starts.Count; i++)
                Push(heap, new State { Track = starts[i].At.Track, Direction = starts[i].Outward, Offset = starts[i].At.Offset, Distance = 0, Throws = 0, Start = i, IsStart = true });
            while (heap.Count > 0)
            {
                var s = Pop(heap);
                if (s.Distance > reach)
                    break;
                // A track entered at an end is done once, the nearest way; a start stands mid-track.
                if (!s.IsStart)
                {
                    if (settled.ContainsKey((s.Track, s.Direction)))
                        continue;
                    settled[(s.Track, s.Direction)] = s.Distance;
                }
                var length = graph.Length(s.Track);
                var forward = s.Direction == TrackDirection.Forward;
                // The targets on this track ahead of the offset.
                if (targets.TryGetValue(s.Track, out var spans))
                {
                    foreach (var span in spans)
                    {
                        double d;
                        if (span.Low <= s.Offset && s.Offset <= span.High)
                            d = 0;
                        else if (forward && span.Low > s.Offset)
                            d = span.Low - s.Offset;
                        else if (!forward && span.High < s.Offset)
                            d = s.Offset - span.High;
                        else
                            continue;
                        var total = s.Distance + d;
                        if (total <= reach && (!best.TryGetValue(span.Car, out var was) || total < was.Distance))
                            best[span.Car] = new ServiceWay(span.Car, total, s.Throws, s.Start);
                    }
                }
                // On through the track's end.
                var exit = s.Direction.ExitEnd();
                var run = forward ? length - s.Offset : s.Offset;
                var at = s.Distance + Math.Max(0, run);
                if (at > reach)
                    continue;
                var links = graph.Links(s.Track, exit);
                if (links.Length == 0)
                    continue;
                var facing = false;
                var selected = -1;
                if (links[0].NeedsJunction)
                {
                    var info = graph.Junction(links[0].Junction);
                    facing = info.StemTrack == s.Track && info.StemEnd == exit;
                    if (facing)
                        selected = selectedBranch(links[0].Junction);
                }
                foreach (var link in links)
                {
                    var throws = s.Throws + (facing && link.Branch != selected ? 1 : 0);
                    var next = new State
                    {
                        Track = link.Track,
                        Direction = link.End.DirectionInto(),
                        Offset = graph.OffsetOf(link.Track, link.End),
                        Distance = at,
                        Throws = throws,
                        Start = s.Start,
                    };
                    if (settled.ContainsKey((next.Track, next.Direction)))
                        continue;
                    Push(heap, next);
                }
            }
        }

        /// <summary>
        /// The targets the train stands over, into <paramref name="best"/> as here:
        /// a search outward from its ends misses one wholly under its middle (#493).
        /// </summary>
        public static void Under(IReadOnlyList<(int Track, double From, double To)> train, IReadOnlyDictionary<int, List<CarSpan>> targets, Dictionary<int, ServiceWay> best)
        {
            foreach (var (track, from, to) in train)
            {
                if (!targets.TryGetValue(track, out var spans))
                    continue;
                foreach (var span in spans)
                    if (span.Low <= Math.Max(from, to) && span.High >= Math.Min(from, to) && (!best.TryGetValue(span.Car, out var was) || was.Distance > 0))
                        best[span.Car] = new ServiceWay(span.Car, 0, 0, 0);
            }
        }

        // A binary heap on distance.
        private static void Push(List<State> heap, State s)
        {
            heap.Add(s);
            var i = heap.Count - 1;
            while (i > 0)
            {
                var p = (i - 1) / 2;
                if (heap[p].Distance <= heap[i].Distance)
                    break;
                (heap[p], heap[i]) = (heap[i], heap[p]);
                i = p;
            }
        }

        private static State Pop(List<State> heap)
        {
            var top = heap[0];
            var last = heap[heap.Count - 1];
            heap.RemoveAt(heap.Count - 1);
            if (heap.Count > 0)
            {
                heap[0] = last;
                var i = 0;
                while (true)
                {
                    var l = 2 * i + 1;
                    var r = l + 1;
                    var m = i;
                    if (l < heap.Count && heap[l].Distance < heap[m].Distance)
                        m = l;
                    if (r < heap.Count && heap[r].Distance < heap[m].Distance)
                        m = r;
                    if (m == i)
                        break;
                    (heap[m], heap[i]) = (heap[i], heap[m]);
                    i = m;
                }
            }
            return top;
        }
    }
}
