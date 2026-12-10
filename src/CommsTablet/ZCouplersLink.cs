using System;
using System.Reflection;
using HarmonyLib;
using UnityModManagerNet;

namespace CommsTablet
{
    /// <summary>
    /// Zeibach's Couplers (ZCouplers), read by reflection so the tablet runs
    /// without it (#199). The SPOT tab reads two things from it: its safe
    /// coupling speed, above which it refuses to make the joint
    /// (<c>Settings.GetSafeCouplingSpeed</c>: the profile's own on the
    /// Recommended strength, else the player's km/h setting), and whether a
    /// closed coupler stops a coupling: unless its auto-coupling mode is on,
    /// or the profile enforces it (Scharfenberg), its contact scanner couples
    /// only when both couplers are open, and a coupler is closed when the
    /// stock <c>Coupler.state</c> is <c>Parked</c>
    /// (<c>KnuckleCouplerState.IsReadyToCouple</c>). On a DvMp guest,
    /// ZCouplers.DvMp sends the host's settings and every car's knuckles, so
    /// both read the same there. Written against ZCouplers 2.4.2-dvmp.1. It
    /// only reads.
    /// </summary>
    internal static class ZCouplersLink
    {
        private const string Id = "ZCouplers";
        private static readonly Type ModMain = AccessTools.TypeByName("DvMod.ZCouplers.Core.Main");
        private static readonly FieldInfo SettingsField = ModMain == null ? null : AccessTools.Field(ModMain, "settings");
        private static readonly Type SettingsType = SettingsField?.FieldType;
        private static readonly MethodInfo SafeSpeed = SettingsType == null ? null : AccessTools.Method(SettingsType, "GetSafeCouplingSpeed", Type.EmptyTypes);
        private static readonly FieldInfo AutoMode = SettingsType == null ? null : AccessTools.Field(SettingsType, "autoCouplingMode");
        private static readonly PropertyInfo Profile = SettingsType == null ? null : AccessTools.Property(SettingsType, "couplerProfile");
        private static Type profileType;
        private static PropertyInfo options, profileId;
        private static Type optionsType;
        private static PropertyInfo enforceAuto;
        private static bool failedOnce;

        /// <summary>What the tablet reads of ZCouplers now.</summary>
        internal struct State
        {
            /// <summary>Whether ZCouplers is on and was read.</summary>
            internal bool On;
            /// <summary>Its safe coupling speed, m/s; NaN when it is off.</summary>
            internal double SafeSpeed;
            /// <summary>Whether a closed coupler stops a coupling: auto-coupling off and not enforced by the profile.</summary>
            internal bool NeedsOpen;
            /// <summary>Its profile's id (AAR, AARClean, SA3, LAP, Scharfenberg), or null.</summary>
            internal string ProfileId;
        }

        internal static bool Resolves => SettingsField != null && SafeSpeed != null && AutoMode != null;

        internal static State Read()
        {
            var off = new State { SafeSpeed = double.NaN };
            if (!Resolves || UnityModManager.FindMod(Id)?.Active != true)
                return off;
            try
            {
                var settings = SettingsField.GetValue(null);
                if (settings == null)
                    return off;
                var state = new State
                {
                    On = true,
                    SafeSpeed = SafeSpeed.Invoke(settings, null) is float f && f > 0 ? f : double.NaN,
                };
                var auto = AutoMode.GetValue(settings) is bool a && a;
                var profile = Profile?.GetValue(settings);
                var enforced = false;
                if (profile != null)
                {
                    var type = profile.GetType();
                    if (type != profileType)
                    {
                        profileType = type;
                        options = AccessTools.Property(type, "Options");
                        profileId = AccessTools.Property(type, "ProfileId");
                    }
                    state.ProfileId = profileId?.GetValue(profile) as string;
                    var opts = options?.GetValue(profile);
                    if (opts != null)
                    {
                        if (opts.GetType() != optionsType)
                        {
                            optionsType = opts.GetType();
                            enforceAuto = AccessTools.Property(optionsType, "EnforceAutoCoupling");
                        }
                        enforced = enforceAuto?.GetValue(opts) is bool e && e;
                    }
                }
                state.NeedsOpen = !auto && !enforced;
                return state;
            }
            catch (Exception e)
            {
                if (!failedOnce)
                {
                    failedOnce = true;
                    Main.Mod?.Logger.LogException("ZCouplers' settings could not be read", e);
                }
                return off;
            }
        }

        /// <summary>Whether a coupler is closed, as ZCouplers counts it: not ready to couple.</summary>
        internal static bool Closed(Coupler coupler) =>
            coupler != null && coupler.state == ChainCouplerInteraction.State.Parked;

        /// <summary>What the profile calls its coupler: a knuckle for the knuckle profiles.</summary>
        internal static string Part(string profile) =>
            profile == "AAR" || profile == "AARClean" || profile == "SA3" ? "knuckle" : "coupler";
    }
}
