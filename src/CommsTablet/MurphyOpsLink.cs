using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CommsTablet
{
 internal static class MurphyOpsLink
    {
        /// <summary>One car's waybill as the cuts show it.</summary>
        internal sealed class Waybill
        {
            /// <summary>The destination's plate code ("HWP-P1"): cars next to each other with the same one are a cut.</summary>
            internal string Code;
            /// <summary>The destination's name ("Harper Paper Pulp unloading"), or its code.</summary>
            internal string Name;
            /// <summary>"en route", "spotting", "loading 40%", "unloading 40%", "awaiting pickup".</summary>
            internal string State;
            /// <summary>The load's name, or null for an empty.</summary>
            internal string Load;
        }

        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const float KeepSeconds = 2f;

        private static bool resolved;
        private static PropertyInfo engineProp, stateProp, dataProp, carsProp, waybillsProp;
        private static PropertyInfo carWaybillId, carProgress;
        private static PropertyInfo wbDest, wbLoadId, wbState;
        private static PropertyInfo destName, destCode;
        private static PropertyInfo loadsProp, loadName;
        private static PropertyInfo componentType;
        private static MethodInfo destinationOf, componentOf, isAtDestination;

        private static readonly Dictionary<string, (Waybill wb, float at)> kept = new Dictionary<string, (Waybill, float)>();

        /// <summary>Whether MurphyOps runs and every member read resolved.</summary>
        internal static bool Present => Resolve();

        /// <summary>
        /// A type from MurphyOps' own two assemblies. Not AccessTools.TypeByName: without MurphyOps that scans every
        /// type of every assembly, seconds on the tablet's first draw now that the Stations app asks (#224).
        /// </summary>
        private static Type Find(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var simple = assembly.GetName().Name;
                if (simple != "MurphyOps" && simple != "MurphyOps.Core")
                    continue;
                var type = assembly.GetType(name, false);
                if (type != null)
                    return type;
            }
            return null;
        }

        private static bool Resolve()
        {
            if (resolved)
                return engineProp != null;
            resolved = true;
            try
            {
                var runtime = Find("MurphyOps.Runtime");
                if (runtime == null)
                    return false;
                var engine = Find("MurphyOps.Core.Sim.OpsEngine");
                var state = Find("MurphyOps.Core.State.OpsState");
                var data = Find("MurphyOps.Core.Data.OpsData");
                var car = Find("MurphyOps.Core.State.CarRecord");
                var waybill = Find("MurphyOps.Core.State.Waybill");
                var destination = Find("MurphyOps.Core.Data.IDestination");
                var load = Find("MurphyOps.Core.Data.LoadDef");
                var component = Find("MurphyOps.Core.Data.IndustryComponent");
                if (runtime == null || engine == null || state == null || data == null || car == null || waybill == null || destination == null
                    || load == null || component == null)
                    return false;
                var props = new[]
                {
                    stateProp = engine.GetProperty("State"), dataProp = engine.GetProperty("Data"),
                    carsProp = state.GetProperty("Cars"), waybillsProp = state.GetProperty("Waybills"),
                    carWaybillId = car.GetProperty("WaybillId"), carProgress = car.GetProperty("Progress"),
                    wbDest = waybill.GetProperty("Dest"), wbLoadId = waybill.GetProperty("LoadId"), wbState = waybill.GetProperty("State"),
                    destName = destination.GetProperty("Name"), destCode = destination.GetProperty("Code"),
                    loadsProp = data.GetProperty("Loads"), loadName = load.GetProperty("Name"), componentType = component.GetProperty("Type"),
                };
                destinationOf = data.GetMethod("Destination", new[] { typeof(string) });
                componentOf = data.GetMethod("Component", new[] { typeof(string) });
                isAtDestination = engine.GetMethod("IsAtDestination", new[] { waybill });
                var engineAt = runtime.GetProperty("Engine", Static);
                if (Array.Exists(props, p => p == null) || destinationOf == null || componentOf == null || isAtDestination == null || engineAt == null)
                {
                    Main.Mod?.Logger.Warning("MurphyOps found, but its waybills could not be read (a member did not resolve); cuts show its cars without them");
                    return false;
                }
                engineProp = engineAt;
                Main.Mod?.Logger.Log("MurphyOps found: Train Status cuts read its waybills");
                return true;
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.Warning($"MurphyOps' waybills could not be read: {e.Message}");
                engineProp = null;
                return false;
            }
        }

        /// <summary>At unload.</summary>
        internal static void Forget()
        {
            kept.Clear();
            Status.LineReader.Forget();
        }

        /// <summary>MurphyOps' running engine, its state and its data, for the station boards (#224); false without them.</summary>
        internal static bool TryEngine(out object engine, out object state, out object data)
        {
            engine = state = data = null;
            if (!Resolve())
                return false;
            try
            {
                engine = engineProp.GetValue(null, null);
                if (engine == null)
                    return false;
                state = stateProp.GetValue(engine, null);
                data = dataProp.GetValue(engine, null);
                return state != null && data != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Whether the waybill's car stands at its destination, as MurphyOps judges it.</summary>
        internal static bool AtDestination(object engine, object waybill)
        {
            try
            {
                return isAtDestination.Invoke(engine, new[] { waybill }) is bool at && at;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Whether the destination is a loading track (a Loader component).</summary>
        internal static bool Loads(object data, string dest)
        {
            var component = componentOf.Invoke(data, new object[] { dest });
            return component != null && componentType.GetValue(component, null)?.ToString() == "Loader";
        }

        /// <summary>A destination's code and name, the name without its trailing code, as the cuts show it; null for an unknown one.</summary>
        internal static (string Code, string Name, object Where) Destination(object data, string dest)
        {
            var where = destinationOf.Invoke(data, new object[] { dest });
            var code = where != null ? destCode.GetValue(where, null) as string : null;
            var name = where != null ? destName.GetValue(where, null) as string : null;
            if (string.IsNullOrEmpty(code))
                code = dest;
            if (name != null && code != null && name.Length > code.Length + 1 && name.EndsWith(" " + code, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - code.Length - 1);
            return (code, string.IsNullOrEmpty(name) ? code : name, where);
        }

        /// <summary>The car's open waybill, or null (no MurphyOps, not its car, or no waybill).</summary>
        internal static Waybill Of(TrainCar car)
        {
            if (car == null || !Resolve())
                return null;
            var guid = car.CarGUID;
            if (string.IsNullOrEmpty(guid))
                return null;
            if (kept.TryGetValue(guid, out var known) && Time.unscaledTime - known.at < KeepSeconds)
                return known.wb;
            Waybill read;
            try
            {
                read = Read(guid);
            }
            catch (Exception)
            {
                read = null;
            }
            kept[guid] = (read, Time.unscaledTime);
            return read;
        }

        private static Waybill Read(string guid)
        {
            var engine = engineProp.GetValue(null, null);
            if (engine == null)
                return null;
            var state = stateProp.GetValue(engine, null);
            if (!(carsProp.GetValue(state, null) is IDictionary cars) || !cars.Contains(guid))
                return null;
            var record = cars[guid];
            var id = carWaybillId.GetValue(record, null) as string;
            if (id == null || !(waybillsProp.GetValue(state, null) is IDictionary waybills) || !waybills.Contains(id))
                return null;
            var wb = waybills[id];
            var data = dataProp.GetValue(engine, null);
            var dest = wbDest.GetValue(wb, null) as string;
            var where = destinationOf.Invoke(data, new object[] { dest });
            var code = where != null ? destCode.GetValue(where, null) as string : null;
            var name = where != null ? destName.GetValue(where, null) as string : null;
            if (string.IsNullOrEmpty(code))
                code = dest;
            if (string.IsNullOrEmpty(code))
                return null;
            // An industry track's name ends with its code ("Whittier Saw Mill WSM-C2"); the cut is already named by it.
            if (name != null && name.Length > code.Length + 1 && name.EndsWith(" " + code, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - code.Length - 1);
            string loadText = null;
            var loadId = wbLoadId.GetValue(wb, null) as string;
            if (loadId != null && loadsProp.GetValue(data, null) is IDictionary loads && loads.Contains(loadId))
                loadText = loadName.GetValue(loads[loadId], null) as string;
            return new Waybill
            {
                Code = code,
                Name = string.IsNullOrEmpty(name) ? code : name,
                Load = string.IsNullOrEmpty(loadText) ? null : loadText.ToLowerInvariant(),
                State = StateOf(engine, data, wb, record, dest),
            };
        }

        // As MurphyOps' radio: Open is en route until the car stands at its destination; Servicing loads or unloads by its component.
        private static string StateOf(object engine, object data, object wb, object record, string dest)
        {
            switch (wbState.GetValue(wb, null)?.ToString())
            {
                case "Open":
                    return isAtDestination.Invoke(engine, new[] { wb }) is bool at && at ? "spotting" : "en route";
                case "Servicing":
                    var component = componentOf.Invoke(data, new object[] { dest });
                    var loading = component != null && componentType.GetValue(component, null)?.ToString() == "Loader";
                    var progress = carProgress.GetValue(record, null) is double p ? p : 0d;
                    return (loading ? "loading " : "unloading ") + (progress * 100).ToString("F0", CultureInfo.InvariantCulture) + "%";
                case "AwaitingPickup":
                    return "awaiting pickup";
                default:
                    return null;
            }
        }
    }
}
