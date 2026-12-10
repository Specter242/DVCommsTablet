using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityModManagerNet;

namespace CommsTablet
{
    /// <summary>
    /// Realistic Firing's public readings (<c>RealisticFiring.Api</c>), reached
    /// by reflection so the tablet runs without it (#200). Its version 1
    /// contract: <c>Has(TrainCar)</c>, and <c>Read(TrainCar)</c>, a dictionary
    /// of floats, bools, strings, more dictionaries, and lists of them, the
    /// names and units listed on it. A reading RF adds later does not change
    /// its version, so every one is read as optional. It only reads.
    /// </summary>
    internal static class FiringLink
    {
        private const string Id = "RealisticFiring";
        private static readonly Type Api = AccessTools.TypeByName("RealisticFiring.Api");
        private static readonly MethodInfo HasMethod = Api == null ? null : AccessTools.Method(Api, "Has", new[] { typeof(TrainCar) });
        private static readonly MethodInfo ReadMethod = Api == null ? null : AccessTools.Method(Api, "Read", new[] { typeof(TrainCar) });
        private static readonly FieldInfo VersionField = Api == null ? null : AccessTools.Field(Api, "Version");
        private static bool failedOnce;

        /// <summary>The API version this was written against.</summary>
        internal const int Written = 1;

        /// <summary>Whether Realistic Firing is on and its API is the version this reads.</summary>
        internal static bool Present =>
            HasMethod != null && ReadMethod != null && VersionField?.GetValue(null) is int v && v == Written
            && UnityModManager.FindMod(Id)?.Active == true;

        /// <summary>The readings of a car's fire, or null when RF does not run it.</summary>
        internal static IDictionary Read(TrainCar car)
        {
            if (car == null || !Present)
                return null;
            try
            {
                if (!(HasMethod.Invoke(null, new object[] { car }) is bool has) || !has)
                    return null;
                return ReadMethod.Invoke(null, new object[] { car }) as IDictionary;
            }
            catch (Exception e)
            {
                if (!failedOnce)
                {
                    failedOnce = true;
                    Main.Mod?.Logger.LogException("Realistic Firing's readings could not be read", e);
                }
                return null;
            }
        }

        internal static IDictionary Section(IDictionary d, string key) => d != null && d.Contains(key) ? d[key] as IDictionary : null;

        internal static float Number(IDictionary d, string key) => d != null && d.Contains(key) && d[key] is float f ? f : float.NaN;

        internal static bool Flag(IDictionary d, string key) => d != null && d.Contains(key) && d[key] is bool b && b;

        internal static bool Has(IDictionary d, string key) => d != null && d.Contains(key);

        internal static string Text(IDictionary d, string key) => d != null && d.Contains(key) ? d[key] as string : null;

        internal static IList List(IDictionary d, string key) => d != null && d.Contains(key) ? d[key] as IList : null;
    }
}
