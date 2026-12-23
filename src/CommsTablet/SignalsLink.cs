using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Tracks;
using CommsTablet.Map;
using UnityEngine;

namespace CommsTablet
{
    /// <summary>
    /// DV Signals' signals (WhistleWiz, Nexus and GitHub; read at 1.1.3), by
    /// reflection only, for Track Ahead (#501): where each stands, which way
    /// it is read, and whether what it shows forbids passing. What else an
    /// aspect means is up to each signal pack, so it is not told. The mod
    /// has no API set aside for this; with a member missing there are no
    /// signals on the tablet. Nothing of the mod is shipped or referenced.
    /// </summary>
    internal static class SignalsLink
    {
        /// <summary>How often the list of signals is read again, in seconds: a pack or a setting can change them.</summary>
        private const float ReadAgain = 30f;

        private static bool bound, failed;
        private static PropertyInfo running, controllers, placement, current, disallows, exists;
        private static FieldInfo type, track, direction, span;
        private static MethodInfo shown;
        private static PropertyInfo instance;

        private static TrackNetwork readFor;
        private static float readAt;
        private static readonly List<LineSignal> signals = new List<LineSignal>();
        private static readonly List<object> own = new List<object>();

        /// <summary>Whether DV Signals is loaded and reads.</summary>
        internal static bool Bound
        {
            get
            {
                Bind();
                return shown != null && !failed;
            }
        }

        internal static void Forget()
        {
            readFor = null;
            signals.Clear();
            own.Clear();
        }

        /// <summary>The first signal a train on this path will read, or null.</summary>
        internal static SignalAhead? First(TrackNetwork network, AheadPath path, double nose)
        {
            if (!Bound)
                return null;
            try
            {
                if (!(bool)running.GetValue(null))
                    return null;
                if (readFor != network || Time.unscaledTime - readAt > ReadAgain)
                    ReadAll(network);
                return SignalAhead.First(path, nose, signals, Shows);
            }
            catch (Exception e)
            {
                failed = true;
                Main.Mod?.Logger.Warning($"DV Signals could not be read ({e.GetType().Name}: {e.Message}); Track Ahead shows no signals for the rest of the session");
                return null;
            }
        }

        // Whether the signal forbids passing now; null for one that is off or gone.
        private static bool? Shows(int index)
        {
            var controller = own[index];
            if (!(bool)exists.GetValue(controller))
                return null;
            var signal = shown.Invoke(controller, null);
            var aspect = signal != null ? current.GetValue(signal) : null;
            return aspect != null ? (bool)disallows.GetValue(aspect) : (bool?)null;
        }

        private static void ReadAll(TrackNetwork network)
        {
            readFor = network;
            readAt = Time.unscaledTime;
            signals.Clear();
            own.Clear();
            var manager = instance.GetValue(null) as UnityEngine.Object;
            if (manager == null)
                return;
            foreach (var controller in (IEnumerable)controllers.GetValue(manager))
            {
                if (controller == null)
                    continue;
                // A shunting or spacing signal is not one for a train on the line (its own HasMainSignal), and a distant or repeater only tells of the one after it.
                var kind = type.GetValue(controller).ToString();
                if (kind == "Shunting" || kind == "Spacing" || kind == "Distant" || kind == "Repeater")
                    continue;
                var placed = placement.GetValue(controller);
                if (placed == null || !(track.GetValue(placed) is RailTrack rail) || rail == null || !network.TryGetTrack(rail, out var index))
                    continue;
                // Its direction is the way it looks, from the switch it guards out to the train: that train runs the other way.
                var away = direction.GetValue(placed).ToString() == "Out";
                signals.Add(new LineSignal(index, (double)span.GetValue(placed), !away));
                own.Add(controller);
            }
        }

        private static void Bind()
        {
            if (bound)
                return;
            bound = true;
            Assembly game = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name == "Signals.Game")
                    game = assembly;
            }
            if (game == null)
                return;
            const BindingFlags any = BindingFlags.Public | BindingFlags.Instance;
            const BindingFlags shared = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
            var manager = game.GetType("Signals.Game.SignalManager", false);
            var controller = game.GetType("Signals.Game.Controllers.BasicSignalController", false);
            var signal = game.GetType("Signals.Game.Signal", false);
            var place = game.GetType("Signals.Game.SignalPlacementInfo", false);
            running = manager?.GetProperty("Running", shared);
            instance = manager?.GetProperty("Instance", shared);
            controllers = manager?.GetProperty("AllControllers", any);
            type = controller?.GetField("Type", any);
            exists = controller?.GetProperty("Exists", any);
            placement = controller?.GetProperty("PlacementInfo", any);
            track = place?.GetField("Track", any);
            direction = place?.GetField("Direction", any);
            span = place?.GetField("Span", any);
            current = signal?.GetProperty("CurrentAspect", any);
            disallows = game.GetType("Signals.Game.Aspects.IAspect", false)?.GetProperty("DisallowPassing", any);
            var read = controller?.GetMethod("GetControllerSignal", any, null, Type.EmptyTypes, null);
            var all = running != null && instance != null && controllers != null && type != null && exists != null && placement != null && track != null
                && direction != null && span != null && span.FieldType == typeof(double) && current != null && disallows != null && read != null;
            shown = all ? read : null;
            Main.Mod?.Logger.Log(all ? "DV Signals found: Track Ahead shows its signals" : "DV Signals found, but not what Track Ahead reads of it: it shows no signals");
        }

#if !PUBLIC_RELEASE
        internal static int CountForTest => signals.Count;

        /// <summary>DV Signals' own object for a signal: its BasicSignalController.</summary>
        internal static object ControllerForTest(int index) => own[index];
#endif
    }
}
