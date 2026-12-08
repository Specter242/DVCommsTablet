using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Spot;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Check
{
    /// <summary>
    /// The SPOT tab's engine-free logic (#193): distances called in 40-foot car
    /// lengths, the first car ahead of a train's end, and where a job's track
    /// lies along the path and how far the train has still to go.
    /// </summary>
    internal static class SpotChecks
    {
        private static Action<bool, string, string> report;

        private static void check(bool ok, string what, string detail = null) => report(ok, what, detail);

        internal static void Run(Action<bool, string, string> reportTo)
        {
            report = reportTo;
            Calls();
            FirstCar();
            Spot();
        }

        private static double Cars(double n) => n * CarLengths.Meters;

        private static void Calls()
        {
            check(Math.Abs(CarLengths.Meters - 12.192) < 1e-9, "SPOT: a car length is a 40-foot boxcar, 12.192 m");
            check(CarLengths.Call(Cars(10.2), "—") == "10 cars" && CarLengths.Call(Cars(4.6), "—") == "5 cars" && CarLengths.Call(Cars(3), "—") == "3 cars",
                "SPOT: from three cars out, whole cars", $"{CarLengths.Call(Cars(10.2), "—")} {CarLengths.Call(Cars(4.6), "—")}");
            check(CarLengths.Call(Cars(2.3), "—") == "2½ cars" && CarLengths.Call(Cars(2), "—") == "2 cars" && CarLengths.Call(Cars(1.4), "—") == "1½ cars"
                && CarLengths.Call(Cars(1.1), "—") == "1 car",
                "SPOT: from three cars to one, halves", $"{CarLengths.Call(Cars(2.3), "—")} {CarLengths.Call(Cars(1.4), "—")} {CarLengths.Call(Cars(1.1), "—")}");
            check(CarLengths.Call(Cars(0.8), "—") == "¾ car" && CarLengths.Call(Cars(0.5), "—") == "½ car" && CarLengths.Call(Cars(0.2), "—") == "¼ car",
                "SPOT: under one car, quarters", $"{CarLengths.Call(Cars(0.8), "—")} {CarLengths.Call(Cars(0.5), "—")} {CarLengths.Call(Cars(0.2), "—")}");
            check(CarLengths.Call(1.0, "together") == "together" && CarLengths.Call(-Cars(2), "—") == "2 cars",
                "SPOT: under an eighth of a car is called as none; a negative distance by its size");
            check(CarLengths.Rounded(Cars(2.74)) == 2.5 && CarLengths.Rounded(Cars(2.76)) == 3 && CarLengths.Rounded(Cars(0.86)) == 0.75 && CarLengths.Rounded(Cars(0.9)) == 1,
                "SPOT: the steps change at 2¾ and ⅞ of a car");
        }

        // lead (300 m) -> switch -> siding (184 m, a dead end)
        //                        \-> main (1000 m, on to a dead end too)
        private static (TrackGraph Graph, int Lead, int Siding, int Main) Yard()
        {
            var b = new TrackGraphBuilder();
            int lead = b.AddTrack(300, new MapPoint(0, 0), new MapPoint(300, 0));
            int siding = b.AddTrack(184, new MapPoint(300, 0), new MapPoint(484, 10));
            int main = b.AddTrack(1000, new MapPoint(300, 0), new MapPoint(1300, 0));
            b.AddJunction(lead, TrackEnd.End, new[] { (siding, TrackEnd.Start), (main, TrackEnd.Start) }, new MapPoint(300, 0));
            return (b.Build(), lead, siding, main);
        }

        private static void FirstCar()
        {
            var (g, lead, siding, main) = Yard();
            var path = AheadPath.Aligned(g, new TrackPosition(lead, 250), TrackDirection.Forward, 250, _ => 0);
            var spans = new Dictionary<int, List<CarSpan>>
            {
                [siding] = new List<CarSpan> { new CarSpan(60, 74, 7), new CarSpan(40, 54, 3) },
                [main] = new List<CarSpan> { new CarSpan(10, 24, 9) },
                [lead] = new List<CarSpan> { new CarSpan(100, 114, 1) },
            };
            check(Approach.FirstCar(path, spans, out var d, out var car) && car == 3 && Math.Abs(d - 90) < 1e-9,
                "SPOT: the first car ahead is the nearest on the switch's way, past the switch; a car behind the end is not ahead", $"{car} at {d}");
            var thrown = AheadPath.Aligned(g, new TrackPosition(lead, 250), TrackDirection.Forward, 250, _ => 1);
            check(Approach.FirstCar(thrown, spans, out d, out car) && car == 9 && Math.Abs(d - 60) < 1e-9, "SPOT: thrown, the switch leads to the other track's car", $"{car} at {d}");
            var back = AheadPath.Aligned(g, new TrackPosition(lead, 250), TrackDirection.Backward, 250, _ => 0);
            check(Approach.FirstCar(back, spans, out d, out car) && car == 1 && Math.Abs(d - 136) < 1e-9, "SPOT: run backward, a car is met at its high end", $"{car} at {d}");
            var touching = new Dictionary<int, List<CarSpan>> { [lead] = new List<CarSpan> { new CarSpan(249.5, 263, 4) } };
            check(Approach.FirstCar(path, touching, out d, out car) && car == 4 && d == 0, "SPOT: a car already at the coupler is at 0");
            check(!Approach.FirstCar(path, new Dictionary<int, List<CarSpan>>(), out _, out car) && car == -1, "SPOT: no car ahead, none found");
        }

        private static void Spot()
        {
            var (g, lead, siding, _) = Yard();
            // The train's end 40 m short of the switch, heading for the siding.
            var path = AheadPath.Aligned(g, new TrackPosition(lead, 260), TrackDirection.Forward, 800, _ => 0);
            check(SpotLine.Find(path, siding, g.Length, out var line) && line.Entry == 40 && line.Exit == 224 && line.Buffer,
                "SPOT: the siding starts at the switch, 40 m on, and ends at its buffer", $"{line.Entry} {line.Exit} {line.Buffer}");
            // Job bogies 3 m and 40 m back from the end: the last needs 80 m more, and the end may go 224 m to the buffer.
            check(line.More(40) == 80 && line.Room(3) == 224, "SPOT: how far more for the last bogie, and the room to the buffer", $"{line.More(40)} {line.Room(3)}");

            // The end 150 m into the siding, run backward out of it: the siding's entry is 150 m behind the end.
            var inside = AheadPath.Aligned(g, new TrackPosition(siding, 150), TrackDirection.Forward, 800, _ => 0);
            check(SpotLine.Find(inside, siding, g.Length, out line) && line.Entry == -150 && line.Exit == 34 && line.Buffer,
                "SPOT: from inside the track, its entry lies behind the end", $"{line.Entry} {line.Exit}");
            check(line.More(140) <= 0 && line.More(160) == 10, "SPOT: a bogie inside needs nothing more; one 10 m out needs 10 m");
            var backward = AheadPath.Aligned(g, new TrackPosition(siding, 150), TrackDirection.Backward, 800, _ => 0);
            check(SpotLine.Find(backward, siding, g.Length, out line) && line.Entry == -34 && line.Exit == 150 && !line.Buffer && line.Room(5) == 155,
                "SPOT: facing the switch, the track runs on: the room ends when the nearest bogie leaves it", $"{line.Entry} {line.Exit} {line.Buffer} {line.Room(5)}");
            var away = AheadPath.Aligned(g, new TrackPosition(lead, 260), TrackDirection.Forward, 800, _ => 1);
            check(!SpotLine.Find(away, siding, g.Length, out _), "SPOT: a switch set the other way, the track is not on the path");
        }
    }
}
