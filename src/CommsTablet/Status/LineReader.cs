using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CommsTablet.Core.Boards;
using DV.Utils;
using UnityEngine;

namespace CommsTablet.Status
{
    /// <summary>
    /// The Murphy Branch line as MurphyOps runs it, for the station boards
    /// (#224): its areas as stations, the tracks its waybills name, and each of
    /// its cars with its waybill and where it stands now. Read by reflection
    /// through <see cref="MurphyOpsLink"/>, as the cuts read waybills; on a
    /// DvMp guest MurphyOps mirrors the host's state, so both read the same.
    /// A car stands at the station its track belongs to (a waybill track's, or
    /// a yard's by the code in its name), else at the nearest station.
    /// </summary>
    internal static class LineReader
    {
        internal sealed class Line
        {
            internal List<LineStation> Stations;
            internal List<LineTrack> Tracks;
            internal readonly List<LineCar> Cars = new List<LineCar>();
            /// <summary>Where the player's train stands, or null without one.</summary>
            internal string TrainStationId;
            /// <summary>The station nearest the player.</summary>
            internal string PlayerStationId;
        }

        private const float ReadSeconds = 1f;

        private static object staticFrom;
        private static List<LineStation> stations;
        private static List<LineTrack> tracks;
        private static Dictionary<string, string> waybillTracks, byCode;
        private static Line line;
        private static float readAt = float.NegativeInfinity;
        private static string why;

        private static readonly Dictionary<(Type, string), PropertyInfo> props = new Dictionary<(Type, string), PropertyInfo>();

        internal static void Forget()
        {
            staticFrom = null;
            stations = null;
            tracks = null;
            line = null;
            readAt = float.NegativeInfinity;
        }

#if !PUBLIC_RELEASE
        internal static void ReadNowForTest() => readAt = float.NegativeInfinity;
#endif

        /// <summary>The line now (read at most once a second), or null with why not.</summary>
        internal static Line Read(out string reason)
        {
            if (Time.unscaledTime - readAt >= ReadSeconds)
            {
                readAt = Time.unscaledTime;
                try
                {
                    line = Fill(out why);
                }
                catch (Exception e)
                {
                    Main.Mod?.Logger.LogException("Reading MurphyOps' line for the station boards failed", e);
                    line = null;
                    why = "MurphyOps' cars could not be read";
                }
            }
            reason = why;
            return line;
        }

        /// <summary>The waybill destinations' codes on a track ("BCE-C1 · BCE-D1"), or null for a track no waybill names.</summary>
        internal static string CodesOn(string track)
        {
            if (track == null || Read(out _) == null || tracks == null)
                return null;
            string codes = null;
            foreach (var t in tracks)
                if (t.Track == track)
                    codes = codes == null ? t.Code : codes + " · " + t.Code;
            return codes;
        }

        private static object P(object o, string name)
        {
            if (o == null)
                return null;
            var type = o.GetType();
            if (!props.TryGetValue((type, name), out var p))
                props[(type, name)] = p = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return p?.GetValue(o, null);
        }

        private static string S(object o, string name) => P(o, name) as string;

        private static Line Fill(out string reason)
        {
            if (!MurphyOpsLink.TryEngine(out var engine, out var state, out var data))
            {
                reason = "MurphyOps is not running operations here";
                return null;
            }
            if (staticFrom != data)
                ReadStatic(data);
            var read = new Line { Stations = stations, Tracks = tracks };

            var spawner = SingletonBehaviour<CarSpawner>.Instance;
            var byGuid = new Dictionary<string, TrainCar>(StringComparer.Ordinal);
            if (spawner != null)
                foreach (var c in spawner.AllCars)
                    if (c != null && !string.IsNullOrEmpty(c.CarGUID))
                        byGuid[c.CarGUID] = c;

            var places = Places();
            var train = Train(out var trainCar);
            if (trainCar != null)
                read.TrainStationId = StationAt(Where(trainCar).Track, trainCar.transform.position, places);
            var player = PlayerManager.PlayerTransform;
            if (player != null)
                read.PlayerStationId = Nearest(player.position, places);

            if (!(P(state, "Cars") is IDictionary cars))
            {
                reason = "MurphyOps has no cars";
                return null;
            }
            var waybills = P(state, "Waybills") as IDictionary;
            var loads = P(data, "Loads") as IDictionary;
            foreach (DictionaryEntry entry in cars)
            {
                var guid = entry.Key as string;
                var record = entry.Value;
                var car = new LineCar
                {
                    Guid = guid,
                    Mark = S(record, "Mark"),
                    Class = S(record, "ClassId"),
                };
                byGuid.TryGetValue(guid ?? "", out var tc);
                if (string.IsNullOrEmpty(car.Mark))
                    car.Mark = tc != null ? tc.ID : guid;
                if (tc != null)
                {
                    var (track, span) = Where(tc);
                    car.Track = track;
                    car.Span = span;
                    car.StationId = StationAt(track, tc.transform.position, places);
                    car.TrainIndex = train.TryGetValue(tc, out var index) ? index : -1;
                }
                else if (P(record, "LastSeen") is object seen)
                {
                    car.Track = S(seen, "Track");
                    car.Span = P(seen, "Span") is double s ? s : 0;
                    car.StationId = StationsOf(car.Track);
                }
                var id = S(record, "WaybillId");
                var wb = id != null && waybills != null && waybills.Contains(id) ? waybills[id] : null;
                if (wb != null)
                {
                    var dest = S(wb, "Dest");
                    var (code, name, where) = MurphyOpsLink.Destination(data, dest);
                    car.Waybill = S(wb, "Id") ?? id;
                    car.State = P(wb, "State")?.ToString();
                    car.DestId = dest;
                    car.DestCode = code;
                    car.DestName = name;
                    car.DestStationId = where == null ? null : S(where, "AreaId") ?? S(P(where, "Industry"), "AreaId");
                    car.Late = P(wb, "Late") is bool late && late;
                    car.AtDestination = car.State == "Open" && MurphyOpsLink.AtDestination(engine, wb);
                    car.Loading = car.State == "Servicing" && MurphyOpsLink.Loads(data, dest);
                    car.Progress = P(record, "Progress") is double progress ? progress : 0;
                    var loadId = S(wb, "LoadId");
                    var loadName = loadId != null && loads != null && loads.Contains(loadId) ? S(loads[loadId], "Name") : null;
                    car.Load = string.IsNullOrEmpty(loadName) ? null : loadName.ToLowerInvariant();
                }
                read.Cars.Add(car);
            }
            reason = null;
            return read;
        }

        /// <summary>MurphyOps' areas and waybill tracks, which change only with its data.</summary>
        private static void ReadStatic(object data)
        {
            staticFrom = data;
            var list = new List<LineStation>();
            foreach (var a in (P(data, "Areas") as IEnumerable) ?? Array.Empty<object>())
                list.Add(new LineStation
                {
                    Id = S(a, "Id"),
                    Name = S(a, "Name"),
                    Code = S(a, "Station"),
                    Color = S(a, "Color"),
                    Milepost = P(a, "Milepost") is double m ? m : 0,
                });
            stations = StationBoards.Order(list);
            tracks = new List<LineTrack>();
            foreach (var industry in (P(data, "Industries") as IEnumerable) ?? Array.Empty<object>())
                foreach (var component in (P(industry, "Components") as IEnumerable) ?? Array.Empty<object>())
                    AddTracks(component, S(component, "FullId"), S(component, "Code"), S(industry, "Name"), S(industry, "AreaId"), false);
            foreach (var x in (P(data, "Interchanges") as IEnumerable) ?? Array.Empty<object>())
                AddTracks(x, S(x, "Id"), S(x, "Code"), S(x, "Name"), S(x, "AreaId"), true);
            waybillTracks = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var t in tracks)
                if (!waybillTracks.ContainsKey(t.Track))
                    waybillTracks[t.Track] = t.StationId;
            byCode = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var s in stations)
                if (!string.IsNullOrEmpty(s.Code) && !byCode.ContainsKey(s.Code))
                    byCode[s.Code] = s.Id;
        }

        private static void AddTracks(object destination, string id, string code, string name, string stationId, bool interchange)
        {
            foreach (var spot in (P(destination, "SpotList") as IEnumerable) ?? Array.Empty<object>())
            {
                var track = S(spot, "RuntimeName");
                if (string.IsNullOrEmpty(track))
                    continue;
                var known = tracks.FirstOrDefault(t => t.Track == track && t.Code == code);
                if (known == null)
                    tracks.Add(known = new LineTrack { Track = track, Code = code, Name = name, StationId = stationId, Interchange = interchange, DestId = id });
                if (P(spot, "From") is double from && P(spot, "To") is double to)
                    known.Spots.Add((from, to));
            }
        }

        private static string StationsOf(string track) => StationBoards.StationOfTrack(track, waybillTracks, byCode);

        private static string StationAt(string track, Vector3 position, List<(Vector3, string)> places) =>
            StationsOf(track) ?? Nearest(position, places);

        /// <summary>The game's stations that are MurphyOps areas, by where they stand.</summary>
        private static List<(Vector3, string)> Places()
        {
            var found = new List<(Vector3, string)>();
            if (StationController.allStations == null)
                return found;
            foreach (var st in StationController.allStations)
                if (st != null && st.stationInfo != null && st.stationInfo.YardID != null && byCode.TryGetValue(st.stationInfo.YardID, out var id))
                    found.Add((st.transform.position, id));
            return found;
        }

        private static string Nearest(Vector3 position, List<(Vector3, string)> places)
        {
            string best = null;
            var bestDistance = float.MaxValue;
            foreach (var (at, id) in places)
            {
                var d = (at - position).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = id;
                }
            }
            return best;
        }

        private static (string Track, double Span) Where(TrainCar car)
        {
            var bogie = car.Bogies != null && car.Bogies.Length > 0 ? car.FrontBogie : null;
            if (bogie == null || bogie.track == null)
                return (null, 0);
            return (bogie.track.name, bogie.traveller != null ? bogie.traveller.Span : 0);
        }

        /// <summary>The player's train (the car they ride, else their last loco), each car's place from the loco end.</summary>
        private static Dictionary<TrainCar, int> Train(out TrainCar anchor)
        {
            var order = new Dictionary<TrainCar, int>();
            anchor = PlayerManager.Car != null ? PlayerManager.Car : PlayerManager.LastLoco;
            if (anchor == null || anchor.trainset == null)
            {
                anchor = null;
                return order;
            }
            var cars = anchor.trainset.cars;
            var reverse = cars.Count > 1 && cars[cars.Count - 1].IsLoco && !cars[0].IsLoco;
            for (var i = 0; i < cars.Count; i++)
                order[cars[reverse ? cars.Count - 1 - i : i]] = i;
            return order;
        }
    }
}
