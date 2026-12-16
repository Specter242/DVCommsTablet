using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using CommsTablet.Core.Boards;
using CommsTablet.Core.Consist;
using CommsTablet.Pages;
using CommsTablet.Tablet;
using UnityEngine;
using static CommsTablet.Tablet.TabletSkin;

namespace CommsTablet.Status
{
 internal static class TabletStationBoard
    {
        private static readonly Rect West = new Rect(12, 96, 180, 64), NameBox = new Rect(204, 96, 476, 64), East = new Rect(692, 96, 180, 64), LinePlate = new Rect(884, 96, 184, 64);
        private static readonly Rect Prev = new Rect(12, 776, 140, 64), Next = new Rect(928, 776, 140, 64), PageWords = new Rect(164, 776, 752, 64);
        private const float Top = 176;
        private const float LaneStep = 112, LaneHeight = 102;
        private const int LanesPerPage = 5;
        private const float ChipLeft = 248, ChipWidth = 70, ChipStep = 76, ChipRight = 1056;
        private const int ChipsPerLane = (int)((ChipRight - ChipLeft + ChipStep - ChipWidth) / ChipStep);
        private const float RowStep = 62, RowHeight = 56;
        private const int RowsPerPage = 9;
        /// <summary>The band along a chip's foot that says what its car needs.</summary>
        private const float BandHeight = 20;
        private static readonly Rect Legend = new Rect(12, 736, 1056, 32);
        private static readonly Rect Sheet = new Rect(140, 104, 800, 664), PickerSheet = new Rect(40, 96, 1000, 672);

        // The action colors of the study's concept: pick up blue, set out orange, at work green, left grey, late red.
        internal static readonly Color PickUpColor = Hex("3f72b8"), SetOutColor = Hex("c7792a"), WorkColor = Hex("4b6a3a"), LeftColor = Hex("4a4238"),
            ThroughColor = Hex("2c2721"), LateColor = Hex("c8432f"), Scrim = new Color(0.04f, 0.035f, 0.03f, 0.82f), Rail = Hex("5a4a35");

        private static string stationId;
        /// <summary>Each long lane's first car shown, by its track.</summary>
        private static readonly Dictionary<string, int> offsets = new Dictionary<string, int>();
        private static string card;
        private static bool picker;
        private static float drawnAt = float.NegativeInfinity;
        private static readonly StringBuilder words = new StringBuilder(96);

        private static Look name30, laneLabel, laneSub, chipText, chipDark, rowText, rowSoft, tagText, tagDark, keyText, valueText, bandText, small22, bandLight, bandDark;
        private static Look Name30 => name30 ?? (name30 = Big.Sized(30, 18).With(TextAnchor.MiddleCenter));
        private static Look LaneLabel => laneLabel ?? (laneLabel = Text.Sized(25, 14).With(TextAnchor.MiddleLeft, true));
        private static Look LaneSub => laneSub ?? (laneSub = SoftText.Sized(20, 13));
        private static Look ChipText => chipText ?? (chipText = Small.Sized(21, 11).With(TextAnchor.MiddleCenter));
        private static Look ChipDark => chipDark ?? (chipDark = ChipText.Tinted(Ink));
        private static Look RowText => rowText ?? (rowText = Small.Sized(24, 14));
        private static Look RowSoft => rowSoft ?? (rowSoft = SoftText.Sized(22, 14));
        private static Look TagText => tagText ?? (tagText = Small.Sized(17, 11).With(TextAnchor.MiddleCenter, true));
        private static Look TagDark => tagDark ?? (tagDark = TagText.Tinted(Ink));
        private static Look BandLight => bandLight ?? (bandLight = Small.Sized(16, 11).With(TextAnchor.MiddleCenter, true));
        private static Look BandDark => bandDark ?? (bandDark = BandLight.Tinted(Ink));
        private static Look KeyText => keyText ?? (keyText = SoftText.Sized(20, 13).With(TextAnchor.MiddleLeft, true));
        private static Look ValueText => valueText ?? (valueText = Text.Sized(26, 14).With(TextAnchor.MiddleLeft, true));
        private static Look BandText => bandText ?? (bandText = Text.Sized(30, 16).With(TextAnchor.MiddleLeft, true));
        private static Look Small22 => small22 ?? (small22 = SoftText.Sized(22, 14).With(TextAnchor.MiddleCenter));

#if !PUBLIC_RELEASE
        /// <summary>The board the last pass drew, for the self-test.</summary>
        internal static Board ShownForTest;
        internal static int PassesForTest;
        internal static string StationForTest { get => stationId; set => stationId = value; }
        internal static string CardForTest { get => card; set => card = value; }
        internal static bool PickerForTest { get => picker; set => picker = value; }
        internal static void LaneFromForTest(string track, int from) => offsets[track] = from;
        internal static Rect NameBoxForTest => NameBox;
#endif

        /// <summary>At unload.</summary>
        internal static void Forget()
        {
            stationId = null;
            card = null;
            picker = false;
            offsets.Clear();
        }

        /// <summary>A tab opened: from another app, the board starts where the player's train stands (else the player).</summary>
        internal static void Opened(StationBoardPage page)
        {
            if (Time.unscaledTime - drawnAt > 2f)
            {
                stationId = null;
                card = null;
                picker = false;
            }
        }

        internal static bool Turn(StationBoardPage page, int step)
        {
            var next = Math.Max(0, Math.Min(page.ListPages - 1, page.ListPage + step));
            if (next == page.ListPage)
                return false;
            page.ListPage = next;
            return true;
        }

        // ---- The pass ------------------------------------------------------

        internal static void Draw(StationBoardPage page)
        {
#if !PUBLIC_RELEASE
            PassesForTest++;
#endif
            drawnAt = Time.unscaledTime;
            var line = LineReader.Read(out var why);
            if (line == null || line.Stations == null || line.Stations.Count == 0)
            {
                page.LastStatus = why ?? "";
                Label(new Rect(60, 340, 960, 80), why ?? "MurphyOps has no stations here", Centered(SoftText));
                return;
            }
            var stations = line.Stations;
            var index = stations.FindIndex(s => s.Id == stationId);
            if (index < 0)
            {
                index = Math.Max(0, stations.FindIndex(s => s.Id == HomeId(line)));
                stationId = stations[index].Id;
            }
            var station = stations[index];
            var board = StationBoards.Build(station, line.Tracks, line.Cars, line.TrainStationId);
#if !PUBLIC_RELEASE
            ShownForTest = board;
#endif
            var open = card != null ? line.Cars.FirstOrDefault(c => c.Guid == card) : null;
            if (open == null)
                card = null;
            var live = open == null && !picker;

            if (Plate(West, "◄ WEST", index > 0, live))
                Step(stations, index - 1, page);
            Box(NameBox, Well);
            Fill(new Rect(NameBox.x + 18, NameBox.y + 18, 14, 28), Swatch(station));
            Label(new Rect(NameBox.x + 40, NameBox.y, NameBox.width - 48, NameBox.height),
                Two(station.Name, Counts(board)), Name30);
            var home = stations.FindIndex(s => s.Id == HomeId(line));
            if (live && Button(NameBox, "", Invisible) && home >= 0 && home != index)
                Step(stations, home, page);
            if (Plate(East, "EAST ►", index < stations.Count - 1, live))
                Step(stations, index + 1, page);
            if (Plate(LinePlate, "LINE", true, live))
            {
                picker = true;
                Changed();
            }

            if (page.Shows == StationBoardPage.Kind.Board)
                Lanes(page, board, line, live);
            else
                Incoming(page, board, line, live);

            if (open != null)
                Card(open, line, board.Station.Id);
            else if (picker)
                Picker(line, station);
            page.LastStatus = StatusLine(page, board, line);
        }

        /// <summary>The station the board starts at and its name jumps to: the player's train's, else the player's.</summary>
        private static string HomeId(LineReader.Line line) => line.TrainStationId ?? line.PlayerStationId;

        private static string Counts(Board b) =>
            $"pick up {b.PickUps}  ·  set out {b.SetOuts}  ·  at work {b.AtWork}  ·  incoming {b.Incoming.Count}";

        private static void Step(List<LineStation> stations, int to, StationBoardPage page)
        {
            stationId = stations[Math.Max(0, Math.Min(stations.Count - 1, to))].Id;
            page.ListPage = 0;
            Changed();
        }

        /// <summary>A plate, pressable only while nothing is open over the board; a covered one is drawn, not placed.</summary>
        private static bool Plate(Rect r, string text, bool enabled, bool live)
        {
            if (live)
                return Button(r, text, TabletSkin.Plate, enabled);
            Box(r, TabletSkin.Plate);
            Label(r, text, TabletSkin.Plate);
            return false;
        }

        // ---- BOARD -----------------------------------------------------------

        private static void Lanes(StationBoardPage page, Board board, LineReader.Line line, bool live)
        {
            var list = page.ListPage;
            page.ListPages = StatusPages.Clamp(board.Lanes.Count, LanesPerPage, ref list);
            page.ListPage = list;
            if (board.Lanes.Count == 0)
                Label(new Rect(60, 300, 960, 80), "No waybill tracks or cars here", Centered(SoftText));
            for (var i = 0; i < LanesPerPage; i++)
            {
                var at = page.ListPage * LanesPerPage + i;
                if (at >= board.Lanes.Count)
                    break;
                Lane(board.Lanes[at], line, board.Station.Id, new Rect(12, Top + i * LaneStep, 1056, LaneHeight), live);
            }
            LegendRow();
            var count = board.Lanes.Count == 1 ? "1 track" : $"{board.Lanes.Count} tracks";
            Paging(page, page.ListPages > 1 ? $"{page.ListPage + 1} / {page.ListPages}  ·  {count}" : count, live);
        }

        private static void Lane(Lane lane, LineReader.Line line, string station, Rect r, bool live)
        {
            Box(r, lane.Train ? CardOn : TabletSkin.Card);
            Label(new Rect(r.x + 16, r.y + 8, 214, 40), lane.Label, LaneLabel);
            Label(new Rect(r.x + 16, r.y + 50, 214, 34), lane.Sub ?? "", LaneSub);
            Fill(new Rect(ChipLeft - 4, r.y + r.height - 12, ChipRight - ChipLeft - 8, 3), Rail);
            if (lane.Cars.Count == 0)
            {
                Label(new Rect(ChipLeft, r.y + 14, 300, 72), "empty", RowSoft);
                return;
            }
            // A lane longer than its row pages through its cars in place: the last slot turns the page.
            var per = lane.Cars.Count > ChipsPerLane ? ChipsPerLane - 1 : lane.Cars.Count;
            var key = lane.Track ?? "train";
            offsets.TryGetValue(key, out var from);
            if (from >= lane.Cars.Count || from % Math.Max(1, per) != 0)
                from = 0;
            var shown = Math.Min(per, lane.Cars.Count - from);
            for (var k = 0; k < shown; k++)
            {
                var car = lane.Cars[from + k];
                var chip = new Rect(ChipLeft + k * ChipStep, r.y + 12, ChipWidth, 74);
                var need = StationBoards.NeedOf(car, station);
                var fill = DestColor(car, line);
                Round(chip, fill);
                Label(new Rect(chip.x, chip.y + 1, chip.width, chip.height - BandHeight - 1),
                    $"<b>{Number(car.Mark)}</b>\n<size=16>{car.DestCode ?? "no bill"}</size>", DarkOn(fill) ? ChipDark : ChipText);
                var band = new Rect(chip.x, chip.yMax - BandHeight, chip.width, BandHeight);
                Fill(new Rect(band.x, band.y - 2, band.width, 2), Ink);
                Round(band, car.Late && need != Need.Through ? LateColor : NeedColor(need));
                Label(band, BandWord(need), need == Need.SetOut && !car.Late ? BandDark : BandLight);
                if (live && Button(chip, "", Invisible))
                {
                    card = car.Guid;
                    Changed();
                }
            }
            if (per < lane.Cars.Count)
            {
                var more = new Rect(ChipLeft + per * ChipStep, r.y + 12, ChipWidth, 74);
                var after = lane.Cars.Count - from - shown;
                Round(more, ThroughColor);
                Label(more, after > 0 ? $"<b>+{after}</b>\n<size=16>more ►</size>" : "<b>◄</b>\n<size=16>first</size>", ChipText);
                if (live && Button(more, "", Invisible))
                {
                    offsets[key] = after > 0 ? from + per : 0;
                    Changed();
                }
            }
        }

        private static void LegendRow()
        {
            var x = Legend.x;
            foreach (var (text, c, dark) in new[] { ("PICK UP", PickUpColor, false), ("SET OUT", SetOutColor, true), ("AT WORK", WorkColor, false), ("LEFT", LeftColor, false), ("LATE", LateColor, false) })
            {
                var r = new Rect(x, Legend.y, 112, Legend.height);
                Round(r, c);
                Label(r, text, dark ? TagDark : TagText);
                x += 124;
            }
            Label(new Rect(x + 8, Legend.y, Legend.xMax - x - 8, Legend.height), "the band; a car's color is where it is billed", RowSoft);
        }

        // ---- INCOMING --------------------------------------------------------

        private static void Incoming(StationBoardPage page, Board board, LineReader.Line line, bool live)
        {
            var list = page.ListPage;
            page.ListPages = StatusPages.Clamp(board.Incoming.Count, RowsPerPage, ref list);
            page.ListPage = list;
            if (board.Incoming.Count == 0)
                Label(new Rect(60, 300, 960, 80), $"No cars elsewhere are billed to {board.Station.Name}", Centered(SoftText));
            for (var i = 0; i < RowsPerPage; i++)
            {
                var at = page.ListPage * RowsPerPage + i;
                if (at >= board.Incoming.Count)
                    break;
                var car = board.Incoming[at];
                var r = new Rect(12, Top + i * RowStep, 1056, RowHeight);
                Box(r, TabletSkin.Card);
                var need = StationBoards.NeedOf(car, board.Station.Id);
                Tag(new Rect(r.x + 12, r.y + 13, 112, 30), need, car.Late);
                Label(new Rect(r.x + 136, r.y, 150, r.height), $"<b>{car.Mark}</b>", RowText);
                Label(new Rect(r.x + 290, r.y, 48, r.height), car.Class ?? "", RowSoft);
                Label(new Rect(r.x + 340, r.y, 170, r.height), car.Load ?? "empty", RowSoft);
                Label(new Rect(r.x + 512, r.y, 420, r.height), $"now {Where(car, line)}  →  {car.DestCode}", RowText);
                Label(new Rect(r.x + 900, r.y, 144, r.height), car.Late ? "LATE" : "", RowText.Tinted(LateColor).With(TextAnchor.MiddleRight, true));
                if (live && Button(r, "", Invisible))
                {
                    card = car.Guid;
                    Changed();
                }
            }
            var count = board.Incoming.Count == 1 ? "1 car" : $"{board.Incoming.Count} cars";
            Paging(page, page.ListPages > 1 ? $"{page.ListPage + 1} / {page.ListPages}  ·  {count} billed here" : $"{count} billed here", live);
        }

        private static void Tag(Rect r, Need need, bool late)
        {
            Round(r, late && need != Need.Through ? LateColor : NeedColor(need));
            Label(r, TagWord(need), need == Need.SetOut && !late ? TagDark : TagText);
        }

        // ---- The car's card and the line's list, over the board ---------------

        private static void Card(LineCar car, LineReader.Line line, string boardStation)
        {
            Fill(new Rect(0, 88, 1080, 692), Scrim);
            Box(Sheet, Panel);
            var dest = line.Stations.FirstOrDefault(s => s.Id == car.DestStationId);
            var band = new Rect(Sheet.x + 4, Sheet.y + 4, Sheet.width - 8, 64);
            Fill(band, dest != null ? Swatch(dest) : ThroughColor);
            Label(new Rect(band.x + 20, band.y, 480, band.height), $"{car.Mark}  <size=24>{car.Class}</size>", BandText);
            Label(new Rect(band.x + 420, band.y, band.width - 440, band.height), car.DestCode != null ? "TO " + car.DestCode : "NO WAYBILL", BandText.With(TextAnchor.MiddleRight));
            var need = StationBoards.NeedOf(car, boardStation);
            var rows = new List<(string, string)>
            {
                ("NOW", Where(car, line)),
                ("TO", car.DestCode != null ? $"{car.DestCode}  ·  {car.DestName}" : "no waybill"),
                ("STATION", dest?.Name ?? "—"),
                ("LOAD", car.Load ?? "empty"),
                ("STATUS", StateWords(car)),
                ("NEEDS", TagWord(need).ToLowerInvariant() + (car.Late ? "  ·  LATE" : "")),
                ("WAYBILL", car.Waybill ?? "—"),
            };
            var y = band.yMax + 16;
            foreach (var (key, value) in rows)
            {
                Label(new Rect(Sheet.x + 28, y, 150, 56), key, KeyText);
                Label(new Rect(Sheet.x + 184, y, Sheet.width - 212, 56), value ?? "", key == "NEEDS" && car.Late ? ValueText.Tinted(LateColor) : ValueText);
                Fill(new Rect(Sheet.x + 24, y + 58, Sheet.width - 48, 1), Dim);
                y += 62;
            }
            if (Button(new Rect(Sheet.xMax - 244, Sheet.yMax - 88, 216, 64), "CLOSE", TabletSkin.Plate))
            {
                card = null;
                Changed();
            }
        }

        private static void Picker(LineReader.Line line, LineStation shown)
        {
            Fill(new Rect(0, 88, 1080, 692), Scrim);
            Box(PickerSheet, Panel);
            Label(new Rect(PickerSheet.x + 28, PickerSheet.y + 12, 700, 52), "<b>THE LINE, WEST TO EAST</b>", Section);
            var stations = line.Stations;
            const int columns = 4;
            var rows = (stations.Count + columns - 1) / columns;
            var step = Mathf.Min(100f, 500f / Math.Max(1, rows));
            for (var i = 0; i < stations.Count; i++)
            {
                var s = stations[i];
                var r = new Rect(PickerSheet.x + 24 + i % columns * 240, PickerSheet.y + 72 + i / columns * step, 228, step - 8);
                var b = StationBoards.Build(s, line.Tracks, line.Cars, line.TrainStationId);
                var note = s.Id == line.TrainStationId ? "your train" : b.PickUps > 0 ? $"{b.PickUps} to pick up" : b.Incoming.Count > 0 ? $"{b.Incoming.Count} incoming" : "";
                if (Button(r, Two(s.Name, note), s.Id == shown.Id ? PlateOn : TabletSkin.Plate))
                {
                    stationId = s.Id;
                    picker = false;
                    Changed();
                }
                Fill(new Rect(r.x + 8, r.y + 8, 8, r.height - 16), Swatch(s));
            }
            if (Button(new Rect(PickerSheet.xMax - 244, PickerSheet.yMax - 84, 216, 64), "CLOSE", TabletSkin.Plate))
            {
                picker = false;
                Changed();
            }
        }

        // ---- Shared ----------------------------------------------------------

        private static void Paging(StationBoardPage page, string text, bool live)
        {
            Label(PageWords, text, Small22);
            if (Plate(Prev, "◄", page.ListPage > 0, live))
            {
                page.ListPage--;
                Changed();
            }
            if (Plate(Next, "►", page.ListPage < page.ListPages - 1, live))
            {
                page.ListPage++;
                Changed();
            }
        }

        private static string StatusLine(StationBoardPage page, Board board, LineReader.Line line)
        {
            if (board.Station.Id == line.TrainStationId && board.SetOuts > 0)
                return board.SetOuts == 1 ? "Your train is here: 1 car to set out" : $"Your train is here: {board.SetOuts} cars to set out";
            if (page.Shows == StationBoardPage.Kind.Incoming)
                return $"Cars elsewhere billed to {board.Station.Name}; tap one for its card";
            var tip = HomeId(line) == null || HomeId(line) == board.Station.Id ? "tap a car for its card"
                : line.TrainStationId != null ? "tap the name for your train" : "tap the name for where you are";
            return board.PickUps > 0 ? $"{board.PickUps} to pick up at {board.Station.Name}; {tip}" : char.ToUpper(tip[0]) + tip.Substring(1);
        }

        internal static Color NeedColor(Need need)
        {
            switch (need)
            {
                case Need.PickUp:
                    return PickUpColor;
                case Need.SetOut:
                    return SetOutColor;
                case Need.Spotting:
                case Need.AtWork:
                    return WorkColor;
                case Need.Left:
                    return LeftColor;
                default:
                    return ThroughColor;
            }
        }

        /// <summary>What a car needs, in the word its chip's band has room for.</summary>
        internal static string BandWord(Need need)
        {
            switch (need)
            {
                case Need.PickUp:
                    return "PICK UP";
                case Need.SetOut:
                    return "SET OUT";
                case Need.Spotting:
                    return "SPOT";
                case Need.AtWork:
                    return "WORK";
                case Need.Left:
                    return "LEFT";
                case Need.Through:
                    return "TRAIN";
                default:
                    return "";
            }
        }

        /// <summary>The color of the station a car is billed to, as on the line's list; dark without a waybill.</summary>
        internal static Color DestColor(LineCar car, LineReader.Line line)
        {
            var dest = car.DestStationId != null ? line.Stations.FirstOrDefault(s => s.Id == car.DestStationId) : null;
            return dest != null ? Swatch(dest) : ThroughColor;
        }

        /// <summary>Whether dark text reads better than light on a color (by its perceived brightness).</summary>
        internal static bool DarkOn(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b > 0.5f;

        internal static string TagWord(Need need)
        {
            switch (need)
            {
                case Need.PickUp:
                    return "PICK UP";
                case Need.SetOut:
                    return "SET OUT";
                case Need.Spotting:
                    return "SPOTTING";
                case Need.AtWork:
                    return "AT WORK";
                case Need.Left:
                    return "LEFT";
                case Need.Through:
                    return "IN TRAIN";
                default:
                    return "NO BILL";
            }
        }

        private static string StateWords(LineCar car)
        {
            switch (car.State)
            {
                case "Open":
                    return car.AtDestination ? "spotting at its destination" : "en route";
                case "Servicing":
                    return (car.Loading ? "loading " : "unloading ") + (car.Progress * 100).ToString("F0", CultureInfo.InvariantCulture) + "%";
                case "AwaitingPickup":
                    return "left for the connecting road's next service";
                default:
                    return "no open waybill";
            }
        }

        /// <summary>Where a car is: "your train, car 3", or its station and track.</summary>
        internal static string Where(LineCar car, LineReader.Line line)
        {
            if (car.InTrain)
                return $"your train, car {car.TrainIndex + 1}";
            var station = line.Stations.FirstOrDefault(s => s.Id == car.StationId)?.Name ?? "not seen";
            if (car.Track == null)
                return station;
            var track = line.Tracks.FirstOrDefault(t => t.Track == car.Track);
            return $"{station} · {track?.Code ?? StationBoards.ShortTrack(car.Track)}";
        }

        /// <summary>A mark's number ("50411" of "SOU 50411"), for a car's chip.</summary>
        private static string Number(string mark)
        {
            if (string.IsNullOrEmpty(mark))
                return "?";
            var space = mark.LastIndexOf(' ');
            return space >= 0 && space < mark.Length - 1 ? mark.Substring(space + 1) : mark;
        }

        private static Color Swatch(LineStation s) =>
            s.Color != null && ColorUtility.TryParseHtmlString(s.Color, out var c) ? c : Brass;
    }
}
