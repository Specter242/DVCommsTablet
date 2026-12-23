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
            Speeds();
            Switches();
            Waybills();
        }

        /// <summary>#298: a waybill's spot, over two tracks end to end, under and ahead of a train.</summary>
        private static void Waybills()
        {
            bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;
            // A lead, then an industry's two tracks end to end, the second laid the other way round (as Sylva Paperboard's are).
            var b1 = new TrackGraphBuilder();
            var lead = b1.AddTrack(300, new MapPoint(0, 0), new MapPoint(300, 0));
            var near = b1.AddTrack(50, new MapPoint(300, 0), new MapPoint(350, 0));
            var far = b1.AddTrack(100, new MapPoint(450, 0), new MapPoint(350, 0));
            b1.Join(lead, TrackEnd.End, near, TrackEnd.Start);
            b1.Join(near, TrackEnd.End, far, TrackEnd.End);
            var g = b1.Build();
            var spots = new[] { new SpotStretch(near, 10, 48), new SpotStretch(far, 20, 98) };

            // The first end at 250 m on the lead, heading for it; the train 60 m long behind.
            var outward = AheadPath.Aligned(g, new TrackPosition(lead, 250), TrackDirection.Forward, 1500, _ => 0);
            var inward = AheadPath.Aligned(g, new TrackPosition(lead, 250), TrackDirection.Backward, 1500, _ => 0);
            var zones = WaybillSpot.Zones(outward, inward, spots);
            check(zones.Count == 1 && Near(zones[0].Lo, 60) && Near(zones[0].Hi, 180), "a spot over two tracks is one zone ahead, up to its end on the second",
                string.Join(" ", zones.ConvertAll(z => $"{z.Lo}..{z.Hi}")));
            check(Near(zones[0].Away(60), 60), "it lies as far as its near edge");
            var last = zones[0].FromLast(60);
            check(Near(last.Lo, -240) && Near(last.Hi, -120), "from the train's other end it lies behind", $"{last.Lo}..{last.Hi}");

            // Standing across the joint: the first end 30 m into the second track.
            outward = AheadPath.Aligned(g, new TrackPosition(far, 70), TrackDirection.Backward, 1500, _ => 0);
            inward = AheadPath.Aligned(g, new TrackPosition(far, 70), TrackDirection.Forward, 1500, _ => 0);
            zones = WaybillSpot.Zones(outward, inward, spots);
            check(zones.Count == 1 && Near(zones[0].Lo, -70) && Near(zones[0].Hi, 50), "under the train it is still one zone",
                string.Join(" ", zones.ConvertAll(z => $"{z.Lo}..{z.Hi}")));
            check(Near(zones[0].Away(60), 0), "a zone under the train is no distance away");
            check(outward.End == AheadEnd.DeadEnd && Near(outward.Length, 70), "the line ends past it");

            // Two cars, bogies 2 and 10, 14 and 22 m behind the measured end.
            var cars = new[] { (2.0, 10.0), (14.0, 22.0) };
            var (more, room) = WaybillSpot.Moves(new SpotZone(40, 80), double.NaN, cars);
            check(Near(more, 54) && Near(room, 90), "the last car's leading bogie has to reach the spot; the first car's trailing one may not leave it", $"{more} {room}");
            (more, room) = WaybillSpot.Moves(new SpotZone(40, 80), 85, cars);
            check(Near(room, 85), "the line's end stops the train before the spot's does");
            (more, room) = WaybillSpot.Moves(new SpotZone(-12, -8), double.NaN, cars);
            check(Near(more, 2) && Near(room, 2), "a spot just long enough for a bogie of each car takes both at one place", $"{more} {room}");
            (more, room) = WaybillSpot.Moves(new SpotZone(40, 41), double.NaN, new[] { (2.0, 10.0), (54.0, 62.0) });
            check(more > room, "cars too long together for the spot do not fit", $"{more} {room}");
            check(WaybillSpot.Zones(outward, inward, new[] { new SpotStretch(99, 0, 10) }).Count == 0, "a spot on no track of the line is not ahead");
        }

        /// <summary>#202: a switch's fouling zone, how a train stands to it, and the clearance point from the geometry.</summary>
        private static void Switches()
        {
            bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;
            var z = SwitchClearance.Zone(10, true, 30, true);
            check(Near(z.Lo, 10) && Near(z.Hi, 40), "met at its points ahead, the zone runs on from them", $"{z}");
            z = SwitchClearance.Zone(10, false, 30, true);
            check(Near(z.Lo, -20) && Near(z.Hi, 10), "met from a leg ahead, the zone runs up to them", $"{z}");
            z = SwitchClearance.Zone(10, true, 30, false);
            check(Near(z.Lo, -40) && Near(z.Hi, -10), "met at its points the other way, the zone mirrors", $"{z}");
            z = SwitchClearance.Zone(10, false, 30, false);
            check(Near(z.Lo, -10) && Near(z.Hi, 20), "met from a leg the other way, the zone mirrors", $"{z}");

            // A 50 m train on [-50, 0].
            var c = SwitchClearance.Call(10, 40, 50, true);
            check(c.State == ClearState.Ahead && Near(c.Distance, 10), "a zone ahead is met after the gap", c.ToString());
            c = SwitchClearance.Call(10, 40, 50, false);
            check(c.State == ClearState.Clear && Near(c.Distance, 10), "moving away from it, the train is in the clear", c.ToString());
            c = SwitchClearance.Call(-60, -45, 50, true);
            check(c.State == ClearState.Fouling && Near(c.Distance, 5), "fouling, its rear end clears it 5 m on", c.ToString());
            c = SwitchClearance.Call(-60, -45, 50, false);
            check(c.State == ClearState.Fouling && Near(c.Distance, 60), "fouling, backing the other way clears it 60 m on", c.ToString());
            c = SwitchClearance.Call(-90, -60, 50, true);
            check(c.State == ClearState.Clear && Near(c.Distance, 10), "a zone behind the rear end is cleared by 10 m", c.ToString());
            c = SwitchClearance.Call(-90, -50, 50, true);
            check(c.State == ClearState.Clear, "the rear end at the clearance point is in the clear", c.ToString());
            c = SwitchClearance.Call(-90, -49.5, 50, true);
            check(c.State == ClearState.Fouling, "half a meter short of it is fouling", c.ToString());

            c = SwitchClearance.CallStanding(-60, -45, 50);
            check(c.State == ClearState.Fouling && Near(c.Distance, 5), "standing and fouling, the shorter way out is called", c.ToString());
            c = SwitchClearance.CallStanding(-20, -5, 50);
            check(c.State == ClearState.Fouling && Near(c.Distance, 20), "standing near its other end, that way out", c.ToString());
            c = SwitchClearance.CallStanding(10, 40, 50);
            check(c.State == ClearState.Clear && Near(c.Distance, 10), "standing short of a zone ahead is in the clear", c.ToString());
            c = SwitchClearance.CallStanding(-90, -60, 50);
            check(c.State == ClearState.Clear && Near(c.Distance, 10), "standing past a zone behind is in the clear", c.ToString());

            // A straight leg and one diverging 1 in 8: 4 m apart at 4 / sin(atan(1/8)) along the straight.
            var straight = new List<MapPoint> { new MapPoint(0, 0), new MapPoint(80, 0) };
            var diverging = new List<MapPoint> { new MapPoint(0, 0), new MapPoint(80, 10) };
            var expect = 4 / Math.Sin(Math.Atan(1.0 / 8));
            var f = SwitchClearance.FoulingPoint(straight, new[] { (IReadOnlyList<MapPoint>)diverging });
            check(Near(f, expect, 0.05), "the clearance point is where the legs stand 4 m apart", $"{f:F2} m, wanted {expect:F2}");
            var parallel = new List<MapPoint> { new MapPoint(0, 3), new MapPoint(80, 3) };
            f = SwitchClearance.FoulingPoint(straight, new[] { (IReadOnlyList<MapPoint>)parallel });
            check(double.IsNaN(f), "legs never 4 m apart give none", $"{f}");

            var sides = SwitchClearance.Sides(new MapPoint(0, 0), new MapPoint(1, 0), new[] { new MapPoint(15, 2), new MapPoint(15, -2) });
            check(sides[0] == "left" && sides[1] == "right", "a leg bending to +z from a stem heading +x is the left", string.Join(",", sides));
            sides = SwitchClearance.Sides(new MapPoint(0, 0), new MapPoint(0, 1), new[] { new MapPoint(-2, 15), new MapPoint(0, 15), new MapPoint(2, 15) });
            check(sides[0] == "left" && sides[1] == "straight" && sides[2] == "right", "a three-way's middle is straight", string.Join(",", sides));

            check(SwitchClearance.Words(new ClearCall(ClearState.Fouling, Cars(1.5))) == "1½ cars to clear", "fouling words", SwitchClearance.Words(new ClearCall(ClearState.Fouling, Cars(1.5))));
            check(SwitchClearance.Words(new ClearCall(ClearState.Clear, 3)) == "in the clear", "clear words");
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
            // A 300 m train with 80 m past one end of a 150 m track and 70 m past the other.
            var over = new TrackGraphBuilder();
            var o1 = over.AddTrack(200, new MapPoint(0, 0), new MapPoint(200, 0));
            var o2 = over.AddTrack(150, new MapPoint(200, 0), new MapPoint(350, 0));
            var o3 = over.AddTrack(200, new MapPoint(350, 0), new MapPoint(550, 0));
            over.Join(o1, TrackEnd.End, o2, TrackEnd.Start);
            over.Join(o2, TrackEnd.End, o3, TrackEnd.Start);
            var inward = AheadPath.Aligned(over.Build(), new TrackPosition(o3, 80), TrackDirection.Backward, 400, _ => 0);
            check(SpotLine.Within(inward, o2, 300, true, out line) && line.Entry == -230 && line.Exit == -80 && line.More(220) == -10 && line.Room(90) == 10,
                "SPOT: a track under the middle of the train is measured back from its first end (#491)", $"{line.Entry} {line.Exit}");
            check(SpotLine.Within(inward, o2, 300, false, out line) && line.Entry == -220 && line.Exit == -70 && !SpotLine.Within(inward, o3, 300, true, out _),
                "SPOT: and from its last end; a track an end stands on is not one (#491)", $"{line.Entry} {line.Exit}");
            var away = AheadPath.Aligned(g, new TrackPosition(lead, 260), TrackDirection.Forward, 800, _ => 1);
            check(!SpotLine.Find(away, siding, g.Length, out _), "SPOT: a switch set the other way, the track is not on the path");
        }

        private static void Speeds()
        {
            const double mph = CoupleSpeeds.Mph, none = double.NaN, aar = 2.7;
            check(Math.Abs(CoupleSpeeds.Coupling * 3.6 - 6.437) < 0.01 && Math.Abs(CoupleSpeeds.Near * 3.6 - 16.09) < 0.01,
                "SPOT #199: too fast to couple above 4 mph (6.4 km/h), slow down above 10 mph");
            check(CoupleSpeeds.Warn(3.9 * mph, 1, none) == CoupleWarning.None && CoupleSpeeds.Warn(4.1 * mph, 1, none) == CoupleWarning.TooFast,
                "SPOT #199: within 1½ cars, 4 mph is the coupling speed (5 km/h no longer warns)", CoupleSpeeds.Warn(5 / 3.6, 1, none).ToString());
            check(CoupleSpeeds.Warn(5 / 3.6, 1, none) == CoupleWarning.None, "SPOT #199: 5 km/h at half a car is fine");
            check(CoupleSpeeds.Warn(4.1 * mph, 1.6, none) == CoupleWarning.None && CoupleSpeeds.Warn(9 * mph, 3, none) == CoupleWarning.None,
                "SPOT #199: past 1½ cars, under 10 mph says nothing");
            check(CoupleSpeeds.Warn(10.5 * mph, 4.9, none) == CoupleWarning.SlowDown && CoupleSpeeds.Warn(10.5 * mph, 5.1, none) == CoupleWarning.None,
                "SPOT #199: above 10 mph within five cars, slow down");
            check(CoupleSpeeds.Warn(2.6, 1, aar) == CoupleWarning.TooFast && CoupleSpeeds.Warn(2.8, 1, aar) == CoupleWarning.WontLatch
                && CoupleSpeeds.Warn(2.8, 1, none) == CoupleWarning.TooFast,
                "SPOT #199: above ZCouplers' safe speed within 1½ cars, won't latch; without it, too fast");
            check(CoupleSpeeds.Warn(2.8, 3, aar) == CoupleWarning.None && CoupleSpeeds.Warn(11 * mph, 1, aar) == CoupleWarning.WontLatch,
                "SPOT #199: won't latch only near the car, and it outranks slow down");
            check(CoupleSpeeds.Warn(1.6, 1, 1.5) == CoupleWarning.WontLatch, "SPOT #199: a latch limit under 4 mph (link and pin) still warns");
            check(CoupleSpeeds.Band(1.7, aar) == SpeedBand.Ok && CoupleSpeeds.Band(2.0, aar) == SpeedBand.Fast && CoupleSpeeds.Band(2.8, aar) == SpeedBand.Over,
                "SPOT #199: the closing speed green to 4 mph, amber above, red above the latch limit");
            check(CoupleSpeeds.Band(4.0, none) == SpeedBand.Fast && CoupleSpeeds.Band(4.6, none) == SpeedBand.Over && CoupleSpeeds.Band(1.6, 1.5) == SpeedBand.Over,
                "SPOT #199: without ZCouplers red above 10 mph; a low latch limit is red above it");
            check(CoupleSpeeds.Words(CoupleWarning.None) == null && CoupleSpeeds.Words(CoupleWarning.WontLatch) != null, "SPOT #199: each warning has its words");
        }
    }
}
