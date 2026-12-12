using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Consist;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Check
{
    /// <summary>Optional Mono measurements. Setup and warmup are outside the measured loop.</summary>
    internal static class Benchmarks
    {
        internal static void Run()
        {
            var graph = new TrackGraphBuilder();
            for (var i = 0; i < 50; i++)
            {
                graph.AddTrack(500, new MapPoint(i * 500, 0), new MapPoint(i * 500 + 500, 0));
                if (i > 0)
                    graph.Join(i - 1, TrackEnd.End, i, TrackEnd.Start);
            }
            var path = AheadPath.Aligned(graph.Build(), new TrackPosition(0, 0), TrackDirection.Forward, 25000, j => 0);
            var offsets = Enumerable.Range(0, 51).Select(x => x * 10d).ToArray();
            var shape = TrackShape.From(offsets, new double[51], offsets.Select(x => new MapPoint(x, 0)).ToArray(), null);
            var profile = AheadProfile.Build(path, t => shape);
            Measure("25 km ETA, 150 cars", 400, () => RunEstimate.Compute(profile, 2100, 2100, 15));

            var cars = Enumerable.Range(0, 150).Select(i => new CarFacts
                { Cylinder = 0, Pipe = 5, Reservoir = 5, Length = 14, JobId = (i / 5).ToString() }).ToList();
            var joints = Enumerable.Repeat(new JointFacts { HosesJoined = true, CocksOpen = true, Coupled = true }, 149).ToList();
            var summary = new ConsistSummary();
            var starts = new List<int>();
            var widths = new List<float>();
            var cuts = new List<Cut>();
            var spare = new List<Cut>();
            Measure("150 cars, totals, cuts and strip", 10000, () =>
            {
                ConsistMath.Summarize(cars, joints, false, false, summary);
                ConsistMath.GroupCuts(cars, cuts, spare);
                TrainStrip.Layout(cars, joints, 1032, widths, starts);
            });
        }

        private static void Measure(string label, int count, Action work)
        {
            for (var i = 0; i < 12; i++)
                work();
            var clock = new Stopwatch();
            var before = GC.GetAllocatedBytesForCurrentThread();
            clock.Start();
            for (var i = 0; i < count; i++)
                work();
            clock.Stop();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine($"{label} averaged {clock.Elapsed.TotalMilliseconds / count:F3} ms and {bytes / count} bytes per call");
        }
    }
}
