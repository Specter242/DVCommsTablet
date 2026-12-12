using System;

namespace CommsTablet
{
    /// <summary>Other mods' types, which may not be there.</summary>
    internal static class ModTypes
    {
        /// <summary>
        /// The loaded type of this full name (namespace included), or null. Not
        /// AccessTools.TypeByName: for a mod that isn't installed that lists every
        /// type of every assembly, together seconds at the tablet's first draw (#325).
        /// Each assembly is asked for the one name instead.
        /// </summary>
        internal static Type Find(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = assembly.GetType(fullName, false);
                    if (type != null)
                        return type;
                }
                catch (Exception)
                {
                    // An assembly whose own references are missing, or one still being emitted: not here.
                }
            }
            return null;
        }
    }
}
