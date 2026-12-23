using System;
using System.Collections.Generic;
using CommsTablet.Core.Service;
using CommsTablet.Status;
using CommsTablet.Core.Spot;
using CommsTablet.Core.Tracks;

namespace CommsTablet.Check
{
    /// <summary>The SERVICE tab's engine-free logic (#200): the use rate, the warnings, the words, and the pit stop's price.</summary>
    internal static class ServiceChecks
    {
        private static Action<bool, string, string> report;

        private static void check(bool ok, string what, string detail = null) => report(ok, what, detail);

        internal static void Run(Action<bool, string, string> reportTo)
        {
            report = reportTo;
            Rates();
            Warnings();
            Readiness();
            Words();
            Cost();
            Nearest();
        }

        private static void Readiness()
        {
            void Case(PowerUnit unit, string brakes, string expected)
            {
                var view = new ServiceView { Brakes = brakes };
                view.Units.Add(unit);
                ServiceReader.Warn(view);
                var worst = ServiceRules.Worst(view.Warnings);
                check(unit.Checks.TrueForAll(c => c.Ok) == (expected == null)
                      && (expected == null ? !worst.HasValue : worst?.Text.Contains(expected) == true),
                    "SERVICE lamps and warnings agree for " + (expected ?? "healthy engine"), worst?.Text);
            }
            Case(new PowerUnit(), null, null);
            Case(new PowerUnit { BoilerBroken = true }, null, "boiler is broken");
            Case(new PowerUnit { CrownSheet = ServiceRules.CrownHot }, "brake reading unknown", "overheating");
            Case(new PowerUnit { Heats = { new Heat { Name = "engine", Celsius = 110, Overheat = 100 } } }, null, "overheating");
            Case(new PowerUnit(), "brake reading unknown", "unknown");
            Case(new PowerUnit { Supplies = { new SupplyLevel { Kind = Supply.Fuel, Capacity = 100, Amount = 5, Name = "Fuel" } } }, null, "Fuel");
        }

        /// <summary>The nearest service whatever way the switches lie: through each leg, counting those to throw.</summary>
        private static void Nearest()
        {
            // A 100 m stem A into a switch at its end, legs B (lined) and C, 100 m each; C runs on into D.
            var g = new TrackGraphBuilder();
            var a = g.AddTrack(100, new MapPoint(0, 0), new MapPoint(100, 0));
            var b = g.AddTrack(100, new MapPoint(100, 0), new MapPoint(200, 0));
            var c = g.AddTrack(100, new MapPoint(100, 0), new MapPoint(200, 10));
            var d = g.AddTrack(300, new MapPoint(200, 10), new MapPoint(500, 10));
            g.AddJunction(a, TrackEnd.End, new[] { (b, TrackEnd.Start), (c, TrackEnd.Start) }, new MapPoint(100, 0));
            g.Join(c, TrackEnd.End, d, TrackEnd.Start);
            var graph = g.Build();
            Func<int, int> lies = j => 0;
            var targets = new Dictionary<int, List<CarSpan>>
            {
                [b] = new List<CarSpan> { new CarSpan(60, 70, 0) },
                [d] = new List<CarSpan> { new CarSpan(40, 60, 1) },
                [a] = new List<CarSpan> { new CarSpan(2, 6, 2) },
            };
            var best = new Dictionary<int, ServiceWay>();
            NearestService.Search(graph, new[] { (new TrackPosition(a, 10), TrackDirection.Forward) }, targets, lies, 25000, best);
            check(best.TryGetValue(0, out var w0) && Math.Abs(w0.Distance - 150) < 1e-6 && w0.Throws == 0, "on the lined leg: 150 m, none to throw", best.ContainsKey(0) ? w0.ToString() : "not found");
            check(best.TryGetValue(1, out var w1) && Math.Abs(w1.Distance - 230) < 1e-6 && w1.Throws == 1, "past the other leg: 230 m, one to throw", best.ContainsKey(1) ? w1.ToString() : "not found");
            check(!best.ContainsKey(2), "one behind the start's end is not reached running away from it");
            NearestService.Search(graph, new[] { (new TrackPosition(a, 10), TrackDirection.Forward) }, targets, lies, 200, best);
            check(best.ContainsKey(0) && !best.ContainsKey(1), "beyond the reach is left out");
            // From D back through C (trailing the switch set for B: nothing to throw) onto A.
            NearestService.Search(graph, new[] { (new TrackPosition(d, 100), TrackDirection.Backward) }, targets, lies, 25000, best);
            check(best.TryGetValue(2, out var w2) && Math.Abs(w2.Distance - (100 + 100 + 94)) < 1e-6 && w2.Throws == 0, "trailing a switch throws nothing", best.ContainsKey(2) ? w2.ToString() : "not found");
            check(!best.ContainsKey(0), "and a train cannot turn back onto the other leg");
            // Two starts: each target from the nearer.
            NearestService.Search(graph, new[] { (new TrackPosition(a, 10), TrackDirection.Forward), (new TrackPosition(d, 100), TrackDirection.Backward) }, targets, lies, 25000, best);
            check(best.TryGetValue(1, out w1) && w1.Start == 1 && Math.Abs(w1.Distance - 40) < 1e-6, "from two ends, the nearer finds it", best.ContainsKey(1) ? w1.ToString() : "not found");
            check(best.TryGetValue(0, out w0) && w0.Start == 0, "and the other end the rest", best.ContainsKey(0) ? w0.ToString() : "not found");
            // Standing on a target.
            NearestService.Search(graph, new[] { (new TrackPosition(b, 65), TrackDirection.Forward) }, targets, lies, 25000, best);
            check(best.TryGetValue(0, out w0) && w0.Distance == 0, "standing at one, it is here");
            // #493: a train over one with both ends past it finds it nowhere outward.
            NearestService.Search(graph, new[] { (new TrackPosition(d, 100), TrackDirection.Forward), (new TrackPosition(d, 10), TrackDirection.Backward) }, targets, lies, 25000, best);
            var missed = !best.ContainsKey(1);
            NearestService.Under(new[] { (d, 10.0, 55.0), (d, 100.0, 55.0) }, targets, best);
            check(missed && best.TryGetValue(1, out w1) && w1.Distance == 0 && w1.Throws == 0, "one under the train's middle is here (#493)", best.ContainsKey(1) ? w1.ToString() : "not found");
            check(best.TryGetValue(2, out w2) && w2.Distance > 0, "and one it does not stand over is not", best.ContainsKey(2) ? w2.ToString() : "not found");
        }

        private static void Rates()
        {
            var r = new UseRate();
            // 10 units a minute, at 10 m/s: 1/600 a meter.
            for (var t = 0; t <= 60; t += 2)
                r.Add(t, 100 - t / 6.0, t * 10.0);
            check(Math.Abs(r.PerSecond - 1 / 6.0) < 1e-9, "SERVICE: the use rate over the last minute", r.PerSecond.ToString("F4"));
            check(Math.Abs(r.SecondsLeft(90) - 540) < 1e-6 && Math.Abs(r.MetersLeft(90) - 5400) < 1e-6, "SERVICE: time and distance left at that rate",
                $"{r.SecondsLeft(90):F0} s, {r.MetersLeft(90):F0} m");
            var fresh = new UseRate();
            fresh.Add(0, 50, 0);
            fresh.Add(10, 49, 100);
            check(double.IsNaN(fresh.PerSecond) && double.IsNaN(fresh.SecondsLeft(49)), "SERVICE: under 20 s of samples, no rate yet");
            check(!fresh.Known && r.Known, "SERVICE: whether a supply is in use is not known until sampled for 20 s (#488)");
            var gap = new UseRate();
            for (var t = 0; t <= 40; t += 2)
                gap.Add(t, 100 - t, t * 10.0);
            gap.Add(340, 50, 6000);
            check(gap.Count == 1 && !gap.Known && double.IsNaN(gap.PerMeter), "SERVICE: after the page was away, the rate starts over (#488)", gap.Count.ToString());
            r.Add(62, 95, 620);
            check(r.Count == 1 && double.IsNaN(r.PerSecond), "SERVICE: a refill starts the rate over");
            var standing = new UseRate();
            for (var t = 0; t <= 40; t += 2)
                standing.Add(t, 30, 0);
            check(double.IsNaN(standing.SecondsLeft(30)) && double.IsNaN(standing.MetersLeft(30)), "SERVICE: nothing used, no time left given");
            var idling = new UseRate();
            for (var t = 0; t <= 40; t += 2)
                idling.Add(t, 30 - t * 0.01, 0);
            check(!double.IsNaN(idling.SecondsLeft(29)) && double.IsNaN(idling.MetersLeft(29)), "SERVICE: standing but burning, a time but no distance");
            var long_ = new UseRate();
            for (var t = 0; t <= 300; t += 1)
                long_.Add(t, 1000 - t, 0);
            check(Math.Abs(long_.PerSecond - 1) < 1e-9 && long_.Count <= 32, "SERVICE: samples kept only for the window, every 2 s", long_.Count.ToString());
        }

        private static void Warnings()
        {
            check(ServiceRules.Level(Supply.Water, 0.5, double.NaN) == null, "SERVICE: half a tank of water, no warning");
            check(ServiceRules.Level(Supply.Water, 0.15, double.NaN)?.Urgency == Urgency.Watch && ServiceRules.Level(Supply.Water, 0.05, double.NaN)?.Urgency == Urgency.Act,
                "SERVICE: water under 20 % watched, under 10 % acted on");
            check(ServiceRules.Level(Supply.Fuel, 0.6, 400)?.Urgency == Urgency.Watch && ServiceRules.Level(Supply.Fuel, 0.6, 200)?.Urgency == Urgency.Act,
                "SERVICE: under 10 minutes left watched, under 5 acted on", ServiceRules.Level(Supply.Fuel, 0.6, 200)?.Text);
            check(ServiceRules.Level(Supply.Sand, 0.6, 100) == null && ServiceRules.Level(Supply.Sand, 0.15, double.NaN)?.Text == "Sand 15 %",
                "SERVICE: sand by its level only");
            check(ServiceRules.Level(Supply.Coal, 0, double.NaN)?.Text == "Coal is empty", "SERVICE: empty says so");
            check(ServiceRules.Part("Engine", 0.25)?.Urgency == Urgency.Act && ServiceRules.Part("Engine", 0.45)?.Urgency == Urgency.Watch && ServiceRules.Part("Engine", 0.8) == null
                  && ServiceRules.Part("Wheels", double.NaN) == null,
                "SERVICE: a part under 30 % acted on, under 50 % watched; a missing part not at all");
            check(ServiceRules.Oiling("Lubricator", 0.05)?.Urgency == Urgency.Act && ServiceRules.Oiling("Lubricator", 0.2)?.Urgency == Urgency.Watch,
                "SERVICE: the lubricator under 10 % acted on, under 30 % watched");
            var list = new List<ServiceWarning> { new ServiceWarning(Urgency.Watch, "a"), new ServiceWarning(Urgency.Act, "b"), new ServiceWarning(Urgency.Act, "c") };
            check(ServiceRules.Worst(list)?.Text == "b" && ServiceRules.Worst(new List<ServiceWarning>()) == null, "SERVICE: the status line takes the first that wants doing now");
        }

        private static void Words()
        {
            check(ServiceRules.Duration(45) == "45 s" && ServiceRules.Duration(18 * 60) == "18 min" && ServiceRules.Duration(130 * 60) == "2 h 10 min" && ServiceRules.Duration(double.NaN) == "—",
                "SERVICE: times left in seconds, minutes, hours", ServiceRules.Duration(130 * 60));
            check(ServiceRules.Distance(780) == "800 m" && ServiceRules.Distance(2400) == "2.4 km" && ServiceRules.Distance(22400) == "22 km",
                "SERVICE: distances in meters, then km", ServiceRules.Distance(780));
            check(ServiceRules.Percent(0.644) == "64 %" && ServiceRules.Percent(-0.1) == "0 %", "SERVICE: levels in whole percent");
        }

        private static void Cost()
        {
            check(PitStopCost.TopUp(300, 1000, 2) == 1400 && PitStopCost.TopUp(1000, 1000, 2) == 0, "SERVICE: topping up costs the missing units at the unit price");
            check(Math.Abs(PitStopCost.Repair(0.74, 10) - 260) < 1e-9 && PitStopCost.Repair(1, 10) == 0 && PitStopCost.Repair(double.NaN, 10) == 0,
                "SERVICE: a repair costs the missing percent at the price per percent");
            check(PitStopCost.Money(1239.6) == "$1,240", "SERVICE: the price in whole dollars", PitStopCost.Money(1239.6));
        }
    }
}
