using System;
using CommsTablet.Core.Service;
using CommsTablet.Map;
using CommsTablet.Pages;
using CommsTablet.Tablet;
using UnityEngine;
using static CommsTablet.Tablet.TabletSkin;

namespace CommsTablet.Status
{
    /// <summary>The driving glance uses the same route and brake assessments
    /// as the detail pages. Each card is a single large touch target.</summary>
    internal static class TabletOverview
    {
        private static readonly Color Over = Hex("ff7b5c");
        private static Look small, value, speed;

        internal static void Draw(TrainStatusPage page, TrainView train)
        {
            small = small ?? SoftText.Sized(23, 15);
            value = value ?? Big.Sized(32, 17);
            speed = speed ?? Big.Sized(54, 30);

            var ahead = train.Where == TrainWhere.Nearby ? null : TabletAhead.Read();
            var service = ServiceReader.Read(train, true);
            var unit = service.Units.Count == 0 ? null : service.Units[service.Preferred];
            var warning = ServiceRules.Worst(service.Warnings);
            var us = TabletUnits.Speed;
            var now = ahead == null ? "—" : Core.Units.UnitFormat.SpeedText(Math.Abs(ahead.Train.Speed) * 3.6, us);
            var limit = ahead?.Profile.KmhAt(ahead.Nose) ?? 0;
            var restriction = limit > 0 ? $"Limit {Core.Units.UnitFormat.LimitText(limit, us)}" : "Limit unavailable";
            if (ahead != null && ahead.OverKmh > 0)
            {
                now = Tint(now, Over);
                restriction = $"Over the limit, {Core.Units.UnitFormat.LimitText(ahead.OverKmh, us)}" + (ahead.OverKmh < limit ? " at the rear" : "");
            }
            var next = "No lower limit shown";
            if (ahead?.Profile.NextDrop(ahead.Nose) is Core.Ahead.LimitRun drop)
                next = $"{Core.Units.UnitFormat.LimitText(drop.Kmh, us)} in {TabletAhead.Km(drop.From - ahead.Nose)}";
            Tile(16, 142, 454, "SPEED", now, restriction, null, true);
            Tile(482, 142, 582, "NEXT LOWER LIMIT", ahead == null ? "—" : next,
                ahead == null ? "Board a train to see the line" : $"Grade {ahead.Profile.GradeAt(ahead.Nose):+0.0;-0.0;0.0} %" + (TabletAhead.HillText(ahead) is string hill ? "   ·   " + hill : ""), null);

            var points = "No switch ahead";
            if (ahead != null)
                foreach (var sw in ahead.FullPath.Switches)
                {
                    if (sw.Distance < ahead.Nose)
                        continue;
                    var side = TabletAhead.Side(ahead, sw.Junction, ahead.Network.Junctions[sw.Junction].selectedBranch);
                    points = $"Next switch in {TabletAhead.Km(sw.Distance - ahead.Nose)} · set {side ?? "unknown"}";
                    break;
                }
            var action = ahead == null ? "Track unavailable" : TabletAhead.NextAction(ahead);
            Tile(16, 318, 1048, "NEXT ACTION", action, ahead == null ? "Open Track Ahead" : points, null);

            var brakes = train.Summary;
            Tile(16, 494, 518, "BRAKES", train.BrakeIssue ?? "Brake pipe connected",
                $"{brakes.Applied} applied   ·   {brakes.Handbrakes} hand brakes   ·   {brakes.Unknown} unknown", TrainStatusPage.Kind.Cars);
            var supplies = "";
            if (unit != null)
                foreach (var level in unit.Supplies)
                {
                    if (!ServiceRules.HasRange(level.Kind) || (level.Kind == Supply.Battery && unit.Shape != LocoShape.Electric))
                        continue;
                    if (supplies.Length > 0)
                        supplies += "   ";
                    supplies += level.Name + " " + (double.IsNaN(level.Normalized) ? "—" : ServiceRules.Percent(level.Normalized));
                }
            Tile(546, 494, 518, "SUPPLIES", supplies.Length == 0 ? "—" : supplies, unit?.Id ?? "No engine reading", TrainStatusPage.Kind.Service);

            var destination = ahead != null && ahead.Routed
                ? $"{ahead.Goal.Name} · {TabletAhead.Km(ahead.FullPath.Length - ahead.FullPath.RouteStart)}"
                : ahead?.Goal?.Name ?? "No destination";
            var detail = ahead != null && ahead.Routed ? TabletAhead.Arrival(ahead) : "Open Track Ahead";
            Tile(16, 670, 518, "DESTINATION", destination, detail, null);
            Tile(546, 670, 518, "SERVICE", warning?.Text ?? (unit == null ? "—" : "No warnings"),
                warning?.Urgency == Urgency.Act ? "Needs attention" : "Open service details", TrainStatusPage.Kind.Service);
            if (warning.HasValue)
                page.LastStatus = warning.Value.Text;
            if (ahead?.Obstruction is double gap)
                page.LastStatus = "Standing cars on route in " + TabletAhead.Km(gap);
            if (ahead?.Moving is Core.Ahead.MovingTrain other && (other.Coming || !(ahead.Obstruction < other.Meters)))
                page.LastStatus = TabletAhead.MovingText(other);

            void Tile(float x, float y, float width, string title, string reading, string note, TrainStatusPage.Kind? target, bool large = false)
            {
                var area = new Rect(x, y, width, 164);
                Box(area, Card);
                Label(new Rect(x + 18, y + 10, width - 36, 32), title, small);
                Label(new Rect(x + 18, y + 42, width - 36, 68), reading, large ? speed : value);
                Label(new Rect(x + 18, y + 116, width - 36, 34), Tint(note, Brass2), small);
                if (Button(area, "", Invisible))
                    page.Open(target);
            }
        }
    }
}
