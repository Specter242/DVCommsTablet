#if IMPERIAL_UNITS
using System;
using System.Reflection;
using CommsTablet.Core.Units;

namespace CommsTablet
{
    /// <summary>
    /// The map loaded, from Mapify by reflection: <c>Mapify.Map.Maps.IsDefaultMap</c> and
    /// <c>LoadedMap.name</c>, the two reads Murphy Imperial's own map check makes
    /// (its <c>MapDetector</c>). The Units setting's Auto is imperial only on the Murphy
    /// Branch (owner, 2026-12-16: "this should not be default on stock map"). Without
    /// Mapify, or with a member missing, the map is the stock one; Murphy Imperial's
    /// <c>ImperialApi.LoadedMapName</c> is asked instead when Mapify cannot be read.
    /// Nothing of Mapify is shipped or referenced.
    /// </summary>
    internal static class MapLink
    {
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private static bool bound;
        private static PropertyInfo isDefault, loaded;
        private static FieldInfo nameField;

        /// <summary>The custom map loaded, by its Mapify name; null on the stock map, without Mapify, or before a session.</summary>
        internal static string LoadedMapName
        {
            get
            {
                Bind();
                if (isDefault == null || loaded == null)
                    return ImperialLink.LoadedMapName;
                try
                {
                    if (!(isDefault.GetValue(null, null) is bool stock) || stock)
                        return null;
                    var map = loaded.GetValue(null, null);
                    if (map == null)
                        return null;
                    nameField = nameField ?? map.GetType().GetField("name", BindingFlags.Public | BindingFlags.Instance);
                    return nameField?.GetValue(map) as string;
                }
                catch (Exception e)
                {
                    Main.Mod?.Logger.Warning($"Mapify's loaded map could not be read ({e.GetType().Name}: {e.Message}); Units' Auto takes the map as the stock one");
                    isDefault = loaded = null;
                    return ImperialLink.LoadedMapName;
                }
            }
        }

        /// <summary>Whether the Murphy Branch is the map loaded.</summary>
        internal static bool OnMurphyBranch => UnitSet.IsMurphyBranch(LoadedMapName);

        private static void Bind()
        {
            if (bound)
                return;
            bound = true;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "Mapify")
                    continue;
                var maps = assembly.GetType("Mapify.Map.Maps", false);
                isDefault = maps?.GetProperty("IsDefaultMap", Static);
                loaded = maps?.GetProperty("LoadedMap", Static);
                if (isDefault?.PropertyType != typeof(bool))
                    isDefault = null;
                break;
            }
        }

        /// <summary>Whether Mapify's members were found (for the contract check).</summary>
        internal static bool Found()
        {
            Bind();
            return isDefault != null && loaded != null;
        }
    }
}
#endif
