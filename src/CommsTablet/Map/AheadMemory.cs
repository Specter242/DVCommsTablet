using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Tracks;
using CommsTablet.Core.Units;
using DV.Utils;
using Newtonsoft.Json.Linq;

namespace CommsTablet.Map
{
    /// <summary>
    /// Track Ahead's destination and the chart's span, kept in the save
    /// (#503): put in the game's save data as they change, so they are
    /// written with the game's next save and come back with the save they
    /// belong to. Only a destination picked on the map: a job's comes from
    /// the job. With them what each type of loco has been seen to pull (#499).
    /// Not on a multiplayer guest, whose save data is not its own.
    /// </summary>
    internal static class AheadMemory
    {
        internal const string DestinationKey = "CommsTablet_AheadDestination", RangeKey = "CommsTablet_AheadRange", PullKey = "CommsTablet_LocoPull",
            AvoidedKey = "CommsTablet_AheadAvoided";

        private static bool warned;

        private static SaveGameData Data
        {
            get
            {
                var saves = Session.IsMultiplayerClient ? null : SingletonBehaviour<SaveGameManager>.Instance;
                return saves != null ? saves.data : null;
            }
        }

        internal static void KeepDestination(AheadGoal goal)
        {
            try
            {
                var data = Data;
                if (data == null)
                    return;
                var saved = goal != null && goal.Picked && MapWorld.HasNetwork ? Written(MapWorld.Network, goal) : null;
                if (saved != null)
                    data.SetJObject(DestinationKey, saved);
                else
                    data.RemoveData(DestinationKey);
            }
            catch (Exception e)
            {
                Warn("Could not keep Track Ahead's destination in the save", e);
            }
        }

        internal static void KeepRange(int range)
        {
            try
            {
                Data?.SetInt(RangeKey, range);
            }
            catch (Exception e)
            {
                Warn("Could not keep Track Ahead's range in the save", e);
            }
        }

        /// <summary>The tracks to keep routes off (#500), each known as a destination is.</summary>
        internal static void KeepAvoided(AvoidedTracks avoided)
        {
            try
            {
                var data = Data;
                if (data == null || !MapWorld.HasNetwork)
                    return;
                if (avoided.Count == 0)
                {
                    data.RemoveData(AvoidedKey);
                    return;
                }
                var network = MapWorld.Network;
                var tracks = new JArray();
                foreach (var track in avoided.Tracks)
                    tracks.Add(new JObject { ["track"] = track, ["rail"] = network.Tracks[track].name, ["length"] = network.Graph.Length(track), ["name"] = avoided.NameOf(track) });
                data.SetJObject(AvoidedKey, new JObject { ["tracks"] = tracks });
            }
            catch (Exception e)
            {
                Warn("Could not keep the tracks to avoid in the save", e);
            }
        }

        internal static void ReadAvoided(TrackNetwork network, JObject saved, AvoidedTracks into)
        {
            if (!(saved?["tracks"] is JArray tracks))
                return;
            foreach (var item in tracks)
            {
                var track = Find(network, item as JObject);
                if (track.HasValue)
                    into.Add(track.Value, (string)item["name"]);
            }
        }

        internal static void KeepPull(IEnumerable<KeyValuePair<string, PullCurve>> curves)
        {
            try
            {
                var data = Data;
                if (data == null)
                    return;
                var saved = new JObject();
                foreach (var curve in curves)
                    saved[curve.Key] = new JArray(curve.Value.Written());
                data.SetJObject(PullKey, saved);
            }
            catch (Exception e)
            {
                Warn("Could not keep what the locos pull in the save", e);
            }
        }

        internal static void RestorePull(IDictionary<string, PullCurve> curves)
        {
            try
            {
                var saved = Data?.GetJObject(PullKey);
                if (saved == null)
                    return;
                foreach (var property in saved.Properties())
                {
                    if (property.Value is JArray kn)
                        curves[property.Name] = PullCurve.From(kn.ToObject<double[]>());
                }
            }
            catch (Exception e)
            {
                Warn("Could not read what the locos pull from the save", e);
            }
        }

        /// <summary>The loaded save's destination and span, once its world's network is read.</summary>
        internal static void Restore(TrackNetwork network)
        {
            try
            {
                var data = Data;
                if (data == null)
                    return;
                var range = data.GetInt(RangeKey);
                if (range.HasValue && range.Value >= 0 && range.Value < UnitFormat.RangeCount)
                    TabletAhead.Range = range.Value;
                ReadAvoided(network, data.GetJObject(AvoidedKey), AheadRoute.Avoided);
                var goal = Read(network, data.GetJObject(DestinationKey));
                if (goal != null)
                    AheadRoute.Destination = goal;
            }
            catch (Exception e)
            {
                Warn("Could not read Track Ahead's destination from the save", e);
            }
        }

        internal static JObject Written(TrackNetwork network, AheadGoal goal) => new JObject
        {
            ["track"] = goal.Track,
            ["rail"] = network.Tracks[goal.Track].name,
            ["length"] = network.Graph.Length(goal.Track),
            ["name"] = goal.Name,
            ["offset"] = goal.Offset,
        };

        private static int? Find(TrackNetwork network, JObject saved)
        {
            if (saved == null)
                return null;
            var place = new SavedPlace((int?)saved["track"] ?? -1, (string)saved["rail"], (double?)saved["length"] ?? double.NaN);
            return place.Find(network.Tracks.Length, t => network.Tracks[t] != null ? network.Tracks[t].name : null, network.Graph.Length);
        }

        internal static AheadGoal Read(TrackNetwork network, JObject saved)
        {
            var track = Find(network, saved);
            if (!track.HasValue)
                return null;
            // A rural platform can have a precise offset even on a short track.
            // A whole-track goal has no offset, even if that yard track is long.
            var offset = (double?)saved["offset"];
            if (offset.HasValue && !(offset >= 0 && offset <= network.Graph.Length(track.Value)))
                return null;
            var goal = AheadGoal.ForPlace(network, new TrackPosition(track.Value, offset ?? 0), null);
            goal.Offset = offset;
            // The name it was picked by: a track with no code of its own was named for the station it was picked at.
            var name = (string)saved["name"];
            if (!string.IsNullOrEmpty(name))
                goal.Name = name;
            return goal;
        }

        private static void Warn(string what, Exception e)
        {
            if (warned)
                return;
            warned = true;
            Main.Mod?.Logger.LogException(what, e);
        }
    }
}
