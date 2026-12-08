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
        /// <summary>Closing faster than this within 1½ car lengths is too fast to couple, in m/s (5 km/h).</summary>
        private const double CouplingSpeed = 1.4;
        /// <summary>Closing faster than this within five car lengths wants slowing, in m/s (15 km/h).</summary>
        private const double NearSpeed = 4.2;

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
            if (s.Goal != null && s.Lined)
                return $"Lined up on {s.Goal.Name}: every one of the job's cars is on the track";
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
                motion = $"moving toward {end}";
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
                var cars = s.Gap / CarLengths.Meters;
                if (s.Closing > CouplingSpeed && cars < 1.5)
                    warn = "Too fast to couple";
                else if (s.Closing > NearSpeed && cars < 5)
                    warn = "Slow down";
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
        /// The train's end at the left, the gap, the cut ahead at the right; a
        /// ruler of car lengths counted back from its coupler, quarters in the
        /// last. The scale tightens as the gap closes.
        /// </summary>
        private static void CoupleDrawing(TrainView v, SpotView s, Rect r)
        {
            var rail = r.y + 98;
            var cl = CarLengths.Meters;
            var ahead = !double.IsNaN(s.Gap) ? s.Gap : !double.IsNaN(s.Buffer) ? s.Buffer : SpotReader.Reach;
            var window = Math.Max(2.5 * cl, Math.Min(SpotReader.Reach + cl, ahead + 1.6 * cl));
            var x0 = r.x + 230f;
            var scale = (float)((r.xMax - x0) / window);
            Fill(new Rect(r.x, rail, r.width, 3), Rail);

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
                Round(new Rect(leftEdge + 2, rail - 30, right - leftEdge - 4, 26), at >= 0 ? TabletTrainStatus.BodyColor(v, at) : Loose);
                right -= w;
                shownCars++;
            }
            Label(new Rect(r.x, rail + 8, x0 - r.x - 8, 26), "your train", Small20.With(TextAnchor.MiddleRight));

            if (double.IsNaN(s.Gap))
            {
                if (!double.IsNaN(s.Buffer))
                {
                    var bx = x0 + (float)s.Buffer * scale;
                    Fill(new Rect(bx, rail - 36, 8, 42), Alarm);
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
                Round(new Rect(x + 2, rail - 30, rightEdge - x - 4, 26), color);
                x += w;
            }
            Label(new Rect(xt, rail + 8, Math.Max(120, r.xMax - xt), 26), Id(s.Target), Small20);
            // The gap itself, the dashes the call counts down.
            if (xt - x0 > 6)
                for (var dx = x0 + 2; dx < xt - 2; dx += 14)
                    Fill(new Rect(dx, rail - 18, Math.Min(8, xt - 2 - dx), 3), Brass2);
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
                Fill(new Rect(x - 1, rail - 56, 2, 52), Tick);
                if (step >= 26 || k % 5 == 0)
                    Label(new Rect(x - 20, rail - 84, 40, 26), k.ToString(), TickText);
            }
            if (step >= 40)
                for (var q = 1; q <= 3; q++)
                {
                    var x = to - step * q / 4f;
                    if (x >= from)
                        Fill(new Rect(x - 1, rail - 40, 2, 20), Tick);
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
                Label(new Rect(card.x + 16, card.y + 60, card.width - 32, 120),
                    "Not on a yard or industry track, and none within 20 cars ahead.\nA job's track, or one picked on the Switches map, shows here too.", Centered(SoftText));
                return;
            }
            var heading = $"SPOT   {Tint("·   " + g.Why + ":", Soft)}  <b>{g.Name}</b>";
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
            string big = s.Lined ? "LINED UP" : $"{s.On} of {s.Total} on";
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
            return Tint(s.Line.Buffer ? $"room {room} to the buffer" : $"room {room} before a car leaves the track", Soft);
        }

        /// <summary>
        /// The track to scale along the way from the measured end (ahead to the
        /// right): its switch, its band, its buffer; the train over it, the
        /// job's cars in their colors, each bogie green on the track, red off.
        /// </summary>
        private static void SpotDrawing(TrainView v, SpotView s, Rect r)
        {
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
            }
            var scale = (float)(r.width / (high - low));
            Func<double, float> X = d => r.x + (float)((d - low) * scale);

            Fill(new Rect(r.x, rail, r.width, 3), Rail);
            if (s.Reached)
            {
                var a = Math.Max(r.x, X(s.Line.Entry));
                var b = Math.Min(r.xMax, X(s.Line.Exit));
                Fill(new Rect(a, rail - 8, b - a, 19), TrackOn);
                Fill(new Rect(a, rail - 8, b - a, 2), TrackEdge);
                Fill(new Rect(a, rail + 9, b - a, 2), TrackEdge);
                if (X(s.Line.Entry) >= r.x)
                {
                    if (s.EntryBuffer)
                    {
                        Fill(new Rect(a - 2, rail - 34, 8, 46), Alarm);
                        Label(new Rect(a - 60, rail + 14, 120, 24), "buffer", TickText);
                    }
                    else
                    {
                        Lamp(a - 6, rail - 5, 12, Tick);
                        Label(new Rect(a - 60, rail + 14, 120, 24), "switch", TickText);
                    }
                }
                if (!clippedAhead && s.Line.Buffer)
                {
                    Fill(new Rect(b - 6, rail - 34, 8, 46), Alarm);
                    Label(new Rect(b - 110, rail + 14, 110, 24), "buffer", Small20.With(TextAnchor.MiddleRight));
                }
                else if (clippedAhead)
                    Label(new Rect(b - 160, rail + 14, 160, 24), "the track runs on ►", Small20.With(TextAnchor.MiddleRight));
                Label(new Rect((a + b) * 0.5f - 200, rail + 34, 400, 26), s.Goal.Name, TickText);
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
                Round(new Rect(a + 1.5f, rail - 34, Math.Max(2, b - a - 3), 24), color);
                Bogie(X(-car.NearBogie), rail, car.Job, car.NearOn, r);
                Bogie(X(-car.FarBogie), rail, car.Job, car.FarOn, r);
            }
            // Which way "more" is: toward the measured end, at the right.
            Label(new Rect(r.x, r.y - 2, r.width, 24), $"{EndName(v, s.SpotFromFirst)} ►", Small20.With(TextAnchor.MiddleRight));
        }

        private static void Bogie(float x, float rail, bool job, bool on, Rect r)
        {
            if (x < r.x || x > r.xMax)
                return;
            Lamp(x - 5, rail - 9, 10, !job ? Dim : on ? Ok : Alarm);
        }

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

        private static string Id(TrainCar car) => car != null && car.logicCar != null ? car.logicCar.ID : car != null ? car.ID : "?";
    }
}
