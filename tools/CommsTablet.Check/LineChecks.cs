using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CommsTablet.Core.Booklet;
using CommsTablet.Core.Routing;
using CommsTablet.Core.Tracks;
using Newtonsoft.Json.Linq;

namespace CommsTablet.Check
{
 internal static class LineChecks
    {
        private const string LoopMain = "[y#]_[doubletrack]_[Main-7-T]", LoopSiding = "[y]_[doubletrack]_[Siding-7-D]";

        private static Action<bool, string, string> report;

        private static void check(bool ok, string what, string detail = null) => report(ok, what, detail);

        internal static void Run(Action<bool, string, string> reportTo)
        {
            report = reportTo;
            Names();
            PassingLoops();
            NamedMainLine();
            DoubleTrack();
            Yards();
            foreach (var path in (Environment.GetEnvironmentVariable("COMMS_NETWORK_JSON") ?? "").Split(new[] { ':' }, StringSplitOptions.RemoveEmptyEntries))
                RealMap(path);
        }

        private static MapPoint[] Line(double x0, double x1, double z)
        {
            var n = (int)(Math.Abs(x1 - x0) / 5);
            return Enumerable.Range(0, n + 1).Select(i => new MapPoint(x0 + (x1 - x0) * i / n, z)).ToArray();
        }

        private static int Add(TrackGraphBuilder b, string name, double x0, double x1, double z, double? length = null)
        {
            var line = Line(x0, x1, z);
            var t = b.AddTrack(length ?? Math.Abs(x1 - x0), line[0], line[line.Length - 1]);
            b.SetLine(t, LinePreference.RoleOf(name), line);
            return t;
        }

        /// <summary>West, two tracks side by side (north is branch 0, 4.5 m north of south), east.</summary>
        private static (TrackGraph Graph, int West, int North, int South, int East) Pair(string north, string south, string ends = "Road 1",
            double southLength = 1000, bool northReversed = false)
        {
            var b = new TrackGraphBuilder();
            var west = Add(b, ends, -1000, 0, 0);
            var n = northReversed ? Add(b, north, 1000, 0, 4.5) : Add(b, north, 0, 1000, 4.5);
            var s = Add(b, south, 0, 1000, 0, southLength);
            var east = Add(b, ends, 1000, 2000, 0);
            var (w, e) = northReversed ? (TrackEnd.End, TrackEnd.Start) : (TrackEnd.Start, TrackEnd.End);
            b.AddJunction(west, TrackEnd.End, new[] { (n, w), (s, TrackEnd.Start) }, new MapPoint(0, 0));
            b.AddJunction(east, TrackEnd.Start, new[] { (n, e), (s, TrackEnd.End) }, new MapPoint(1000, 0));
            return (b.Build(), west, n, s, east);
        }

        private static Route Find(TrackGraph g, int from, int to, bool eastward, Action<RouteRequest> change = null)
        {
            var request = new RouteRequest
            {
                EndA = new TrackPosition(from, 400),
                OutwardA = TrackDirection.Backward,
                EndB = new TrackPosition(from, 450),
                OutwardB = TrackDirection.Forward,
                TrainLength = 50,
                FirstLeader = eastward ? ConsistEnd.B : ConsistEnd.A,
                Goal = new TrackPosition(to, Math.Min(500, g.Length(to) / 2)),
            };
            change?.Invoke(request);
            return new Router(g).Find(request);
        }

        private static int[] Tracks(Route r) => r == null ? new int[0] : r.Legs.SelectMany(l => l.Pieces).Select(p => p.Track).ToArray();

        private static bool Uses(Route r, int track, int instead) => Tracks(r).Contains(track) && !Tracks(r).Contains(instead);

        private static void Names()
        {
            var roles = new (string Name, LineRole Role)[]
            {
                ("[y#]_[doubletrack]_[Main-0-D]", LineRole.LoopMain), ("[y]_[doubletrack]_[Siding-0-T]", LineRole.LoopSiding),
                ("[y]_[doubletrack]_[Siding-DonutHelpers-D] 47", LineRole.LoopSiding), ("[#] main-a13-2", LineRole.MainLine),
                ("main-12", LineRole.MainLine), ("[#] rr-line-3", LineRole.None), ("[Y]_[HB]_[A-01-M]", LineRole.None),
                ("[#] Road 12", LineRole.None), ("[#] maintenance-1", LineRole.None), ("", LineRole.None), (null, LineRole.None),
            };
            var bad = roles.Where(r => LinePreference.RoleOf(r.Name) != r.Role).Select(r => r.Name ?? "null").ToList();
            check(bad.Count == 0, "Preferred track: a track's name gives its part on the line", string.Join(", ", bad));

            var yards = new (string Name, string Yard, bool Cars)[]
            {
                ("[Y]_[SM]_[A-07-L]", "SM", true), ("[Y]_[GF]_[C-02-LP]", "GF", true), ("[Y]_[CS]_[P1]", "CS", true), ("[Y]_[FF]_[--]", "FF", false),
                ("[Y]_[CS]_[A-01-M]", "CS", false), ("[track t 12]", null, false), ("[#] Road 86", null, false), ("[Y]_[#Y]_[#S-#N-#T]", null, false), (null, null, false),
            };
            bad = yards.Where(y => YardTrackName.TryReadStation(y.Name, out var yard, out var cars) != (y.Yard != null) || yard != y.Yard || cars != y.Cars).Select(y => y.Name ?? "null").ToList();
            check(bad.Count == 0, "Preferred track: a yard track's name gives its yard and whether cars stand there", string.Join(", ", bad));
        }

        private static void PassingLoops()
        {
            // The siding is the straight leg (branch 0) and 14 m shorter, as at Double Track's loop 1.
            var (g, west, siding, main, east) = Pair(LoopSiding, LoopMain, southLength: 1014);
            check(Uses(Find(g, west, east, true), main, siding) && Uses(Find(g, east, west, false), main, siding),
                "Preferred track: a passing loop's main is taken both ways, though it diverges and is longer");
            check(Uses(Find(g, west, east, true, r => r.PassingSidingPenalty = 0), siding, main), "Preferred track: without the siding's cost the shorter siding wins");
            check(Uses(Find(g, west, east, true, r => r.Blocked = (t, _, __) => t == main), siding, main), "Preferred track: cars on the main send the route by the siding");
            var to = Find(g, west, siding, true);
            check(to != null && to.Reversals == 0 && Tracks(to).SequenceEqual(new[] { west, siding }), "Preferred track: a siding that is the destination is reached directly");
            var free = Find(g, west, siding, true, r => r.PassingSidingPenalty = 0);
            check(to != null && free != null && Math.Abs(to.SearchCost - free.SearchCost) < 1e-6, "Preferred track: the destination's own track has no extra cost");
            check(!g.Preference.IsDouble(siding) && !g.Preference.IsDouble(main), "Preferred track: a passing loop is not double track");
        }

        private static void NamedMainLine()
        {
            var b = new TrackGraphBuilder();
            var west = Add(b, "main-1", -1000, 0, 0);
            var offLeg = Add(b, "cs-a-d", 0, 25, 2);
            var siding1 = Add(b, "rr-line-1", 25, 400, 5);
            var siding2 = Add(b, "rr-line-2", 400, 975, 5);
            var backLeg = Add(b, "cs-b-d", 975, 1000, 2);
            var mainLeg = Add(b, "cs-a-n", 0, 25, 0);
            var main = Add(b, "main-2", 25, 1000, 0, 985);
            var east = Add(b, "main-3", 1000, 2000, 0);
            var spur = Add(b, "ind-mill", 400, 700, 10);
            b.AddJunction(west, TrackEnd.End, new[] { (offLeg, TrackEnd.Start), (mainLeg, TrackEnd.Start) }, new MapPoint(0, 0));
            b.AddJunction(east, TrackEnd.Start, new[] { (backLeg, TrackEnd.End), (main, TrackEnd.End) }, new MapPoint(1000, 0));
            b.Join(offLeg, TrackEnd.End, siding1, TrackEnd.Start);
            b.AddJunction(siding1, TrackEnd.End, new[] { (siding2, TrackEnd.Start), (spur, TrackEnd.Start) }, new MapPoint(400, 5));
            b.Join(siding2, TrackEnd.End, backLeg, TrackEnd.Start);
            b.Join(mainLeg, TrackEnd.End, main, TrackEnd.Start);
            var g = b.Build();
            var share = new[] { offLeg, siding1, siding2, backLeg }.Sum(g.Preference.SidingShare);
            check(Math.Abs(share - 1) < 1e-6 && Math.Abs(g.Preference.SidingShare(siding2) - 0.575) < 1e-6 && new[] { west, mainLeg, main, east, spur }.All(t => g.Preference.SidingShare(t) == 0),
                "Preferred track: a siding beside a named main line is found, its cost shared by length", $"{share}");
            check(Uses(Find(g, west, east, true), main, siding1) && Uses(Find(g, east, west, false), main, siding1), "Preferred track: the named main line is taken both ways");
            check(Tracks(Find(g, west, spur, true)).Contains(siding1), "Preferred track: a spur off the siding is still reached by it");
        }

        private static void DoubleTrack()
        {
            foreach (var reversed in new[] { false, true })
            {
                var (g, west, north, south, east) = Pair("DT-CWNAA 24", "Road 16", northReversed: reversed);
                var way = reversed ? " (laid the other way)" : "";
                check(g.Preference.IsDouble(north) && g.Preference.IsDouble(south) && Uses(Find(g, west, east, true), south, north) && Uses(Find(g, east, west, false), north, south),
                    "Preferred track: double track is run on the right, each way" + way);
                check(Uses(Find(g, west, east, true, r => r.Blocked = (t, _, __) => t == south), north, south), "Preferred track: cars on the right send the route by the left" + way);
                check(Tracks(Find(g, west, north, true)).SequenceEqual(new[] { west, north }), "Preferred track: a destination on the left is reached directly" + way);
            }
            var (named, w, n, s, _) = Pair("rr-line-1", "main-2", ends: "main-1");
            check(!named.Preference.IsDouble(n) && !named.Preference.IsDouble(s) && !named.Preference.IsDouble(w), "Preferred track: where a map names its main line, a track beside it is no second main");
        }

        private static void Yards()
        {
            (TrackGraph Graph, int West, int CarTrack, int Main, int East) Loop(double mainLength, int yardEnd = -1)
            {
                var b = new TrackGraphBuilder();
                var west = b.AddTrack(1000, new MapPoint(-1000, 0), new MapPoint(0, 0));
                var cars = b.AddTrack(500, new MapPoint(0, 0), new MapPoint(500, 0));
                var main = b.AddTrack(mainLength, new MapPoint(0, 0), new MapPoint(500, 0));
                var east = b.AddTrack(1000, new MapPoint(500, 0), new MapPoint(1500, 0));
                b.AddJunction(west, TrackEnd.End, new[] { (cars, TrackEnd.Start), (main, TrackEnd.Start) }, new MapPoint(0, 0));
                b.AddJunction(east, TrackEnd.Start, new[] { (cars, TrackEnd.End), (main, TrackEnd.End) }, new MapPoint(500, 0));
                b.SetYard(cars, 0, true);
                if (yardEnd >= 0)
                    b.SetYard(yardEnd, 0, false);
                return (b.Build(), west, cars, main, east);
            }

            var l = Loop(800);
            check(Uses(Find(l.Graph, l.West, l.East, true), l.Main, l.CarTrack), "Preferred track: a route passing a yard goes round its car track");
            check(Uses(Find(l.Graph, l.West, l.East, true, r => r.SidingPenalty = 0), l.CarTrack, l.Main), "Preferred track: without the yard's cost the car track is the shorter way");
            check(Tracks(Find(l.Graph, l.West, l.CarTrack, true)).SequenceEqual(new[] { l.West, l.CarTrack }), "Preferred track: a car track that is the destination is reached directly");
            var far = Loop(500 + Router.SidingPenalty + 100);
            check(Uses(Find(far.Graph, far.West, far.East, true), far.CarTrack, far.Main), "Preferred track: a way round over 350 m longer loses to the car track");
            check(Router.SidingPenalty < new RouteRequest().ReversalPenalty, "Preferred track: a passed yard's car track costs less than a reversal");
            check(new[] { l.West, l.East }.Select(end => Loop(800, end)).All(y => Uses(Find(y.Graph, y.West, y.East, true), y.CarTrack, y.Main)),
                "Preferred track: a train starting or ending in a yard may use its car tracks");
        }

        /// <summary>The export's network, built as the game side builds it (<see cref="Map.TrackNetwork"/>).</summary>
        private static (TrackGraph Graph, string[] Names) Load(string path)
        {
            var doc = JObject.Parse(File.ReadAllText(path));
            var b = new TrackGraphBuilder();
            var names = new List<string>();
            var yards = new Dictionary<string, int>();
            MapPoint At(JToken p) => new MapPoint((double)p[0], (double)p[1]);
            foreach (var t in doc["tracks"])
            {
                var track = b.AddTrack((double)t["len"], At(t["s"]), At(t["e"]));
                var name = (string)t["name"] ?? "";
                names.Add(name);
                var role = LinePreference.RoleOf(name);
                b.SetLine(track, role, t["pts"]?.Select(At).ToArray());
                if (role != LineRole.None || !YardTrackName.TryReadStation(name, out var yard, out var cars))
                    continue;
                if (!yards.TryGetValue(yard, out var number))
                    yards[yard] = number = yards.Count;
                b.SetYard(track, number, cars);
            }
            var index = 0;
            foreach (var t in doc["tracks"])
            {
                foreach (var (prop, end) in new[] { ("in", TrackEnd.Start), ("out", TrackEnd.End) })
                {
                    foreach (var link in t[prop])
                    {
                        if ((int)link[2] == TrackLink.NoJunction)
                            b.Join(index, end, (int)link[0], (TrackEnd)(int)link[1]);
                    }
                }
                index++;
            }
            foreach (var j in doc["junctions"])
                b.AddJunction((int)j["stem"][0], (TrackEnd)(int)j["stem"][1], j["branches"].Select(x => ((int)x[0], (TrackEnd)(int)x[1])).ToArray(), new MapPoint((double)j["x"], (double)j["z"]));
            return (b.Build(), names.ToArray());
        }

        private static void RealMap(string path)
        {
            var map = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path)));
            var watch = Stopwatch.StartNew();
            var (g, names) = Load(path);
            var p = g.Preference;
            var all = Enumerable.Range(0, g.TrackCount).ToArray();
            var ends = all.Where(t => g.Length(t) > 120).ToArray();
            var router = new Router(g);
            var random = new Random(327);
            int found = 0, unequal = 0, changed = 0, sidings0 = 0, sidings1 = 0, left0 = 0, left1 = 0, reversals = 0;
            double most = 0;
            (double Sidings, double Left) Count(Route r, int from, int to)
            {
                double sidings = 0, left = 0;
                foreach (var piece in r.Legs.SelectMany(l => l.Pieces).Where(x => x.Track != from && x.Track != to))
                {
                    var part = Math.Abs(piece.To - piece.From);
                    sidings += p.SidingShare(piece.Track) * part / g.Length(piece.Track);
                    left += p.WrongHand(piece.Track, piece.To >= piece.From ? TrackDirection.Forward : TrackDirection.Backward) ? part : 0;
                }
                return (sidings, left);
            }
            for (var k = 0; k < 1500; k++)
            {
                int from = ends[random.Next(ends.Length)], to = ends[random.Next(ends.Length)];
                RouteRequest Request(bool plain) => new RouteRequest
                {
                    EndA = new TrackPosition(from, g.Length(from) / 2 - 50),
                    OutwardA = TrackDirection.Backward,
                    EndB = new TrackPosition(from, g.Length(from) / 2 + 50),
                    OutwardB = TrackDirection.Forward,
                    TrainLength = 100,
                    Goal = new TrackPosition(to, g.Length(to) / 2),
                    PassingSidingPenalty = plain ? 0 : Router.PassingSidingPenalty,
                    WrongHandPenalty = plain ? 0 : Router.WrongHandPenalty,
                };
                var before = router.Find(Request(true));
                var after = router.Find(Request(false));
                if (before == null || after == null)
                {
                    unequal += before == null != (after == null) ? 1 : 0;
                    continue;
                }
                found++;
                var (s0, l0) = Count(before, from, to);
                var (s1, l1) = Count(after, from, to);
                sidings0 += s0 > 0.5 ? 1 : 0;
                sidings1 += s1 > 0.5 ? 1 : 0;
                left0 += l0 > 200 ? 1 : 0;
                left1 += l1 > 200 ? 1 : 0;
                reversals += after.Reversals > before.Reversals ? 1 : 0;
                if (Tracks(before).Distinct().OrderBy(t => t).SequenceEqual(Tracks(after).Distinct().OrderBy(t => t)))
                    continue;
                changed++;
                most = Math.Max(most, after.Running - before.Running);
            }
            var detail = $"{all.Count(t => p.SidingShare(t) > 0)} tracks of passing sidings, {all.Count(p.IsDouble)} of double track; {found} routes, {changed} changed, {most:F0} m farther at most; " +
                $"through a whole siding {sidings0} to {sidings1}, over 200 m on the left {left0} to {left1}, {reversals} reverse more; {watch.ElapsedMilliseconds} ms";
            System.Console.WriteLine($"{map}: {detail}");
            check(found > 1000 && unequal == 0, $"Real map {map}: the costs close no route", detail);
            check(sidings1 <= sidings0 && left1 <= left0 && reversals <= found / 100, $"Real map {map}: routes keep to the main line and the right", detail);
            var inYard = all.Where(t => LinePreference.RoleOf(names[t]) != LineRole.None && g.YardOf(t) >= 0).ToList();
            check(inYard.Count == 0, $"Real map {map}: no passing loop's track counts as a yard's", string.Join(", ", inYard.Take(3).Select(t => names[t])));
        }
    }
}
