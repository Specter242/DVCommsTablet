using System;
using System.Collections.Generic;
using System.Reflection;
using CommsTablet.Core.Ahead;

namespace CommsTablet.Map
{
 internal static class AuthoredSpeeds
    {
        private static Type type;
        private static FieldInfo from, to, forward, reverse;

        private static bool Resolve()
        {
            if (type != null)
                return true;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "MapifyEditor")
                    continue;
                var found = assembly.GetType("Mapify.Editor.AuthoredTrackSpeed", false);
                from = found?.GetField("fromFractions");
                to = found?.GetField("toFractions");
                forward = found?.GetField("forwardMph");
                reverse = found?.GetField("reverseMph");
                if (from != null && to != null && forward != null && reverse != null)
                    type = found;
                return type != null;
            }
            return false;
        }

        /// <summary>The limits the map gives each track, by the network's index; null where it gives none, or when the map gives none at all.</summary>
        internal static PostedLimits[] Read(TrackNetwork network)
        {
            PostedLimits[] read = null;
            try
            {
                if (!Resolve())
                    return null;
                for (var t = 0; t < network.Tracks.Length; t++)
                {
                    var track = network.Tracks[t];
                    var data = track != null ? track.GetComponent(type) : null;
                    if (data == null)
                        continue;
                    var limits = PostedLimits.FromMap(from.GetValue(data) as float[], to.GetValue(data) as float[],
                        forward.GetValue(data) as int[], reverse.GetValue(data) as int[], network.Graph.Length(t));
                    if (limits == null)
                        continue;
                    read = read ?? new PostedLimits[network.Tracks.Length];
                    read[t] = limits;
                }
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.Warning($"The map's own speed limits could not be read; Track Ahead works them out from the curves: {e.Message}");
                return null;
            }
            return read;
        }
    }
}
