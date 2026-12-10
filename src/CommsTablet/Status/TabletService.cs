using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using CommsTablet.Core.Service;
using CommsTablet.Tablet;
using UnityEngine;
using static CommsTablet.Tablet.TabletSkin;

namespace CommsTablet.Status
{
 internal static class TabletService
    {
        private const float Left = 12, Width = 1056, Top = 136, Pad = 16, Row = 32;
        // SERVICE has no list to page, so it takes the room down to the status strip (the other tabs' page line).
        private const float HeadTop = 136, IdentityTop = 88, IdentityHeight = 42, DrawHeight = 210, FootTop = 794, Bottom = 840;
        private const float ColLeft = Left + Pad, ColWidth = 500, ColRight = Left + 532, ColRightWidth = 508;

        private static readonly Color Track = Hex("2b241d"), Alarm = Hex("ff7b5c");
        private static readonly Color Rail = Hex("4a4138"), Frame = Hex("2e2721"), Body = Hex("4f463d"), Edge = Hex("7a7062"), WheelOk = Hex("6e655a"), Window = Hex("191512"), CoalBlack = Hex("1c1916");
        private static Look heading21, row25, soft22, small19, cap17;
        private static Look Heading21 => heading21 ?? (heading21 = Section.Sized(21, 16));
        private static Look Row25 => row25 ?? (row25 = Small.Sized(25, 15));
        private static Look Soft22 => soft22 ?? (soft22 = SoftText.Sized(22, 14));
        private static Look Small19 => small19 ?? (small19 = Small.Sized(22, 13));
        private static Look wrap19;
        private static Look Wrap19
        {
            get
            {
                if (wrap19 == null)
                {
                    wrap19 = Small19.With(TextAnchor.UpperLeft);
                    wrap19.Wrap = true;
                }
                return wrap19;
            }
        }
        private static Look Cap17 => cap17 ?? (cap17 = SoftText.Sized(17, 11).With(TextAnchor.MiddleCenter));

        private static ServiceView shown;
        /// <summary>The loco shown, kept across reads; null opens on the preferred one.</summary>
        private static TrainCar selected;
        private static PowerUnit unit;
        private static readonly StringBuilder sb = new StringBuilder(160);
        private static readonly List<(string Name, bool Ok)> checks = new List<(string, bool)>();
        private static readonly List<(float X, string Text, Color Color)> captions = new List<(float, string, Color)>();
        private static readonly List<ServiceWarning> sideWarnings = new List<ServiceWarning>();
        /// <summary>Where the drawing's card starts: under the arrows with more than one loco, else at the top (the app's own header names the loco).</summary>
        private static float drawTop;

#if !PUBLIC_RELEASE
        internal static ServiceView ShownForTest => shown;
        internal static PowerUnit UnitForTest => unit;
        internal static IReadOnlyList<(string Name, bool Ok)> ChecksForTest => checks;
        internal static void SelectForTest(TrainCar car) => selected = car;
#endif

        internal static void Forget()
        {
            shown = null;
            selected = null;
            unit = null;
            ServiceReader.Forget();
            LocoOutline.Forget();
            Map.ServiceStops.Forget();
        }

        /// <summary>
        /// Draws the tab; true when it drew the identity row itself (more than
        /// one loco: the one shown, its place, the arrows), so the app's own
        /// row, naming the lead loco, is left out.
        /// </summary>
        internal static bool Draw(TrainView v, string brakes)
        {
            shown = ServiceReader.Read(v, true, selected);
            unit = null;
            if (shown == null)
                return false;
            if (shown.Units.Count == 0)
            {
                Box(new Rect(Left, HeadTop, Width, 2 * Row + 24), Card);
                Label(new Rect(Left + Pad, HeadTop + 8, Width - 2 * Pad, Row + 4), "No loco in this train", Row25);
                Label(new Rect(Left + Pad, HeadTop + 12 + Row, Width - 2 * Pad, Row), "Couple an engine to see its fuel, water and condition", Soft22);
                return false;
            }
            var at = shown.Units.FindIndex(x => x.Car == selected);
            if (at < 0)
            {
                at = shown.Preferred;
                selected = shown.Units[at].Car;
            }
            unit = shown.Units[at];
            drawTop = HeadTop;
            var many = shown.Units.Count > 1;
            if (many)
                Header(v, at, brakes);
            Drawing(new Rect(Left, drawTop, Width, DrawHeight));
            // The detail card as tall as what it holds, the pre-run check under it; never past the status strip.
            var detailTop = drawTop + DrawHeight + 8;
            Lines(unit);
            var footTop = Mathf.Min(FootTop, detailTop + DetailHeight(unit) + 8);
            Detail(new Rect(Left, detailTop, Width, footTop - detailTop - 8));
            Footer(v, footTop);
            return many;
        }

        /// <summary>The status strip on the SERVICE tab: the worst warning of any loco, the train's brakes among them, else ready.</summary>
        internal static string StatusLine()
        {
            var s = shown;
            if (s == null)
                return null;
            var worst = ServiceRules.Worst(s.Warnings);
            if (worst.HasValue)
                return s.Warnings.Count > 1 ? $"{worst.Value.Text}  (+{s.Warnings.Count - 1} more)" : worst.Value.Text;
            return s.Units.Count > 0 ? "Nothing wants doing: supplies, condition and brakes fine" : null;
        }

        // ---- The header: which loco, the arrows, the consist's outlines ---------------

        /// <summary>
        /// The identity row with more than one loco, in place of the app's: the
        /// loco shown and its place in the train, the consist's outlines (the
        /// one shown framed), ◄ 1 of 2 ►, and the brakes at the right.
        /// </summary>
        private static void Header(TrainView v, int at, string brakes)
        {
            var u = unit;
            var n = shown.Units.Count;
            var who = v.PlayerAt >= 0 && v.Cars[v.PlayerAt] is TrainCar on && (on == u.Car || on == u.Tender) ? "the engine you are on"
                : u.Car == v.Lead ? "the lead loco" : $"loco {at + 1} in the train";
            var y = IdentityTop;
            var h = IdentityHeight;
            var brakesRect = new Rect(Left + Width - 196, y, 192, h);
            Label(brakesRect, brakes, Soft22.Sized(22, 13).With(TextAnchor.MiddleRight));
            var next = new Rect(brakesRect.x - 64, y, 56, h);
            var count = new Rect(next.x - 84, y, 84, h);
            var prev = new Rect(count.x - 56, y, 56, h);
            if (Button(prev, "◄", Plate))
            {
                selected = shown.Units[(at + n - 1) % n].Car;
                Changed();
            }
            Label(count, $"{at + 1} of {n}", Row25.With(TextAnchor.MiddleCenter));
            if (Button(next, "►", Plate))
            {
                selected = shown.Units[(at + 1) % n].Car;
                Changed();
            }
            // The consist's outlines in train order, in at most 200 pixels.
            var step = Mathf.Min(58f, 200f / n);
            var w = step - 6;
            var x = prev.x - 12 - n * step;
            for (var k = 0; k < n; k++, x += step)
            {
                var r = new Rect(x, y + 10, w, 22);
                if (k == at)
                    Round(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), Brass2);
                Mini(shown.Units[k], r);
            }
            Label(new Rect(16, y, x - n * step - 16 - 8, h),
                $"<b>{u.Id}</b>  {Tint(u.Type, Soft)}   {Tint("·", Dim)}   {who}", Row25.Sized(27, 16));
        }

        /// <summary>A loco's outline in a few pixels: its body colored by its worst warning.</summary>
        private static void Mini(PowerUnit u, Rect r)
        {
            Fill(r, Frame);
            var worst = u.Worst;
            var tint = worst == null ? WheelOk : worst.Value.Urgency == Urgency.Act ? Alarm : Brass2;
            if (u.Shape == LocoShape.Steam || u.Shape == LocoShape.TankEngine)
            {
                Round(new Rect(r.x + 3, r.y + 8, r.width * 0.55f, 12), tint);
                Fill(new Rect(r.x + r.width * 0.45f, r.y + 4, r.width * 0.15f, 16), tint);
                Fill(new Rect(r.x + r.width * 0.64f, r.y + 7, r.width * 0.32f, 13), tint);
            }
            else
            {
                Fill(new Rect(r.x + 3, r.y + 9, r.width - 6, 11), tint);
                Fill(new Rect(r.x + r.width * 0.55f, r.y + 4, r.width * 0.2f, 16), tint);
            }
        }

        // ---- The drawing ------------------------------------------------------------

        // ---- Metres to pixels: each car's front (+z) at the left, the rail at the ground ----

        private static float px, carLeft, carFront, ground;

        private static void Place(LocoOutline o, float left)
        {
            carLeft = left;
            carFront = o.Front;
        }

        private static float X(float z) => carLeft + (carFront - z) * px;
        private static float Y(float y) => ground - y * px;

        /// <summary>A part between two places along the car and two heights, in pixels.</summary>
        private static Rect M(float z1, float z2, float y1, float y2)
            => Rect.MinMaxRect(X(Mathf.Max(z1, z2)), Y(Mathf.Max(y1, y2)), X(Mathf.Min(z1, z2)), Y(Mathf.Min(y1, y2)));

        /// <summary>A rect grown about its center to at least a size, for gauges on small parts.</summary>
        private static Rect AtLeast(Rect r, float w, float h)
        {
            var c = r.center;
            return new Rect(c.x - Mathf.Max(w, r.width) / 2, c.y - Mathf.Max(h, r.height) / 2, Mathf.Max(w, r.width), Mathf.Max(h, r.height));
        }

        private static Rect Inset(Rect r, float by) => new Rect(r.x + by, r.y + by, Mathf.Max(4, r.width - 2 * by), Mathf.Max(4, r.height - 2 * by));

        private static void Drawing(Rect card)
        {
            Box(card, Card);
            captions.Clear();
            var art = new Rect(card.x + 20, card.y + 14, 640, card.height - 62);
            ground = art.yMax;
            Fill(new Rect(card.x + 12, ground, 660, 3), Rail);
            var loco = LocoOutline.Of(unit.Car);
            var tender = unit.Shape == LocoShape.Steam ? LocoOutline.Of(unit.Tender) : null;
            const float Gap = 0.9f;
            var length = loco.Length + (tender != null ? Gap + tender.Length : 0);
            var height = Mathf.Max(loco.Top, tender != null ? tender.Top : 0) + 0.3f;
            px = Mathf.Min(art.width / length, art.height / height, 46f);
            var left = art.x + (art.width - length * px) / 2;
            Place(loco, left);
            switch (unit.Shape)
            {
                case LocoShape.Steam:
                    Steam(loco, false);
                    break;
                case LocoShape.TankEngine:
                    Steam(loco, true);
                    break;
                case LocoShape.Tender:
                    TenderCar(loco, true);
                    break;
                default:
                    Diesel(loco, unit.Shape == LocoShape.Electric);
                    break;
            }
            if (tender != null)
            {
                Place(tender, left + (loco.Length + Gap) * px);
                TenderCar(tender, false);
            }
            Captions(card);
            Side(new Rect(card.x + 690, card.y + 10, card.width - 706, card.height - 20));
        }

        /// <summary>
        /// The captions under the rail in two rows, each under its part where
        /// it fits, else beside the one before; a tick from the rail down to
        /// each caption that sits under its part.
        /// </summary>
        private static void Captions(Rect card)
        {
            captions.Sort((a, b) => a.X.CompareTo(b.X));
            var lastRight = new[] { float.NegativeInfinity, float.NegativeInfinity };
            float minX = card.x + 8, maxX = card.x + 676;
            placed.Clear();
            foreach (var (x, text, color) in captions)
            {
                var w = text.Length * 8.6f + 10;
                var cx = Mathf.Clamp(x, minX + w / 2, maxX - w / 2);
                var row = cx - w / 2 >= lastRight[0] + 6 ? 0 : cx - w / 2 >= lastRight[1] + 6 ? 1 : -1;
                if (row < 0)
                {
                    row = lastRight[0] <= lastRight[1] ? 0 : 1;
                    cx = Mathf.Min(lastRight[row] + 6 + w / 2, maxX - w / 2);
                }
                lastRight[row] = cx + w / 2;
                placed.Add((x, new Rect(cx - w / 2, ground + 8 + row * 19, w, 20), row, text, color));
            }
            foreach (var p in placed)
            {
                if (Mathf.Abs(p.Rect.center.x - p.X) > p.Rect.width / 2 - 4)
                    continue;
                var crossed = false;
                foreach (var q in placed)
                    if (p.Row == 1 && q.Row == 0 && p.X > q.Rect.x - 2 && p.X < q.Rect.xMax + 2)
                        crossed = true;
                if (!crossed)
                    Fill(new Rect(p.X - 1, ground + 3, 2, 5 + p.Row * 19), Edge);
            }
            foreach (var p in placed)
                Label(p.Rect, p.Text, Cap17.Tinted(p.Color));
        }

        private static readonly List<(float X, Rect Rect, int Row, string Text, Color Color)> placed = new List<(float, Rect, int, string, Color)>();

        /// <summary>The warnings beside the drawing, worst first, else ready; the pit stop's price under them.</summary>
        private static void Side(Rect r)
        {
            // This loco's warnings, and the train's brakes, which the footer's lamp shows too.
            sideWarnings.Clear();
            sideWarnings.AddRange(unit.Warnings);
            if (shown.Brakes != null)
                sideWarnings.Add(new ServiceWarning(Urgency.Watch, shown.Brakes));
            var w = sideWarnings;
            if (w.Count == 0)
            {
                Label(new Rect(r.x, r.y, r.width, 32), Tint("<b>READY TO RUN</b>", Ok), Heading21);
                Label(new Rect(r.x, r.y + 32, r.width, 60), "Supplies and parts fine", Soft22);
            }
            else
            {
                Label(new Rect(r.x, r.y, r.width, 30), w[0].Urgency == Urgency.Act ? Tint("<b>NEEDS DOING</b>", Alarm) : Tint("<b>KEEP AN EYE ON</b>", Brass2), Heading21);
                var y = r.y + 32;
                var shownLines = Math.Min(w.Count, 4);
                for (var k = 0; k < shownLines; k++, y += 28)
                {
                    var text = k == shownLines - 1 && w.Count > shownLines ? $"{w[k].Text}  +{w.Count - shownLines}" : w[k].Text;
                    Lamp(r.x, y + 9, 10, w[k].Urgency == Urgency.Act ? Alarm : Brass2);
                    Label(new Rect(r.x + 18, y, r.width - 18, 28), text, Small19);
                }
            }
            if (shown.Priced && unit.TopUpCost + unit.RepairCost >= 0.5)
                Label(new Rect(r.x, r.yMax - 30, r.width, 30), Tint($"Fill and repair at a pit stop: about {PitStopCost.Money(unit.TopUpCost + unit.RepairCost)}", Soft), Small19);
        }

        private static Color Band(int band) => band == 2 ? Alarm : band == 1 ? Brass2 : Ok;

        private static int SupplyBand(SupplyLevel s)
        {
            if (s == null)
                return 0;
            var n = s.Normalized;
            var level = ServiceRules.Band(n, ServiceRules.LowLevel, ServiceRules.VeryLow);
            if (!ServiceRules.HasRange(s.Kind) || double.IsNaN(s.SecondsLeft))
                return level;
            return Math.Max(level, s.SecondsLeft < ServiceRules.VeryLowTime ? 2 : s.SecondsLeft < ServiceRules.LowTime ? 1 : 0);
        }

        private static int PartBand(double health) => ServiceRules.Band(health, ServiceRules.Worn, ServiceRules.BadlyWorn);

        private static SupplyLevel Supply(Supply kind) => unit.Supplies.Find(s => s.Kind == kind);

        /// <summary>A gauge drawn into a part: its frame, and its level filling from the bottom (or the left), in its band's color.</summary>
        private static void Gauge(Rect r, SupplyLevel s, string name, bool across = false)
        {
            Fill(r, Track);
            var n = s != null ? s.Normalized : double.NaN;
            var band = SupplyBand(s);
            if (!double.IsNaN(n))
            {
                var f = Mathf.Clamp01((float)n);
                if (across)
                    Fill(new Rect(r.x, r.y, r.width * f, r.height), Band(band));
                else
                    Fill(new Rect(r.x, r.yMax - r.height * f, r.width, r.height * f), Band(band));
            }
            Edges(r, Edge);
            captions.Add((r.center.x, $"{name} {(double.IsNaN(n) ? "—" : ServiceRules.Percent(n))}", band > 0 ? Band(band) : Soft));
        }

        /// <summary>A part's health as a caption, colored by its band, under where it is drawn.</summary>
        private static void PartCaption(float x, string name, double health)
        {
            if (double.IsNaN(health))
                return;
            var band = PartBand(health);
            captions.Add((x, $"{name} {ServiceRules.Percent(health)}", band > 0 ? Band(band) : Soft));
        }

        private static Color PartColor(double health, Color good)
        {
            var band = PartBand(health);
            return band == 0 || double.IsNaN(health) ? good : Band(band);
        }

        private static void Edges(Rect r, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, 2), c);
            Fill(new Rect(r.x, r.yMax - 2, r.width, 2), c);
            Fill(new Rect(r.x, r.y, 2, r.height), c);
            Fill(new Rect(r.xMax - 2, r.y, 2, r.height), c);
        }

        private static void Wheel(float cx, float ground, float radius, Color c)
        {
            Lamp(cx - radius, ground - 2 * radius, 2 * radius, c);
            Lamp(cx - radius * 0.35f, ground - radius * 1.35f, radius * 0.7f, Frame);
        }

        /// <summary>A badge over the loco with its worst warning's color.</summary>
        private static void Badge(float x, float y)
        {
            var worst = unit.Worst;
            if (worst == null)
                return;
            y = Mathf.Max(y, drawTop + 6);
            Lamp(x, y, 30, worst.Value.Urgency == Urgency.Act ? Alarm : Brass2);
            Label(new Rect(x, y, 30, 30), "<b>!</b>", Row25.With(TextAnchor.MiddleCenter).Tinted(Frame));
        }

        private static void BodyBox(Rect r) => BodyBox(r, unit.Body);

        private static void BodyBox(Rect r, double health)
        {
            Fill(r, Body);
            Edges(r, PartColor(health, Edge));
        }

        /// <summary>
        /// The running gear as the car has it: a wheel at each axle as big as
        /// its wheel, the coupling rods its drivers share, a frame along each
        /// bogie of two or more axles; the wheels' caption under them.
        /// </summary>
        private static void Running(LocoOutline o, Color wheels, bool caption)
        {
            var axles = o.Axles;
            foreach (var a in axles)
                Wheel(X(a.Z), ground, a.Radius * px, wheels);
            for (var k = 0; k + 1 < axles.Count; k++)
                if (axles[k].RodToNext)
                {
                    var y = Y(axles[k].Radius * 0.55f);
                    Fill(Rect.MinMaxRect(X(axles[k].Z) - 3, y - 2, X(axles[k + 1].Z) + 3, y + 3), Edge);
                }
            for (var s = 0; s < axles.Count;)
            {
                var e = s;
                var rods = false;
                while (e + 1 < axles.Count && axles[e + 1].Bogie == axles[s].Bogie)
                    rods |= axles[e++].RodToNext;
                if (e > s && !rods)
                {
                    var r = Mathf.Max(axles[s].Radius, axles[e].Radius);
                    Fill(M(axles[s].Z + r * 0.8f, axles[e].Z - r * 0.8f, r * 0.8f, r * 1.3f), Hex("3a332c"));
                }
                s = e + 1;
            }
            if (caption)
                PartCaption((X(axles[0].Z) + X(axles[axles.Count - 1].Z)) / 2, "wheels", unit.Wheels);
        }

        /// <summary>
        /// A diesel or battery loco to its measure: frame, cab where its
        /// windows are, hoods to either side (a railcar's bed behind), the
        /// engine's grille in the long hood, the fuel tank under the frame
        /// between the bogies where there is room (else in the hood), sand on
        /// the hood, the engine oil in the short hood, the electrics on the cab.
        /// </summary>
        private static void Diesel(LocoOutline o, bool electric)
        {
            var deck = Mathf.Max(1.1f, 2 * o.MaxRadius + 0.15f);
            var top = Mathf.Max(o.Top, deck + 1.2f);
            Fill(M(o.Front, o.Rear, deck - 0.3f, deck), Frame);
            // The fuel tank: between the bogies, in the widest gap between wheels.
            var tankFront = float.NaN;
            var tankRear = float.NaN;
            if (!electric && deck - 0.35f - 0.3f >= 0.3f)
            {
                var best = 1.8f;
                for (var k = 0; k + 1 < o.Axles.Count; k++)
                {
                    var a = o.Axles[k];
                    var b = o.Axles[k + 1];
                    var gap = a.Z - a.Radius - (b.Z + b.Radius);
                    if (gap > best)
                    {
                        best = gap;
                        tankFront = a.Z - a.Radius - 0.25f;
                        tankRear = b.Z + b.Radius + 0.25f;
                    }
                }
            }
            Running(o, PartColor(unit.Wheels, WheelOk), true);
            // Cab, hoods.
            var hoodTop = !float.IsNaN(o.BedTop) ? Mathf.Clamp(o.BedTop, deck + 0.3f, top - 0.4f) : deck + (top - deck) * 0.68f;
            float cf = o.Front, cr = o.Rear;
            if (o.HasCab)
            {
                cf = Mathf.Min(o.CabFront, o.Front);
                cr = Mathf.Max(o.CabRear, o.Rear);
            }
            var front = (F: o.Front, R: cf);
            var rear = (F: cr, R: o.Rear);
            if (front.F - front.R >= 0.3f)
                BodyBox(M(front.F, front.R, deck, hoodTop));
            if (rear.F - rear.R >= 0.3f)
                BodyBox(M(rear.F, rear.R, deck, hoodTop));
            var cab = M(cf, cr, deck, top);
            BodyBox(cab);
            if (o.HasCab)
                Fill(M(cf - 0.25f, Mathf.Min(cf - 0.6f, cr + 0.25f), top - Mathf.Min(1.2f, (top - deck) * 0.45f), top - 0.35f), Window);
            // The long hood holds the engine (or the batteries), the short one the oil.
            var hasHood = Mathf.Max(front.F - front.R, rear.F - rear.R) >= 0.5f;
            var lng = !hasHood ? (F: o.Front, R: o.Rear) : front.F - front.R >= rear.F - rear.R ? front : rear;
            var shrt = !hasHood ? lng : front.F - front.R >= rear.F - rear.R ? rear : front;
            var lngTop = hasHood ? hoodTop : top;
            var lngLen = lng.F - lng.R;
            if (electric)
            {
                var battery = Supply(Core.Service.Supply.Battery);
                if (battery != null)
                {
                    var cell = M(lng.F - lngLen * 0.15f, lng.R + lngLen * 0.15f, deck + 0.2f, lngTop - 0.2f);
                    var across = cell.width >= 70;
                    Gauge(across ? new Rect(cell.x, cell.center.y - 11, cell.width, 22) : AtLeast(Inset(cell, 2), 18, 30), battery, "battery", across);
                }
                if (!double.IsNaN(unit.Engine))
                    PartCaption(X((o.Axles[0].Z + o.Axles[o.Axles.Count - 1].Z) / 2) + 70, "motors", unit.Engine);
            }
            else
            {
                var underFrame = !float.IsNaN(tankFront);
                // The grille along the long hood; with no room under the frame the fuel tank beside it.
                var grille = underFrame ? M(lng.F - lngLen * 0.18f, lng.R + lngLen * 0.18f, deck + 0.3f, lngTop - 0.3f)
                    : lng.F == o.Front ? M(lng.F - lngLen * 0.1f, lng.F - lngLen * 0.48f, deck + 0.3f, lngTop - 0.3f)
                    : M(lng.R + lngLen * 0.1f, lng.R + lngLen * 0.4f, deck + 0.3f, lngTop - 0.3f);
                Fill(grille, PartColor(unit.Engine, Hex("3a332c")));
                for (var gx = grille.x + 6; gx < grille.xMax - 4; gx += 10)
                    Fill(new Rect(gx, grille.y + 4, 3, Mathf.Max(2, grille.height - 8)), Frame);
                PartCaption(grille.center.x, "engine", unit.Engine);
                var fuel = Supply(Core.Service.Supply.Fuel);
                if (fuel != null)
                {
                    var r = underFrame ? M(tankFront, tankRear, 0.3f, deck - 0.35f)
                        : lng.F == o.Front ? M(lng.F - lngLen * 0.56f, lng.R + lngLen * 0.24f, deck + 0.3f, lngTop - 0.3f)
                        : M(lng.F - lngLen * 0.24f, lng.R + lngLen * 0.44f, deck + 0.3f, lngTop - 0.3f);
                    Gauge(new Rect(r.x, r.center.y - Mathf.Min(11, r.height / 2), r.width, Mathf.Min(22, r.height)), fuel, fuel.Name.ToLowerInvariant(), true);
                }
                var oil = Supply(Core.Service.Supply.Oil);
                if (oil != null)
                {
                    // In the short hood, else in the long one's cab end, clear of the fuel.
                    var at = shrt.F - shrt.R >= 0.5f ? (shrt.F + shrt.R) / 2 : lng.F == o.Front ? lng.R + lngLen * 0.1f : lng.F - lngLen * 0.1f;
                    Gauge(AtLeast(M(at + 0.15f, at - 0.15f, deck + 0.25f, Mathf.Min(hoodTop, top) - 0.3f), 14, 24), oil, oil.Name.ToLowerInvariant());
                }
            }
            // The electrics, a panel on the cab under its window.
            if (!double.IsNaN(unit.Electrics) && o.HasCab)
            {
                var panel = AtLeast(M(cf - 0.3f, cf - 0.8f, deck + 0.3f, deck + 0.9f), 16, 20);
                Fill(panel, PartColor(unit.Electrics, Hex("3a332c")));
                Edges(panel, Edge);
                PartCaption(panel.center.x, "electrics", unit.Electrics);
            }
            // Sand on the long hood's outer end.
            var sand = Supply(Core.Service.Supply.Sand);
            if (sand != null)
            {
                var outer = lng.F == o.Front ? o.Front - 0.25f : o.Rear + 0.85f;
                Gauge(AtLeast(M(outer, outer - 0.6f, lngTop, lngTop + 0.45f), 20, 18), sand, "sand");
            }
            Badge(cab.xMax - 16, cab.y - 24);
        }

        /// <summary>
        /// A steam engine to its measure, smokebox to the left: its wheels on
        /// their axles (the S060's six coupled, the S282's pony, eight drivers
        /// and trailing truck), the cylinders ahead of the drivers, boiler,
        /// stack, dome and sandbox, the cab where its windows are with the
        /// water glass in it; a tank engine's side tanks along the boiler with
        /// its water, and its bunker behind the cab with its coal.
        /// </summary>
        private static void Steam(LocoOutline o, bool tank)
        {
            var r = o.MaxRadius;
            var deck = Mathf.Max(1.15f, 2 * r + 0.12f);
            var top = Mathf.Max(o.Top, deck + 1.6f);
            float cf, cr;
            if (o.HasCab)
            {
                cf = Mathf.Min(o.CabFront, o.Front - 2f);
                cr = Mathf.Max(o.CabRear, o.Rear);
            }
            else
            {
                cr = o.Rear + (tank ? o.Length * 0.1f : 0.1f);
                cf = cr + Mathf.Min(3.2f, o.Length * 0.25f);
            }
            if (tank && cr - o.Rear < 0.5f && cf - cr > 2f)
                cr = o.Rear + 0.5f;
            var wheels = PartColor(unit.Wheels, WheelOk);
            Fill(M(o.Front - 0.1f, o.Rear, deck - 0.15f, deck), Frame);
            // The cylinders ahead of the leading driver.
            LocoOutline.Axle lead = o.Axles[0];
            foreach (var a in o.Axles)
                if (a.Radius >= r * 0.85f)
                {
                    lead = a;
                    break;
                }
            var cyl0 = lead.Z + lead.Radius + 0.15f;
            var cyl1 = Mathf.Min(o.Front - 0.3f, cyl0 + 1.1f);
            if (cyl1 - cyl0 < 0.5f)
                cyl0 = cyl1 - 0.6f;
            var cylinders = M(cyl1, cyl0, 0.5f, deck - 0.2f);
            Fill(cylinders, PartColor(unit.Engine, Hex("3a332c")));
            Edges(cylinders, Edge);
            PartCaption(cylinders.center.x, "engine", unit.Engine);
            Running(o, wheels, true);
            // Boiler, smokebox, stack, dome.
            var bd = Mathf.Min(1.7f, (top - deck) * 0.62f);
            var boilerFront = o.Front - 0.3f;
            Round(M(boilerFront, cf, deck - 0.05f, deck + bd), PartColor(unit.Body, Body));
            Fill(M(boilerFront, boilerFront - 0.9f, deck + 0.05f, deck + bd - 0.05f), Hex("2a241f"));
            var stack = boilerFront - 0.5f;
            Fill(M(stack + 0.26f, stack - 0.26f, deck + bd - 0.1f, top - 0.1f), Body);
            Fill(M(stack + 0.34f, stack - 0.34f, top - 0.3f, top - 0.1f), Body);
            var dome = stack - (stack - cf) * 0.4f;
            Round(M(dome + 0.42f, dome - 0.42f, deck + bd - 0.2f, deck + bd + 0.42f), Body);
            // The sandbox on the boiler behind the dome.
            var sand = Supply(Core.Service.Supply.Sand);
            if (sand != null)
            {
                var at = (dome + cf) / 2;
                Gauge(AtLeast(M(at + 0.3f, at - 0.3f, deck + bd - 0.05f, deck + bd + 0.45f), 18, 18), sand, "sand");
            }
            if (tank)
            {
                // The side tanks along the boiler, its water in them; its top below the boiler's, as the S060's are.
                var front = Mathf.Min(o.Front - 1.4f, lead.Z + 0.5f);
                var tanks = M(front, cf, deck - 0.1f, deck + bd * 0.82f);
                BodyBox(tanks);
                var water = Supply(Core.Service.Supply.Water);
                if (water != null)
                {
                    var inner = Inset(tanks, 8);
                    Gauge(new Rect(inner.x, inner.center.y - Mathf.Min(12, inner.height / 2), inner.width, Mathf.Min(24, inner.height)), water, "water", true);
                }
            }
            // The cab.
            var cab = M(cf, cr, deck - 0.1f, top);
            BodyBox(cab);
            Fill(M(cf - 0.25f, cf - 0.25f - Mathf.Min(0.9f, (cf - cr) * 0.35f), top - 1.05f, top - 0.4f), Window);
            // The water glass: Realistic Firing's when it runs the boiler, else the stock boiler's level.
            var rf = FiringLink.Section(unit.Firing, "boiler");
            var glass = rf != null ? FiringLink.Number(rf, "glassPct") / 100.0 : unit.BoilerWater;
            if (!double.IsNaN(glass))
            {
                var gx = X(cr + (cf - cr) * 0.35f);
                var tube = Rect.MinMaxRect(gx - 7, Y(top - 1.0f), gx + 7, Y(deck + 0.3f));
                Fill(tube, Track);
                var level = (float)Math.Max(0, Math.Min(1, glass));
                var glassBand = glass < 0.15 ? 2 : glass < 0.3 ? 1 : 0;
                Fill(new Rect(tube.x, tube.yMax - tube.height * level, tube.width, tube.height * level), glassBand == 0 ? Hex("6aa8d8") : Band(glassBand));
                Edges(tube, Edge);
                captions.Add((tube.center.x, $"glass {ServiceRules.Percent(glass)}", glassBand > 0 ? Band(glassBand) : Soft));
            }
            if (tank && cr - o.Rear >= 0.3f)
            {
                // The bunker behind the cab, its coal in it.
                var bunker = M(cr, o.Rear, deck - 0.1f, deck + (top - deck) * 0.55f);
                BodyBox(bunker);
                var coal = Supply(Core.Service.Supply.Coal) ?? Supply(Core.Service.Supply.Fuel);
                if (coal != null)
                    Gauge(AtLeast(Inset(bunker, 5), 16, 24), coal, coal.Name.ToLowerInvariant());
            }
            // The lubricator on the running board over the cylinders; the oiling points at the middle driver's axlebox.
            Oiling(cylinders.center.x, Y(deck) - 9, "lubricator", unit.Lubricator);
            var drivers = o.Axles.FindAll(a => a.Radius >= r * 0.85f);
            var mid = drivers.Count > 0 ? drivers[drivers.Count / 2] : lead;
            Oiling(X(mid.Z), Y(mid.Radius), "oiling points", unit.OilingPoints);
            Badge(cab.xMax - 16, cab.y - 24);
        }

        /// <summary>A lamp centered on a place, its caption under it.</summary>
        private static void Oiling(float x, float y, string name, double level)
        {
            if (double.IsNaN(level))
                return;
            var band = ServiceRules.Band(level, ServiceRules.LowOil, ServiceRules.VeryLowOil);
            Lamp(x - 7, y - 7, 14, Band(band));
            captions.Add((x, $"{name} {ServiceRules.Percent(level)}", band > 0 ? Band(band) : Soft));
        }

        /// <summary>A tender to its measure: its tank on its bogies, the coal (or oil) at the engine's end, the water behind.</summary>
        private static void TenderCar(LocoOutline o, bool alone)
        {
            var deck = Mathf.Max(1.0f, 2 * o.MaxRadius + 0.15f);
            var top = Mathf.Max(o.Top, deck + 1.2f);
            Fill(M(o.Front, o.Rear, deck - 0.25f, deck), Frame);
            var car = alone ? unit.Car : unit.Tender;
            var health = car != null && car.CarDamage != null ? car.CarDamage.EffectiveHealthPercentage : double.NaN;
            Running(o, alone ? PartColor(unit.Wheels, WheelOk) : WheelOk, alone);
            var tank = M(o.Front - 0.15f, o.Rear, deck, top);
            BodyBox(tank, health);
            var inner = Inset(tank, 10);
            var coal = Supply(Core.Service.Supply.Coal) ?? Supply(Core.Service.Supply.Fuel);
            if (coal != null)
                Gauge(new Rect(inner.x, inner.y, inner.width * 0.36f, inner.height), coal, coal.Name.ToLowerInvariant());
            var water = Supply(Core.Service.Supply.Water);
            if (water != null)
                Gauge(new Rect(inner.x + inner.width * 0.44f, inner.y, inner.width * 0.56f, inner.height), water, "water");
            if (!double.IsNaN(health) && PartBand(health) > 0)
                PartCaption(tank.center.x, "tender", health);
            if (alone)
                Badge(tank.xMax - 16, tank.y - 24);
        }

        // ---- The detail -------------------------------------------------------------

        private static readonly List<string> lines = new List<string>();
        private static readonly List<(string Name, double Health)> parts = new List<(string, double)>();
        /// <summary>Rows Realistic Firing's advice, the last of <see cref="lines"/>, takes wrapped; 0 without one.</summary>
        private static int adviceRows;

        /// <summary>The right column's parts and lines for a loco, read once a pass for its height and its drawing.</summary>
        private static void Lines(PowerUnit u)
        {
            parts.Clear();
            foreach (var p in new[] { ("body", u.Body), ("wheels", u.Wheels), (u.Shape == LocoShape.Electric ? "motors" : "engine", u.Engine), ("electrics", u.Electrics) })
                if (!double.IsNaN(p.Item2))
                    parts.Add(p);
            if (u.Tender != null && u.Tender.CarDamage != null)
                parts.Add(("tender", u.Tender.CarDamage.EffectiveHealthPercentage));
            lines.Clear();
            adviceRows = 0;
            if (!double.IsNaN(u.Lubricator) || !double.IsNaN(u.OilingPoints))
                lines.Add("OILING   " + Oiling(u));
            if (u.Heats.Count > 0)
                lines.Add("TEMPERATURE   " + Heats(u));
            var firing = u.Firing;
            var rfBoiler = FiringLink.Section(firing, "boiler");
            if (u.Steam && rfBoiler == null)
                lines.Add("BOILER   " + StockBoiler(u));
            if (firing == null)
                return;
            if (rfBoiler != null)
                lines.Add("BOILER   " + RfBoiler(rfBoiler));
            var fire = FireLine(firing);
            if (fire != null)
                lines.Add("FIRE   " + fire);
            var feed = FeedLine(firing);
            if (feed != null)
                lines.Add("FEED   " + feed);
            var advice = FiringLink.Section(firing, "advice");
            var text = FiringLink.Text(advice, "text");
            var level = FiringLink.Text(advice, "level");
            if (!string.IsNullOrEmpty(text) && level != "Ok")
            {
                lines.Add(Tint(text, level == "Act" ? Alarm : Brass2));
                // About 10.5 pixels a character at the panel's size.
                adviceRows = Mathf.Clamp(Mathf.CeilToInt(text.Length * 10.5f / ColRightWidth), 1, 3);
            }
        }

        /// <summary>The detail card's height: its taller column, from <see cref="Lines"/>.</summary>
        private static float DetailHeight(PowerUnit u)
        {
            var left = Row * (2 + u.Supplies.Count + Math.Max(1, u.Near.Count)) + 6;
            var rows = lines.Count + (adviceRows > 1 ? adviceRows - 1 : 0);
            var right = Row * (1 + (parts.Count + 1) / 2 + rows) + 4;
            return Math.Max(left, right) + 12;
        }

        private static void Detail(Rect card)
        {
            Box(card, Card);
            var u = unit;
            // Left: the supplies, and the nearest service.
            var y = card.y + 6;
            Label(new Rect(ColLeft, y, ColWidth, Row), "SUPPLIES", Heading21);
            y += Row;
            foreach (var s in u.Supplies)
            {
                SupplyRow(s, y);
                y += Row;
            }
            y += 6;
            Label(new Rect(ColLeft, y, ColWidth, Row), "NEAREST SERVICE   " + Tint("· whatever the switches", Dim), Heading21);
            y += Row;
            if (u.Near.Count == 0)
                Label(new Rect(ColLeft, y, ColWidth, Row), Tint(u.NearWhy ?? "—", Soft), Small19);
            foreach (var n in u.Near)
            {
                if (y > card.yMax - Row)
                    break;
                NearRow(n, y);
                y += Row;
            }

            // Right: the parts, oiling, temperatures, the boiler and fire.
            y = card.y + 6;
            Label(new Rect(ColRight, y, ColRightWidth, Row), "CONDITION", Heading21);
            y += Row;
            for (var k = 0; k < parts.Count; k++)
            {
                var x = ColRight + (k % 2) * (ColRightWidth / 2);
                PartRow(parts[k].Item1, parts[k].Item2, x, y);
                if (k % 2 == 1 || k == parts.Count - 1)
                    y += Row;
            }
            y += 4;
            for (var k = 0; k < lines.Count; k++)
            {
                if (y > card.yMax - Row)
                    break;
                // The last line (Realistic Firing's advice, when it has one) may take what room is left, wrapped.
                var h = k == lines.Count - 1 && adviceRows > 0 ? Mathf.Min(adviceRows * Row, card.yMax - 4 - y) : Row;
                Label(new Rect(ColRight, y, ColRightWidth, h), lines[k], h > Row ? Wrap19 : Small19);
                y += h;
            }
        }

        private static void SupplyRow(SupplyLevel s, float y)
        {
            var n = s.Normalized;
            var band = SupplyBand(s);
            var color = Band(band);
            Label(new Rect(ColLeft, y, 108, Row), s.Name, Small19);
            var bar = new Rect(ColLeft + 112, y + (Row - 12) / 2, 140, 12);
            Fill(bar, Track);
            if (!double.IsNaN(n))
                Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01((float)n), bar.height), color);
            Label(new Rect(bar.xMax + 10, y, 70, Row), double.IsNaN(n) ? "—" : ServiceRules.Percent(n), Small19.Tinted(band > 0 ? color : Cream));
            if (ServiceRules.HasRange(s.Kind))
                Label(new Rect(bar.xMax + 84, y, ColWidth - 112 - 140 - 84, Row), Range(s), Soft22.Sized(20, 12));
        }

        /// <summary>"18 min · 22 km", "not in use".</summary>
        private static string Range(SupplyLevel s)
        {
            if (!double.IsNaN(s.SecondsLeft))
                return ServiceRules.Duration(s.SecondsLeft) + (double.IsNaN(s.MetersLeft) ? "" : " · " + ServiceRules.Distance(s.MetersLeft));
            return "not in use";
        }

        /// <summary>"Water   OWN · 2.4 km ahead · lined", with what would be left on arriving when that is short.</summary>
        private static void NearRow(NearStop n, float y)
        {
            Label(new Rect(ColLeft, y, 108, Row), NearName(n.What), Small19);
            var where = n.Stop.Name ?? "a pit stop";
            var how = n.Meters < 1 ? "here" : $"{ServiceRules.Distance(n.Meters)} {(n.Ahead ? "ahead" : "behind")}";
            var way = Tint(Refills.Way(n.Throws), n.Throws == 0 ? Ok : Brass2);
            var line = $"<b>{where}</b>  {Tint("·", Dim)}  {how}  {Tint("·", Dim)}  {way}";
            if (!double.IsNaN(n.ArriveWith) && n.ArriveWith < ServiceRules.LowLevel)
                line += n.ArriveWith <= 0.02 ? Tint("  · won't make it", Alarm) : Tint($"  · {ServiceRules.Percent(n.ArriveWith)} left there", Brass2);
            Label(new Rect(ColLeft + 112, y, ColWidth - 112, Row), line, Small19);
        }

        /// <summary>What a nearest-service row is for: the supply's name for this loco ("Fuel oil"), or the refill's.</summary>
        private static string NearName(Refill what)
        {
            switch (what)
            {
                case Refill.Water: return ServiceReader.Name(unit, Core.Service.Supply.Water);
                case Refill.Coal: return ServiceReader.Name(unit, Core.Service.Supply.Coal);
                case Refill.Fuel: return ServiceReader.Name(unit, Core.Service.Supply.Fuel);
                case Refill.Sand: return ServiceReader.Name(unit, Core.Service.Supply.Sand);
                default: return Refills.Name(what);
            }
        }

        private static void PartRow(string name, double health, float x, float y)
        {
            var band = PartBand(health);
            Label(new Rect(x, y, 94, Row), name, Small19);
            var bar = new Rect(x + 96, y + (Row - 12) / 2, 80, 12);
            Fill(bar, Track);
            Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01((float)health), bar.height), Band(band));
            Label(new Rect(bar.xMax + 8, y, 64, Row), ServiceRules.Percent(health), Small19.Tinted(band > 0 ? Band(band) : Cream));
        }

        private static string StockBoiler(PowerUnit u)
        {
            if (u.BoilerBroken)
                return Tint("broken", Alarm);
            var crown = u.CrownSheet >= ServiceRules.CrownHot ? Tint("crown sheet overheating", Alarm)
                : u.CrownSheet >= ServiceRules.CrownWarm ? Tint("crown sheet hot", Brass2) : "crown sheet covered";
            return $"{u.BoilerPressure:F1} bar  {Tint("·", Dim)}  water {ServiceRules.Percent(u.BoilerWater)}  {Tint("·", Dim)}  {crown}";
        }

        private static string Oiling(PowerUnit u)
        {
            sb.Length = 0;
            Oil("lubricator", u.Lubricator);
            Oil("oiling points", u.OilingPoints);
            return sb.ToString();
        }

        private static void Oil(string name, double level)
        {
            if (double.IsNaN(level))
                return;
            if (sb.Length > 0)
                sb.Append(Tint("  ·  ", Dim));
            var band = ServiceRules.Band(level, ServiceRules.LowOil, ServiceRules.VeryLowOil);
            sb.Append(name).Append(' ').Append(Tint(ServiceRules.Percent(level), band == 2 ? Alarm : band == 1 ? Brass2 : Cream));
        }

        private static string Heats(PowerUnit u)
        {
            sb.Length = 0;
            foreach (var h in u.Heats)
            {
                if (sb.Length > 0)
                    sb.Append(Tint("  ·  ", Dim));
                var hot = h.Overheat > 0 && h.Celsius >= h.Overheat ? Alarm : h.Overheat > 0 && h.Celsius >= 0.9 * h.Overheat ? Brass2 : Cream;
                sb.Append(h.Name).Append(' ').Append(Tint($"{h.Celsius:F0} °C", hot));
            }
            return sb.ToString();
        }

        // ---- Realistic Firing -------------------------------------------------------

        private static Color LevelColor(string level) => level == "Act" ? Alarm : level == "Watch" ? Brass2 : Cream;

        private static string RfBoiler(IDictionary b)
        {
            sb.Length = 0;
            var glass = FiringLink.Number(b, "glassPct");
            var pressure = FiringLink.Number(b, "pressureBar");
            var working = FiringLink.Number(b, "workingBar");
            Item($"glass {Tint($"{glass:F0} %", LevelColor(FiringLink.Text(b, "glassLevel")))}", !float.IsNaN(glass));
            Item($"{Tint($"{pressure:F1}", LevelColor(FiringLink.Text(b, "pressureLevel")))} / {working:F1} bar", !float.IsNaN(pressure) && !float.IsNaN(working));
            var scale = FiringLink.Number(b, "scaleLossPct");
            var soot = FiringLink.Number(b, "sootLossPct");
            Item($"scale −{scale:F0} %", scale >= 0.5f);
            Item($"soot −{soot:F0} %", soot >= 0.5f);
            var foam = FiringLink.Number(b, "foamPct");
            Item(Tint($"foam {foam:F0} %", foam >= 30 ? Alarm : Brass2), foam >= 1);
            var leak = FiringLink.Number(b, "tubeLeakKgPerS");
            Item(Tint("tubes leaking", Brass2), leak > 0.001f);
            var wear = FiringLink.Number(b, "thermalShockWearPct");
            Item($"tube wear {wear:F0} %", wear >= 1);
            Item(Tint("plug melted", Alarm), FiringLink.Flag(FiringLink.Section(b, "plug"), "melted"));
            Item(Tint("low-water alarm", Alarm), FiringLink.Flag(FiringLink.Section(b, "lowWaterAlarm"), "sounding"));
            return sb.ToString();
        }

        private static string FireLine(IDictionary firing)
        {
            var fire = FiringLink.Section(firing, "fire");
            if (fire == null)
                return null;
            sb.Length = 0;
            if (!FiringLink.Flag(fire, "lit"))
                Item(Tint("out", Brass2), true);
            else
            {
                Item($"heat {Tint($"{Mathf.Clamp(FiringLink.Number(fire, "heatPct"), 0, 999):F0} %", LevelColor(FiringLink.Text(fire, "level")))}", true);
                Item($"draft {Tint($"{FiringLink.Number(fire, "draftPct"):F0} %", LevelColor(FiringLink.Text(fire, "draftLevel")))}", true);
                Item($"smoke {FiringLink.Number(fire, "smokePct"):F0} %", true);
            }
            var grate = FiringLink.Section(firing, "grate");
            if (grate != null)
            {
                var ash = FiringLink.Number(grate, "ashpanPct");
                Item($"ash pan {Tint($"{ash:F0} %", FiringLink.Flag(grate, "ashpanFull") ? Alarm : Cream)}", !float.IsNaN(ash));
                var clinker = FiringLink.Number(grate, "clinkerKg");
                Item($"clinker {Tint($"{clinker:F0} kg", FiringLink.Flag(grate, "needsCleaning") ? Brass2 : Cream)}", clinker >= 1);
                var thin = FiringLink.Text(grate, "thinZone");
                Item(Tint("thin " + Words(thin), Brass2), !string.IsNullOrEmpty(thin));
            }
            var burner = FiringLink.Section(firing, "burner");
            if (burner != null)
            {
                var atomizing = FiringLink.Number(burner, "atomizingPct");
                Item($"atomizing {Tint($"{atomizing:F0} %", atomizing < 90 ? Brass2 : Cream)}", !float.IsNaN(atomizing));
                Item($"oil {FiringLink.Number(burner, "oilC"):F0} °C", FiringLink.Has(burner, "oilC"));
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        private static string FeedLine(IDictionary firing)
        {
            sb.Length = 0;
            var injectors = FiringLink.List(firing, "injectors");
            if (injectors != null)
                foreach (var o in injectors)
                {
                    var i = o as IDictionary;
                    var state = FiringLink.Text(i, "state");
                    if (i == null || state == null)
                        continue;
                    Item($"{FiringLink.Text(i, "name") ?? "injector"} {Tint(Words(state), state == "Working" ? Ok : state == "Off" ? Soft : Brass2)}", true);
                }
            var pump = FiringLink.Section(firing, "feedPump");
            if (pump != null)
                Item($"feed pump {Tint(Words(FiringLink.Text(pump, "state") ?? "?"), Soft)}", true);
            var engine = FiringLink.Section(firing, "engine");
            var superheater = FiringLink.Number(engine, "superheaterHealthPct");
            Item($"superheater {Tint($"{superheater:F0} %", superheater < 50 ? Alarm : Brass2)}", superheater < 99.5f);
            return sb.Length > 0 ? sb.ToString() : null;
        }

        private static void Item(string text, bool when)
        {
            if (!when)
                return;
            if (sb.Length > 0)
                sb.Append(Tint("  ·  ", Dim));
            sb.Append(text);
        }

        /// <summary>"FrontLeft" as "front left".</summary>
        private static string Words(string name)
        {
            if (string.IsNullOrEmpty(name))
                return name;
            var w = new StringBuilder(name.Length + 4);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (i > 0 && char.IsUpper(c))
                    w.Append(' ');
                w.Append(i == 0 ? c : char.ToLowerInvariant(c));
            }
            return w.ToString();
        }

        // ---- The pre-run check --------------------------------------------------------

        /// <summary>
        /// The pre-run check for the loco shown, a lamp each, and what a red one
        /// means at the left: the train's brake problem in the CARS tab's words.
        /// </summary>
        private static void Footer(TrainView v, float top)
        {
            var r = new Rect(Left, top, Width, Bottom - FootTop);
            Box(r, Card);
            Checks();
            var failing = checks.FindIndex(c => !c.Ok);
            string why;
            if (shown.Brakes != null)
                why = Tint(shown.Brakes, Brass2);
            else if (failing >= 0)
                why = Tint(unit.Warnings.Count > 0 ? unit.Warnings[0].Text : "Not ready", Brass2);
            else
                why = Tint("Pre-run check: ready", Soft);
            if (v.Guest && shown.Priced)
                why += Tint("  (this game's prices)", Dim);
            var x = Left + Width - Pad;
            for (var i = checks.Count - 1; i >= 0; i--)
            {
                var (name, ok) = checks[i];
                var w = 18 + name.Length * 11.5f + 14;
                x -= w;
                // The brakes are a warning to watch (amber), the loco's own failings to act on (red).
                var bad = name == "brakes" ? Brass2 : Alarm;
                Lamp(x, r.y + r.height / 2 - 7, 14, ok ? Ok : bad);
                Label(new Rect(x + 20, r.y, w - 20, r.height), name, Small19.Tinted(ok ? Soft : bad));
            }
            Label(new Rect(Left + Pad, r.y, x - Left - Pad - 12, r.height), why, Small19);
        }

        /// <summary>The pre-run check: each supply, oiling, parts, and the train's brakes, each failing exactly when a warning says so.</summary>
        private static void Checks()
        {
            checks.Clear();
            var u = unit;
            foreach (var s in u.Supplies)
            {
                if (s.Kind == Core.Service.Supply.Battery && u.Shape != LocoShape.Electric)
                    continue;
                checks.Add((s.Name.ToLowerInvariant(), !ServiceRules.Level(s.Kind, s.Normalized, s.SecondsLeft).HasValue));
            }
            if (!double.IsNaN(u.Lubricator) || !double.IsNaN(u.OilingPoints))
                checks.Add(("oiling", !ServiceRules.Oiling("", u.Lubricator).HasValue && !ServiceRules.Oiling("", u.OilingPoints).HasValue));
            var partsOk = true;
            foreach (var h in new[] { u.Body, u.Wheels, u.Engine, u.Electrics })
                partsOk &= !ServiceRules.Part("", h).HasValue;
            checks.Add(("parts", partsOk));
            checks.Add(("brakes", shown.Brakes == null));
        }
    }
}
