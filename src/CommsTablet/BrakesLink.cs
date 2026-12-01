using System;
using System.Reflection;

namespace CommsTablet
{
    /// <summary>
    /// Realistic Brakes' public API (<c>RealisticBrakes.Api</c>, from 1.3.4),
    /// by reflection only, for the Train Status app: each car's pressures in
    /// gauge bar or inches of mercury, its equipment, its G/P mode, and its
    /// cut-outs. The API's names, units, and meanings are kept from version
    /// to version; its internals are not, so nothing else of the mod is read
    /// (its retainers are not in the API, so the app does not show them).
    /// Without the mod, or with a member missing, the app reads the stock
    /// brake. Nothing of the mod is shipped or referenced.
    /// </summary>
    internal static class BrakesLink
    {
        private static bool bound;
        private static Func<bool> active;
        private static Func<TrainCar, string, float> pressure, vacuum;
        private static Func<TrainCar, string> equipment, mode;
        private static Func<TrainCar, bool?> cutOut, valveCutOut;

        /// <summary>Whether Realistic Brakes is loaded, its API bound, and running the brakes now.</summary>
        internal static bool Active
        {
            get
            {
                Bind();
                if (active == null || pressure == null)
                    return false;
                try
                {
                    return active();
                }
                catch (Exception e)
                {
                    Fail("Active", e);
                    return false;
                }
            }
        }

        /// <summary>A part's pressure in gauge bar (BrakePipe, AuxiliaryReservoir, BrakeCylinder, ...); NaN where it has none.</summary>
        internal static float Pressure(TrainCar car, string part) => Call(pressure, car, part, "Pressure");

        /// <summary>A vacuum brake's part in inches of mercury; NaN on an air-braked car.</summary>
        internal static float VacuumInches(TrainCar car, string part) => Call(vacuum, car, part, "VacuumInches");

        /// <summary>"European", "American", or "Vacuum"; null when the mod isn't running the car's brake.</summary>
        internal static string Equipment(TrainCar car) => Call(equipment, car, "Equipment");

        /// <summary>"Goods" or "Passenger" for a European car; null otherwise.</summary>
        internal static string BrakeMode(TrainCar car) => Call(mode, car, "BrakeMode");

        internal static bool? CutOut(TrainCar car) => Call(cutOut, car, "CutOut");

        internal static bool? BrakeValveCutOut(TrainCar car) => Call(valveCutOut, car, "BrakeValveCutOut");

        private static float Call(Func<TrainCar, string, float> f, TrainCar car, string part, string name)
        {
            if (f == null)
                return float.NaN;
            try
            {
                return f(car, part);
            }
            catch (Exception e)
            {
                Fail(name, e);
                return float.NaN;
            }
        }

        private static T Call<T>(Func<TrainCar, T> f, TrainCar car, string name)
        {
            if (f == null)
                return default;
            try
            {
                return f(car);
            }
            catch (Exception e)
            {
                Fail(name, e);
                return default;
            }
        }

        // A member that throws is the mod's to fix: the app reads the stock brake for the rest of the session.
        private static void Fail(string member, Exception e)
        {
            Main.Mod?.Logger.Warning($"Realistic Brakes' Api.{member} failed ({e.GetType().Name}: {e.Message}); the Train Status app reads the stock brake for the rest of the session");
            active = null;
            pressure = vacuum = null;
            equipment = mode = null;
            cutOut = valveCutOut = null;
        }

        private static void Bind()
        {
            if (bound)
                return;
            bound = true;
            Type api = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "RealisticBrakes")
                    continue;
                api = assembly.GetType("RealisticBrakes.Api", false);
                if (api != null)
                    break;
            }
            if (api == null)
                return;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            active = Bind<Func<bool>>(api.GetProperty("Active", flags)?.GetGetMethod());
            pressure = Bind<Func<TrainCar, string, float>>(api.GetMethod("Pressure", flags, null, new[] { typeof(TrainCar), typeof(string) }, null));
            vacuum = Bind<Func<TrainCar, string, float>>(api.GetMethod("VacuumInches", flags, null, new[] { typeof(TrainCar), typeof(string) }, null));
            equipment = Bind<Func<TrainCar, string>>(api.GetMethod("Equipment", flags, null, new[] { typeof(TrainCar) }, null));
            mode = Bind<Func<TrainCar, string>>(api.GetMethod("BrakeMode", flags, null, new[] { typeof(TrainCar) }, null));
            cutOut = Bind<Func<TrainCar, bool?>>(api.GetMethod("CutOut", flags, null, new[] { typeof(TrainCar) }, null));
            valveCutOut = Bind<Func<TrainCar, bool?>>(api.GetMethod("BrakeValveCutOut", flags, null, new[] { typeof(TrainCar) }, null));
            Main.Mod?.Logger.Log($"Realistic Brakes' API found: Active {Has(active)}, Pressure {Has(pressure)}, VacuumInches {Has(vacuum)}, Equipment {Has(equipment)}, " +
                                 $"BrakeMode {Has(mode)}, CutOut {Has(cutOut)}, BrakeValveCutOut {Has(valveCutOut)}");
        }

        private static string Has(Delegate d) => d != null ? "yes" : "no";

        private static T Bind<T>(MethodInfo method) where T : Delegate
        {
            if (method == null)
                return null;
            try
            {
                return (T)Delegate.CreateDelegate(typeof(T), method, false);
            }
            catch (Exception)
            {
                return null;
            }
        }

/// <summary>Whether the API was found, and the members it lacks (for the contract check).</summary>
        internal static bool Found(out string missing)
        {
            Bind();
            var names = new System.Collections.Generic.List<string>();
            if (active == null) names.Add("Active");
            if (pressure == null) names.Add("Pressure");
            if (vacuum == null) names.Add("VacuumInches");
            if (equipment == null) names.Add("Equipment");
            if (mode == null) names.Add("BrakeMode");
            if (cutOut == null) names.Add("CutOut");
            if (valveCutOut == null) names.Add("BrakeValveCutOut");
            missing = string.Join(", ", names);
            return names.Count < 7;
        }
    }
}
