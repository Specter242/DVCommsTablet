using System;
using System.Collections.Generic;
using System.Linq;

namespace CommsTablet.Core.Boards
{
    /// <summary>What a car on a station board needs, which colors it (#224).</summary>
    public enum Need
    {
        /// <summary>In the player's train and billed to this station: set it out here.</summary>
        SetOut,
        /// <summary>Billed somewhere it does not stand: it needs a move.</summary>
        PickUp,
        /// <summary>Standing at its destination, about to be serviced.</summary>
        Spotting,
        /// <summary>Loading or unloading at its industry.</summary>
        AtWork,
        /// <summary>Delivered to an interchange; the connecting road takes it at its next service.</summary>
        Left,
        /// <summary>In the player's train and billed elsewhere.</summary>
        Through,
        /// <summary>A MurphyOps car with no open waybill.</summary>
        NoBill,
    }

    /// <summary>A station on the line: one of MurphyOps' areas.</summary>
    public sealed class LineStation
    {
        public string Id;
        public string Name;
        /// <summary>The game's station code ("BC"), as in its track names; null for an area without one.</summary>
        public string Code;
        /// <summary>"#B5462E", MurphyOps' color for the area.</summary>
        public string Color;
        /// <summary>MurphyOps' billing milepost: higher is further east along the line.</summary>
        public double Milepost;
    }

    /// <summary>A track a waybill can name: an industry component's or an interchange's.</summary>
    public sealed class LineTrack
    {
        /// <summary>The track's name in the game, as a car's bogie reads it.</summary>
        public string Track;
        /// <summary>The plate code ("BCF-FR1", "EWH-IX").</summary>
        public string Code;
        /// <summary>What it is ("Bryson Freight House").</summary>
        public string Name;
        public string StationId;
        public bool Interchange;
        /// <summary>The destination's MurphyOps ID, as a waybill names it.</summary>
        public string DestId;
        /// <summary>The stretches of the track a car is spotted on, in meters along it.</summary>
        public readonly List<(double From, double To)> Spots = new List<(double, double)>();
    }

    /// <summary>One MurphyOps car, where it is, and its waybill.</summary>
    public sealed class LineCar
    {
        public string Guid;
        /// <summary>"SOU 50411".</summary>
        public string Mark;
        /// <summary>"XM".</summary>
        public string Class;
        /// <summary>The load's name, or null for an empty.</summary>
        public string Load;
        /// <summary>The waybill's ID ("MB-000124"), or null without one.</summary>
        public string Waybill;
        /// <summary>"Open", "Servicing" or "AwaitingPickup", MurphyOps' waybill states; null without a waybill.</summary>
        public string State;
        /// <summary>The destination's MurphyOps ID.</summary>
        public string DestId;
        public string DestCode;
        public string DestName;
        public string DestStationId;
        public bool AtDestination;
        public bool Loading;
        public double Progress;
        public bool Late;
        /// <summary>The track the car stands on (its front bogie's), or null if unknown.</summary>
        public string Track;
        /// <summary>Along that track, for standing order.</summary>
        public double Span;
        /// <summary>The station it stands at: its track's, else the nearest; null if unknown.</summary>
        public string StationId;
        /// <summary>Its place in the player's train from the loco end, or -1 when not in it.</summary>
        public int TrainIndex = -1;

        public bool InTrain => TrainIndex >= 0;
    }

    /// <summary>One track drawn on a board, or the player's train standing there.</summary>
    public sealed class Lane
    {
        public string Label;
        public string Sub;
        /// <summary>The track's game name; null for the player's train.</summary>
        public string Track;
        public bool Train;
        public readonly List<LineCar> Cars = new List<LineCar>();
    }

    /// <summary>A station's board: its tracks with their cars, and the cars bound there from elsewhere.</summary>
    public sealed class Board
    {
        public LineStation Station;
        public readonly List<Lane> Lanes = new List<Lane>();
        public readonly List<LineCar> Incoming = new List<LineCar>();
        public int PickUps, SetOuts, AtWork;
    }

 public static class StationBoards
    {
        /// <summary>
        /// The stations west to east. MurphyOps' billing mileposts rise eastward
        /// (Andrews -32.4 … Bryson City 255 … Sylva 1550), so the line's order
        /// is theirs; equal mileposts keep MurphyOps' own order.
        /// </summary>
        public static List<LineStation> Order(IEnumerable<LineStation> stations) =>
            stations.Select((s, i) => (s, i)).OrderBy(x => x.s.Milepost).ThenBy(x => x.i).Select(x => x.s).ToList();

        /// <summary>
        /// The station code in a yard track's name: the game names them
        /// "[Y]_[BC]_[B-04-S]", the second bracket the station's. Null for any
        /// other name.
        /// </summary>
        public static string StationCodeOf(string track)
        {
            if (string.IsNullOrEmpty(track) || track[0] != '[')
                return null;
            var parts = track.Split('_');
            if (parts.Length < 3)
                return null;
            var code = parts[1];
            return code.Length > 2 && code[0] == '[' && code[code.Length - 1] == ']' ? code.Substring(1, code.Length - 2) : null;
        }

        /// <summary>A track's short name on a board: "B-04-S" for a yard's, else the name.</summary>
        public static string ShortTrack(string track)
        {
            if (StationCodeOf(track) == null)
                // A custom map's own track: "[#] main-24" is "main-24".
                return track != null && track.StartsWith("[#] ", StringComparison.Ordinal) ? track.Substring(4) : track;
            var parts = track.Split('_');
            var last = parts[parts.Length - 1];
            return last.Length > 2 && last[0] == '[' && last[last.Length - 1] == ']' ? last.Substring(1, last.Length - 2) : last;
        }

        /// <summary>What a car needs, seen from <paramref name="stationId"/>'s board.</summary>
        public static Need NeedOf(LineCar car, string stationId)
        {
            if (car.State == null)
                return car.InTrain ? Need.Through : Need.NoBill;
            if (car.InTrain)
                return car.State == "Open" && car.DestStationId == stationId ? Need.SetOut : Need.Through;
            switch (car.State)
            {
                case "Open":
                    return car.AtDestination ? Need.Spotting : Need.PickUp;
                case "Servicing":
                    return Need.AtWork;
                case "AwaitingPickup":
                    return Need.Left;
                default:
                    return Need.NoBill;
            }
        }

        /// <summary>
        /// A station's board. Its tracks are its waybill tracks in MurphyOps'
        /// order (tracks shared by components drawn once), then any other
        /// track where cars stand there, by name; the player's train first when
        /// it stands there, then the tracks holding cars, then the empty ones. Cars stand in order along each track. Incoming are
        /// the cars elsewhere billed here and still to arrive, the train's first.
        /// </summary>
        public static Board Build(LineStation station, IReadOnlyList<LineTrack> tracks, IReadOnlyList<LineCar> cars, string trainStationId)
        {
            var board = new Board { Station = station };
            var id = station.Id;
            if (trainStationId == id)
            {
                var train = new Lane { Label = "YOUR TRAIN", Sub = "from the loco end", Train = true };
                train.Cars.AddRange(cars.Where(c => c.InTrain).OrderBy(c => c.TrainIndex));
                if (train.Cars.Count > 0)
                    board.Lanes.Add(train);
            }
            var byTrack = new Dictionary<string, Lane>(StringComparer.Ordinal);
            foreach (var t in tracks)
            {
                if (t.StationId != id || string.IsNullOrEmpty(t.Track))
                    continue;
                if (byTrack.TryGetValue(t.Track, out var shared))
                {
                    if (!shared.Label.Split(new[] { " / " }, StringSplitOptions.None).Contains(t.Code))
                        shared.Label += " / " + t.Code;
                    continue;
                }
                var lane = new Lane { Label = t.Code, Sub = t.Name, Track = t.Track };
                byTrack[t.Track] = lane;
                board.Lanes.Add(lane);
            }
            var others = new SortedDictionary<string, Lane>(StringComparer.Ordinal);
            foreach (var car in cars)
            {
                if (car.InTrain || car.StationId != id)
                    continue;
                var key = car.Track ?? "";
                if (!byTrack.TryGetValue(key, out var lane) && !others.TryGetValue(key, out lane))
                {
                    var yard = StationCodeOf(key) != null;
                    lane = new Lane
                    {
                        Label = key.Length == 0 ? "UNKNOWN" : ShortTrack(key),
                        Sub = key.Length == 0 ? "not seen yet" : yard ? "yard track" : "other track",
                        Track = key,
                    };
                    others[key] = lane;
                }
                lane.Cars.Add(car);
            }
            board.Lanes.AddRange(others.Values);
            foreach (var lane in board.Lanes)
                if (!lane.Train)
                    lane.Cars.Sort((a, b) => a.Span.CompareTo(b.Span));
            // Two tracks one code names (a mill's two spurs) are told apart by their order.
            foreach (var same in board.Lanes.Where(l => !l.Train).GroupBy(l => l.Label).Where(g => g.Count() > 1))
            {
                var n = 0;
                foreach (var lane in same)
                    lane.Sub = $"{lane.Sub} · track {++n}";
            }
            // The tracks holding cars first, so the work is on the first page; each keeps MurphyOps' order within.
            var ordered = board.Lanes.Select((l, i) => (l, i)).OrderBy(x => x.l.Train ? 0 : x.l.Cars.Count > 0 ? 1 : 2).ThenBy(x => x.i).Select(x => x.l).ToList();
            board.Lanes.Clear();
            board.Lanes.AddRange(ordered);

            foreach (var lane in board.Lanes)
                foreach (var car in lane.Cars)
                    switch (NeedOf(car, id))
                    {
                        case Need.PickUp:
                            board.PickUps++;
                            break;
                        case Need.SetOut:
                            board.SetOuts++;
                            break;
                        case Need.AtWork:
                        case Need.Spotting:
                            board.AtWork++;
                            break;
                    }

            board.Incoming.AddRange(cars
                .Where(c => c.State == "Open" && c.DestStationId == id && (c.InTrain || c.StationId != id))
                .OrderBy(c => c.InTrain ? 0 : 1).ThenBy(c => c.TrainIndex).ThenBy(c => c.Mark, StringComparer.Ordinal));
            return board;
        }

        /// <summary>The station a car's tracks put it at: a waybill track's, else a yard's by its code; null if neither.</summary>
        public static string StationOfTrack(string track, IReadOnlyDictionary<string, string> waybillTracks, IReadOnlyDictionary<string, string> byCode)
        {
            if (string.IsNullOrEmpty(track))
                return null;
            if (waybillTracks.TryGetValue(track, out var station))
                return station;
            var code = StationCodeOf(track);
            return code != null && byCode.TryGetValue(code, out station) ? station : null;
        }
    }
}
