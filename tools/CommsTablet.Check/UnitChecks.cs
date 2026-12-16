using System;
using System.Collections.Generic;
using System.Linq;
using CommsTablet.Core.Service;
using CommsTablet.Core.Units;

namespace CommsTablet.Check
{
    /// <summary>
    /// #352: the tablet's units. Metric text unchanged; in private and test
    /// builds (IMPERIAL_UNITS), imperial conversions, authored mph limits
    /// recovered from Mapify's km/h, the setting's Auto following Murphy
    /// Imperial's groups, and its public API bound by reflection.
    /// </summary>
    internal static class UnitChecks
    {
        private static Action<bool, string, string> report;

        private static void check(bool ok, string what, string detail = null) => report(ok, what, detail);

        internal static void Run(Action<bool, string, string> reportTo, List<string> mods)
        {
            report = reportTo;
            Metric();
            Limits();
            Chart();
#if IMPERIAL_UNITS
            Imperial();
            Settings();
            Link(mods);
#endif
        }

        private static void Metric()
        {
            var got = new[]
            {
                UnitFormat.Distance(-3, false), UnitFormat.Distance(42, false), UnitFormat.Distance(784, false), UnitFormat.Distance(1520, false),
                UnitFormat.LongLength(400, false), UnitFormat.LongLength(1200, false), UnitFormat.SpeedText(61.6, false), UnitFormat.LimitText(72, false),
                UnitFormat.Mass(8200, false), UnitFormat.Mass(412000, false), UnitFormat.Pressure(4.96, false), UnitFormat.Temperature(95, false),
                UnitFormat.Elevation(245, false), ServiceRules.Distance(780), ServiceRules.Distance(2400),
            };
            var want = new[] { "0 m", "42 m", "780 m", "1.5 km", "400 m", "1.2 km", "62 km/h", "72 km/h", "8.2 t", "412 t", "5.0", "95 °C", "245 m", "800 m", "2.4 km" };
            check(got.SequenceEqual(want), "metric distances, speeds, weights, pressures and heights read as before", string.Join(" | ", got));
        }

#if IMPERIAL_UNITS
        private static void Imperial()
        {
            var got = new[]
            {
                UnitFormat.Distance(30, true), UnitFormat.Distance(200, true), UnitFormat.Distance(1609.344 * 2.34, true),
                UnitFormat.Length(100, true), UnitFormat.LongLength(400, true), UnitFormat.LongLength(3218.688, true),
                UnitFormat.SpeedText(80.4672, true), UnitFormat.Mass(907.18474 * 450, true), UnitFormat.Mass(907.18474 * 4.5, true),
                UnitFormat.SmallMass(10, true), UnitFormat.Pressure(5, true) + " " + UnitFormat.PressureUnit(true),
                UnitFormat.Temperature(100, true), UnitFormat.Reach(8046.72, true), UnitFormat.Short(10, true), UnitFormat.Spare(10, true),
                ServiceRules.Distance(240, true), ServiceRules.Distance(1609.344 * 3.26, true), ServiceRules.Distance(1609.344 * 22.4, true),
            };
            var want = new[]
            {
                "98 ft", "660 ft", "2.3 mi", "328 ft", "1312 ft", "2.0 mi", "50 mph", "450 T", "4.5 T", "22 lb", "73 psi", "212 °F", "5 mi",
                "33 ft", "32 ft", "800 ft", "3.3 mi", "22 mi",
            };
            check(got.SequenceEqual(want), "imperial: feet and miles, mph, short tons, pounds, psi and °F", string.Join(" | ", got));
        }
#endif

        private static void Limits()
        {
            check(Enumerable.Range(0, 200).All(k => UnitFormat.Limit(k, false) == k) && UnitFormat.LimitText(50, false) == "50 km/h", "metric limits stay as stored");
#if IMPERIAL_UNITS
            var wrong = Enumerable.Range(1, 24).Select(n => n * 5)
                .Where(mph => UnitFormat.Limit((int)Math.Round(mph * UnitFormat.KmhPerMph, MidpointRounding.AwayFromZero), true) != mph)
                .ToList();
            check(wrong.Count == 0, "a board authored in mph (stored as rounded km/h) reads back as its own mph, 5 to 120", string.Join(", ", wrong));
            var cases = new[] { (50, 30), (72, 45), (56, 35), (16, 10), (100, 60), (60, 35), (80, 50), (120, 75), (10, 5), (5, 5), (1, 5), (0, 0) };
            var off = cases.Where(c => UnitFormat.Limit(c.Item1, true) != c.Item2).Select(c => $"{c.Item1} km/h → {UnitFormat.Limit(c.Item1, true)}").ToList();
            check(off.Count == 0, "LIMIT in mph to the nearest 5, at least 5: 50 km/h is 30, 72 is 45, 56 is 35, 16 is 10, 100 is 60", string.Join(", ", off));
            check(Enumerable.Range(1, 200).All(k => UnitFormat.Limit(k, true) % 5 == 0) && UnitFormat.LimitText(50, true) == "30 mph",
                "every mph limit is a multiple of 5, and says so in its text");
            check(UnitFormat.SpeedText(50, true) == "31 mph", "a train's own speed stays to the mph");
#endif
        }

        private static void Chart()
        {
            var metric = Enumerable.Range(0, UnitFormat.RangeCount).Select(i => UnitFormat.RangeMeters(i, false)).ToArray();
            check(metric.SequenceEqual(new double[] { 2000, 5000, 10000 }), "Track Ahead's metric spans stay 2, 5 and 10 km");
#if IMPERIAL_UNITS
            var miles = Enumerable.Range(0, UnitFormat.RangeCount).Select(i => UnitFormat.RangeMeters(i, true) / UnitFormat.MetersPerMile).ToArray();
            check(miles.SequenceEqual(new double[] { 1, 3, 6 }) && UnitFormat.RangeUnit(true) == "mi", "Track Ahead's imperial spans are 1, 3 and 6 miles");
#endif

            var km = string.Join(" ", Enumerable.Range(0, 5).Select(s => UnitFormat.TickLabel(s, 0, false)));
            check(km == "0 0.5 1 km 1.5 2 km", "metric axis: 0, 0.5, 1 km, 1.5, 2 km", km);
#if IMPERIAL_UNITS
            var mi = string.Join(" ", Enumerable.Range(0, 7).Select(s => UnitFormat.TickLabel(s, 0, true)));
            check(mi == "0 ¼ ½ ¾ 1 mi 1¼ 1½", "imperial axis in quarter miles", mi);
            var half = string.Join(" ", Enumerable.Range(0, 7).Select(s => UnitFormat.TickLabel(s, 1, true)));
            check(half == "0 ½ 1 mi 1½ 2 mi 2½ 3 mi", "imperial axis in half miles", half);
#endif
            var spans = Enumerable.Range(0, 3).All(i =>
                Math.Abs(UnitFormat.RangeMeters(i, true) / UnitFormat.TickMeters(i, true) % 1) < 1e-9 &&
                Math.Abs(UnitFormat.RangeMeters(i, false) / UnitFormat.TickMeters(i, false) % 1) < 1e-9);
            check(spans, "every span ends on an axis tick");

            var rulesM = UnitFormat.Rules(203, 241, false).ToList();
            check(rulesM.SequenceEqual(new double[] { 220, 240 }), "metric elevation rules as before", string.Join(",", rulesM));
#if IMPERIAL_UNITS
            var rulesFt = UnitFormat.Rules(203, 241, true).Select(m => Math.Round(m / UnitFormat.MetersPerFoot, 6)).ToList();
            check(rulesFt.Count > 0 && rulesFt.All(f => f % 10 == 0) && rulesFt.All(f => f * UnitFormat.MetersPerFoot >= 203 - 1e-6 && f * UnitFormat.MetersPerFoot <= 241 + 1e-6),
                "imperial elevation rules sit on round feet within the chart", string.Join(",", rulesFt));
            check(UnitFormat.Elevation(rulesFt[0] * UnitFormat.MetersPerFoot, true) == $"{rulesFt[0]:F0} ft", "an imperial rule is labeled in its own feet");
#endif
        }

#if IMPERIAL_UNITS
        private static void Settings()
        {
            check(new TabletSettings().Units == UnitsChoice.Auto, "the Units setting defaults to Auto");
            check(UnitSet.Resolve(UnitsChoice.Metric, true, true, true, true).Equals(UnitSet.Metric), "Metric ignores Murphy Imperial");
            check(UnitSet.Resolve(UnitsChoice.Imperial, false, false, false, false).Equals(UnitSet.Imperial), "Imperial converts every group without Murphy Imperial, on the stock map too");
            var auto = UnitSet.Resolve(UnitsChoice.Auto, true, true, false, true);
            check(auto.Speed && !auto.Lengths && auto.Weights, "Auto on the Murphy Branch follows each of Murphy Imperial's groups on its own");
            check(UnitSet.Resolve(UnitsChoice.Auto, true, false, false, false).Equals(UnitSet.Metric), "Auto without Murphy Imperial is metric");
            // Owner, 2026-12-16: "this should not be default on stock map".
            check(UnitSet.Resolve(UnitsChoice.Auto, false, true, true, true).Equals(UnitSet.Metric), "Auto on the stock map is metric even while Murphy Imperial converts");
            check(UnitSet.IsMurphyBranch("MurphyBranchPoCRailroader") && UnitSet.IsMurphyBranch("murphy branch")
                && !UnitSet.IsMurphyBranch(null) && !UnitSet.IsMurphyBranch("") && !UnitSet.IsMurphyBranch("DoubleTrackValley"),
                "the Murphy Branch is told by its Mapify name; no name is the stock map");
        }

        private static void Link(List<string> mods)
        {
            var found = ImperialLink.Found(out var missing);
            if (mods.Contains("MurphyImperial"))
                check(found && missing.Length == 0, "Murphy Imperial's public API binds every member the tablet reads", missing);
            else
                check(!found && !ImperialLink.Speed && !ImperialLink.Lengths && !ImperialLink.Weights, "without Murphy Imperial, Auto reads metric", missing);
            check(!MapLink.OnMurphyBranch && MapLink.LoadedMapName == null && !TabletUnits.Now.Speed, "outside a game, the map is the stock one and Auto is metric");
        }
#endif
    }
}
