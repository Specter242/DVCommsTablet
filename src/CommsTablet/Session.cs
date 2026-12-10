using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DV;
using DV.UserManagement;
using DV.Utils;
using HarmonyLib;
using UnityEngine;

namespace CommsTablet
{
    /// <summary>What the session allows: the rules the radio offers its modes by.</summary>
    internal static class Session
    {
        /// <summary>"Career", "FreeRoam", ..., or null outside a game.</summary>
        internal static string GameMode
        {
            get
            {
                var users = SingletonBehaviour<UserManager>.Instance;
                return users != null ? users.CurrentUser?.CurrentSession?.GameMode : null;
            }
        }

        internal static bool Career => GameMode == "Career";

        /// <summary>The radio's own rule for Spawn, Cargo, Paint (<c>CommsRadioController.UpdateModesAvailability</c>).</summary>
        internal static bool CheatMode
        {
            get
            {
                var parameters = Globals.G?.GameParams;
                return parameters != null && ((parameters.CommsRadioSandboxCheatMode && GameMode == "FreeRoam") || parameters.CommsRadioCheatMode);
            }
        }

        private const float LifecycleRetrySeconds = 1f;

        private static readonly Type Lifecycle = AccessTools.TypeByName("Multiplayer.Components.Networking.NetworkLifecycle");
        private static readonly PropertyInfo ClientRunning = Lifecycle == null ? null : AccessTools.Property(Lifecycle, "IsClientRunning");
        private static readonly PropertyInfo ServerRunning = Lifecycle == null ? null : AccessTools.Property(Lifecycle, "IsServerRunning");
        private static readonly Type MultiplayerClient = AccessTools.TypeByName("Multiplayer.Networking.Managers.Client.NetworkClient");
        private static readonly MethodInfo ItemChangeHandler = MultiplayerClient == null ? null : AccessTools.Method(MultiplayerClient, "OnCommonItemChangePacket");
        private static UnityEngine.Object lifecycle;
        private static float nextLifecycleCheck;
        private static bool sceneHooked;

        /// <summary>
        /// Whether this game is a Multiplayer client: its client runs without
        /// the host's server; or a guest in a Multiplayer Rewrite (DvMp)
        /// session, gated the same way: those radio actions of a guest don't
        /// reach the host there either. False without either mod.
        /// </summary>
        internal static bool IsMultiplayerClient => DvMp.IsGuest || (Running(out var client, out var server, forceRefresh: false) && client && !server);

        /// <summary>Uncached client check for host-only actions so a newly connected client cannot bypass the gate.</summary>
        internal static bool IsMultiplayerClientFresh => DvMp.IsGuest || (Running(out var client, out var server, forceRefresh: true) && client && !server);

        /// <summary>Whether this game hosts a Multiplayer or DvMp session. False without either mod.</summary>
        internal static bool IsMultiplayerHost => DvMp.IsHost || (Running(out _, out var server, forceRefresh: false) && server);

        /// <summary>
        /// Whether every player sees Car Changer's changes: in a DvMp session, which carries a
        /// guest's change to the host and the host's to all. Multiplayer keeps them per game.
        /// </summary>
        internal static bool SharesCarChanges => DvMp.InSession;

        /// <summary>
        /// Whether this game hands items out to its players: alone, Multiplayer's host, a
        /// Multiplayer client whose Multiplayer doesn't share items, or any DvMp player (its
        /// items are shared).
        /// </summary>
        internal static bool MayGiveItems => DvMp.InSession || Tablet.TabletItem.CanGiveToPlayer(IsMultiplayerClientFresh, MultiplayerSharesItems);

        /// <summary>
        /// Whether <paramref name="car"/> here only shows what another game simulates: every car
        /// on a Multiplayer client; under DvMp, a car another player's game drives (the host's
        /// too).
        /// </summary>
        internal static bool Follows(TrainCar car) => DvMp.InSession ? !DvMp.SimulatedHere(car) : IsMultiplayerClient;

        /// <summary>Where a followed train's readings come from, for the status page.</summary>
        internal static string FollowedFrom => DvMp.InSession ? "the driver's game" : "the host";

        /// <summary>
        /// The Multiplayer Rewrite (DvMp), read by reflection from DvMp.Api's <c>DvMpApi</c>, so
        /// the tablet needs no DvMp assembly. Whoever drives a train simulates it there.
        /// </summary>
        internal static class DvMp
        {
            private static bool looked;
            private static Func<bool> isHost, isGuest;
            private static Func<TrainCar, bool> simulatedHere;

            internal static bool IsHost => Look() && isHost();

            internal static bool IsGuest => Look() && isGuest();

            internal static bool InSession => IsHost || IsGuest;

            /// <summary>Whether DvMp's API is here: the mod is installed and enabled, in a session or not.</summary>
            internal static bool Present => Look();

            internal static bool SimulatedHere(TrainCar car) => !Look() || simulatedHere(car);

            private static bool Look()
            {
                if (!looked)
                {
                    looked = true;
                    var api = AccessTools.TypeByName("DvMp.Api.DvMpApi");
                    var host = api == null ? null : AccessTools.PropertyGetter(api, "IsHost");
                    var guest = api == null ? null : AccessTools.PropertyGetter(api, "IsGuest");
                    var simulated = api == null ? null : AccessTools.Method(api, "IsSimulatedHere", new[] { typeof(TrainCar) });
                    if (host != null && guest != null && simulated != null)
                    {
                        isHost = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), host);
                        isGuest = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), guest);
                        simulatedHere = (Func<TrainCar, bool>)Delegate.CreateDelegate(typeof(Func<TrainCar, bool>), simulated);
                    }
                    else if (api != null)
                    {
                        // Fail closed: treated as a guest, the host's actions stay off.
                        Debug.LogWarning("[CommsTablet] DvMp API found, but its session members didn't match; acting as a guest");
                        isHost = () => false;
                        isGuest = () => true;
                        simulatedHere = _ => false;
                    }
                }
                return isHost != null;
            }
        }

        /// <summary>
        /// Whether the installed Multiplayer mod (or a mod patching its receiver)
        /// actually delivers world items to clients. Stock 0.1.16.0's client item
        /// handler is an empty void method, so a host cannot give tablets to guests.
        /// </summary>
        internal static bool MultiplayerSharesItems => HandlerSharesItems(ItemChangeHandler);

        internal static bool HandlerSharesItems(MethodBase handler)
        {
            if (handler == null)
                return false;
            try
            {
                var il = handler.GetMethodBody()?.GetILAsByteArray();
                if (!IsEmptyVoidIl(il))
                    return true;
                var patches = Harmony.GetPatchInfo(handler);
                if (patches == null)
                    return false;
                foreach (var patch in patches.Prefixes.Concat(patches.Postfixes))
                    if (PatchDeliversItems(patch?.PatchMethod))
                        return true;
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool PatchDeliversItems(MethodInfo patch)
        {
            if (patch == null || IsEmptyVoidIl(patch.GetMethodBody()?.GetILAsByteArray()))
                return false;
            try
            {
                foreach (var instruction in PatchProcessor.GetOriginalInstructions(patch))
                {
                    if (instruction.operand is MethodInfo called && IsItemDeliveryMethod(called))
                        return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
            return false;
        }

        private static bool IsItemDeliveryMethod(MethodInfo method)
        {
            var type = method?.DeclaringType?.FullName;
            if (type == "Multiplayer.Components.Networking.World.NetworkedItemManager")
                return method.Name == "ReceiveSnapshots";
            if (type == "DV.StorageController" || type == "StorageController")
                return method.Name == "AddItemToWorldStorage" || method.Name == "AddItemToInventory"
                    || method.Name == "AddItemToLostAndFound";
            return false;
        }

        internal static bool IsEmptyVoidIl(byte[] il)
        {
            if (il == null || il.Length == 0)
                return true;
            if (il[il.Length - 1] != 0x2A)
                return false;
            for (var i = 0; i < il.Length - 1; i++)
                if (il[i] != 0x00)
                    return false;
            return true;
        }

        private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene _, UnityEngine.SceneManagement.LoadSceneMode __) =>
            nextLifecycleCheck = 0f;

        private static bool Running(out bool client, out bool server, bool forceRefresh)
        {
            client = server = false;
            if (ClientRunning == null || ServerRunning == null)
                return false;
            if (lifecycle == null)
            {
                if (!sceneHooked)
                {
                    sceneHooked = true;
                    UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
                }
                var now = Time.unscaledTime;
                if (!forceRefresh && now < nextLifecycleCheck)
                    return false;
                lifecycle = UnityEngine.Object.FindObjectOfType(Lifecycle);
                if (lifecycle == null)
                {
                    nextLifecycleCheck = now + LifecycleRetrySeconds;
                    return false;
                }
            }
            try
            {
                client = (bool)ClientRunning.GetValue(lifecycle);
                server = (bool)ServerRunning.GetValue(lifecycle);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The live comms radios, so a page stays hidden where the player's radio
    /// has that mode off (DisableRadioFunctions, for one): the tablet is no
    /// way around another mod's rules.
    /// </summary>
    [HarmonyPatch(typeof(CommsRadioController))]
    internal static class Radios
    {
        private static readonly HashSet<CommsRadioController> live = new HashSet<CommsRadioController>();

        [HarmonyPostfix]
        [HarmonyPatch("Awake")]
        private static void Awake(CommsRadioController __instance) => live.Add(__instance);

        [HarmonyPrefix]
        [HarmonyPatch("OnDestroy")]
        private static void OnDestroy(CommsRadioController __instance) => live.Remove(__instance);

        /// <summary>
        /// Whether a radio would offer <paramref name="mode"/>: true with no
        /// radio about, or when any live radio has it on.
        /// </summary>
        internal static bool Allow(Func<CommsRadioController, ICommsRadioMode> mode)
        {
            live.RemoveWhere(r => r == null);
            if (live.Count == 0 || GameMembers.RadioModes == null || GameMembers.RadioDisabled == null)
                return true;
            return live.Any(radio =>
            {
                var modes = GameMembers.RadioModes(radio);
                var index = modes?.IndexOf(mode(radio)) ?? -1;
                return index >= 0 && !(GameMembers.RadioDisabled(radio)?.Contains(index) ?? false);
            });
        }
    }

    /// <summary>Silences the radio's sounds while the tablet steps a mode through several states at once.</summary>
    [HarmonyPatch(typeof(CommsRadioController), nameof(CommsRadioController.PlayAudioFromRadio))]
    internal static class QuietSteps
    {
        internal static bool Active;

        private static bool Prefix() => !Active;
    }
}
