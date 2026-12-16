#if IMPERIAL_UNITS
using System;
using System.Reflection;
using CommsTablet.Core.Units;
using UnityModManagerNet;

namespace CommsTablet
{
    /// <summary>
    /// Murphy Imperial's public API (<c>MurphyImperial.ImperialApi</c>, from
    /// 0.1.0), by reflection only: whether it is converting the game's speeds,
    /// its lengths, and its pressures, temperatures and weights now. Its
    /// <c>StateChanged</c> event bumps <see cref="Revision"/>, so a page that
    /// keeps a picture redraws it. Without the mod, or with a member missing,
    /// every group reads false and Auto shows metric. Nothing of the mod is
    /// shipped or referenced (#352).
    /// </summary>
    internal static class ImperialLink
    {
        private static bool bound;
        private static Func<bool> speed, lengths, weights;
        private static Func<string> mapName;
        private static Delegate subscribed;

        /// <summary>Bumped when Murphy Imperial says its state changed.</summary>
        internal static int Revision { get; private set; }

        /// <summary>The map Murphy Imperial says is loaded (its <c>LoadedMapName</c>), or null.</summary>
        internal static string LoadedMapName
        {
            get
            {
                Bind();
                if (mapName == null)
                    return null;
                try
                {
                    return mapName();
                }
                catch (Exception)
                {
                    mapName = null;
                    return null;
                }
            }
        }

        // Bound before the field is read: the first read of a session is Murphy Imperial's too.
        internal static bool Speed => Bind() && Read(speed, "IsSpeedActive");
        internal static bool Lengths => Bind() && Read(lengths, "IsLengthsActive");
        internal static bool Weights => Bind() && Read(weights, "IsPressuresTempsWeightsActive");

        private static bool Read(Func<bool> f, string name)
        {
            if (f == null)
                return false;
            try
            {
                return f();
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.Warning($"The imperial units API's {name} failed ({e.GetType().Name}: {e.Message}); the tablet shows metric in Auto for the rest of the session");
                speed = lengths = weights = null;
                return false;
            }
        }

        /// <summary>Binds the API once; true, so a getter can bind before it reads its field.</summary>
        private static bool Bind()
        {
            if (bound)
                return true;
            bound = true;
            Type api = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "MurphyImperial")
                    continue;
                api = assembly.GetType("MurphyImperial.ImperialApi", false);
                if (api != null)
                    break;
            }
            if (api == null)
                return true;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            speed = Getter(api.GetProperty("IsSpeedActive", flags));
            lengths = Getter(api.GetProperty("IsLengthsActive", flags));
            weights = Getter(api.GetProperty("IsPressuresTempsWeightsActive", flags));
            var name = api.GetProperty("LoadedMapName", flags)?.GetGetMethod();
            if (name != null && name.ReturnType == typeof(string))
                mapName = (Func<string>)Delegate.CreateDelegate(typeof(Func<string>), name, false);
            var changed = api.GetEvent("StateChanged", flags);
            if (changed != null && changed.EventHandlerType == typeof(Action))
            {
                try
                {
                    subscribed = (Action)OnStateChanged;
                    changed.AddEventHandler(null, subscribed);
                }
                catch (Exception)
                {
                    subscribed = null;
                }
            }
            Main.Mod?.Logger.Log($"Imperial units API found: IsSpeedActive {Has(speed)}, IsLengthsActive {Has(lengths)}, " +
                                 $"IsPressuresTempsWeightsActive {Has(weights)}, StateChanged {(subscribed != null ? "yes" : "no")}");
            return true;
        }

        private static void OnStateChanged() => Revision++;

        private static string Has(Delegate d) => d != null ? "yes" : "no";

        private static Func<bool> Getter(PropertyInfo property)
        {
            var get = property?.GetGetMethod();
            if (get == null || get.ReturnType != typeof(bool))
                return null;
            try
            {
                return (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), get, false);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Whether the API was found, and the members it lacks (for the contract check and the self-test).</summary>
        internal static bool Found(out string missing)
        {
            Bind();
            var names = new System.Collections.Generic.List<string>();
            if (speed == null) names.Add("IsSpeedActive");
            if (lengths == null) names.Add("IsLengthsActive");
            if (weights == null) names.Add("IsPressuresTempsWeightsActive");
            if (subscribed == null) names.Add("StateChanged");
            missing = string.Join(", ", names);
            return names.Count < 4;
        }
    }

    /// <summary>
    /// The Comms Tablet's own settings, saved in its Settings.xml and shown
    /// in the tablet's Settings app under Comms Tablet.
    /// </summary>
    public sealed class TabletSettings : UnityModManager.ModSettings, IDrawable
    {
        [Draw("Units", Tooltip = "Auto uses metric unless the map runs in imperial units. Imperial and Metric hold on every map.")]
        public UnitsChoice Units = UnitsChoice.Auto;

        public override void Save(UnityModManager.ModEntry modEntry) => Save(this, modEntry);

        public void OnChange() { }
    }
}
#endif
