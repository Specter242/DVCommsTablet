using System;
using CommsTablet.Core.Spot;
using CommsTablet.Tablet;
using UnityEngine;
using static CommsTablet.Tablet.TabletSkin;

namespace CommsTablet.Status
{
 internal static class TabletSpot
    {
        private const float Left = 12, Width = 1056;
        private const float CoupleTop = 248, CoupleHeight = 252, SpotTop = 508, SpotHeight = 260;
        /// <summary>Within this many car lengths a closed coupler turns red and takes the status line (#199).</summary>
        private const double ClosedNearCars = 2;

        private static readonly Color Rail = Hex("4a4138"), TrackOn = Hex("2c4a2a"), TrackEdge = Hex("5c9a52"), Loose = Hex("7a7062"), Other = Hex("6a6258"), Tick = Hex("8a7f6c");
        private static readonly Color Alarm = Hex("ff7b5c");

        private static Look heading21, call52, line27, small20, tickText;
        private static Look Heading21 => heading21 ?? (heading21 = Section.Sized(21, 16));
        private static Look Call52 => call52 ?? (call52 = Big.Sized(52, 30));
        private static Look Line27 => line27 ?? (line27 = Small.Sized(27, 18).With(TextAnchor.MiddleRight));
        private static Look Small20 => small20 ?? (small20 = SoftText.Sized(20, 14));
        private static Look TickText => tickText ?? (tickText = SoftText.Sized(18, 12).With(TextAnchor.MiddleCenter));

        private static SpotView shown;

#if !PUBLIC_RELEASE
        internal static SpotView ShownForTest => shown;
        internal static Rect CoupleCardForTest => new Rect(Left, CoupleTop, Width, CoupleHeight);
        internal static Rect SpotCardForTest => new Rect(Left, SpotTop, Width, SpotHeight);
#endif

        internal static void Forget()
        {
            shown = null;
            SpotReader.Forget();
        }

        internal static void Draw(TrainView v)
        {
            shown = SpotReader.Read(v);
            if (shown.Why != null)
            {
                Label(new Rect(60, 400, 960, 80), shown.Why, Centered(SoftText));
                return;
            }
            Couple(v, shown);
            Spot(v, shown);
        }

        /// <summary>The status strip's line for the SPOT tab, or null to leave the train's own.</summary>
        internal static string StatusLine()
        {
            var s = shown;
            if (s == null || s.Why != null)
                return null;
            var closed = ClosedWords(s);
            if (closed != null && s.Gap / CarLengths.Meters < ClosedNearCars)
                return closed;
            // A switch the train fouls, unless a car is close (#202).
            var sw = SwitchLine(s);
            if (sw != null && (double.IsNaN(s.Gap) || s.Gap / CarLengths.Meters >= ClosedNearCars))
                return sw;
            if (s.Goal != null && s.Lined)
                return s.Goal.Waybill ? $"Spotted at {s.Goal.Name}: every car billed there is on its spot"
                    : $"Lined up on {s.Goal.Name}: every one of the job's cars is on the track";
            if (!double.IsNaN(s.Gap))
                return $"{CarLengths.Call(s.Gap, "Together")} to {Id(s.Target)}";
            return null;
        }

        // ---- COUPLE -----------------------------------------------------------

        private static void Couple(TrainView v, SpotView s)
        {
            var card = new Rect(Left, CoupleTop, Width, CoupleHeight);
            Box(card, Card);
            var end = EndName(v, s.CoupleFromFirst);
            string motion;
            if (s.Closing > 0.3)
                motion = $"moving toward {end}  " + Tint(Core.Units.UnitFormat.SpeedText(s.Closing * 3.6, TabletUnits.Speed), BandColor(CoupleSpeeds.Band(s.Closing, s.Latch)));
            else if (s.Closing < -0.3)
                motion = $"moving away from {end}";
            else
                motion = "standing";
            Label(new Rect(card.x + 16, card.y + 6, 700, 30), $"COUPLE   {Tint("·   from " + end + ", " + motion, Soft)}", Heading21);

            string call, line, warn = null;
            if (!double.IsNaN(s.Gap))
            {
                call = CarLengths.Call(s.Gap, "Together");
                line = $"to <b>{Id(s.Target)}</b>" + Tint(s.TargetCutCount > 1 ? $"  ·  a cut of {s.TargetCutCount}" : "  ·  a lone car", Soft);
                if (s.TargetJob != null)
                    line += Tint("  ·  job ", Soft) + s.TargetJob;
                warn = CoupleSpeeds.Words(CoupleSpeeds.Warn(s.Closing, s.Gap / CarLengths.Meters, s.Latch));
                // A closed coupler (ZCouplers, auto-coupling off): amber, red within two cars.
                var closed = ClosedWords(s);
                if (closed != null)
                {
                    var near = s.Gap / CarLengths.Meters < ClosedNearCars;
                    Label(new Rect(card.x + 600, card.y + 6, card.width - 616, 30), $"<b>{closed}</b>",
                        Heading21.With(TextAnchor.MiddleRight).Tinted(near ? Alarm : Brass2));
                }
            }
            else if (!double.IsNaN(s.Buffer))
            {
                call = CarLengths.Call(s.Buffer, "At the end");
                line = "to the end of the track, no car before it";
            }
            else
            {
                call = "—";
                line = $"No car within {SpotReader.Reach / CarLengths.Meters:F0} cars on the switches as they lie";
            }
            Label(new Rect(card.x + 16, card.y + 36, 400, 64), call, Call52.Tinted(warn != null ? Alarm : Cream));
            Label(new Rect(card.x + 420, card.y + 36, card.width - 436, 34), line, Line27);
            if (warn != null)
                Label(new Rect(card.x + 420, card.y + 68, card.width - 436, 30), $"<b>{warn}</b>", Line27.Tinted(Alarm));

            CoupleDrawing(v, s, new Rect(card.x + 16, card.y + 104, card.width - 32, card.height - 112));
        }

        /// <summary>
        /// The train's end, the gap, the cut ahead; a ruler of car lengths
        /// counted back from its coupler, quarters in the last. The scale
        /// tightens as the gap closes. Laid out with the gap at the right, and
        /// mirrored when it is measured from the first end, which the CARS tab
        /// draws at the left.
        /// </summary>
        private static void CoupleDrawing(TrainView v, SpotView s, Rect r)
        {
            Mirror(r, s.CoupleFromFirst);
            var rail = r.y + 98;
            var cl = CarLengths.Meters;
            var ahead = !double.IsNaN(s.Gap) ? s.Gap : !double.IsNaN(s.Buffer) ? s.Buffer : SpotReader.Reach;
            var window = Math.Max(2.5 * cl, Math.Min(SpotReader.Reach + cl, ahead + 1.6 * cl));
            var x0 = r.x + 230f;
            var scale = (float)((r.xMax - x0) / window);
            DFill(new Rect(r.x, rail, r.width, 3), Rail);

            // Our end: the end car and the next, back from the coupler, cut at the card's edge.
            var right = x0;
            var shownCars = 0;
            foreach (var car in new[] { s.EndCar, s.NextCar })
            {
                if (car == null || right <= r.x)
                    break;
                var w = car.InterCouplerDistance * scale;
                var leftEdge = Math.Max(r.x, right - w);
                var at = v.Cars.IndexOf(car);
                DRound(new Rect(leftEdge + 2, rail - 30, right - leftEdge - 4, 26), at >= 0 ? TabletTrainStatus.BodyColor(v, at) : Loose);
                right -= w;
                shownCars++;
            }
            DLabel(new Rect(r.x, rail + 8, x0 - r.x - 8, 26), "your train", Small20Right);

            if (double.IsNaN(s.Gap))
            {
                if (!double.IsNaN(s.Buffer))
                {
                    var bx = x0 + (float)s.Buffer * scale;
                    DFill(new Rect(bx, rail - 36, 8, 42), Alarm);
                    Ruler(x0, bx, scale, rail);
                }
                return;
            }

            var xt = x0 + (float)s.Gap * scale;
            Ruler(x0, xt, scale, rail);
            // The cut ahead, from the coupler the gap ends at outward.
            var x = xt;
            var color = s.TargetJob != null ? Brass2 : Other;
            for (var i = 0; i < s.TargetCut.Count && x < r.xMax; i++)
            {
                var w = s.TargetCut[i].InterCouplerDistance * scale;
                var rightEdge = Math.Min(r.xMax, x + w);
                DRound(new Rect(x + 2, rail - 30, rightEdge - x - 4, 26), color);
                x += w;
            }
            DLabel(new Rect(xt, rail + 8, Math.Max(120, r.xMax - xt), 26), Id(s.Target), Small20);
            // A closed coupler at its end of the gap.
            if (s.NeedsOpen && (s.OursClosed || s.TheirsClosed))
            {
                var tone = s.Gap / CarLengths.Meters < ClosedNearCars ? Alarm : Brass2;
                if (s.OursClosed)
                    DLamp(x0 - 8, rail - 24, 14, tone);
                if (s.TheirsClosed)
                    DLamp(xt - 6, rail - 24, 14, tone);
            }
            // The gap itself, the dashes the call counts down.
            if (xt - x0 > 6)
                for (var dx = x0 + 2; dx < xt - 2; dx += 14)
                    DFill(new Rect(dx, rail - 18, Math.Min(8, xt - 2 - dx), 3), Brass2);
        }

        /// <summary>Ticks every car length back from <paramref name="to"/>, numbered, and quarters in the last car.</summary>
        private static void Ruler(float from, float to, float scale, float rail)
        {
            var step = (float)CarLengths.Meters * scale;
            if (step <= 0)
                return;
            var k = 1;
            for (var x = to - step; x >= from - 1 && k <= 40; x -= step, k++)
            {
                DFill(new Rect(x - 1, rail - 56, 2, 52), Tick);
                if (step >= 26 || k % 5 == 0)
                    DLabel(new Rect(x - 20, rail - 84, 40, 26), k.ToString(), TickText);
            }
            if (step >= 40)
                for (var q = 1; q <= 3; q++)
                {
                    var x = to - step * q / 4f;
                    if (x >= from)
                        DFill(new Rect(x - 1, rail - 40, 2, 20), Tick);
                }
        }

        // ---- SPOT -------------------------------------------------------------

        private static void Spot(TrainView v, SpotView s)
        {
            var card = new Rect(Left, SpotTop, Width, SpotHeight);
            Box(card, Card);
            var g = s.Goal;
            if (g == null)
            {
                Label(new Rect(card.x + 16, card.y + 6, 700, 30), "SPOT", Heading21);
                Label(new Rect(card.x + 16, card.y + 36, card.width - 32, 64),
                    "Not on a yard or industry track, and none within 20 cars ahead.\nA job's or waybill's track, or one picked on the map, shows here too.", Centered(SoftText));
                // The train alone, for its switches (#202).
                if (s.Switches.Count > 0)
                    SpotDrawing(v, s, new Rect(card.x + 16, card.y + 104, card.width - 32, card.height - 112));
                return;
            }
            var heading = g.Waybill ? $"SPOT   {Tint("·   billed to", Soft)}  <b>{g.Name}</b>  {Tint(g.Why, Soft)}"
                : $"SPOT   {Tint("·   " + g.Why + ":", Soft)}  <b>{g.Name}</b>";
            if (s.Reached)
                heading += Tint($"   ·   {CarLengths.Call(s.Line.Length, "—")} long", Soft);
            if (g.JobId != null)
                heading += Tint("   ·   job ", Soft) + g.JobId;
            Label(new Rect(card.x + 16, card.y + 6, card.width - 32, 30), heading, Heading21);

            if (!s.Marks)
            {
                // No job here: where the train stands on the track, the room to each end.
                Place(v, s, card);
                SpotDrawing(v, s, new Rect(card.x + 16, card.y + 104, card.width - 32, card.height - 112));
                return;
            }
            string big = s.Lined ? (g.Waybill ? "SPOTTED" : "LINED UP") : $"{s.On} of {s.Total} on";
            Label(new Rect(card.x + 16, card.y + 36, 400, 64), big, Call52.Tinted(s.Lined ? Ok : Cream));
            Label(new Rect(card.x + 420, card.y + 36, card.width - 436, 34), Instruction(v, s), Line27);
            // Under it the room left, and any of the job's cars not in this train.
            var under = RoomLeft(s);
            if (s.Elsewhere > 0)
            {
                var missing = Tint($"{s.Elsewhere} of the job's cars not in this train", Brass2);
                under = under != null ? under + Tint("  ·  ", Dim) + missing : missing;
            }
            if (under != null)
                Label(new Rect(card.x + 420, card.y + 68, card.width - 436, 30), under, Line27);

            SpotDrawing(v, s, new Rect(card.x + 16, card.y + 104, card.width - 32, card.height - 112));
        }

 private static void Place(TrainView v, SpotView s, Rect card)
        {
            if (!s.Reached)
            {
                Label(new Rect(card.x + 16, card.y + 36, card.width - 32, 64), "The train runs across the track", Line27.With(TextAnchor.MiddleLeft));
                return;
            }
            var end = EndName(v, s.SpotFromFirst);
            var other = EndName(v, !s.SpotFromFirst);
            Label(new Rect(card.x + 16, card.y + 36, 400, 64), CarLengths.Call(Math.Max(0, s.Ahead), "None"), Call52.Tinted(s.Ahead < CarLengths.Meters ? Brass2 : Cream));
            Label(new Rect(card.x + 420, card.y + 36, card.width - 436, 34),
                $"{(s.Line.Buffer ? "to the buffer" : "to the end of the track")} from {end}", Line27);
            string behind;
            if (s.Behind >= 0)
                behind = Tint(s.EntryBuffer ? $"{CarLengths.Call(s.Behind, "none")} from the buffer behind {other}" : $"{CarLengths.Call(s.Behind, "none")} clear of the switch behind {other}", Soft);
            else
                behind = Tint($"{CarLengths.Call(-s.Behind, "under ¼ car")} of {other} still off the track", Brass2);
            var line = behind;
            if (s.Aside != null)
                line += Tint("  ·  ", Dim) + Tint($"{s.Aside} is not ahead", Soft);
            Label(new Rect(card.x + 420, card.y + 68, card.width - 436, 30), line, Line27);
        }

        /// <summary>What the train has still to do: how far more, or too far; or that the track is not on its way.</summary>
        private static string Instruction(TrainView v, SpotView s)
        {
            if (!s.Reached)
                return "Not ahead of either end on the switches as they lie";
            var end = EndName(v, s.SpotFromFirst);
            if (s.Goal.Waybill)
            {
                if (s.Lined)
                    return "All on";
                if (s.More > 0 && s.More > s.Room)
                    return $"The spot is too short for all {s.Total} at once";
            }
            if (s.More > 0 && CarLengths.Rounded(s.More) > 0)
                return $"<b>{CarLengths.Call(s.More, "—")}</b> more toward {end}";
            if (s.Room < 0 && CarLengths.Rounded(s.Room) > 0)
                return $"<b>{CarLengths.Call(-s.Room, "—")}</b> too far: back away from {end}";
            return "All on";
        }

        /// <summary>The room left ahead: to the buffer, or until the first of the job's cars would leave the track; null when not reached.</summary>
        private static string RoomLeft(SpotView s)
        {
            if (!s.Reached || double.IsNaN(s.Room) || s.Room < 0)
                return null;
            var room = CarLengths.Call(s.Room, "none");
            if (s.Goal.Waybill)
                return Tint($"room {room} before a car leaves the spot", Soft);
            return Tint(s.Line.Buffer ? $"room {room} to the buffer" : $"room {room} before a car leaves the track", Soft);
        }

        /// <summary>
        /// The track to scale along the way from the measured end (ahead to the
        /// right, mirrored when that is the first end): its switch, its band, its buffer; the train over it, the
        /// job's cars in their colors, each bogie green on the track, red off.
        /// </summary>
        private static void SpotDrawing(TrainView v, SpotView s, Rect r)
        {
            Mirror(r, s.SpotFromFirst);
            var rail = r.y + 92;
            var cl = CarLengths.Meters;
            var low = -s.TrainLength - 0.5 * cl;
            var high = 0.5 * cl;
            var clippedAhead = false;
            if (s.Reached)
            {
                low = Math.Min(low, s.Line.Entry - 0.5 * cl);
                // A long track is drawn as far as the train needs and a little more.
                var wanted = Math.Max(0, s.Line.Entry) + s.TrainLength + 3 * cl;
                high = Math.Max(high, Math.Min(s.Line.Exit, wanted) + 0.5 * cl);
                clippedAhead = s.Line.Exit > wanted;
                // A buffer close past a waybill's spot is drawn too.
                if (!double.IsNaN(s.Stop) && s.Stop < s.Line.Exit + 2 * cl)
                    high = Math.Max(high, s.Stop + 0.5 * cl);
            }
            // The switches the train fouls, and those within a few cars of it (#202).
            foreach (var sw in s.Switches)
            {
                if (sw.Call.State == ClearState.Fouling || (sw.Hi > low - 3 * cl && sw.Lo < high + 3 * cl))
                {
                    low = Math.Min(low, Math.Max(sw.Lo, -s.TrainLength - 6 * cl) - 0.5 * cl);
                    high = Math.Max(high, Math.Min(sw.Hi, 6 * cl) + 0.5 * cl);
                }
            }
            var scale = (float)(r.width / (high - low));
            Func<double, float> X = d => r.x + (float)((d - low) * scale);

            DFill(new Rect(r.x, rail, r.width, 3), Rail);
            if (s.Reached)
            {
                var a = Math.Max(r.x, X(s.Line.Entry));
                var b = Math.Min(r.xMax, X(s.Line.Exit));
                DFill(new Rect(a, rail - 8, b - a, 19), TrackOn);
                DFill(new Rect(a, rail - 8, b - a, 2), TrackEdge);
                DFill(new Rect(a, rail + 9, b - a, 2), TrackEdge);
                if (X(s.Line.Entry) >= r.x)
                {
                    // A waybill's spot starts part way along its track, at no switch.
                    if (s.Goal.Waybill)
                    {
                    }
                    else if (s.EntryBuffer)
                    {
                        DFill(new Rect(a - 2, rail - 34, 8, 46), Alarm);
                        DLabel(new Rect(a - 60, rail + 14, 120, 24), "buffer", TickText);
                    }
                    else
                    {
                        DLamp(a - 6, rail - 5, 12, Tick);
                        // A switch drawn with its clearance says so itself.
                        var drawn = false;
                        foreach (var sw in s.Switches)
                            drawn |= Math.Abs(X(sw.Points) - a) < 40;
                        if (!drawn)
                            DLabel(new Rect(a - 60, rail + 14, 120, 24), "switch", TickText);
                    }
                }
                if (!clippedAhead && s.Line.Buffer)
                {
                    DFill(new Rect(b - 6, rail - 34, 8, 46), Alarm);
                    DLabel(new Rect(b - 110, rail + 14, 110, 24), "buffer", Small20Right);
                }
                else if (clippedAhead)
                    DLabel(new Rect(b - 160, rail + 14, 160, 24), Arrow("the track runs on"), Small20Right);
                DLabel(new Rect((a + b) * 0.5f - 200, rail + 34, 400, 26), s.Goal.Name, TickText);
            }

            // The waybill spots on a plain track, and the end of the line past a waybill's own (#298).
            foreach (var (zone, code) in s.Zones)
            {
                var a = Math.Max(r.x, X(zone.Lo));
                var b = Math.Min(r.xMax, X(zone.Hi));
                if (b <= a)
                    continue;
                Fill(new Rect(a, rail + 12, b - a, 4), Brass2);
                Label(new Rect((a + b) * 0.5f - 100, rail + 16, 200, 24), code, TickText.Tinted(Brass2));
            }
            if (!double.IsNaN(s.Stop) && X(s.Stop) <= r.xMax)
            {
                Fill(new Rect(X(s.Stop) - 6, rail - 34, 8, 46), Alarm);
                Label(new Rect(X(s.Stop) - 110, rail + 14, 110, 24), "buffer", Small20.With(TextAnchor.MiddleRight));
            }

            foreach (var car in s.Cars)
            {
                var a = X(-car.Far);
                var b = X(-car.Near);
                if (b < r.x || a > r.xMax)
                    continue;
                a = Math.Max(r.x, a);
                b = Math.Min(r.xMax, b);
                var color = car.Job ? TabletTrainStatus.BodyColor(v, car.At) : v.Facts[car.At].Loco ? TabletTrainStatus.BodyColor(v, car.At) : Other;
                DRound(new Rect(a + 1.5f, rail - 34, Math.Max(2, b - a - 3), 24), color);
                Bogie(X(-car.NearBogie), rail, car.Job, car.NearOn, r);
                Bogie(X(-car.FarBogie), rail, car.Job, car.FarOn, r);
            }
            SwitchMarks(s, r, rail, X);
            // Which way "more" is: toward the measured end, at the right.
            DLabel(new Rect(r.x, r.y - 2, r.width, 24), Arrow(EndName(v, s.SpotFromFirst)), Small20Right);
        }

        /// <summary>
        /// Each switch on the drawing (#202): its points, its fouling zone along
        /// the train's leg to the clearance point (amber while the train fouls
        /// it, green once clear), and above the train how far to clear it, or
        /// "in the clear", and the way it is lined.
        /// </summary>
        private static void SwitchMarks(SpotView s, Rect r, float rail, Func<double, float> X)
        {
            var labels = new System.Collections.Generic.List<float>();
            // Those the train fouls first, so their words win the room.
            for (var pass = 0; pass < 2; pass++)
            {
                foreach (var sw in s.Switches)
                {
                    if ((sw.Call.State == ClearState.Fouling) != (pass == 0))
                        continue;
                    var p = X(sw.Points);
                    var a = Math.Max(r.x, X(sw.Lo));
                    var b = Math.Min(r.xMax, X(sw.Hi));
                    var color = SwitchColor(sw.Call.State);
                    if (b > a)
                        DFill(new Rect(a, rail - 3, b - a, 9), color);
                    // The clearance point: the zone's end away from the points.
                    var clear = Math.Abs(X(sw.Lo) - p) > Math.Abs(X(sw.Hi) - p) ? X(sw.Lo) : X(sw.Hi);
                    if (clear >= r.x && clear <= r.xMax)
                        DFill(new Rect(clear - 1.5f, rail - 12, 3, 27), color);
                    if (p < r.x || p > r.xMax)
                        continue;
                    DFill(new Rect(p - 2, rail - 16, 4, 35), Cream);
                    var mid = (p + clear) * 0.5f;
                    var free = true;
                    foreach (var l in labels)
                        free &= Math.Abs(l - mid) > 230;
                    if (!free)
                        continue;
                    labels.Add(mid);
                    var words = SwitchClearance.Words(sw.Call);
                    var call = $"<b>{words}</b>";
                    var lined = sw.LinedSide != null ? Tint($" · lined {sw.LinedSide}", sw.LinedForTrain ? Soft : Brass2) : "";
                    var x = Mathf.Clamp(mid - 140, r.x, r.xMax - 280);
                    DLabel(new Rect(x, rail - 66, 280, 26), Tint(call, color) + lined, TickText);
                }
            }
        }

        private static Color SwitchColor(ClearState state) => state == ClearState.Fouling ? Brass2 : state == ClearState.Clear ? Ok : Tick;

        /// <summary>The status line for the switch the train fouls nearest to clearing, or null.</summary>
        private static string SwitchLine(SpotView s)
        {
            SpotSwitch? best = null;
            foreach (var sw in s.Switches)
                if (sw.Call.State == ClearState.Fouling && (best == null || sw.Call.Distance < best.Value.Call.Distance))
                    best = sw;
            if (best == null)
                return null;
            return $"{CarLengths.Call(best.Value.Call.Distance, "Under ¼ car")} to clear the switch";
        }

        private static void Bogie(float x, float rail, bool job, bool on, Rect r)
        {
            if (x < r.x || x > r.xMax)
                return;
            DLamp(x - 5, rail - 9, 10, !job ? Dim : on ? Ok : Alarm);
        }

        // ---- Sides (#334) ------------------------------------------------------
        // The drawings keep the train as the CARS tab draws it, its first end
        // (the loco end) at the left, whichever way the track or the measured
        // end lies. Each is laid out with the measured end facing right, and
        // mirrored inside its area when the measured end is the first.

        private static Look small20Right;
        private static Look Small20Right => small20Right ?? (small20Right = Small20.With(TextAnchor.MiddleRight));

        private static bool mirrored;
        private static float mirrorSum;
        private static readonly System.Collections.Generic.Dictionary<Look, Look> flippedLooks = new System.Collections.Generic.Dictionary<Look, Look>();

        private static void Mirror(Rect area, bool fromFirst)
        {
            mirrored = fromFirst;
            mirrorSum = area.x + area.xMax;
        }

        private static Rect Side(Rect r) => mirrored ? new Rect(mirrorSum - r.xMax, r.y, r.width, r.height) : r;

        private static Look Side(Look look)
        {
            if (!mirrored)
                return look;
            if (!flippedLooks.TryGetValue(look, out var flipped))
                flippedLooks[look] = flipped = look.With(Flipped(look.Align));
            return flipped;
        }

        internal static TextAnchor Flipped(TextAnchor a)
        {
            switch (a)
            {
                case TextAnchor.UpperLeft: return TextAnchor.UpperRight;
                case TextAnchor.UpperRight: return TextAnchor.UpperLeft;
                case TextAnchor.MiddleLeft: return TextAnchor.MiddleRight;
                case TextAnchor.MiddleRight: return TextAnchor.MiddleLeft;
                case TextAnchor.LowerLeft: return TextAnchor.LowerRight;
                case TextAnchor.LowerRight: return TextAnchor.LowerLeft;
                default: return a;
            }
        }

        /// <summary>Words pointing the way the measured end faces.</summary>
        private static string Arrow(string words) => mirrored ? "◄ " + words : words + " ►";

        private static void DFill(Rect r, Color c) => Fill(Side(r), c);

        private static void DRound(Rect r, Color c) => Round(Side(r), c);

        private static void DLamp(float x, float y, float size, Color c) => Lamp(mirrored ? mirrorSum - x - size : x, y, size, c);

        private static void DLabel(Rect r, string text, Look look) => Label(Side(r), text, Side(look));

        /// <summary>A train's end as the CARS tab draws it: the loco end at the left.</summary>
        private static string EndName(TrainView v, bool first)
        {
            var count = v.Facts.Count;
            if (first)
                return v.Facts[0].Loco ? "the loco end" : "the left end";
            if (v.Facts[count - 1].Loco)
                return "the loco end";
            return v.Facts[0].Loco ? "the far end" : "the right end";
        }

        private static Color BandColor(SpeedBand band) => band == SpeedBand.Over ? Alarm : band == SpeedBand.Fast ? Brass2 : Ok;

        /// <summary>The closed-coupler warning for the car ahead, or null: only with ZCouplers needing both open.</summary>
        private static string ClosedWords(SpotView s)
        {
            if (!s.NeedsOpen || double.IsNaN(s.Gap) || (!s.OursClosed && !s.TheirsClosed))
                return null;
            var part = s.Part ?? "coupler";
            if (s.OursClosed && s.TheirsClosed)
                return $"Both {part}s closed";
            return s.OursClosed ? $"Your {part} is closed" : $"{Id(s.Target)}'s {part} is closed";
        }

        private static string Id(TrainCar car) => car != null && car.logicCar != null ? car.logicCar.ID : car != null ? car.ID : "?";
    }
}
