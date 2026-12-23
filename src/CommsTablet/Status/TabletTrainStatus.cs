using System;
using System.Collections.Generic;
using System.Text;
using CommsTablet.Core.Consist;
using CommsTablet.Core.Jobs;
using CommsTablet.Pages;
using CommsTablet.Tablet;
using UnityEngine;
using static CommsTablet.Tablet.TabletSkin;

namespace CommsTablet.Status
{
 internal static class TabletTrainStatus
    {
        private const float Left = 12, Width = 1056;
        private const float CardsTop = 136, CardHeight = 100, CardWidth = 204, CardStep = 213;
        private const float ListBottom = 768;
        private const float CutsTop = 250, CutHeight = 76, CutStep = 84;
        private static readonly Rect Prev = new Rect(12, 776, 140, 64), Next = new Rect(928, 776, 140, 64), PageWords = new Rect(164, 776, 752, 64);

        private const int CutsPerPage = (int)((ListBottom - CutsTop + (CutStep - CutHeight)) / CutStep);

        // The job kinds' colors, AI Engineer's (its TabletSkin), as the game's job booklets color them.
        private static readonly Color FreightHaul = Hex("3f72b8"), LogisticHaul = Hex("5e8f3a"), ShuntLoad = Hex("c7792a"), ShuntUnload = Hex("a8473b");
        // Opaque, so it reads the same on every screen: the player's car in the lit plate's brown.
        private static readonly Color Alarm = Hex("ff7b5c"), PlayerRow = Hex("3d311f");

        private static readonly StringBuilder words = new StringBuilder(96);

        private static Look heading21, soft22, small21, stat30, rowText, cutText, brakeText, handbrakeText, overviewHandbrakeText, numberText, detailTitle, crossText;
        private static Look Heading21 => heading21 ?? (heading21 = Section.Sized(21, 16));
        private static Look Soft22 => soft22 ?? (soft22 = SoftText.Sized(22, 16));
        private static Look Small21 => small21 ?? (small21 = SoftText.Sized(21, 15));
        private static Look Stat30 => stat30 ?? (stat30 = Big.Sized(30, 20));
        private static Look RowText => rowText ?? (rowText = Small.Sized(25, 16));
        private static Look CutText => cutText ?? (cutText = Text.Sized(27, 18));
        private static Look BrakeText => brakeText ?? (brakeText = Small.Sized(22, 13));
        private static Look HandbrakeText => handbrakeText ?? (handbrakeText = Small.Tinted(Ink).Sized(17, 12).With(TextAnchor.MiddleCenter, true));
        // The overview's marks: an HB in amber on a dark badge, a dark cross on a cut-out brake's block.
        private static Look OverviewHandbrakeText => overviewHandbrakeText ?? (overviewHandbrakeText = Small.Tinted(Brass2).Sized(18, 12).With(TextAnchor.MiddleCenter, true));
        private static Look CrossText => crossText ?? (crossText = Small.Tinted(Ink).Sized(22, 12).With(TextAnchor.MiddleCenter, true));
        // A car's number and ID on one line, shrunk to fit its car.
        private static Look NumberText => numberText ?? (numberText = Small.Sized(22, 12).With(TextAnchor.MiddleCenter));
        private static Look DetailTitle => detailTitle ?? (detailTitle = Text.Sized(28, 18));

        private static TrainView shown;
        private static string why;
#if !PUBLIC_RELEASE
        /// <summary>The read the last pass drew, for the self-test.</summary>
        internal static TrainView ShownForTest => shown;
        /// <summary>How many passes have drawn the app, for its refresh rate.</summary>
        internal static int PassesForTest;
        /// <summary>The first and last car (train order) the CARS tab drew at the last pass.</summary>
        internal static (int First, int Last) StripForTest => (shownFirst, shownLast);
        /// <summary>Car <paramref name="at"/>'s plate as the last pass drew it, or an empty rect off the page.</summary>
        internal static Rect CarPlateForTest(int at) => at >= shownFirst && at <= shownLast && at - shownFirst < lefts.Count ? Column(at) : default;
        /// <summary>Car <paramref name="at"/>'s block in the whole-train overview as the last pass drew it (inside its plate).</summary>
        internal static Rect OverviewBlockForTest(int at) => Block(at);
        /// <summary>Where the overview's blocks may go: the strip's width.</summary>
        internal static float OverviewRightForTest => StripLeft + StripWidth;
        internal static Rect NextPlateForTest => Next;
        internal static Rect PrevPlateForTest => Prev;
        /// <summary>The job guide's cards as the last pass drew them; the cuts' come after them (#497).</summary>
        internal static IReadOnlyList<JobCard> JobsForTest => jobs;
        /// <summary>The LINE UP plate of the card <paramref name="onPage"/>th on the JOBS page shown (#338).</summary>
        internal static Rect LineUpPlateForTest(int onPage) => new Rect(Left + Width - 152, CutsTop + onPage * CutStep + 10, 140, 56);
#endif

        /// <summary>At unload: every car is gone.</summary>
        internal static void Forget()
        {
            shown = null;
            why = null;
            widths.Clear();
            starts.Clear();
            lefts.Clear();
            shownFirst = 0;
            shownLast = -1;
            jobs.Clear();
            JobGuide.Forget();
            TrainStatusReader.Forget();
            TabletSpot.Forget();
            TabletService.Forget();
        }

        // ---- The pass ------------------------------------------------------

        internal static void Draw(TrainStatusPage page)
        {
#if !PUBLIC_RELEASE
            PassesForTest++;
#endif
            shown = TrainStatusReader.Read(out why);
            page.LastStatus = why ?? "";
            if (shown == null)
            {
                // The taken jobs are the player's, train or no train (#497).
                if (page.Shows == TrainStatusPage.Kind.Cuts)
                {
                    Label(new Rect(60, 146, 960, 80), why, Centered(SoftText));
                    Jobs(page, null);
                }
                else
                    Label(new Rect(60, 340, 960, 80), why, Centered(SoftText));
                return;
            }
            page.LastStatus = shown.BrakeIssue ?? BrakeStatus(shown);
            if (page.Shows == TrainStatusPage.Kind.Service)
            {
                // SERVICE takes the totals' room: its card is the engine, not the brakes. With more than one loco it
                // names the one it shows in the identity row itself.
                if (!TabletService.Draw(page, shown, BrakesName(shown)))
                    Identity(shown);
                page.LastStatus = TabletService.StatusLine() ?? page.LastStatus;
                return;
            }
            Identity(shown);
            if (page.Shows == TrainStatusPage.Kind.Overview)
            {
                TabletOverview.Draw(page, shown);
                return;
            }
            Totals(shown);
            // The supplies' rates are sampled on every tab, so SERVICE's time left is ready when it is opened (#200);
            // what most needs doing about them takes a quiet status line.
            var service = ServiceReader.Read(shown, false);
            var urgent = service != null ? Core.Service.ServiceRules.Worst(service.Warnings) : null;
            var quiet = shown.BrakeIssue == null;
            if (quiet && urgent.HasValue && urgent.Value.Urgency == Core.Service.Urgency.Act)
            {
                page.LastStatus = urgent.Value.Text;
                quiet = false;
            }
            if (page.Shows == TrainStatusPage.Kind.Cars)
                Cars(page, shown);
            else if (page.Shows == TrainStatusPage.Kind.Spot)
            {
                TabletSpot.Draw(shown);
                // The strip says what most needs doing about the train; else the approach.
                if (quiet)
                    page.LastStatus = TabletSpot.StatusLine() ?? page.LastStatus;
            }
            else
                Jobs(page, shown);
        }

        private static string BrakeStatus(TrainView v)
        {
            if (v.Guest)
                return Session.DvMp.InSession ? "Read from the train as its driver's game sends it" : "Read from the host's train as Multiplayer sends it";
            var applied = v.Summary.Applied;
            return applied > 0 ? $"{Count(applied, "brake", "brakes")} on, every car's air through" : "Every brake off, every car's air through";
        }

        /// <summary>Which train, by its lead loco, and where the player is in it.</summary>
        private static void Identity(TrainView v)
        {
            var lead = v.Lead != null ? v.Facts[v.Cars.IndexOf(v.Lead)] : v.Facts[0];
            string where;
            switch (v.Where)
            {
                case TrainWhere.Aboard:
                    where = v.PlayerAt == 0 ? (lead.Loco ? "You are in the lead loco" : "You are on the lead car")
                        : $"You are on car {v.PlayerAt + 1} of {v.Facts.Count}";
                    break;
                case TrainWhere.LastLoco:
                    where = "Your last loco's train; you are off it";
                    break;
                default:
                    where = $"The nearest train, {Core.Units.UnitFormat.Length(v.Distance, TabletUnits.Lengths)} away";
                    break;
            }
            var name = v.Lead != null ? $"<b>{lead.Id}</b>  {Tint(lead.Type, Soft)}" : $"<b>{lead.Id}</b>  {Tint("no loco", Soft)}";
            Label(new Rect(16, 88, 700, 42), $"{name}   {Tint("·", Dim)}   {where}", RowText.Sized(27, 18));
            Label(new Rect(724, 88, 340, 42), BrakesName(v), Soft22.With(TextAnchor.MiddleRight));
        }

        /// <summary>The train's brakes as the identity row names them.</summary>
        internal static string BrakesName(TrainView v)
        {
            var brakes = v.RealisticBrakes ? "Realistic Brakes" + (v.Equipment != null ? " · " + v.Equipment : "") : "Stock brakes";
            return v.Guest ? brakes + " · from " + Session.FollowedFrom : brakes;
        }

        private static void Totals(TrainView v)
        {
            var s = v.Summary;
            Card(0, "WEIGHT", Tonnes(s.Mass), s.CargoMass > 0 ? $"cargo {Tonnes(s.CargoMass)}" : "no cargo");
            Card(1, "LENGTH", Meters(s.Length), "coupler to coupler");
            var cars = s.Cars - s.Locos;
            Card(2, "VEHICLES", s.Cars.ToString(), $"{Count(s.Locos, "loco", "locos")}, {Count(cars, "car", "cars")}");
            var hand = Count(s.Handbrakes, "hand brake", "hand brakes");
            var under = s.CutOut > 0 ? $"{hand}, {s.CutOut} cut out" : hand;
            if (s.Unknown > 0)
                under += $", {s.Unknown} unknown";
            Card(3, "BRAKES", $"{Tint(s.Applied.ToString(), Brass2)} on  {s.Released} off", under);
            var (pipe, units) = PipeReadings(s);
            Card(4, "BRAKE PIPE", pipe, units);
        }

        internal static (string readings, string units) PipeReadings(ConsistSummary s)
        {
            string Value(double reading, BrakeUnit unit) => double.IsNaN(reading) ? "—" : Pressure(reading, unit);
            string Unit(BrakeUnit unit) => unit == BrakeUnit.InchesHg ? "in Hg" : Core.Units.UnitFormat.PressureUnit(TabletUnits.Weights);
            var head = Value(s.HeadPipe, s.HeadUnit);
            var units = Unit(s.HeadUnit);
            if (s.Cars <= 1)
                return (head, units);
            if (s.RearUnit != s.HeadUnit)
                units += " / " + Unit(s.RearUnit);
            return ($"{head} / {Value(s.RearPipe, s.RearUnit)}", $"head / rear, {units}");
        }

        private static void Card(int i, string label, string value, string under)
        {
            var x = Left + i * CardStep;
            Box(new Rect(x, CardsTop, CardWidth, CardHeight), TabletSkin.Card);
            Label(new Rect(x + 14, CardsTop + 4, CardWidth - 28, 30), label, Heading21);
            Label(new Rect(x + 14, CardsTop + 32, CardWidth - 28, 40), value, Stat30);
            Label(new Rect(x + 14, CardsTop + 70, CardWidth - 28, 26), under, Small21);
        }

        // ---- CARS: the whole train, a screenful drawn, and the picked car ------------

        private const float StripLeft = 24, StripWidth = 1032;
        private const float FrameTop = 246, StripeTop = 252, StripeHeight = 5, BlockTop = 261, BlockBottom = 305, GaugeTop = 310, GaugeHeight = 7, PickLine = 321, OverviewBottom = 329;
        private const float PlateTop = 336, RailTop = 416, BrakeTop = 424, BarTop = 453, NumberTop = 460, PlateBottom = 490;
        private const float DetailTop = 496, DetailHeight = 252, PairHeight = 38;
        /// <summary>The overview's blocks: across the strip's width, at most this wide (a short train), and the most plates (a longer train's share).</summary>
        private const float OverviewLeft = StripLeft, OverviewWidth = StripWidth, MaxBlock = 120;
        private const int MaxOverviewPlates = 64;
        /// <summary>A charged reservoir, for its gauge: the stock brake pipe's running pressure, and a vacuum brake's.</summary>
        private const double ChargedBar = 5.0, ChargedInches = 21;
        /// <summary>A full cylinder bar: about the stock brake's full service, and a vacuum brake's full application.</summary>
        private const double FullBar = 3.8, FullInches = 20;

        private static readonly Color Rail = Hex("4a4138"), Frame = Hex("2e2721"), Wheel = Hex("6e655a"), Coupler = Hex("a39780"), Hose = Hex("7d7465");
        private static readonly Color Window = Hex("191512"), Loose = Hex("7a7062"), Coal = Hex("2a2420"), Load = Hex("9a8c74"), BarTrack = Hex("2b241d");
        // A car's brake color, from released (neutral) to any application in a dull amber, bright amber at about half service, red at full.
        private static readonly Color Unread = Hex("34302b"), Released = Hex("4a423a"), LightOn = Hex("a8782a"), FullOn = Hex("e8573a");

        private static readonly List<float> widths = new List<float>();
        private static readonly List<int> starts = new List<int>();
        // The left edge of each car on the page drawn, from its first car.
        private static readonly List<float> lefts = new List<float>();
        private static int shownFirst, shownLast = -1;
        // The overview's blocks at the last pass: the first's left edge, each one's width, and the step from one to the next.
        private static float blockLeft = OverviewLeft, blockWidth, blockStep;

        private static void Cars(TrainStatusPage page, TrainView v)
        {
            var count = v.Facts.Count;
            page.ListPages = TrainStrip.Layout(v.Facts, v.Joints, StripWidth, widths, starts);
            var picked = page.Picked != null ? v.Cars.IndexOf(page.Picked) : -1;
            if (picked < 0)
            {
                // A train not seen before: the player's car, else the lead, and the page it is on.
                picked = Math.Max(0, v.PlayerAt);
                page.ListPage = TrainStrip.PageOf(starts, picked);
            }
            page.ListPage = Math.Max(0, Math.Min(page.ListPage, page.ListPages - 1));
            var first = starts[page.ListPage];
            var last = TrainStrip.LastOn(starts, page.ListPage, count);
            // The details are always of a car in sight: turned away from it, of the page's first.
            if (picked < first || picked > last)
                picked = first;
            page.Picked = v.Cars[picked];
            shownFirst = first;
            shownLast = last;
            lefts.Clear();
            var x = StripLeft;
            for (var i = first; i <= last; i++)
            {
                if (i > first)
                    x += TrainStrip.GapAfter(v.Joints, i - 1);
                lefts.Add(x);
                x += widths[i];
            }

            for (var i = first; i <= last; i++)
            {
                var column = Column(i);
                if (i == picked)
                    Box(column, CardOn);
                if (i == v.PlayerAt)
                    Fill(new Rect(column.x + 3, column.y + 3, column.width - 6, column.height - 6), PlayerRow);
            }
            Fill(new Rect(StripLeft - 12, RailTop, x - StripLeft + 24, 3), Rail);
            Joints(v, first, last);
            for (var i = first; i <= last; i++)
                Body(v.Facts[i], lefts[i - first], widths[i], BodyColor(v, i));
            for (var i = first; i <= last; i++)
            {
                var left = lefts[i - first];
                BrakeMark(v.Facts[i], left, widths[i]);
                var number = (i + 1).ToString();
                Label(new Rect(left, NumberTop, widths[i], 28), $"<b>{(i == v.PlayerAt ? Tint(number, Brass2) : number)}</b>  {Tint(v.Facts[i].Id, Soft)}", NumberText);
            }
            WholeTrain(page, v, first, last, picked);
            // Each car's column is its plate: pressed (or picked by the VR pointer), its details show.
            for (var i = first; i <= last; i++)
            {
                if (Button(Column(i), "", Invisible) && i != picked)
                {
                    page.Picked = v.Cars[i];
                    Changed();
                }
            }
            Detail(v, picked);

            if (page.ListPages > 1)
            {
                Label(PageWords, $"Cars {first + 1}–{last + 1} of {count}   ·   the loco end at the left", Soft22.With(TextAnchor.MiddleCenter));
                Plates(page, "◄", "►");
            }
            else
                Label(PageWords, "The loco end at the left   ·   pick a car for its details", Soft22.With(TextAnchor.MiddleCenter));
        }

 private static void WholeTrain(TrainStatusPage page, TrainView v, int first, int last, int picked)
        {
            var count = v.Facts.Count;
            // Generous gaps, narrowing as the train grows, so an air stop's mark has room.
            var gap = count <= 12 ? 12f : count <= 30 ? 7f : 3f;
            blockWidth = Math.Min(MaxBlock, (OverviewWidth - (count - 1) * gap) / Math.Max(1, count));
            blockStep = blockWidth + gap;
            blockLeft = OverviewLeft;
            var lead = v.Lead != null ? v.Cars.IndexOf(v.Lead) : -1;

            // The cars drawn below, framed.
            var from = Block(first).x - 6;
            var to = Block(last).xMax + 6;
            Fill(new Rect(from, FrameTop, to - from, 2), Brass2);
            Fill(new Rect(from, OverviewBottom - 2, to - from, 2), Brass2);
            Fill(new Rect(from, FrameTop, 2, OverviewBottom - FrameTop), Brass2);
            Fill(new Rect(to - 2, FrameTop, 2, OverviewBottom - FrameTop), Brass2);

            for (var i = 0; i < count; i++)
            {
                var car = v.Facts[i];
                var block = Block(i);
                var cut = CutOf(v, i);
                if (cut != null && cut.JobId != null)
                    Fill(new Rect(block.x, StripeTop, block.width, StripeHeight), KindColor(cut));
                if (i == lead)
                    Round(new Rect(block.x - 3, block.y - 3, block.width + 6, block.height + 6), Brass);
                Round(block, BrakeColor(car));
                if (car.CutOut == true && block.width >= 12)
                    Label(block, "X", CrossText);
                ReservoirGauge(car, new Rect(block.x, GaugeTop, block.width, GaugeHeight));
                if (BrakeRules.HandbrakeApplied(car))
                {
                    var w = Math.Min(36f, block.width - 4);
                    var badge = new Rect(block.center.x - w * 0.5f, block.center.y - 12, w, 24);
                    Round(badge, Ink);
                    if (w >= 22)
                        Label(badge, "HB", OverviewHandbrakeText);
                    else
                        Fill(new Rect(badge.center.x - 3, badge.center.y - 3, 6, 6), Brass2);
                }
                if ((!double.IsNaN(car.Health) && car.Health < 0.5) || (!double.IsNaN(car.CargoHealth) && car.CargoHealth < 0.5))
                {
                    Lamp(block.xMax - 14, block.y - 4, 18, Ink);
                    Lamp(block.xMax - 11, block.y - 1, 12, Alarm);
                }
                if (i == picked)
                    Fill(new Rect(block.x, PickLine, block.width, 3), Cream);
            }

            // Where the air stops, and an end's cock open: a red bar in the gap, a red lamp over it.
            for (var i = 0; i + 1 < count; i++)
                if (v.Joints[i].Stop != AirStop.None)
                    AirBreak(Block(i).xMax + gap * 0.5f);
            if (v.Summary.LeadCockOpen)
                AirBreak(Block(0).x - 4);
            if (v.Summary.RearCockOpen)
                AirBreak(Block(count - 1).xMax + 4);

            // Each block a plate; a train longer than the plates go round shares them, a plate picking its first car.
            var per = (count + MaxOverviewPlates - 1) / MaxOverviewPlates;
            for (var i = 0; i < count; i += per)
            {
                var end = Math.Min(count, i + per) - 1;
                var plate = new Rect(Block(i).x - gap * 0.5f, FrameTop, Block(end).xMax - Block(i).x + gap, OverviewBottom - FrameTop);
                if (Button(plate, "", Invisible) && i != picked)
                {
                    page.Picked = v.Cars[i];
                    page.ListPage = TrainStrip.PageOf(starts, i);
                    Changed();
                }
            }
        }

        /// <summary>A car's brake cylinder as a color: neutral released, any application a clear amber, bright at about half service, red at full; grey cut out, dark unread.</summary>
        private static Color BrakeColor(CarFacts car)
        {
            if (car.CutOut == true)
                return Dim;
            if (double.IsNaN(car.Cylinder))
                return Unread;
            if (!BrakeRules.Applied(car))
                return Released;
            var t = (float)Math.Max(0, Math.Min(1, car.Cylinder / (car.Unit == BrakeUnit.InchesHg ? FullInches : FullBar)));
            return t < 0.5f ? Color.Lerp(LightOn, Brass2, t / 0.5f) : Color.Lerp(Brass2, FullOn, (t - 0.5f) / 0.5f);
        }

        /// <summary>
        /// A car's reservoir (a loco's main reservoir) as a slim gauge: green
        /// charged, amber charging, red empty or with no air to charge from;
        /// an empty track where there is none to read.
        /// </summary>
        private static void ReservoirGauge(CarFacts car, Rect gauge)
        {
            Round(gauge, BarTrack);
            if (double.IsNaN(car.Reservoir))
                return;
            var full = car.Unit == BrakeUnit.InchesHg ? ChargedInches : ChargedBar;
            var fraction = (float)Math.Max(0, Math.Min(1, car.Reservoir / full));
            Color color;
            switch (BrakeRules.Charge(car))
            {
                case ChargeState.Charging:
                    color = Brass2;
                    break;
                case ChargeState.NoAir:
                    color = Alarm;
                    break;
                default:
                    color = Ok;
                    break;
            }
            if (car.Reservoir < (car.Unit == BrakeUnit.InchesHg ? BrakeRules.PipeVacuumInches : BrakeRules.PipeAirBar))
                color = Alarm;
            if (fraction > 0)
                Round(new Rect(gauge.x, gauge.y, Math.Max(gauge.height, gauge.width * fraction), gauge.height), color);
        }

        /// <summary>Where the air stops: a red bar through the overview's row, a red lamp over it.</summary>
        private static void AirBreak(float x)
        {
            Fill(new Rect(x - 2.5f, StripeTop, 5, GaugeTop + GaugeHeight - StripeTop), Alarm);
            Lamp(x - 8, StripeTop - 6, 16, Alarm);
        }

        /// <summary>Car <paramref name="at"/>'s block in the overview, as the last pass laid it out.</summary>
        private static Rect Block(int at) => new Rect(blockLeft + at * blockStep, BlockTop, blockWidth, BlockBottom - BlockTop);

        /// <summary>Car <paramref name="at"/>'s column on the page drawn: its plate, and where it is picked out.</summary>
        private static Rect Column(int at)
        {
            var left = lefts[at - shownFirst];
            return new Rect(left - 4, PlateTop, widths[at] + 8, PlateBottom - PlateTop);
        }

        /// <summary>The cut car <paramref name="at"/> is in.</summary>
        private static Cut CutOf(TrainView v, int at)
        {
            foreach (var cut in v.Cuts)
                if (at >= cut.First && at <= cut.Last)
                    return cut;
            return null;
        }

        /// <summary>A car's body in its job's color; a loco in brass, a car with no job in grey.</summary>
        internal static Color BodyColor(TrainView v, int at)
        {
            if (v.Facts[at].Loco)
                return Brass;
            var cut = CutOf(v, at);
            return cut == null || cut.JobId == null ? Loose : KindColor(cut);
        }

        /// <summary>The couplers and hoses between the page's cars: where the air stops, a red link and a red line through the gap.</summary>
        private static void Joints(TrainView v, int first, int last)
        {
            for (var i = first; i < last; i++)
            {
                var gap = lefts[i - first] + widths[i];
                var span = lefts[i + 1 - first] - gap;
                var joint = v.Joints[i];
                if (joint.Coupled)
                    Fill(new Rect(gap - 6, RailTop - 26, span + 12, 5), Coupler);
                if (joint.Stop == AirStop.None)
                {
                    Fill(new Rect(gap - 4, RailTop - 14, span + 8, 3), Hose);
                    continue;
                }
                // The two hoses hanging apart, a red line through the gap, and a red lamp over it.
                Fill(new Rect(gap - 4, RailTop - 15, 12, 5), Alarm);
                Fill(new Rect(gap + span - 8, RailTop - 15, 12, 5), Alarm);
                Fill(new Rect(gap + span * 0.5f - 2, RailTop - 74, 4, 78), Alarm);
                Lamp(gap + span * 0.5f - 7, RailTop - 80, 14, Alarm);
            }
            // An end's angle cock open: a red hose hanging off it.
            var s = v.Summary;
            if (first == 0 && s.LeadCockOpen)
                Fill(new Rect(lefts[0] - 12, RailTop - 15, 14, 4), Alarm);
            if (last == v.Facts.Count - 1 && s.RearCockOpen)
                Fill(new Rect(lefts[last - first] + widths[last] - 2, RailTop - 15, 14, 4), Alarm);
        }

        /// <summary>A car's outline by its kind, from filled boxes and discs, its wheels on the rail.</summary>
        private static void Body(CarFacts car, float left, float width, Color c)
        {
            var x = left + 3;
            var w = width - 6;
            var right = x + w;
            var light = Color.Lerp(c, Color.white, 0.22f);
            var dark = Color.Lerp(c, Color.black, 0.45f);
            switch (car.Shape)
            {
                case CarShape.Boxcar:
                {
                    Fill(new Rect(x, RailTop - 68, w, 46), c);
                    Fill(new Rect(x - 1, RailTop - 72, w + 2, 5), light);
                    var door = Math.Max(20, w * 0.22f);
                    Fill(new Rect(x + (w - door) * 0.5f, RailTop - 63, door, 37), dark);
                    Fill(new Rect(x + w * 0.5f - 1, RailTop - 63, 2, 37), c);
                    break;
                }
                case CarShape.Hopper:
                    if (car.Cargo != null)
                        Fill(new Rect(x + 8, RailTop - 73, w - 16, 6), Load);
                    Fill(new Rect(x, RailTop - 64, w, 32), c);
                    Fill(new Rect(x - 1, RailTop - 68, w + 2, 5), light);
                    Fill(new Rect(x + w * 0.1f, RailTop - 32, w * 0.34f, 10), c);
                    Fill(new Rect(x + w * 0.56f, RailTop - 32, w * 0.34f, 10), c);
                    for (var k = 1; k < 4; k++)
                        Fill(new Rect(x + w * k / 4f - 1, RailTop - 61, 2, 27), dark);
                    break;
                case CarShape.Flatcar:
                    if (car.Cargo != null)
                    {
                        Fill(new Rect(x + w * 0.1f, RailTop - 60, w * 0.8f, 26), Load);
                        Fill(new Rect(x + w * 0.1f, RailTop - 60, w * 0.8f, 3), Color.Lerp(Load, Color.white, 0.25f));
                    }
                    Fill(new Rect(x, RailTop - 34, w, 10), c);
                    Fill(new Rect(x, RailTop - 34, w, 3), light);
                    break;
                case CarShape.Tank:
                {
                    const float d = 36;
                    Fill(new Rect(x + w * 0.5f - 9, RailTop - 72, 18, 10), c);
                    Lamp(x, RailTop - 64, d, c);
                    Lamp(right - d, RailTop - 64, d, c);
                    Fill(new Rect(x + d * 0.5f, RailTop - 64, w - d, d), c);
                    Fill(new Rect(x + d * 0.5f, RailTop - 59, w - d, 4), light);
                    break;
                }
                case CarShape.Passenger:
                {
                    Fill(new Rect(x, RailTop - 67, w, 45), c);
                    Fill(new Rect(x + 4, RailTop - 73, w - 8, 7), light);
                    var windows = Math.Max(1, (int)((w - 20) / 17));
                    var step = (w - 20) / windows;
                    for (var k = 0; k < windows; k++)
                        Fill(new Rect(x + 10 + k * step + (step - 10) * 0.5f, RailTop - 59, 10, 14), Window);
                    Fill(new Rect(x, RailTop - 38, w, 3), dark);
                    break;
                }
                case CarShape.DieselLoco:
                {
                    Fill(new Rect(x + 2, RailTop - 54, w - 4, 32), c);
                    var cab = Math.Max(28, w * 0.28f);
                    var cabX = x + w * 0.16f;
                    Fill(new Rect(cabX, RailTop - 72, cab, 50), c);
                    Fill(new Rect(cabX - 2, RailTop - 75, cab + 4, 5), light);
                    Fill(new Rect(cabX + 5, RailTop - 66, cab - 10, 13), Window);
                    Fill(new Rect(x + 2, RailTop - 34, w - 4, 4), dark);
                    break;
                }
                case CarShape.SteamLoco:
                {
                    var boiler = w * 0.68f;
                    Fill(new Rect(x + 12, RailTop - 60, boiler - 12, 28), c);
                    Lamp(x + 2, RailTop - 60, 28, Color.Lerp(c, Color.black, 0.25f));
                    Fill(new Rect(x + 12, RailTop - 74, 10, 15), dark);
                    Fill(new Rect(x + boiler * 0.55f, RailTop - 68, 14, 9), c);
                    var cabX = x + boiler;
                    Fill(new Rect(cabX, RailTop - 72, right - cabX, 50), c);
                    Fill(new Rect(cabX - 2, RailTop - 75, right - cabX + 4, 5), light);
                    Fill(new Rect(cabX + 5, RailTop - 66, right - cabX - 10, 13), Window);
                    Fill(new Rect(x, RailTop - 32, w, 4), dark);
                    break;
                }
                case CarShape.Tender:
                    Fill(new Rect(x, RailTop - 60, w, 38), c);
                    Fill(new Rect(x + 4, RailTop - 67, w - 8, 8), Coal);
                    Fill(new Rect(x, RailTop - 60, w, 3), light);
                    break;
                default:
                    Fill(new Rect(x, RailTop - 64, w, 42), c);
                    Fill(new Rect(x - 1, RailTop - 68, w + 2, 5), light);
                    break;
            }
            if (car.Shape == CarShape.SteamLoco)
            {
                // A pony wheel and three drivers.
                Lamp(x + 4, RailTop - 16, 16, Wheel);
                var span = w * 0.62f;
                for (var k = 0; k < 3; k++)
                    Lamp(x + w * 0.2f + k * (span - 26) / 2f, RailTop - 26, 26, Wheel);
                return;
            }
            if (car.Shape != CarShape.Flatcar && car.Shape != CarShape.Tank)
                Fill(new Rect(x + 4, RailTop - 23, w - 8, 5), Frame);
            else if (car.Shape == CarShape.Tank)
                Fill(new Rect(x + 2, RailTop - 28, w - 4, 6), dark);
            // Two two-axle trucks.
            Lamp(x + 4, RailTop - 18, 18, Wheel);
            Lamp(x + 24, RailTop - 18, 18, Wheel);
            Lamp(right - 42, RailTop - 18, 18, Wheel);
            Lamp(right - 22, RailTop - 18, 18, Wheel);
        }

        /// <summary>
        /// Under a car's wheels: a lamp, green off, amber on with its cylinder
        /// pressure and a bar of it, grey cut out or unread; an amber HB when its
        /// hand brake is on.
        /// </summary>
        private static void BrakeMark(CarFacts car, float left, float width)
        {
            Color lamp;
            string text;
            var applied = false;
            if (car.CutOut == true)
            {
                lamp = Dim;
                text = Tint("cut out", Dim);
            }
            else if (double.IsNaN(car.Cylinder))
            {
                lamp = Dim;
                text = Tint("—", Dim);
            }
            else if (BrakeRules.Applied(car))
            {
                applied = true;
                lamp = Brass2;
                text = Tint(Pressure(car.Cylinder, car.Unit), Brass2);
            }
            else if (BrakeRules.Charge(car) == ChargeState.NoAir)
            {
                lamp = Dim;
                text = Tint(car.Unit == BrakeUnit.InchesHg ? "no vac" : "no air", Alarm);
            }
            else
            {
                lamp = Ok;
                text = Tint("off", Ok);
            }
            var hand = BrakeRules.HandbrakeApplied(car);
            Lamp(left + 8, BrakeTop + 6, 14, lamp);
            Label(new Rect(left + 26, BrakeTop, width - 26 - (hand ? 42 : 4), 26), text, BrakeText);
            if (hand)
            {
                var badge = new Rect(left + width - 40, BrakeTop + 2, 36, 22);
                Fill(badge, Brass2);
                Label(badge, "HB", HandbrakeText);
            }
            if (applied)
            {
                var full = car.Unit == BrakeUnit.InchesHg ? FullInches : FullBar;
                var bar = new Rect(left + 8, BarTop, width - 16, 5);
                Fill(bar, BarTrack);
                Fill(new Rect(bar.x, bar.y, bar.width * (float)Math.Min(1.0, car.Cylinder / full), bar.height), Brass2);
            }
        }

        /// <summary>The picked car: what it is and carries, its job, and its brake in full.</summary>
        private static void Detail(TrainView v, int at)
        {
            var car = v.Facts[at];
            var cut = CutOf(v, at);
            Box(new Rect(Left, DetailTop, Width, DetailHeight), TabletSkin.Card);
            words.Length = 0;
            words.Append("<b>Car ").Append(at + 1).Append("</b>   <b>").Append(car.Id).Append("</b>   ").Append(Tint(car.Type, Soft));
            if (at == v.PlayerAt)
                words.Append(Tint("   ·   your car", Brass2));
            // The car on the left, its cut's job on the right, over the columns below them.
            Label(new Rect(28, DetailTop + 6, 516, 40), words.ToString(), DetailTitle);
            if (cut != null)
            {
                Fill(new Rect(556, DetailTop + 12, 8, 28), KindColor(cut));
                Label(new Rect(574, DetailTop + 6, 480, 40), CutWords(cut), RowText);
            }

            var y = DetailTop + 50;
            const float l = 28, r = 556;
            Pair(l, y, "CARGO", car.Cargo ?? (car.Loco ? Tint("—", Dim) : Tint("empty", Soft)));
            Pair(l, y + PairHeight, "WEIGHT", car.CargoMass > 0 ? $"{Tonnes(car.Mass)}{Tint($"   cargo {Tonnes(car.CargoMass)}", Soft)}" : Tonnes(car.Mass));
            Pair(l, y + PairHeight * 2, "LENGTH", Meters(car.Length));
            Pair(l, y + PairHeight * 3, "CONDITION", Condition(car));
            var notes = Notes(car);
            Pair(l, y + PairHeight * 4, "NOTES", notes.Length > 0 ? notes : Tint("—", Dim));

            var unit = car.Unit == BrakeUnit.InchesHg ? " in" : " " + Core.Units.UnitFormat.PressureUnit(TabletUnits.Weights);
            BrakePair(r, y, car, unit);
            string hand;
            if (BrakeRules.HandbrakeApplied(car))
                hand = $"{Tint("<b>on</b>", Brass2)}{Tint($"   wound {Percent(car.Handbrake)}", Soft)}";
            else
                hand = car.HasHandbrake ? Tint("off", Ok) : Tint("none", Dim);
            Pair(r, y + PairHeight, "HAND BRAKE", hand);
            Pair(r, y + PairHeight * 2, car.Unit == BrakeUnit.InchesHg ? "TRAIN PIPE" : "BRAKE PIPE", Reading(car.Pipe, car.Unit, unit));
            var reservoir = Reading(car.Reservoir, car.Unit, unit);
            switch (BrakeRules.Charge(car))
            {
                case ChargeState.Charged:
                    reservoir += Tint("   charged", Soft);
                    break;
                case ChargeState.Charging:
                    reservoir += Tint("   charging", Brass2);
                    break;
            }
            Pair(r, y + PairHeight * 3, car.Unit == BrakeUnit.InchesHg ? "CHAMBER" : car.MainReservoir ? "MAIN RES." : "RESERVOIR", reservoir);
            if (car.Mode != null)
                Pair(r, y + PairHeight * 4, "SETTING", car.Mode == "G" ? "G   " + Tint("goods", Soft) : car.Mode == "P" ? "P   " + Tint("passenger", Soft) : car.Mode);
        }

        private static void Pair(float x, float y, string label, string value)
        {
            Label(new Rect(x, y, 170, PairHeight), label, Heading21);
            Label(new Rect(x + 172, y, 340, PairHeight), value, RowText);
        }

        private static void BrakePair(float x, float y, CarFacts car, string unit)
        {
            Label(new Rect(x, y, 170, PairHeight), "BRAKE", Heading21);
            Color lamp;
            string text;
            if (car.CutOut == true)
            {
                lamp = Dim;
                text = Tint("cut out", Dim);
            }
            else if (double.IsNaN(car.Cylinder))
            {
                lamp = Dim;
                text = Tint("no reading", Dim);
            }
            else if (BrakeRules.Applied(car))
            {
                lamp = Brass2;
                text = $"{Tint("<b>on</b>", Brass2)}   {Pressure(car.Cylinder, car.Unit)}{Tint(unit + " in the cylinder", Soft)}";
            }
            else
            {
                lamp = Ok;
                text = Tint("off", Ok);
            }
            Lamp(x + 174, y + (PairHeight - 14) * 0.5f, 14, lamp);
            Label(new Rect(x + 196, y, 316, PairHeight), text, RowText);
        }

        private static string Reading(double value, BrakeUnit unit, string suffix) => double.IsNaN(value) ? Tint("—", Dim) : Pressure(value, unit) + Tint(suffix, Soft);

        private static string Condition(CarFacts car)
        {
            if (double.IsNaN(car.Health))
                return Tint("—", Dim);
            var body = Tint($"body {Percent(car.Health)}", car.Health < 0.5 ? Alarm : Cream);
            if (double.IsNaN(car.CargoHealth))
                return body;
            return body + Tint(", ", Dim) + Tint($"cargo {Percent(car.CargoHealth)}", car.CargoHealth < 0.5 ? Alarm : Cream);
        }

        /// <summary>What else to know about a car's brake: cut out, its valve cut out, or no air to work it.</summary>
        private static string Notes(CarFacts car)
        {
            words.Length = 0;
            if (car.CutOut == true)
                Note(Tint("brake cut out", Brass2));
            if (car.ValveCutOut)
                Note(Tint("brake valve cut out", Soft));
            if (BrakeRules.Charge(car) == ChargeState.NoAir)
                Note(Tint(car.Unit == BrakeUnit.InchesHg ? "no vacuum in the train pipe" : "no air in the brake pipe", Alarm));
            return words.ToString();
        }

        private static void Note(string text)
        {
            if (words.Length > 0)
                words.Append(Tint(", ", Dim));
            words.Append(text);
        }

        // ---- JOBS ------------------------------------------------------------

        private static readonly List<JobCard> jobs = new List<JobCard>();

        /// <summary>The taken jobs' next steps (#497), then the train's cuts from the loco end.</summary>
        private static void Jobs(TrainStatusPage page, TrainView v)
        {
            JobGuide.Read(v, jobs);
            var cuts = v?.Cuts.Count ?? 0;
            var list = page.ListPage;
            page.ListPages = StatusPages.Clamp(jobs.Count + cuts, CutsPerPage, ref list);
            page.ListPage = list;
            for (var i = 0; i < CutsPerPage; i++)
            {
                var index = page.ListPage * CutsPerPage + i;
                var r = new Rect(Left, CutsTop + i * CutStep, Width, CutHeight);
                if (index < jobs.Count)
                    StepCard(page, v, jobs[index], r);
                else if (index < jobs.Count + cuts)
                    CutCard(page, v, v.Cuts[index - jobs.Count], r);
                else
                    break;
            }
            words.Length = 0;
            if (page.ListPages > 1)
                words.Append($"Page {page.ListPage + 1} of {page.ListPages}   ·   ");
            if (jobs.Count > 0)
                words.Append(Count(jobs.Count, "job step", "job steps"));
            if (cuts > 0)
                words.Append(jobs.Count > 0 ? ", then " : "").Append(Count(cuts, "cut", "cuts")).Append(", from the loco end");
            Paging(page, words.Length > 0 ? words.ToString() : "No job taken");
        }

        private static void StepCard(TrainStatusPage page, TrainView v, JobCard card, Rect r)
        {
            Box(r, TabletSkin.Card);
            // A train Track Ahead follows is routed up to the cars, as LINE UP takes a cut to its next track.
            var routed = card.Step == JobStepKind.Fetch && card.Track >= 0 && v != null && v.Where != TrainWhere.Nearby;
            if (routed && Button(new Rect(r.xMax - 152, r.y + 10, 140, 56), "LINE UP", Plate))
            {
                var goal = JobGuide.GoalFor(card);
                if (goal != null)
                {
                    Map.TabletAhead.LineUp(goal);
                    page.Open(null);
                }
            }
            r.width -= routed ? 156f : 0f;
            Fill(new Rect(r.x + 3, r.y + 3, 10, r.height - 6), KindColor(card.Kind));
            words.Length = 0;
            words.Append("<b>").Append(card.JobId).Append("</b>  ").Append(Tint(card.Kind, Soft));
            Label(new Rect(r.x + 28, r.y + 4, r.width - 260, 38), words.ToString(), CutText);
            Label(new Rect(r.xMax - 228, r.y + 4, 214, 38), TimeWords(card.SecondsLeft), Soft22.With(TextAnchor.MiddleRight));
            words.Length = 0;
            var cars = Count(card.LogicCars.Count, "car", "cars");
            switch (card.Step)
            {
                case JobStepKind.HandIn:
                    words.Append("Every task done: hand the booklet in at a station office");
                    break;
                case JobStepKind.Load:
                case JobStepKind.Unload:
                    words.Append(card.Step == JobStepKind.Load ? "Load " : "Unload ").Append(cars).Append(" at ").Append(card.From ?? "the machine's track");
                    break;
                case JobStepKind.MoveOn:
                    words.Append("Move ").Append(cars).Append(" all the way onto ").Append(card.To ?? "the track");
                    break;
                case JobStepKind.Couple:
                    words.Append("Couple the job's ").Append(cars).Append(" together at ").Append(card.To ?? "the track");
                    break;
                case JobStepKind.HandBrake:
                    words.Append("Set a hand brake on the cars at ").Append(card.To ?? "the track");
                    break;
                case JobStepKind.Rerail:
                    words.Append("Rerail ").Append(cars);
                    if (card.To != null)
                        words.Append(", for ").Append(card.To);
                    break;
                default:
                    words.Append("Fetch ").Append(cars).Append(card.From != null ? " at " + card.From : " on the line");
                    if (card.To != null)
                        words.Append(", for ").Append(card.To);
                    break;
            }
            if (card.Mass > 0)
                words.Append(Tint("  ·  ", Dim)).Append(Tonnes(card.Mass)).Append(Tint("  ·  ", Dim)).Append(Meters(card.Length));
            Label(new Rect(r.x + 28, r.y + 40, r.width - 42, 32), words.ToString(), RowText);
        }

        /// <summary>The bonus time left, in the alarm color once it is over and amber under five minutes.</summary>
        private static string TimeWords(double seconds)
        {
            var text = JobSteps.TimeLeft(seconds);
            return text == null ? "" : seconds < 60 ? Tint(text, Alarm) : seconds < 300 ? Tint(text, Brass2) : text;
        }

        private static void CutCard(TrainStatusPage page, TrainView v, Cut cut, Rect r)
        {
            Box(r, TabletSkin.Card);
            // #338: a job's cut lines the route up to where its cars go next, in one press.
            var goal = LineUpGoal(v, cut);
            var button = goal != null ? 156f : 0f;
            if (goal != null && Button(new Rect(r.xMax - 152, r.y + 10, 140, 56), "LINE UP", Plate))
            {
                Map.TabletAhead.LineUp(goal);
                page.Open(null);
            }
            r.width -= button;
            Fill(new Rect(r.x + 3, r.y + 3, 10, r.height - 6), KindColor(cut));
            words.Length = 0;
            words.Append("<b>").Append(CutName(cut)).Append("</b>");
            if (cut.JobId != null)
            {
                words.Append("  ").Append(Tint(cut.Kind ?? "Job", Soft));
                if (cut.State != null)
                    words.Append(Tint(" · " + cut.State, Soft));
                var left = TimeWords(cut.SecondsLeft);
                if (left.Length > 0)
                    words.Append(Tint(" · ", Soft)).Append(left);
            }
            Label(new Rect(r.x + 28, r.y + 4, r.width - 260, 38), words.ToString(), CutText);
            var span = cut.Count == 1 ? $"car {cut.First + 1}" : $"cars {cut.First + 1}–{cut.Last + 1}";
            Label(new Rect(r.xMax - 228, r.y + 4, 214, 38), span, Soft22.With(TextAnchor.MiddleRight));
            words.Length = 0;
            if (cut.To != null)
                words.Append(cut.To).Append(Tint("  ·  ", Dim));
            words.Append(Vehicles(cut)).Append(Tint("  ·  ", Dim)).Append(Tonnes(cut.Mass));
            if (cut.CargoMass > 0)
                words.Append(Tint($" (cargo {Tonnes(cut.CargoMass)})", Soft));
            words.Append(Tint("  ·  ", Dim)).Append(Meters(cut.Length));
            Label(new Rect(r.x + 28, r.y + 40, r.width - 42, 32), words.ToString(), RowText);
        }

        /// <summary>
        /// The goal a job's cut moves to next, which LINE UP routes Track Ahead
        /// to and sets the switches for (#338); null for a cut with nothing to
        /// move, or a train Track Ahead doesn't follow (one the player only stands by).
        /// </summary>
        private static Map.AheadGoal LineUpGoal(TrainView v, Cut cut)
        {
            var network = Map.MapWorld.Network;
            if (cut.JobId == null || network == null || v.Where == TrainWhere.Nearby || cut.First < 0 || cut.Last >= v.Cars.Count)
                return null;
            lineUpCars.Clear();
            for (var i = cut.First; i <= cut.Last; i++)
                lineUpCars.Add(v.Cars[i]);
            return Map.AheadGoal.ForCars(network, lineUpCars);
        }

        private static readonly List<TrainCar> lineUpCars = new List<TrainCar>();

        // ---- Shared ----------------------------------------------------------

        private static void Paging(TrainStatusPage page, string text)
        {
            Label(PageWords, text, Soft22.With(TextAnchor.MiddleCenter));
            if (page.ListPages > 1)
                Plates(page, "▲", "▼");
        }

        /// <summary>The previous and next plates, a page each.</summary>
        private static void Plates(TrainStatusPage page, string previous, string next)
        {
            if (Button(Prev, previous, Plate, page.ListPage > 0))
            {
                page.ListPage--;
                Changed();
            }
            if (Button(Next, next, Plate, page.ListPage < page.ListPages - 1))
            {
                page.ListPage++;
                Changed();
            }
        }

        /// <summary>The scroll wheel's step through a tab's pages; whether it turned one.</summary>
        internal static bool Turn(TrainStatusPage page, int step)
        {
            var next = Math.Max(0, Math.Min(page.ListPages - 1, page.ListPage + step));
            if (next == page.ListPage)
                return false;
            page.ListPage = next;
            return true;
        }

        /// <summary>A cut's name and its job: its kind, whether it is taken, and where its cars go next.</summary>
        private static string CutWords(Cut cut)
        {
            words.Length = 0;
            words.Append("<b>").Append(CutName(cut)).Append("</b>");
            if (cut.JobId != null)
            {
                words.Append("  ").Append(Tint(cut.Kind ?? "Job", Soft));
                if (cut.State != null)
                    words.Append(Tint(" · " + cut.State, Soft));
                if (cut.To != null)
                    words.Append("  ").Append(cut.To);
            }
            return words.ToString();
        }

        private static string Vehicles(Cut cut) => cut.AllLocos ? Count(cut.Count, "loco", "locos") : Count(cut.Count, "car", "cars");

        private static string CutName(Cut cut) => cut.JobId ?? (cut.AllLocos ? (cut.Count == 1 ? "Loco" : "Locos") : "No job");

        private static Color KindColor(Cut cut)
        {
            return cut.JobId == null ? (cut.AllLocos ? Brass : Dim) : KindColor(cut.Kind);
        }

        private static Color KindColor(string kind)
        {
            switch (kind)
            {
                case "Freight haul":
                    return FreightHaul;
                case "Logistical haul":
                    return LogisticHaul;
                case "Shunting load":
                    return ShuntLoad;
                case "Shunting unload":
                    return ShuntUnload;
                case TrainStatusReader.WaybillKind:
                    return FreightHaul;
                default:
                    return Soft;
            }
        }

        /// <summary>A weight in tonnes, or US short tons (#352).</summary>
        private static string Tonnes(double kg) => Core.Units.UnitFormat.Mass(kg, TabletUnits.Weights);

        private static string Meters(double m) =>
            TabletUnits.Lengths ? Core.Units.UnitFormat.LongLength(m, true, "F2") : m >= 1000 ? $"{m / 1000:F2} km" : $"{m:F0} m";

        /// <summary>A brake reading: inches of mercury whole, air in bar to a tenth or psi whole (#352).</summary>
        private static string Pressure(double value, BrakeUnit unit) => unit == BrakeUnit.InchesHg ? $"{Math.Max(0, value):F0}" : Core.Units.UnitFormat.Pressure(Math.Max(0, value), TabletUnits.Weights);

        private static string Percent(double fraction) => $"{Math.Floor(fraction * 100):F0}%";

        private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
    }
}
