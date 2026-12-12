using System;
using System.Collections.Generic;
using System.Linq;
using CommsTablet.Core.Consist;
using CommsTablet.Pages;
using CommsTablet.Status;

namespace CommsTablet.Check
{
 internal static class TrainStatusChecks
    {
        private static Action<bool, string, string> report;

        private static void check(bool ok, string what, string detail = null) => report(ok, what, detail);

        internal static void Run(Action<bool, string, string> reportTo, List<string> mods)
        {
            report = reportTo;
            Order();
            Grouping();
            Totals();
            Changes();
            Brakes();
            Strip();
            Shapes();
            Link(mods);
        }

        private static CarFacts Car(string id, double tonnes, string job = null, bool loco = false, double cargoTonnes = 0, double length = 14,
            double cylinder = 0, double handbrake = 0, double pipe = 5, double reservoir = 5)
        {
            var c = new CarFacts();
            c.Clear();
            c.Id = id;
            c.Mass = tonnes * 1000;
            c.CargoMass = cargoTonnes * 1000;
            c.JobId = job;
            c.Loco = loco;
            c.Length = length;
            c.Cylinder = cylinder;
            c.HasHandbrake = true;
            c.Handbrake = handbrake;
            c.Pipe = pipe;
            c.Reservoir = reservoir;
            return c;
        }

        private static List<JointFacts> Joined(int cars) =>
            Enumerable.Range(0, Math.Max(0, cars - 1)).Select(_ => new JointFacts { Coupled = true, HosesJoined = true, CocksOpen = true }).ToList();

        private static void Order()
        {
            // A loco at either end leads from its own end.
            check(TrainOrder.FromFirst(8, 0, false), "a loco at the game list's start leads from the start");
            check(!TrainOrder.FromFirst(8, 7, true), "a loco at the game list's end leads from the end");
            check(TrainOrder.FromFirst(8, 2, false) && !TrainOrder.FromFirst(8, 5, true), "a loco nearer one end leads from that end, whichever way it faces");
            check(TrainOrder.FromFirst(5, 2, true) && !TrainOrder.FromFirst(5, 2, false), "a loco exactly in the middle leads the way its front faces");
            check(TrainOrder.FromFirst(6, -1, false) && TrainOrder.FromFirst(1, 0, false), "with no loco, or one car, the game's own first car leads");
            check(TrainOrder.IndexAt(5, true, 1) == 1 && TrainOrder.IndexAt(5, false, 0) == 4 && TrainOrder.IndexAt(5, false, 4) == 0,
                "train order maps to the game's list either way round");
        }

        private static void Grouping()
        {
            var cars = new List<CarFacts>
            {
                Car("L-1", 120, loco: true), Car("L-2", 120, loco: true),
                Car("A1", 60, "SM-FH-01", cargoTonnes: 40), Car("A2", 60, "SM-FH-01", cargoTonnes: 40),
                Car("X1", 20),
                Car("B1", 30, "FF-SU-02"), Car("B2", 30, "FF-SU-02"), Car("A3", 60, "SM-FH-01", cargoTonnes: 40),
                Car("X2", 20), Car("X3", 25),
            };
            var cuts = new List<Cut>();
            var pool = new List<Cut>();
            ConsistMath.GroupCuts(cars, cuts, pool);
            var shape = string.Join(" ", cuts.Select(c => $"{c.JobId ?? "-"}:{c.First}+{c.Count}"));
            check(shape == "-:0+2 SM-FH-01:2+2 -:4+1 FF-SU-02:5+2 SM-FH-01:7+1 -:8+2", "cars next to each other with one job, or none, are one cut; the same job apart is two", shape);
            check(cuts[0].AllLocos && !cuts[2].AllLocos && !cuts[5].AllLocos, "a jobless cut of locos alone is the locos' own");
            check(Math.Abs(cuts[1].Mass - 120000) < 1 && Math.Abs(cuts[1].CargoMass - 80000) < 1 && Math.Abs(cuts[1].Length - 28) < 1e-9,
                "a cut's weight, cargo, and length are its cars'", $"{cuts[1].Mass} kg, {cuts[1].CargoMass} kg, {cuts[1].Length} m");
            check(cuts[1].Last == 3 && cuts[4].Last == 7, "a cut's last car");
            // Read again: the pool's cuts come back, emptied.
            var before = new HashSet<Cut>(cuts);
            ConsistMath.GroupCuts(cars, cuts, pool);
            check(cuts.All(before.Contains) && pool.Count == 0 && cuts[1].Count == 2 && cuts[1].Kind == null,
                "grouping again reuses its cuts, each one cleared");
            cars.Clear();
            ConsistMath.GroupCuts(cars, cuts, pool);
            check(cuts.Count == 0 && pool.Count == 6, "no cars, no cuts");
        }

        private static void Changes()
        {
            var cars = Enumerable.Range(0, 150).Select(i => Car("A" + i, 25, "J" + i / 5)).ToList();
            cars[149].Pipe = double.NaN;
            cars[149].Unit = BrakeUnit.InchesHg;
            var train = new TrainView();
            var pool = new List<Cut>();
            void Refresh()
            {
                ConsistMath.Summarize(cars, Joined(cars.Count), false, false, train.Summary);
                ConsistMath.GroupCuts(cars, train.Cuts, pool);
                train.UpdateReadings(false, 0, BrakeRules.Problem(train.Summary, cars));
            }
            Refresh();
            check(train.Cuts.Count == 30 && train.Summary.Length == 2100 && train.BrakeIssue != null &&
                train.Summary.RearUnit == BrakeUnit.InchesHg, "150 cars retain a missing reading at the far end");
            var tail = cars.GetRange(75, 75);
            cars.RemoveRange(75, 75);
            Refresh();
            check(train.Cuts.Count == 15 && train.Summary.Length == 1050 && train.BrakeIssue == null &&
                train.Summary.RearUnit == BrakeUnit.Bar, "uncoupling clears the departed cut's warning and units");
            cars.AddRange(tail);
            Refresh();
            check(train.Cuts.Count == 30 && train.Summary.MissingPipes == 1 && train.BrakeIssue != null,
                "recoupling restores the warning exactly once");

            TrainCar Shell() => (TrainCar)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TrainCar));
            var set = new[] { Shell(), Shell(), Shell() };
            train.SetCars(set, true);
            var revision = train.Revision;
            train.SetCars(set, true);
            train.UpdateReadings(false, 0, train.BrakeIssue);
            check(revision == train.Revision, "stable cars and readings share a cached refresh");
            set[1] = Shell();
            train.SetCars(set, true);
            check(revision != train.Revision && ReferenceEquals(train.Cars[1], set[1]),
                "replacing a car at the same length invalidates cached readings");
            revision = train.Revision;
            train.SetCars(set, false);
            check(revision != train.Revision && ReferenceEquals(train.Cars[0], set[2]),
                "changing the leading end invalidates cached readings");
            revision = train.Revision;
            train.UpdateReadings(true, 0, train.BrakeIssue);
            var guest = train.Revision;
            train.UpdateReadings(false, 0, train.BrakeIssue);
            check(revision != guest && guest != train.Revision, "local to followed train and back invalidates both reads");
            revision = train.Revision;
            train.UpdateReadings(false, 0, null);
            check(revision != train.Revision, "a resolved brake warning invalidates the service read");
        }

        private static void Totals()
        {
            var cars = new List<CarFacts>
            {
                Car("L-1", 120.5, loco: true, length: 18.2, pipe: 5.0),
                Car("A1", 60, "J", cargoTonnes: 38.5, length: 14.1, pipe: 4.9),
                Car("A2", 22, length: 12.3, pipe: 4.8),
            };
            var s = new ConsistSummary();
            ConsistMath.Summarize(cars, Joined(3), false, false, s);
            check(s.Cars == 3 && s.Locos == 1, "the cars and locos are counted");
            check(Math.Abs(s.Mass - 202500) < 1 && Math.Abs(s.CargoMass - 38500) < 1, "the weight is every vehicle's with its cargo, and the cargo's part of it",
                $"{s.Mass} kg, cargo {s.CargoMass} kg");
            check(Math.Abs(s.Length - 44.6) < 1e-9, "the length is coupler to coupler, every car's added", $"{s.Length} m");
            check(Math.Abs(s.HeadPipe - 5.0) < 1e-9 && Math.Abs(s.RearPipe - 4.8) < 1e-9, "the pipe at the head and at the rear", $"{s.HeadPipe} / {s.RearPipe}");
            check(s.AirStopsAfter == -1 && s.AirStop == AirStop.None, "joined hoses with open cocks: the air goes through");
            var joints = Joined(3);
            joints[1] = new JointFacts { Coupled = true, HosesJoined = false };
            ConsistMath.Summarize(cars, joints, false, true, s);
            check(s.AirStopsAfter == 1 && s.AirStop == AirStop.HosesApart, "hoses apart stop the air after that car", $"{s.AirStopsAfter} {s.AirStop}");
            joints[0] = new JointFacts { Coupled = true, HosesJoined = true, CocksOpen = false };
            ConsistMath.Summarize(cars, joints, false, true, s);
            check(s.AirStopsAfter == 0 && s.AirStop == AirStop.CockClosed && s.RearCockOpen && !s.LeadCockOpen,
                "the first stop from the lead is the one told, a closed cock as such; an open end cock is noted", $"{s.AirStopsAfter} {s.AirStop}");
            var unknown = Car("Q", 10, pipe: double.NaN);
            unknown.Cylinder = double.NaN;
            ConsistMath.Summarize(new[] { unknown }, new JointFacts[0], false, false, s);
            check(double.IsNaN(s.HeadPipe) && s.Unknown == 1 && s.Released == 0, "a car with no brake reading counts as unknown, and leaves the pipe unread");
        }

        private static void Brakes()
        {
            var cars = new List<CarFacts>
            {
                Car("1", 50, cylinder: 0.0),
                Car("2", 50, cylinder: 0.19),
                Car("3", 50, cylinder: 0.2),
                Car("4", 50, cylinder: 3.5),
                Car("5", 50, handbrake: 1),
                Car("6", 50, cylinder: 2.0, handbrake: 0.5),
                Car("7", 50, cylinder: 2.0),
                Car("8", 50, handbrake: 0.04),
            };
            cars[6].CutOut = true;
            var s = new ConsistSummary();
            ConsistMath.Summarize(cars, Joined(cars.Count), false, false, s);
            check(BrakeRules.Applied(cars[2]) && !BrakeRules.Applied(cars[1]), "a brake is on from 0.2 bar in the cylinder");
            check(s.Applied == 3 && s.Released == 3 && s.Handbrakes == 2 && s.CutOut == 1,
                "counted: on by air, off (no air and no hand brake), hand brakes on, and cut out apart from on",
                $"on {s.Applied}, off {s.Released}, hand {s.Handbrakes}, cut out {s.CutOut}");
            check(!BrakeRules.HandbrakeApplied(cars[7]) && BrakeRules.HandbrakeApplied(cars[4]), "a hand brake counts as on from 5% wound");
            var noHand = Car("9", 50, handbrake: 1);
            noHand.HasHandbrake = false;
            check(!BrakeRules.HandbrakeApplied(noHand), "a car without a hand brake never has one on");

            var missing = Car("?", 1, cylinder: double.NaN, pipe: double.NaN);
            var known = Car("ok", 1, pipe: 4.5);
            var pair = new[] { missing, known };
            ConsistMath.Summarize(pair, Joined(2), false, false, s);
            check(double.IsNaN(s.HeadPipe) && s.RearPipe == 4.5 && s.Unknown == 1 && BrakeRules.Problem(s, pair).Contains("unknown"),
                "missing head pressure stays missing and an unknown cylinder prevents an all-clear");
            missing.Cylinder = 0;
            Array.Reverse(pair);
            ConsistMath.Summarize(pair, Joined(2), false, false, s);
            check(double.IsNaN(s.RearPipe) && s.HeadPipe == 4.5 && BrakeRules.Problem(s, pair).Contains("pipe"),
                "a missing rear pressure is never substituted by the lead car's");
            missing.Unit = BrakeUnit.InchesHg;
            missing.Pipe = 19;
            ConsistMath.Summarize(pair, Joined(2), false, false, s);
            check(s.RearPipe == 19 && s.HeadUnit == BrakeUnit.Bar && s.RearUnit == BrakeUnit.InchesHg,
                "each end keeps its own brake unit");

            var spot = new TrainStatusPage(null, TrainStatusPage.Kind.Spot) { LastStatus = "Closing" };
            var service = new TrainStatusPage(null, TrainStatusPage.Kind.Service) { LastStatus = "Fuel" };
            var board = new StationBoardPage(null, StationBoardPage.Kind.Board) { LastStatus = "Set out" };
            var incoming = new StationBoardPage(null, StationBoardPage.Kind.Incoming) { LastStatus = "Incoming" };
            check(spot.Status == "Closing" && service.Status == "Fuel" && board.Status == "Set out" && incoming.Status == "Incoming",
                "mounted and handheld pages keep their own status across refreshes");

            // Charge: the reservoir from the pipe.
            check(BrakeRules.Charge(Car("c", 1, pipe: 5.0, reservoir: 4.8)) == ChargeState.Charged, "a reservoir within 0.3 bar of the pipe is charged");
            check(BrakeRules.Charge(Car("c", 1, pipe: 5.0, reservoir: 3.0)) == ChargeState.Charging, "one well under the pipe is charging");
            check(BrakeRules.Charge(Car("c", 1, pipe: 3.6, reservoir: 5.0)) == ChargeState.Charged, "one above the pipe (the brake applied) is charged");
            check(BrakeRules.Charge(Car("c", 1, pipe: 0.1, reservoir: 0.0)) == ChargeState.NoAir, "an empty pipe has no air to charge from");
            check(BrakeRules.Charge(Car("c", 1, pipe: 5.0, reservoir: double.NaN)) == ChargeState.Unknown, "an unread reservoir (a Multiplayer guest's) is unknown");
            var vacuum = Car("v", 1, cylinder: 1.5, pipe: 20, reservoir: 19);
            vacuum.Unit = BrakeUnit.InchesHg;
            check(!BrakeRules.Applied(vacuum) && BrakeRules.Charge(vacuum) == ChargeState.Charged, "a vacuum car reads in inches: off under 2 in, charged within 1.5 in");
            vacuum.Cylinder = 12;
            check(BrakeRules.Applied(vacuum), "and on at 12 in across its piston");
            ConsistMath.Summarize(new[] { Car("a", 1, pipe: 5, reservoir: 2), Car("b", 1, pipe: 0, reservoir: 0) }, Joined(2), false, false, s);
            check(s.Charging == 1 && s.NoAir == 1, "the summary counts cars charging and with no air");

            // A tender or slug copying its engine, where Realistic Brakes' API has no cylinder for it (tracker #156).
            check(Math.Abs(BrakeRules.CopiedCylinder(double.NaN, false, false, 3.4) - 2.4) < 1e-9, "a copying tender with no API reading has the cylinder the game copied to it, gauge");
            check(BrakeRules.CopiedCylinder(1.5, false, false, 3.4) == 1.5 && BrakeRules.CopiedCylinder(0, false, false, 3.4) == 0, "the API's own reading, 0 too, comes first");
            check(double.IsNaN(BrakeRules.CopiedCylinder(double.NaN, true, false, 3.4)) && double.IsNaN(BrakeRules.CopiedCylinder(double.NaN, false, true, 3.4))
                  && double.IsNaN(BrakeRules.CopiedCylinder(double.NaN, true, true, 3.4)), "an engine's, or a car with its own valve's, missing reading stays missing");
            var on = Car("t", 60, cylinder: BrakeRules.CopiedCylinder(double.NaN, false, false, 3.4), reservoir: double.NaN);
            var off = Car("t", 60, cylinder: BrakeRules.CopiedCylinder(double.NaN, false, false, 1.0), reservoir: double.NaN);
            var dry = Car("t", 60, cylinder: 0, pipe: 0.1, reservoir: double.NaN);
            check(BrakeRules.Applied(on) && !BrakeRules.Applied(off) && BrakeRules.Charge(on) == ChargeState.Unknown && BrakeRules.Charge(dry) == ChargeState.Unknown,
                "a copying tender reads on or off, its charge unknown for want of a reservoir, an empty pipe's too");
            ConsistMath.Summarize(new[] { on, off, dry }, Joined(3), false, false, s);
            check(s.Applied == 1 && s.Released == 2 && s.Unknown == 0 && s.NoAir == 0 && s.Charging == 0, "and counts on or off, not unknown, no air, or charging",
                $"on {s.Applied}, off {s.Released}, unknown {s.Unknown}, no air {s.NoAir}, charging {s.Charging}");
            // Its hose to the engine shut: it keeps the last pressure, and the train says the air stops there.
            var cut = new[] { Car("e", 120, loco: true), on };
            ConsistMath.Summarize(cut, new[] { new JointFacts { Coupled = true, HosesJoined = true, CocksOpen = false } }, false, false, s);
            check(s.Applied == 1 && s.Released == 1 && s.AirStopsAfter == 0 && s.AirStop == AirStop.CockClosed, "cut off from its engine, a tender still on counts on, and the air's stop between them is told");
        }

        private static void Strip()
        {
            // Widths by length, kept between the least a car's number and brake fit in and the most.
            check(TrainStrip.CarWidth(14) == 112f && TrainStrip.CarWidth(5) == TrainStrip.MinWidth && TrainStrip.CarWidth(40) == TrainStrip.MaxWidth
                  && TrainStrip.CarWidth(double.NaN) == TrainStrip.MinWidth, "a car is drawn as wide as its length, between the least and the most width");

            // A DE2 and six cars fit one page of the tablet's strip.
            var seven = new List<CarFacts> { Car("L", 38, loco: true, length: 9.5) };
            foreach (var length in new[] { 14.5, 14.5, 18.6, 13.6, 13.6, 13.0 })
                seven.Add(Car("C", 30, length: length));
            var widths = new List<float>();
            var starts = new List<int>();
            check(TrainStrip.Layout(seven, Joined(7), 1032, widths, starts) == 1 && starts.SequenceEqual(new[] { 0 }) && widths.Count == 7,
                "a loco and six cars are one page of the strip", string.Join(" ", widths));

            // Thirty cars of 14 m: as many to a page as fit with their gaps, every car on one page, in order.
            var cars = new List<CarFacts> { Car("L", 100, loco: true, length: 14) };
            for (var i = 1; i < 30; i++)
                cars.Add(Car("C" + i, 30, length: 14));
            var joints = Joined(cars.Count);
            var pages = TrainStrip.Layout(cars, joints, 1032, widths, starts);
            var perPage = (int)((1032 + TrainStrip.Gap) / (112 + TrainStrip.Gap));
            check(pages == (30 + perPage - 1) / perPage && starts.Select((s, p) => s == p * perPage).All(b => b),
                $"thirty 14 m cars take pages of {perPage}, a screenful each", string.Join(",", starts));
            var fits = true;
            for (var p = 0; p < pages; p++)
            {
                var first = starts[p];
                var last = TrainStrip.LastOn(starts, p, cars.Count);
                var used = 0f;
                for (var i = first; i <= last; i++)
                    used += widths[i] + (i > first ? TrainStrip.GapAfter(joints, i - 1) : 0);
                fits &= used <= 1032 && last >= first;
            }
            check(fits && TrainStrip.LastOn(starts, pages - 1, cars.Count) == 29, "every page's cars and gaps fit its width, and the last page ends at the last car");
            check(TrainStrip.PageOf(starts, 0) == 0 && TrainStrip.PageOf(starts, perPage) == 1 && TrainStrip.PageOf(starts, 29) == pages - 1,
                "the page a car is on");

            // Where the air stops the gap is wider: on a strip eight cars fill exactly, the eighth goes on to the next page.
            var exact = 8 * 112 + 7 * TrainStrip.Gap;
            TrainStrip.Layout(cars, Joined(cars.Count), exact, widths, starts);
            var whole = starts[1];
            joints = Joined(cars.Count);
            joints[2] = new JointFacts { Coupled = true, HosesJoined = false };
            check(TrainStrip.GapAfter(joints, 2) == TrainStrip.BrokenGap && TrainStrip.GapAfter(joints, 1) == TrainStrip.Gap, "hoses apart widen the gap after that car");
            TrainStrip.Layout(cars, joints, exact, widths, starts);
            check(whole == 8 && starts[1] == 7, "the wider gap pushes the page's last car on to the next", $"{whole} then {starts[1]}");

            // A car wider than the strip still gets a page of its own; no cars, one empty page.
            check(TrainStrip.Layout(new[] { Car("W", 1, length: 500) }, new JointFacts[0], 100, widths, starts) == 1 && starts[0] == 0, "a car wider than the strip is a page alone");
            check(TrainStrip.Layout(new CarFacts[0], new JointFacts[0], 1032, widths, starts) == 1 && widths.Count == 0, "no cars: one empty page");

            var page = 7;
            check(StatusPages.Clamp(13, 6, ref page) == 3 && page == 2, "a card list's pages, and a page past its end clamped");
            page = -2;
            check(StatusPages.Clamp(0, 6, ref page) == 1 && page == 0, "no cards: one page");
        }

        private static void Shapes()
        {
            check(CarShapes.Of("LocoS282A", true, true, false) == CarShape.SteamLoco && CarShapes.Of("LocoShunter", true, false, false) == CarShape.DieselLoco,
                "a loco is drawn steam by its firebox, else diesel");
            check(CarShapes.Of("LocoS282B", false, false, true) == CarShape.Tender, "a tender by the game's kind");
            var cases = new (string id, CarShape shape)[]
            {
                ("Boxcar", CarShape.Boxcar), ("BoxcarMilitary", CarShape.Boxcar), ("Refrigerator", CarShape.Boxcar), ("Stock", CarShape.Boxcar), ("Autorack", CarShape.Boxcar),
                ("Hopper", CarShape.Hopper), ("HopperCovered", CarShape.Hopper), ("Gondola", CarShape.Hopper),
                ("Flatbed", CarShape.Flatcar), ("FlatbedStakes", CarShape.Flatcar), ("FlatbedShort", CarShape.Flatcar), ("NuclearFlask", CarShape.Flatcar),
                ("Tank", CarShape.Tank), ("TankShortFood", CarShape.Tank),
                ("Passenger", CarShape.Passenger), ("Caboose", CarShape.Passenger),
                ("HandCar", CarShape.Other), ("", CarShape.Other), (null, CarShape.Other),
            };
            var wrong = cases.Where(c => CarShapes.Of(c.id, false, false, false) != c.shape).Select(c => $"{c.id}: {CarShapes.Of(c.id, false, false, false)}").ToList();
            check(wrong.Count == 0, "each kind of car is drawn by words in its type's ID, an unknown one as a plain box", string.Join(", ", wrong));
        }

        private static void Link(List<string> mods)
        {
            var found = BrakesLink.Found(out var missing);
            if (mods.Contains("RealisticBrakes"))
                check(found && missing.Length == 0, "Realistic Brakes' public API binds every member the Train Status app reads", missing);
            else
                check(!found && !BrakesLink.Active, "without Realistic Brakes, the Train Status app reads the stock brake", missing);
        }
    }
}
