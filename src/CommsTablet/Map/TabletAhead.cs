using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Tracks;
using CommsTablet.Core.Units;
using CommsTablet.Pages;
using CommsTablet.Tablet;
using UnityEngine;
using static CommsTablet.Tablet.TabletSkin;

namespace CommsTablet.Map
{
 internal static class TabletAhead
    {
        // The chart, in canvas pixels, and its bands within it.
        private const int ChartX = 12, ChartY = 146, ChartW = 1056, ChartH = 430;
        private const int ProfileBottom = 256, LimitTop = 290, LimitBottom = 326, SwitchLine = 374, TickTop = 402, TickBottom = 410;
        private const int Pad = 12;

        /// <summary>How far past the longest view the path is followed, for braking at the view's edge.</summary>
        private const double Beyond = 1500;
        private const double LongestView = 10000;


        private static readonly Color32 Clear = new Color32(0, 0, 0, 0), Well = C(0x0b0a09), Rule = C(0x3a3027), Up = C(0xD4A537), Down = C(0x4F9FDC), Level = C(0x6f675b),
            LimitOff = C(0x26211b), LimitLow = C(0x4a3a1c), BrassEdge = C(0xc9a24a), Train = C(0xe0bf6a), Dark = C(0x100e0c), Through = C(0x9BD65F), Dimmed = C(0x8f8574), Against = C(0xD9452C);

        /// <summary>The chart's span: 2, 5 or 10 km (<see cref="UnitFormat.RangeMeters"/>).</summary>
        private static int range = 1;

        /// <summary>Which of the spans is shown, for the save (<see cref="AheadMemory"/>).</summary>
        internal static int Range { set => range = value; }

#if IMPERIAL_UNITS
        /// <summary>The units of this pass (#352), read once at its start.</summary>
        private static UnitSet units;
        private static bool SpeedUs => units.Speed;
        private static bool LengthsUs => units.Lengths;
#else
        private const bool SpeedUs = false, LengthsUs = false;
#endif
        private static bool showAligned;
        private static Texture2D texture;
        private static Color32[] pixels;
        private static int painted, textureVersion;

        private static View view;
        private static string why;
        // What SET SWITCHES did, shown in place of the status line for a few seconds.
        private static string notice;
        private static float noticeUntil;
        private const float NoticeSeconds = 6f;
#if !PUBLIC_RELEASE
        private static Rect setSwitchesDrawn;
#endif
        private static ViewKey cachedKey;
        private static bool hasCachedView, cachedPathComplete;
        private static readonly List<(int junction, int branch)> cachedSwitches = new List<(int, int)>();
        private static readonly Dictionary<string, string> yardNames = new Dictionary<string, string>();

        private struct ViewKey : IEquatable<ViewKey>
        {
            public TrackNetwork Network;
            public TrainCar Loco, FrontCar, RearCar;
            public int Cars, LengthDm;
            public int RearTrack, RearOffsetDm, Toward;
            public int FrontTrack, FrontOffsetDm, FrontOutward;
            public int BackTrack, BackOffsetDm, BackOutward;
            public int SpeedQuarterMs, SpeedKmh;
            public bool Stopped, LeaderStopped, LeaderReversing;
            public bool ShowAligned, HasGoal;
            public int GoalTrack;
            public string GoalJobId, GoalName, GoalWhy;
            public double? GoalOffset;
            public int PostedChanges, ShapesRead, RouteRevision, Pull;

            public bool Equals(ViewKey o) =>
                ReferenceEquals(Network, o.Network)
                && Loco == o.Loco && FrontCar == o.FrontCar && RearCar == o.RearCar
                && Cars == o.Cars && LengthDm == o.LengthDm
                && RearTrack == o.RearTrack && RearOffsetDm == o.RearOffsetDm && Toward == o.Toward
                && FrontTrack == o.FrontTrack && FrontOffsetDm == o.FrontOffsetDm && FrontOutward == o.FrontOutward
                && BackTrack == o.BackTrack && BackOffsetDm == o.BackOffsetDm && BackOutward == o.BackOutward
                && SpeedQuarterMs == o.SpeedQuarterMs && SpeedKmh == o.SpeedKmh
                && Stopped == o.Stopped && LeaderStopped == o.LeaderStopped && LeaderReversing == o.LeaderReversing
                && ShowAligned == o.ShowAligned && HasGoal == o.HasGoal && GoalTrack == o.GoalTrack
                && GoalJobId == o.GoalJobId && GoalName == o.GoalName && GoalWhy == o.GoalWhy
                && GoalOffset == o.GoalOffset
                && PostedChanges == o.PostedChanges && ShapesRead == o.ShapesRead && RouteRevision == o.RouteRevision && Pull == o.Pull;
        }

        private static Color32 C(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        /// <summary>What was read for one pass.</summary>
        internal sealed class View
        {
            public TrackNetwork Network;
            public AheadTrain Train;
            public AheadProfile Profile;
            public AheadPath FullPath;
            public RouteSwitches Switches;
            public double? Obstruction, Spare;
            private Dictionary<int, List<(double Low, double High)>> traffic;

            /// <summary>The first train that moves on the line ahead (#501).</summary>
            public MovingTrain? Moving;

            /// <summary>The next signal the train will read, with DV Signals (#501).</summary>
            public SignalAhead? Signal;

            internal void UpdateTraffic()
            {
                Moving = MovingTrain.First(FullPath, Routed ? FullPath.RouteStart : Nose, AheadRoute.Moving(Network, Train));
                Signal = SignalsLink.First(Network, FullPath, Routed ? FullPath.RouteStart : Nose);
                if (!Routed)
                    return;
                var next = AheadRoute.Traffic(Network, Train);
                if (ReferenceEquals(traffic, next))
                    return;
                traffic = next;
                Obstruction = RouteSpace.FirstCar(FullPath, FullPath.RouteStart, traffic);
                Spare = Goal.Offset.HasValue ? null : RouteSpace.Spare(FullPath, Goal.Track, Network.Graph.Length(Goal.Track), Train.Length, traffic);
            }
            public RunEstimate Run;

            /// <summary>Whether the train makes the climbs ahead (#499).</summary>
            public HillCheck Hill;
            public double Nose;

            /// <summary>When to brake, and for what (#498).</summary>
            public BrakeCue Brake;

            /// <summary>The limit the train is over now, in km/h; 0 when it is within it.</summary>
            public int OverKmh;
            public List<AheadWaypoint> Waypoints;

            /// <summary>Where the train is bound, whether or not its route is what is shown.</summary>
            public AheadGoal Goal;

            /// <summary>Whether the path is the route to <see cref="Goal"/>, and not the aligned tracks.</summary>
            public bool Routed;
        }

        /// <summary>The status strip's line.</summary>
        internal static string Status { get; private set; } = "";

        /// <summary>At unload: every track and car is gone.</summary>
        internal static void Forget()
        {
            ReleaseTexture();
            view = null;
            why = null;
            hasCachedView = false;
            cachedPathComplete = false;
            cachedKey = default;
            cachedSwitches.Clear();
            Status = "";
            showAligned = false;
            notice = null;
            noticeUntil = 0;
            lineUp = null;
            yardNames.Clear();
            AheadTrain.Forget();
            AheadRoute.Forget();
        }

        /// <summary>Lets the chart's picture go (with the screen's); it is painted again when next shown.</summary>
        internal static void ReleaseTexture()
        {
            if (texture != null)
                UnityEngine.Object.Destroy(texture);
            texture = null;
            pixels = null;
            painted = 0;
        }

        private static bool SwitchesMatch(Junction[] junctions)
        {
            for (var i = 0; i < cachedSwitches.Count; i++)
            {
                var (junction, branch) = cachedSwitches[i];
                if (junction < 0 || junction >= junctions.Length || junctions[junction] == null || junctions[junction].selectedBranch != branch)
                    return false;
            }
            return true;
        }

        internal static View Read()
        {
            var network = MapWorld.Network;
            if (network == null)
            {
                hasCachedView = false;
                why = "Reading the track network";
                return null;
            }
            var train = AheadTrain.Read(network, out why);
            if (train == null)
            {
                hasCachedView = false;
                return null;
            }
            var junctions = network.Junctions;
            var shapes = network.Shapes;
            var goal = AheadRoute.GoalFor(network, train);
            // Looking at the aligned tracks lasts as long as there is a route to come back to.
            if (goal == null)
                showAligned = false;

            var key = new ViewKey
            {
                Network = network,
                Loco = train.Loco,
                FrontCar = train.LocoFrontEnd.Car,
                RearCar = train.LocoRearEnd.Car,
                Cars = train.Cars,
                LengthDm = (int)Math.Round(train.Length * 10),
                RearTrack = train.Rear.Track,
                RearOffsetDm = (int)Math.Round(train.Rear.Offset * 10),
                Toward = (int)train.Toward,
                FrontTrack = train.LocoFrontEnd.At.Track,
                FrontOffsetDm = (int)Math.Round(train.LocoFrontEnd.At.Offset * 10),
                FrontOutward = (int)train.LocoFrontEnd.Outward,
                BackTrack = train.LocoRearEnd.At.Track,
                BackOffsetDm = (int)Math.Round(train.LocoRearEnd.At.Offset * 10),
                BackOutward = (int)train.LocoRearEnd.Outward,
                SpeedQuarterMs = (int)Math.Round(train.Speed * 4),
                SpeedKmh = (int)Math.Round(Math.Abs(train.Speed) * 3.6),
                Stopped = Math.Abs(train.Speed) < 1f,
                LeaderStopped = AheadRoute.Leader.HasValue && Math.Abs(AheadRoute.SpeedToward(train, AheadRoute.Leader.Value)) < 1f,
                LeaderReversing = AheadRoute.Leader.HasValue && AheadRoute.SpeedToward(train, AheadRoute.Leader.Value) < -1f,
                ShowAligned = showAligned,
                HasGoal = goal != null,
                GoalTrack = goal?.Track ?? -1,
                GoalJobId = goal?.JobId,
                GoalName = goal?.Name,
                GoalWhy = goal?.Why,
                GoalOffset = goal?.Offset,
                PostedChanges = shapes.PostedChanges,
                ShapesRead = shapes.ShapesRead,
                RouteRevision = AheadRoute.Revision,
                Pull = train.PullKey,
            };
            var routeNeeded = goal != null && !showAligned;
            var routeReady = !routeNeeded || (view != null && view.Routed && cachedPathComplete && AheadRoute.Stable
                && !AheadRoute.CarsCameOnto(view.FullPath, network, train));
            if (hasCachedView && view != null && routeReady && key.Equals(cachedKey) && SwitchesMatch(junctions))
            {
                view.UpdateTraffic();
                return view;
            }

            var horizon = train.Length + LongestView + Beyond;
            var route = routeNeeded ? AheadRoute.Follow(network, train, goal) : null;
            AheadPath path;
            double nose;
            double speed;
            var pathComplete = true;
            if (route != null)
            {
                // Past the view, tracks are read a few a frame, and the time to the end waits for them.
                pathComplete = shapes.ReadSoon(route);
                path = pathComplete ? route : route.Upto(horizon);
                nose = route.RouteStart;
                speed = Math.Max(0, AheadRoute.SpeedToward(train, AheadRoute.Leader.Value));
            }
            else
            {
                path = AheadPath.Aligned(network.Graph, train.Rear, train.Toward, horizon, j => junctions[j].selectedBranch);
                nose = Math.Min(train.Length, path.Length);
                speed = Math.Abs(train.Speed);
            }
            shapes.WantPosted(route ?? path);
            var readable = ReadablePrefix(path, shapes);
            if (readable.Legs.Count == 0)
            {
                hasCachedView = false;
                why = "Could not read the track ahead";
                return null;
            }
            var profile = AheadProfile.Build(readable, t => shapes[t]);
            var routed = route != null;
            var clampedNose = Math.Min(nose, readable.Length);
            var result = new View
            {
                Network = network,
                Train = train,
                Profile = profile,
                FullPath = route ?? path,
                Switches = routed ? new RouteSwitches(route) : null,
                Nose = clampedNose,
                Run = RunEstimate.Compute(profile, clampedNose, train.Length, speed, pull: train.Pull),
                Goal = goal,
                Routed = routed,
            };
            if (train.Pull != null)
                result.Hill = RunEstimate.Hills(result.Run, (sand, spare) => RunEstimate.Compute(profile, clampedNose, train.Length, speed, pull: train.Pull, sand: sand, spare: spare),
                    view != null ? view.Hill.Call : HillCall.Clear);
            result.UpdateTraffic();
            result.Brake = BrakeCue.Find(profile, clampedNose, train.Length, speed, train.Brakes, result.Obstruction, view != null && view.Brake.Call == BrakeCall.Now);
            result.OverKmh = BrakeCue.OverLimit(profile, clampedNose, train.Length, speed);
            result.Waypoints = AheadWaypoints.Pick(profile, nose, t => shapes[t], s => Flagged(result, s), result.FullPath);
            cachedSwitches.Clear();
            var switches = result.FullPath.Switches;
            for (var i = 0; i < switches.Count; i++)
            {
                var j = switches[i].Junction;
                if (j >= 0 && j < junctions.Length && junctions[j] != null)
                    cachedSwitches.Add((j, junctions[j].selectedBranch));
            }
            key.PostedChanges = shapes.PostedChanges;
            key.ShapesRead = shapes.ShapesRead;
            key.RouteRevision = AheadRoute.Revision;
            cachedKey = key;
            cachedPathComplete = pathComplete;
            hasCachedView = true;
            view = result;
            return result;
        }

        private static AheadPath ReadablePrefix(AheadPath path, TrackShapes shapes)
        {
            for (var i = 0; i < path.Legs.Count; i++)
                if (!shapes.TryGet(path.Legs[i].Track, out _))
                    return path.Upto(path.Legs[i].Start);
            return path;
        }

        // The switch to point out: on a route one set against it, on the aligned tracks one set off the main line.
        private static bool Flagged(View v, AheadSwitch s) => v.Routed ? !s.Lined : Diverging(v.Network, s);

        private static bool Diverging(TrackNetwork network, AheadSwitch s)
        {
            var branches = network.Junctions[s.Junction].outBranches;
            return s.Branch >= 0 && s.Branch < branches.Count && branches[s.Branch].track != null && branches[s.Branch].track.name.Contains("diverging");
        }

        private static string SwitchName(TrackNetwork network, AheadSwitch s)
        {
            var id = network.Junctions[s.Junction].junctionData.junctionIdLong;
            return string.IsNullOrEmpty(id) ? "Switch" : id;
        }

        private static string YardName(string yard)
        {
            if (yardNames.TryGetValue(yard, out var name))
                return name;
            var station = StationController.GetStationByYardID(yard);
            name = station != null && station.stationInfo != null && !string.IsNullOrEmpty(station.stationInfo.Name) ? station.stationInfo.Name : yard;
            yardNames[yard] = name;
            return name;
        }

        /// <summary>A distance ahead in the units shown (#352).</summary>
        internal static string Km(double meters) => UnitFormat.Distance(meters, TabletUnits.Lengths);

        private static string Clock(double seconds)
        {
            // Past where it stalls.
            if (double.IsInfinity(seconds))
                return "–";
            var s = (int)Math.Round(seconds);
            return $"{s / 60}:{s % 60:00}";
        }

        private static string Percent(double grade) => Math.Abs(grade) < 0.05 ? "0.0" : (grade > 0 ? "+" : "−") + Math.Abs(grade).ToString("F1");

        // ---- The pass ------------------------------------------------------

        internal static void Draw(AheadPage owner)
        {
#if IMPERIAL_UNITS
            units = TabletUnits.Now;
#endif
            view = Read();
            LineUpWhenRouted(owner, view);
            DestinationRow(owner, view);
            if (view == null)
            {
                Status = AheadRoute.Destination == null && why != null && why.StartsWith("Board", StringComparison.Ordinal)
                    ? "Board a train to see the track ahead and set a destination"
                    : why ?? "";
                Label(new Rect(60, 340, 960, 80), why, Centered(SoftText));
                return;
            }
            Controls();
            Summary(view);
            var span = UnitFormat.RangeMeters(range, LengthsUs);
            var back = span * 0.044;
            var start = view.Nose - back;
            var total = span + back;
            var marks = SwitchMarks(view, start, total);
            Paint(view, start, total, marks);
            Box(new Rect(ChartX - 2, ChartY - 2, ChartW + 4, ProfileBottom + 4), Look_Well);
            Picture(new Rect(ChartX, ChartY, ChartW, ChartH), texture, textureVersion);
            ChartWords(view, start, total, span, marks);
            Rows(view);
            Status = notice != null && Time.unscaledTime < noticeUntil ? notice
                : view.Routed && Time.unscaledTime < AheadRoute.WentRoundUntil ? "Cars came to stand on the route; this way goes round them"
                : StatusLine(view);
        }

        private static Look Look_Well => TabletSkin.Well;

 private static void DestinationRow(AheadPage owner, View v)
        {
            var destination = AheadRoute.Destination;
            var toSet = v != null && v.Routed && !showAligned ? v.Switches.ToSet.Count : 0;
#if !PUBLIC_RELEASE
            setSwitchesDrawn = Rect.zero;
#endif
            if (destination != null)
            {
                Label(new Rect(268, 16, 56, 56), "TO", Heading22);
                Label(new Rect(324, 16, toSet > 0 ? 380 : 620, 56), destination.Name, Stat30);
                if (toSet > 0)
                    SetSwitchesButton(owner, v, new Rect(712, 16, 232, 56));
                if (Button(new Rect(952, 16, 112, 56), "CLEAR", Plate))
                {
                    AheadRoute.Destination = null;
                    Changed();
                }
                return;
            }
            if (toSet > 0)
                SetSwitchesButton(owner, v, new Rect(496, 16, 280, 56));
            if (Button(new Rect(784, 16, 280, 56), "SET DESTINATION", Plate, v != null && owner.MapReady))
                owner.PickDestination();
        }

        private static void SetSwitchesButton(AheadPage owner, View v, Rect r)
        {
#if !PUBLIC_RELEASE
            setSwitchesDrawn = r;
#endif
            if (!Button(r, "SET SWITCHES", Plate))
                return;
            notice = SetSwitches(v, owner.Where);
            noticeUntil = Time.unscaledTime + NoticeSeconds;
            Changed();
        }

        /// <summary>
        /// Throws each switch on this leg to the route's
        /// branch, as the Switches map throws one (the game's own check refuses a
        /// switch a car stands on), with the Dispatcher license; what happened.
        /// </summary>
        private static string SetSwitches(View v, Transform at)
        {
            if (!TabletMaps.CanSwitch)
                return "Setting switches from the tablet takes the Dispatcher license";
            var list = v.Switches.ToSet;
            int set = 0, refused = 0;
            string first = null;
            foreach (var s in list)
            {
                var junction = s.Junction >= 0 && s.Junction < v.Network.Junctions.Length ? v.Network.Junctions[s.Junction] : null;
                if (junction == null || junction.outBranches == null || s.Branch < 0 || s.Branch >= junction.outBranches.Count)
                {
                    refused++;
                    continue;
                }
                if (junction.selectedBranch == s.Branch)
                    continue;
                // A two-way switch takes one throw to the other branch; any other is left to the player.
                if (junction.outBranches.Count != 2 || !TabletMaps.Flip(junction, at))
                {
                    refused++;
                    first = first ?? SwitchName(v.Network, s);
                    continue;
                }
                set++;
            }
            var more = v.Switches.Count - list.Count;
            var text = set == 0 && refused == 0 ? "Every switch to the next stop is already set for the route"
                : set == 0 ? $"{Count(refused, "switch", "switches")} could not be thrown now (the first, {first})"
                : refused == 0 ? $"Set {Count(set, "switch", "switches")} for the route"
                : $"Set {Count(set, "switch", "switches")}; {refused} could not be thrown now (the first, {first})";
            return more > 0 ? $"{text}. More past the reversal" : text;
        }

        private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

        // ---- LINE UP (#338) ------------------------------------------------

        /// <summary>How long LINE UP waits for its route before saying there is none, in seconds.</summary>
        private const float LineUpSeconds = 20;

        private static AheadGoal lineUp;
        private static float lineUpUntil;

 internal static void LineUp(AheadGoal goal)
        {
            if (goal == null)
                return;
            AheadRoute.Destination = goal;
            showAligned = false;
            lineUp = goal;
            lineUpUntil = Time.unscaledTime + LineUpSeconds;
            notice = $"Lining up for {goal.Name}…";
            noticeUntil = lineUpUntil;
            // No Changed() here: it is called from another page's pass (CUTS), which then opens Track Ahead.
        }

        private static void LineUpWhenRouted(AheadPage owner, View v)
        {
            if (lineUp == null)
                return;
            var wanted = AheadRoute.Destination;
            if (wanted == null || !wanted.SameAs(lineUp))
            {
                // Cleared, replaced, or reached: nothing left to line up.
                lineUp = null;
                return;
            }
            if (v != null && v.Routed && v.Goal != null && v.Goal.SameAs(lineUp) && AheadRoute.Stable)
            {
                notice = SetSwitches(v, owner.Where);
                noticeUntil = Time.unscaledTime + NoticeSeconds;
                lineUp = null;
                Changed();
                return;
            }
            if (Time.unscaledTime > lineUpUntil)
            {
                notice = $"No route to {lineUp.Name} to line up" + (AheadRoute.Note != null ? $": {AheadRoute.Note}" : "");
                noticeUntil = Time.unscaledTime + NoticeSeconds;
                lineUp = null;
                Changed();
            }
        }

        private static void Controls()
        {
            // Beside it, the one that fits: back to the route, or dropping the destination the player picked.
            if (showAligned)
            {
                if (view.Goal != null && Button(new Rect(520, 84, 112, 56), "ROUTE", Plate))
                {
                    showAligned = false;
                    Changed();
                }
            }
            if (view.Routed)
            {
                if (Button(new Rect(640, 84, 112, 56), "AS SET", Plate))
                {
                    showAligned = true;
                    Changed();
                }
            }
            else
            {
                if (Button(new Rect(640, 84, 112, 56), "TURN", Plate))
                {
                    AheadTrain.Turn();
                    Changed();
                }
            }
            Label(new Rect(760, 84, 36, 56), UnitFormat.RangeUnit(LengthsUs), Soft22);
            for (var r = 0; r < UnitFormat.RangeCount; r++)
            {
                if (Button(new Rect(800 + r * 90, 84, 84, 56), UnitFormat.RangeLabel(r, LengthsUs), r == range ? PlateOn : Plate))
                {
                    range = r;
                    AheadMemory.KeepRange(r);
                    Changed();
                }
            }
        }

        private static Look soft22, small21, bold21, row, rowBold, rowRight, rowTime, mark20, limit23, heading22, heading21, stat30, trainWord, heightWord;

        private static Look Soft22 => soft22 ?? (soft22 = SoftText.Sized(22, 18));
        private static Look Small21 => small21 ?? (small21 = SoftText.Sized(21, 16));
        private static Look Bold21 => bold21 ?? (bold21 = Centered(Small).Sized(21, 16));
        private static Look Row => row ?? (row = SoftText.Sized(23, 18));
        private static Look RowBold => rowBold ?? (rowBold = Big.Sized(27, 20));
        private static Look RowRight => rowRight ?? (rowRight = Big.Sized(27, 20).With(TextAnchor.MiddleRight));
        private static Look RowTime => rowTime ?? (rowTime = SoftText.Sized(27, 20).With(TextAnchor.MiddleRight));
        private static Look Mark20 => mark20 ?? (mark20 = Centered(Small).Sized(20, 16).Tinted(Ink));
        private static Look Limit23 => limit23 ?? (limit23 = Centered(Small).Sized(23, 18));
        private static Look Heading22 => heading22 ?? (heading22 = Section.Sized(22, 18));
        private static Look Heading21 => heading21 ?? (heading21 = Section.Sized(21, 16));
        private static Look Stat30 => stat30 ?? (stat30 = Big.Sized(30, 22));
        private static Look TrainWord => trainWord ?? (trainWord = Bold21.Tinted(Brass2));
        private static Look HeightWord => heightWord ?? (heightWord = Small21.With(TextAnchor.MiddleRight));

        private static void Summary(View v)
        {
            var now = UnitFormat.SpeedText(Math.Abs(v.Train.Speed) * 3.6, SpeedUs);
            Stat(16, 66, "NOW", 146, v.OverKmh > 0 ? Tint(now, Against) : now);
            Stat(232, 92, "GRADE", 126, Percent(v.Profile.GradeAt(v.Nose)) + " %");
            // ROUTE takes this place while the aligned tracks are shown instead of a route.
            if (!showAligned || v.Goal == null)
                Stat(456, 84, "TRAIN", 96, UnitFormat.LongLength(v.Train.Length, LengthsUs));
        }

        private static void Stat(float x, float labelWidth, string label, float valueWidth, string value)
        {
            Label(new Rect(x, 88, labelWidth, 48), label, Heading22);
            Label(new Rect(x + labelWidth, 88, valueWidth, 48), value, Stat30);
        }

        private static string StatusLine(View v)
        {
            var path = v.Profile.Path;
            if (v.Routed)
            {
                // Said before the switches to set: the way runs where the player asked it not to.
                if (AheadRoute.Avoided.FirstOn(v.FullPath) is string avoided)
                    return $"The only {(AheadRoute.ThroughCars ? "" : "clear ")}way to {v.Goal.Name} is over {avoided}, which you avoid";
                if (v.Switches.First is AheadSwitch first)
                {
                    var when = first.RouteLeg > 0 ? " after reversal" : "";
                    var count = v.Switches.Count > v.Switches.ToSet.Count && v.Switches.ToSet.Count > 0
                        ? $"{v.Switches.ToSet.Count} now, {v.Switches.Count - v.Switches.ToSet.Count} later"
                        : Count(v.Switches.Count, "switch", "switches");
                    return $"{count} set against the route, first {SwitchName(v.Network, first)}{when} in {Km(first.Distance - v.FullPath.RouteStart)}";
                }
                var whose = v.Goal.JobId != null ? $"Job {v.Goal.JobId} to " : "To ";
                return $"{whose}{v.Goal.Name}, every switch ahead set for it";
            }
            if (v.Goal != null && !showAligned && AheadRoute.Note != null)
                return AheadRoute.Note;
            foreach (var w in v.Waypoints)
            {
                if (w.Kind == WaypointKind.Switch && Diverging(v.Network, v.FullPath.Switches[w.SwitchIndex]))
                    return $"{SwitchName(v.Network, v.FullPath.Switches[w.SwitchIndex])} is set to diverge in {Km(w.Distance - v.Nose)}";
            }
            return path.End == AheadEnd.DeadEnd
                ? $"The track ends in {Km(path.Length - v.Nose)}"
                : "Following the switches as they are set";
        }

        private static DrivingAdvice Advice(View v) => DrivingAdvice.Next(v.FullPath,
            v.Routed ? v.FullPath.RouteStart : v.Nose, v.Switches, v.Waypoints, v.Obstruction);

        internal static string NextAction(View v) => NextAction(v, Advice(v));

        /// <summary>The next thing to do: to brake, once it is time to (#498), else the first thing ahead.</summary>
        private static string NextAction(View v, DrivingAdvice next)
        {
            var cue = v.Brake;
            if (cue.Call == BrakeCall.Now)
                return Tint("Brake now" + BrakeFor(v, cue), Against);
            if (v.Signal is SignalAhead signal && signal.Stop && signal.Meters < next.Meters && !(cue.Call == BrakeCall.Soon && cue.InMeters < signal.Meters))
                return Tint("Signal at stop in " + Km(signal.Meters), Against);
            // A switch to set comes first while it is the nearer.
            if (cue.Call == BrakeCall.Soon && (next.Action != DrivingAction.SetSwitch || cue.InMeters < next.Meters))
                return Tint("Brake in " + Km(cue.InMeters) + BrakeFor(v, cue), Train);
            return Describe(v, next);
        }

        /// <summary>The first train that moves on the line ahead, how far off and which way (#501).</summary>
        internal static string MovingText(MovingTrain other) => other.Coming
            ? Tint("Train coming, " + Km(other.Meters), Against)
            : Tint($"Train {Km(other.Meters)} ahead, {UnitFormat.SpeedText(other.Speed * 3.6, SpeedUs)}", Train);

        /// <summary>
        /// Where the train stalls on a climb, or needs sand not to (#499);
        /// null when it makes every climb read so far, as far as is known.
        /// </summary>
        internal static string HillText(View v) => HillText(v, v.Hill);

        private static string HillText(View v, HillCheck hill)
        {
            if (hill.Call == HillCall.Clear)
                return null;
            var ahead = hill.At - v.Nose;
            var stalls = hill.Call == HillCall.Stalls;
            return Tint((stalls ? "Stalls" : "Needs sand") + (ahead < 20 ? " here" : " in " + Km(ahead)), stalls ? Against : Train);
        }

        // That it does not make the climb, or the slowest it is held to there once its locos have been measured: before that only the rails' grip is known.
        private static string ClimbNote(View v, AheadWaypoint w)
        {
            if (w.Percent <= 0 || v.Train.Pull == null)
                return "";
            var over = w.Distance + w.Length + v.Train.Length;
            var hill = v.Hill.Before(over);
            if (hill.Call != HillCall.Clear && hill.At >= w.Distance && hill.At < over)
                return hill.Call == HillCall.Stalls ? " · stalls" : " · needs sand";
            if (!v.Train.Pull.Known || v.Run.StallsAt < over)
                return "";
            var slowest = v.Run.SlowestHeld(w.Distance, w.Distance + w.Length + v.Train.Length);
            return slowest.HasValue ? " · at " + UnitFormat.SpeedText(slowest.Value * 3.6, SpeedUs) : "";
        }

        private static string BrakeFor(View v, BrakeCue cue)
        {
            switch (cue.For)
            {
                case DrivingAction.Slow: return " for " + UnitFormat.LimitText(cue.Kmh, TabletUnits.Speed);
                case DrivingAction.Reverse: return " to reverse";
                case DrivingAction.Stop: return " for " + v.Goal.Name;
                case DrivingAction.StandingCars: return ": standing cars";
                default: return ": the track ends";
            }
        }

        private static string Describe(View v, DrivingAdvice next)
        {
            string action;
            switch (next.Action)
            {
                case DrivingAction.Reverse: action = "Reverse"; break;
                case DrivingAction.Stop: action = "Stop at " + v.Goal.Name; break;
                case DrivingAction.TrackEnd: action = "End of track"; break;
                case DrivingAction.Slow: action = $"Slow to {UnitFormat.LimitText(next.Kmh, TabletUnits.Speed)}"; break;
                case DrivingAction.StandingCars: action = "Standing cars"; break;
                case DrivingAction.SetSwitch:
                    var side = Side(v, next.Switch.Junction, next.Switch.Branch);
                    action = "Set " + SwitchName(v.Network, next.Switch) + (side == null ? "" : " " + side);
                    break;
                default:
                    return !v.Routed && v.Goal != null && !showAligned
                        ? AheadRoute.Note ?? "Finding route" : "Follow the line";
            }
            return action + " in " + Km(next.Meters);
        }

        internal static string Arrival(View v)
        {
            if (!v.Spare.HasValue)
                return v.Goal.Why;
            var spare = v.Spare.Value;
            return spare < 0 ? $"Short by {UnitFormat.Short(-spare, TabletUnits.Lengths)}" : $"{UnitFormat.Spare(spare, TabletUnits.Lengths)} spare";
        }

        // ---- The list ------------------------------------------------------

        private const int RowCount = 4;

        private static List<AheadWaypoint> RowsFor(View v) => AheadWaypoints.Shortlist(WithSignal(v), RowCount, w =>
            w.Kind == WaypointKind.Destination || w.Kind == WaypointKind.Reversal
            || (w.Kind == WaypointKind.Signal && v.Signal?.Stop == true)
            || (v.Routed && w.Kind == WaypointKind.Switch && !v.FullPath.Switches[w.SwitchIndex].Lined));

        // A signal changes while the rest stands, so it is not among what was picked with the view.
        private static List<AheadWaypoint> WithSignal(View v)
        {
            if (!v.Signal.HasValue)
                return v.Waypoints;
            var all = new List<AheadWaypoint>(v.Waypoints) { new AheadWaypoint(WaypointKind.Signal, v.Signal.Value.Meters + (v.Routed ? v.FullPath.RouteStart : v.Nose)) };
            all.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            return all;
        }

        private static void Rows(View v)
        {
            var path = v.Profile.Path;
            var nose = v.Routed ? v.FullPath.RouteStart : v.Nose;
            var shown = RowsFor(v);
            var count = shown.Count;
            Box(new Rect(16, 580, 1048, 48), TabletSkin.Well);
            Label(new Rect(28, 580, 82, 48), "NEXT", Heading22);
            var advice = Advice(v);
            Label(new Rect(112, 580, 548, 48), NextAction(v, advice), RowBold);
            // What is to the right is the nearest of what is on the line and a climb it does not make: a train that comes this way before all.
            var cars = v.Obstruction ?? double.PositiveInfinity;
            var climb = v.Hill.Before(v.Nose + cars);
            var hill = climb.Call != HillCall.Clear ? climb.At - v.Nose : double.PositiveInfinity;
            if (v.Moving is MovingTrain other && (other.Coming || (other.Meters <= cars && other.Meters <= hill)))
                Label(new Rect(664, 580, 388, 48), MovingText(other), RowRight);
            else if (climb.Call != HillCall.Clear)
                Label(new Rect(664, 580, 388, 48), HillText(v, climb), RowRight);
            else if (v.Obstruction.HasValue)
            {
                if (advice.Action != DrivingAction.StandingCars)
                    Label(new Rect(664, 580, 388, 48), Tint("Standing cars in " + Km(cars), Against), RowRight);
                else
                    Lamp(1010, 594, 20, Against);
            }
            for (var i = 0; i < count; i++)
            {
                var w = shown[i];
                var y = 632 + i * 53;
                Color lamp;
                string mark, title, note;
                switch (w.Kind)
                {
                    case WaypointKind.Switch:
                        var s = v.FullPath.Switches[w.SwitchIndex];
                        title = SwitchName(v.Network, s);
                        if (v.Routed)
                        {
                            lamp = s.Lined ? (Color)Through : Against;
                            mark = s.Lined ? "Y" : "!";
                            var side = Side(v, s.Junction, s.Branch);
                            note = s.Lined ? "Set for route" : s.RouteLeg == 0 ? "Set against route" : "After reversal";
                            if (side != null)
                                note += " · " + side;
                            break;
                        }
                        var off = Diverging(v.Network, s);
                        lamp = off ? (Color)Up : Through;
                        mark = "Y";
                        note = off ? "Set to diverge" : "Set straight through";
                        break;
                    case WaypointKind.Reversal:
                        lamp = Brass2;
                        mark = "R";
                        title = "Reverse";
                        note = "Whole train clear, then back";
                        break;
                    case WaypointKind.Destination:
                        lamp = Brass2;
                        mark = "■";
                        title = v.Goal.Name;
                        note = Arrival(v);
                        break;
                    case WaypointKind.LowerLimit:
                        lamp = (Color)BrassEdge;
                        mark = "▼";
                        title = $"Slow to {UnitFormat.LimitText(w.Kmh, TabletUnits.Speed)}";
                        note = "Speed limit";
                        break;
                    case WaypointKind.Grade:
                        lamp = w.Percent > 0 ? (Color)Up : Down;
                        mark = w.Percent > 0 ? "▲" : "▼";
                        title = (w.Percent > 0 ? "Climb " : "Descent ") + Percent(w.Percent) + " %";
                        note = $"{UnitFormat.Tens(w.Length, TabletUnits.Lengths)} long" + ClimbNote(v, w);
                        break;
                    case WaypointKind.Signal:
                        var stop = v.Signal?.Stop == true;
                        lamp = stop ? Against : (Color)Through;
                        mark = "S";
                        title = stop ? "Signal at stop" : "Signal";
                        note = stop ? "Do not pass" : "Not at stop";
                        break;
                    case WaypointKind.Yard:
                        lamp = Brass2;
                        mark = "■";
                        title = YardName(w.Yard);
                        note = "Yard";
                        break;
                    default:
                        lamp = (Color)Dimmed;
                        mark = "■";
                        title = "End of track";
                        note = "Stop here";
                        break;
                }
                Box(new Rect(16, y, 1048, 49), Card);
                Lamp(32, y + 7, 34, lamp);
                Label(new Rect(32, y + 7, 34, 34), mark, Mark20);
                Label(new Rect(80, y, 380, 49), title, RowBold);
                Label(new Rect(464, y, 300, 49), note, Row);
                Label(new Rect(770, y, 150, 49), Km(w.Distance - nose), RowRight);
                Label(new Rect(924, y, 126, 49), w.Distance > path.Length ? "…" : Clock(v.Run.SecondsTo(w.Distance)), RowTime);
            }
            if (count == 0)
                Label(new Rect(60, 640, 960, 60), "Nothing to note on the track ahead", Centered(SoftText));
        }

        // ---- The chart's words ------------------------------------------------

        /// <summary>Room for a switch's mark, and the farthest one is moved to find it (0.3 km at 5 km).</summary>
        private const double MarkGap = 40, MarkShift = 60;
        private const int MarkRadius = 19;

        private static float XOf(double distance, double start, double total) => (float)(Pad + (distance - start) / total * (ChartW - 2 * Pad));

        private static float HeightY(double height, double low, double scale) => (float)(ProfileBottom - 12 - (height - low) * scale);

        private static void HeightRange(View v, double start, double total, out double low, out double scale)
        {
            double min = double.MaxValue, max = double.MinValue;
            var from = Math.Max(0, start);
            var to = Math.Min(v.Profile.Path.Length, start + total);
            for (var d = from; d <= to; d += total / 200)
            {
                var h = v.Profile.HeightAt(d);
                min = Math.Min(min, h);
                max = Math.Max(max, h);
            }
            if (min > max)
                min = max = 0;
            // At least 10 m tall, so level track does not look like hills.
            var spread = Math.Max(10, max - min);
            low = (min + max - spread) / 2;
            scale = (ProfileBottom - 72) / spread;
        }

        private static void ChartWords(View v, double start, double total, double span, List<(AheadSwitch Switch, float X)> marks)
        {
            HeightRange(v, start, total, out var low, out var scale);
            var end = start + total;

            // The key.
            var x = ChartX + 10f;
            foreach (var (color, word, width) in new[] { ((Color)Up, "climb", 66f), ((Color)Down, "descent", 90f), ((Color)Level, "under 0.5 %", 128f) })
            {
                Fill(new Rect(x, ChartY + 11, 18, 12), color);
                Label(new Rect(x + 24, ChartY + 3, width, 28), word, Small21);
                x += 24 + width + 12;
            }

            // Grades, where there is room for them.
            var lastRight = -1000f;
            foreach (var g in v.Profile.Grades)
            {
                if (g.To <= v.Nose || g.From >= end || Math.Abs(g.Percent) < 0.5)
                    continue;
                var a = Math.Max(g.From, v.Nose);
                var b = Math.Min(g.To, end);
                var left = XOf(a, start, total);
                var right = XOf(b, start, total);
                if (right - left < 62)
                    continue;
                var mid = (left + right) / 2;
                if (mid - 42 < lastRight)
                    continue;
                lastRight = mid + 42;
                var top = Mathf.Min(HeightY(v.Profile.HeightAt(a), low, scale), HeightY(v.Profile.HeightAt(b), low, scale));
                Label(new Rect(ChartX + mid - 42, ChartY + top - 32, 84, 26), (g.Percent > 0 ? "▲ " : "▼ ") + Percent(g.Percent), Bold21);
            }

            // The train.
            var noseX = XOf(v.Nose, start, total);
            Label(new Rect(ChartX + Mathf.Max(34, noseX) - 34, ChartY + HeightY(v.Profile.HeightAt(v.Nose), low, scale) - 36, 68, 24), "TRAIN", TrainWord);

            // Limits, on the blocks wide enough.
            Label(new Rect(ChartX + Pad, ChartY + LimitTop - 26, 200, 24), SpeedUs ? "LIMIT mph" : "LIMIT km/h", Heading21);
            foreach (var r in v.Profile.Limits)
            {
                if (r.To <= start || r.From >= end)
                    continue;
                var left = XOf(Math.Max(r.From, start), start, total);
                var right = XOf(Math.Min(r.To, end), start, total);
                if (right - left >= 42)
                    Label(new Rect(ChartX + left, ChartY + LimitTop, right - left, LimitBottom - LimitTop), UnitFormat.Limit(r.Kmh, SpeedUs).ToString(), Limit23);
            }

            // The switches to mind by name, and the axis.
            Label(new Rect(ChartX + Pad, ChartY + LimitBottom + 4, 200, 24), "SWITCHES", Heading21);
            var nameRight = 150f;
            foreach (var (s, mark) in marks)
            {
                if (s.Distance >= end || (!v.Routed && s.Meeting != SwitchMeeting.Facing) || !Flagged(v, s))
                    continue;
                var at = Mathf.Min(mark, ChartW - 66);
                if (at - 62 < nameRight)
                    continue;
                nameRight = at + 62;
                Label(new Rect(ChartX + at - 62, ChartY + LimitBottom + 4, 124, 24), SwitchName(v.Network, s), Bold21);
            }
            ProfileWords(v, start, total, low, scale);
            var tick = UnitFormat.TickMeters(range, LengthsUs);
            for (var k = 0; k * tick <= span + 1; k++)
            {
                var at = XOf(v.Nose + k * tick, start, total);
                var text = UnitFormat.TickLabel(k, range, LengthsUs);
                Label(new Rect(ChartX + Mathf.Clamp(at, 40, ChartW - 40) - 40, ChartY + TickBottom, 80, 22), text, Centered(Small21));
            }
        }

        /// <summary>Keep stop labels and elevations clear of the vertical lines (#309).</summary>
        private static void ProfileWords(View v, double start, double total, double low, double scale)
        {
            var path = v.Profile.Path;
            var stops = new List<(float X, string Text)>();
            foreach (var stop in path.Stops)
                if (stop.Distance > v.Nose && stop.Distance < start + total)
                    stops.Add((XOf(stop.Distance, start, total), stop.Kind == AheadStopKind.Reversal ? "REVERSE" : "ARRIVE"));
            if (path.End == AheadEnd.DeadEnd && path.Length < start + total)
                stops.Add((XOf(path.Length, start, total), "END"));

            var taken = new List<Rect>();
            foreach (var (at, text) in stops)
            {
                // Prefer the right or left of this line. Near a chart edge, stack the
                // labels beside the whole cluster if neither side of one line fits.
                var width = text == "END" ? 60 : 104;
                var left = at - 8 - width;
                var right = at + 8;
                for (var i = 0; i < stops.Count; i++)
                {
                    var before = stops[stops.Count - 1 - i].X;
                    var after = stops[i].X;
                    if (before < at && before >= left - 2)
                        left = before - 8 - width;
                    if (after > at && after <= right + width + 2)
                        right = after + 8;
                }
                var preferRight = right - at <= at - (left + width);
                for (var n = 0; n < 8; n++)
                {
                    var x = (n % 2 == 0) == preferRight ? right : left;
                    var r = new Rect(x, ProfileBottom - 34 - n / 2 * 26, width, 24);
                    if (x < 4 || r.xMax > ChartW - 4 || taken.Exists(o => o.Overlaps(r)))
                        continue;
                    taken.Add(r);
                    Label(new Rect(ChartX + r.x, ChartY + r.y, width, 24), text, Small21);
                    break;
                }
            }

            foreach (var m in Rules(low, low + (ProfileBottom - 72) / scale))
            {
                var r = new Rect(ChartW - 96, HeightY(m, low, scale) - 26, 88, 24);
                for (var i = stops.Count - 1; i >= 0; i--)
                    if (stops[i].X >= r.x - 2 && stops[i].X <= r.xMax + 2)
                        r.x = stops[i].X - 8 - r.width;
                if (r.x >= 4 && !taken.Exists(o => o.Overlaps(r)))
                    Label(new Rect(ChartX + r.x, ChartY + r.y, r.width, r.height), UnitFormat.Elevation(m, LengthsUs), HeightWord);
            }
        }

        /// <summary>Use the same positions for each switch icon and its name.</summary>
        private static List<(AheadSwitch Switch, float X)> SwitchMarks(View v, double start, double total)
        {
            var shown = new List<AheadSwitch>();
            var at = new List<double>();
            foreach (var s in v.Profile.Path.Switches)
            {
                var x = XOf(s.Distance, start, total);
                if (s.Distance <= v.Nose || x < Pad || x >= ChartW - Pad)
                    continue;
                shown.Add(s);
                at.Add(x);
            }
            var last = ChartW - MarkRadius - 1;
            if (v.Profile.Path.End == AheadEnd.DeadEnd)
                last = Mathf.Min(last, (int)XOf(v.Profile.Path.Length, start, total) - MarkRadius - 2);
            var placed = GlyphRow.Spread(at.ToArray(), MarkGap, MarkShift, MarkRadius, Math.Max(MarkRadius, last));
            var marks = new List<(AheadSwitch, float)>(shown.Count);
            for (var i = 0; i < placed.Length; i++)
                marks.Add((shown[i], (float)placed[i]));
            return marks;
        }

        private static IEnumerable<double> Rules(double low, double high) => UnitFormat.Rules(low, high, LengthsUs);

        // ---- The picture ------------------------------------------------------

        private static int Fingerprint(View v, double start)
        {
            unchecked
            {
                var h = 17;
                h = h * 31 + range;
#if IMPERIAL_UNITS
                h = h * 31 + units.GetHashCode();
#endif
                h = h * 31 + v.Train.Rear.Track;
                h = h * 31 + (int)Math.Round(v.Train.Rear.Offset);
                h = h * 31 + (int)v.Train.Toward;
                h = h * 31 + (int)Math.Round(v.Train.Length);
                h = h * 31 + v.Network.Shapes.PostedChanges;
                h = h * 31 + (int)Math.Round(v.Profile.Path.Length);
                h = h * 31 + (v.Routed ? 1 : 0);
                h = h * 31 + (int)Math.Round(v.Nose);
                foreach (var s in v.Profile.Path.Switches)
                {
                    h = h * 31 + s.Junction * 3 + s.Branch + (int)s.Meeting * 7 + (s.Lined ? 0 : 11);
                    h = h * 31 + v.Network.Junctions[s.Junction].selectedBranch;
                }
                return h;
            }
        }

        private static void Paint(View v, double start, double total, List<(AheadSwitch Switch, float X)> marks)
        {
            if (texture == null)
            {
                texture = new Texture2D(ChartW, ChartH, TextureFormat.RGBA32, false)
                {
                    name = "CommsTablet_TrackAhead",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                };
                pixels = new Color32[ChartW * ChartH];
                painted = 0;
            }
            var print = Fingerprint(v, start);
            if (print == painted && painted != 0)
                return;
            painted = print;
            Array.Clear(pixels, 0, pixels.Length);
            HeightRange(v, start, total, out var low, out var scale);
            var profile = v.Profile;
            var length = profile.Path.Length;
            var inner = ChartW - 2 * Pad;

            foreach (var m in Rules(low, low + (ProfileBottom - 72) / scale))
                Span(0, ChartW - 1, (int)HeightY(m, low, scale), Rule);

            var lineY = new int[ChartW];
            for (var x = 0; x < ChartW; x++)
            {
                lineY[x] = -1;
                var d = start + (x - Pad) / (double)inner * total;
                if (x < Pad || x >= ChartW - Pad || d < 0 || d > length)
                    continue;
                var y = Mathf.Clamp((int)HeightY(profile.HeightAt(d), low, scale), 0, ProfileBottom - 1);
                lineY[x] = y;
                var grade = profile.GradeAt(d);
                var flat = Math.Abs(grade) < 0.5;
                var color = flat ? Level : grade > 0 ? Up : Down;
                var fill = Dim(color, Math.Abs(grade) >= 2 ? 0.5f : 0.24f);
                Column(x, y, ProfileBottom - 1, fill);
                Column(x, y - 1, y + 1, color);

                var kmh = profile.KmhAt(d);
                var low50 = kmh <= 50;
                Column(x, LimitTop, LimitBottom - 1, low50 ? LimitLow : LimitOff);
                if (low50)
                {
                    Put(x, LimitTop, BrassEdge);
                    Put(x, LimitBottom - 1, BrassEdge);
                }
                Column(x, SwitchLine - 1, SwitchLine + 1, Rule);
            }

            // A gap where one limit gives way to the next.
            foreach (var r in profile.Limits)
            {
                var x = (int)XOf(r.From, start, total);
                if (x >= Pad && x < ChartW - Pad)
                    Column(x, LimitTop, LimitBottom - 1, Clear);
            }

            // Yards along the switch line.
            foreach (var leg in profile.Path.Legs)
            {
                if (v.Network.Shapes[leg.Track].Yard == null || leg.End <= v.Nose)
                    continue;
                var a = Mathf.Max(Pad, (int)XOf(Math.Max(leg.Start, v.Nose), start, total));
                var b = Mathf.Min(ChartW - Pad - 1, (int)XOf(leg.End, start, total));
                for (var x = a; x <= b; x++)
                    Column(x, SwitchLine - 5, SwitchLine + 5, BrassEdge);
            }

            // The train on the line, dark-edged so it stands off the profile.
            var tail = Mathf.Max(Pad, (int)XOf(v.Nose - v.Train.Length, start, total));
            var nose = Mathf.Min(ChartW - Pad - 1, (int)XOf(v.Nose, start, total));
            for (var x = tail; x <= nose; x++)
            {
                if (lineY[x] < 0)
                    continue;
                Column(x, lineY[x] - 7, lineY[x] + 7, Dark);
            }
            for (var x = tail; x <= nose; x++)
            {
                if (lineY[x] >= 0)
                    Column(x, lineY[x] - 4, lineY[x] + 4, Train);
            }

            // The lines first, so no switch is under one; a reversal's ends above the switches (#309).
            if (profile.Path.End == AheadEnd.DeadEnd && length < start + total)
            {
                var x = (int)XOf(length, start, total);
                for (var w = 0; w < 3; w++)
                    Column(x + w, 32, SwitchLine + 12, BrassEdge);
            }

            foreach (var stop in profile.Path.Stops)
            {
                var x = (int)XOf(stop.Distance, start, total);
                if (stop.Distance <= v.Nose || x < Pad || x >= ChartW - Pad)
                    continue;
                for (var w = 0; w < 3; w++)
                    Column(x + w, 32, LimitBottom + 3, stop.Kind == AheadStopKind.Reversal ? Train : BrassEdge);
            }

            // Diamonds face the points, squares trail them. Color describes the
            // route and the arrow shows the live branch seen from the stem.
            for (var i = 0; i < marks.Count; i++)
            {
                var (s, place) = marks[i];
                var x = Mathf.RoundToInt(place);
                // When a dense yard needs tighter spacing, fit the icon and its arrow between its neighbors.
                var radius = MarkRadius;
                if (i > 0)
                    radius = Math.Min(radius, (x - Mathf.RoundToInt(marks[i - 1].X) - 1) / 2);
                if (i + 1 < marks.Count)
                    radius = Math.Min(radius, (Mathf.RoundToInt(marks[i + 1].X) - x - 1) / 2);
                var facing = s.Meeting == SwitchMeeting.Facing;
                var off = v.Routed ? !s.Lined : facing ? Diverging(v.Network, s) : s.Meeting == SwitchMeeting.TrailingAgainst;
                var color = off ? (v.Routed ? Against : Up) : facing ? Through : Dimmed;
                if (facing)
                {
                    Diamond(x, SwitchLine, radius, Dark);
                    Diamond(x, SwitchLine, Math.Max(0, radius - (radius < 14 ? 1 : 2)), color);
                }
                else
                {
                    var half = Math.Min(13, radius);
                    for (var dx = -half; dx <= half; dx++)
                        Column(x + dx, SwitchLine - half, SwitchLine + half, color);
                }
                Arrow(x, SwitchLine, Side(v, s.Junction, v.Network.Junctions[s.Junction].selectedBranch), Math.Min(9, radius / 2));
            }

            var step = UnitFormat.TickMeters(range, LengthsUs);
            for (var k = 0; k * step <= UnitFormat.RangeMeters(range, LengthsUs) + 1; k++)
            {
                var x = (int)XOf(v.Nose + k * step, start, total);
                if (x >= 0 && x < ChartW)
                    Column(x, TickTop, TickBottom, Dimmed);
            }

            texture.SetPixels32(pixels);
            texture.Apply(false);
            textureVersion++;
        }

        private static Color32 Dim(Color32 c, float alpha) => new Color32(c.r, c.g, c.b, (byte)(alpha * 255));

        private static void Put(int x, int y, Color32 c)
        {
            if (x >= 0 && x < ChartW && y >= 0 && y < ChartH)
                pixels[(ChartH - 1 - y) * ChartW + x] = c;
        }

        private static void Column(int x, int top, int bottom, Color32 c)
        {
            for (var y = top; y <= bottom; y++)
                Put(x, y, c);
        }

        private static void Span(int left, int right, int y, Color32 c)
        {
            for (var x = left; x <= right; x++)
                Put(x, y, c);
        }

        private static void Diamond(int cx, int cy, int r, Color32 c)
        {
            for (var dy = -r; dy <= r; dy++)
                Span(cx - (r - Math.Abs(dy)), cx + (r - Math.Abs(dy)), cy + dy, c);
        }

        // Always show the live lie from the stem. The route's requested side
        // belongs in the instruction, since it may differ from the arrow.
        internal static string Side(View v, int junction, int branch)
        {
            var sides = SwitchGeometry.Of(v.Network, junction).Sides;
            return branch >= 0 && branch < sides.Length ? sides[branch] : null;
        }

        private static void Arrow(int x, int y, string side, int size)
        {
            if (side == null || size < 2)
                return;
            var dx = side == "left" ? -1 : side == "right" ? 1 : 0;
            var dy = dx == 0 ? -1 : 0;
            for (var along = -size; along <= size; along++)
            {
                var width = along < Math.Max(1, size / 4) ? size / 4 : size - along;
                for (var across = -width; across <= width; across++)
                    Put(x + dx * along - dy * across, y + dy * along + dx * across, Dark);
            }
        }

#if !PUBLIC_RELEASE
        // ---- For the self-test ----

        internal static View ShownForTest => view;

        internal static View ReadForTest() => Read();

        /// <summary>The span shown in kilometers, metric (2, 5, 10).</summary>
        internal static int RangeForTest => new[] { 2, 5, 10 }[range];

        internal static List<AheadWaypoint> RowsForTest(View v) => RowsFor(v);

        internal static bool ShowAlignedForTest
        {
            get => showAligned;
            set => showAligned = value;
        }

        internal static Texture2D TextureForTest => texture;

        internal static string SwitchNameForTest(View v, AheadSwitch s) => SwitchName(v.Network, s);

        internal static bool DivergingForTest(View v, AheadSwitch s) => Diverging(v.Network, s);

        internal static readonly Vector2 TurnPlateForTest = new Vector2(696, 112);

        internal static readonly Vector2 ClearPlateForTest = new Vector2(1008, 44);

        internal static readonly Vector2 SetDestinationPlateForTest = new Vector2(924, 44);

        /// <summary>AS SET while a route is shown, TURN otherwise: the same plate.</summary>
        internal static readonly Vector2 AsSetPlateForTest = TurnPlateForTest;

        internal static readonly Vector2 RoutePlateForTest = new Vector2(576, 112);

        /// <summary>Where SET SWITCHES was drawn on the last pass; zero when it was not.</summary>
        internal static Rect SetSwitchesForTest => setSwitchesDrawn;

        internal static List<AheadSwitch> SwitchesToSetForTest(View v) => v.Switches.ToSet;

        internal static int CountAgainstForTest(View v) => v.Switches.Count;

        /// <summary>SET SWITCHES's line, cleared so the next press is read alone.</summary>
        internal static string NoticeForTest
        {
            get => notice;
            set
            {
                notice = value;
                noticeUntil = 0f;
            }
        }

        internal static Vector2 RangePlateForTest(int index) => new Vector2(842 + index * 90, 112);
#endif
    }
}
