using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CommsTablet.Core.Service;
using DV;
using DV.Damage;
using DV.ThingTypes;
using HarmonyLib;
using LocoSim.Implementations;
using LocoSim.Resources;
using UnityEngine;

namespace CommsTablet.Status
{
    /// <summary>A supply of a loco and its tender together: how much, of how much, and how long it lasts.</summary>
    internal sealed class SupplyLevel
    {
        internal Supply Kind;
        /// <summary>What it is called for this loco: "Fuel oil" in an oil burner's tender, "Valve oil" on a steam engine, "Engine oil" on a diesel.</summary>
        internal string Name;
        internal double Amount, Capacity;
        /// <summary>Seconds and meters left at the current rate; NaN until known.</summary>
        internal double SecondsLeft = double.NaN, MetersLeft = double.NaN;
        /// <summary>Whether its use has been sampled long enough to say how fast it goes, or that it is not in use.</summary>
        internal bool RateKnown;
        internal double Normalized => Capacity > 0 ? Amount / Capacity : double.NaN;
    }

    /// <summary>A temperature the game keeps for a loco: its engine's, its traction motors'.</summary>
    internal struct Heat
    {
        internal string Name;
        internal double Celsius, Overheat;
    }

    /// <summary>How a loco is drawn on SERVICE.</summary>
    internal enum LocoShape
    {
        Diesel,
        Electric,
        /// <summary>A steam engine with its tender.</summary>
        Steam,
        /// <summary>A steam engine carrying its own water and coal.</summary>
        TankEngine,
        /// <summary>A tender whose engine is not in this train.</summary>
        Tender,
    }

    /// <summary>The nearest place selling one thing a loco needs, whatever way the switches lie (#200).</summary>
    internal sealed class NearStop
    {
        internal Refill What;
        internal Map.ServiceStop Stop;
        internal double Meters;
        /// <summary>Switches met at their points that lie for another leg.</summary>
        internal int Throws;
        /// <summary>Whether it is ahead of the loco's front, else behind it.</summary>
        internal bool Ahead;
        /// <summary>How much of the supply would be left on arriving at the current rate; NaN unknown.</summary>
        internal double ArriveWith = double.NaN;
    }

    /// <summary>One loco, with its tender, as the SERVICE tab shows it.</summary>
    internal sealed class PowerUnit
    {
        internal TrainCar Car, Tender;
        /// <summary>Its place in the train, for its color on CARS.</summary>
        internal int At;
        internal string Id, Type;
        internal readonly List<SupplyLevel> Supplies = new List<SupplyLevel>();
        /// <summary>Health 0 to 1, NaN where the car has no such part.</summary>
        internal double Body = double.NaN, Wheels = double.NaN, Engine = double.NaN, Electrics = double.NaN;
        // The stock steam engine's read-outs; NaN on others.
        internal double BoilerPressure = double.NaN, BoilerWater = double.NaN, CrownSheet = double.NaN, Lubricator = double.NaN, OilingPoints = double.NaN;
        internal bool BoilerBroken, Steam;
        internal readonly List<Heat> Heats = new List<Heat>();
        /// <summary>What the pit stop would charge to fill it and repair it.</summary>
        internal double TopUpCost, RepairCost;
        /// <summary>Realistic Firing's readings of its fire, or null.</summary>
        internal IDictionary Firing;
        internal LocoShape Shape;
        /// <summary>Burning oil under Realistic Firing: its tender's coal space holds fuel oil.</summary>
        internal bool OilFired;
        /// <summary>The loco itself holds water: a tank engine when it is steam (the S060), whatever is coupled to it.</summary>
        internal bool OwnWater;
        /// <summary>Whether its front faces the train's first end.</summary>
        internal bool FrontTowardFirst;
        /// <summary>The nearest place for each thing it needs, nearest first; empty with none known.</summary>
        internal readonly List<NearStop> Near = new List<NearStop>();
        /// <summary>Why none is given, or null.</summary>
        internal string NearWhy;
        /// <summary>Its own warnings, worst first.</summary>
        internal readonly List<ServiceWarning> Warnings = new List<ServiceWarning>();
        internal readonly List<(string Name, bool Ok)> Checks = new List<(string, bool)>();
        internal ServiceWarning? Worst => ServiceRules.Worst(Warnings);
    }

    /// <summary>One read of the SERVICE tab (#200).</summary>
    internal sealed class ServiceView
    {
        /// <summary>The train's locos in train order, each with its tender.</summary>
        internal readonly List<PowerUnit> Units = new List<PowerUnit>();
        /// <summary>The one the tab opens on: the engine the player is on, else the lead loco.</summary>
        internal int Preferred;
        /// <summary>Every loco's warnings, the train's brakes among them, for the status line.</summary>
        internal readonly List<ServiceWarning> Warnings = new List<ServiceWarning>();
        /// <summary>What is wrong with the train's brakes, as the CARS tab says it; null when they are fine.</summary>
        internal string Brakes;
        internal bool Priced;
        internal double TotalCost => SumUnits();

        private double SumUnits()
        {
            var t = 0.0;
            foreach (var u in Units)
                t += u.TopUpCost + u.RepairCost;
            return t;
        }
    }

 internal static class ServiceReader
    {
        private const float ReadSeconds = 0.5f;

        private static readonly ServiceView view = new ServiceView();
        private static readonly Dictionary<TrainCar, Dictionary<Supply, UseRate>> rates = new Dictionary<TrainCar, Dictionary<Supply, UseRate>>();
        private static readonly Dictionary<TrainCar, double> runs = new Dictionary<TrainCar, double>();
        private static readonly List<TrainCar> gone = new List<TrainCar>();
        private static readonly FieldInfo LubricationField = AccessTools.Field(typeof(MechanicalLubricator), "lubricationNormalized");
        private static float readAt = float.NegativeInfinity, ranAt = float.NegativeInfinity;
        private static TrainView readFor;
        private static int readRevision;
        private static bool readFiring;
        private static TrainCar readFocus;

#if !PUBLIC_RELEASE
        internal static ServiceView ShownForTest => view;
        internal static void ReadNowForTest()
        {
            readAt = float.NegativeInfinity;
            searchedAt = float.NegativeInfinity;
        }
        /// <summary>A supply's use rate, for the self-test.</summary>
        internal static UseRate RateForTest(TrainCar car, Supply s) => rates.TryGetValue(car, out var r) && r.TryGetValue(s, out var u) ? u : null;
#endif

        internal static void Forget()
        {
            readAt = ranAt = float.NegativeInfinity;
            readFor = null;
            readFocus = null;
            searchedFor = null;
            searchedAt = float.NegativeInfinity;
            ways.Clear();
            starts.Clear();
            oilFired.Clear();
            gone.Clear();
            rates.Clear();
            runs.Clear();
            Clear(view);
        }

        /// <summary>
        /// The train's service now; with <paramref name="firing"/>, Realistic
        /// Firing's readings too (only for the tab itself: its API asks for a
        /// few calls a second at most).
        /// </summary>
        internal static ServiceView Read(TrainView train, bool firing, TrainCar focus = null)
        {
            if (train == null)
                return null;
            if (Time.unscaledTime - readAt < ReadSeconds && readFor == train && readRevision == train.Revision && readFiring == firing && readFocus == focus)
                return view;
            readFocus = focus;
            var dt = ranAt > float.NegativeInfinity ? Mathf.Max(0f, Time.time - ranAt) : 0f;
            readAt = Time.unscaledTime;
            ranAt = Time.time;
            readFor = train;
            readRevision = train.Revision;
            readFiring = firing;
            Clear(view);
            try
            {
                Fill(train, view, firing, focus, dt);
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.LogException("Train Status: the SERVICE tab could not be read", e);
                Clear(view);
            }
            return view;
        }

        private static void Clear(ServiceView v)
        {
            v.Units.Clear();
            v.Preferred = 0;
            v.Brakes = null;
            v.Warnings.Clear();
            v.Priced = false;
        }

        private static void Fill(TrainView train, ServiceView v, bool firing, TrainCar focus, float dt)
        {
            var prices = Globals.G?.GameParams?.ResourcesParams;
            v.Priced = prices != null;
            var cars = train.Cars;
            var claimed = new HashSet<TrainCar>();
            // Locos first, each taking the tender next to it.
            for (var i = 0; i < cars.Count; i++)
            {
                var car = cars[i];
                if (car == null || !IsPower(car) || CarTypes.IsTender(car.carLivery))
                    continue;
                TrainCar tender = null;
                foreach (var j in new[] { i + 1, i - 1 })
                {
                    if (j < 0 || j >= cars.Count || claimed.Contains(cars[j]))
                        continue;
                    if (cars[j] != null && CarTypes.IsTender(cars[j].carLivery) && CarTypes.IsSteamLocomotive(car.carLivery))
                    {
                        tender = cars[j];
                        break;
                    }
                }
                claimed.Add(car);
                if (tender != null)
                    claimed.Add(tender);
                v.Units.Add(Unit(train, i, car, tender, prices, dt));
            }
            // A tender on its own (its loco elsewhere) is shown as one.
            for (var i = 0; i < cars.Count; i++)
            {
                var car = cars[i];
                if (car != null && !claimed.Contains(car) && CarTypes.IsTender(car.carLivery))
                {
                    claimed.Add(car);
                    v.Units.Add(Unit(train, i, car, null, prices, dt));
                }
            }
            v.Units.Sort((a, b) => a.At.CompareTo(b.At));
            // Opened on the engine the player is on, else the lead loco; the rest in train order.
            v.Preferred = Preferred(train, v.Units);
            var cars0 = cars[0];
            var firstOuterFront = cars.Count == 1 || !(cars0.frontCoupler != null && cars0.frontCoupler.coupledTo != null && cars0.frontCoupler.coupledTo.train == cars[1]);
            foreach (var u in v.Units)
            {
                var c = u.Car;
                u.FrontTowardFirst = u.At == 0 ? firstOuterFront : c.frontCoupler != null && c.frontCoupler.coupledTo != null && c.frontCoupler.coupledTo.train == cars[u.At - 1];
            }
            if (firing && FiringLink.Present && v.Units.Count > 0)
            {
                // The last selected engine may have just uncoupled.
                var selected = v.Units.Find(u => u.Car == focus) ?? v.Units[v.Preferred];
                selected.Firing = FiringLink.Read(selected.Car);
            }
            if (firing)
                Nearest(train, v, firstOuterFront);
            v.Brakes = train.BrakeIssue;
            Warn(v);
            Prune(cars);
        }

        private static bool IsPower(TrainCar car) =>
            car.IsLoco || (car.SimController != null && car.SimController.resourceContainerController != null && car.SimController.resourceContainerController.resourceContainers.Count > 0);

        private static int Preferred(TrainView train, List<PowerUnit> units)
        {
            if (train.PlayerAt >= 0 && train.PlayerAt < train.Cars.Count)
            {
                var on = train.Cars[train.PlayerAt];
                for (var k = 0; k < units.Count; k++)
                    if (units[k].Car == on || units[k].Tender == on)
                        return k;
            }
            if (train.Lead != null)
                for (var k = 0; k < units.Count; k++)
                    if (units[k].Car == train.Lead)
                        return k;
            return 0;
        }

        private static PowerUnit Unit(TrainView train, int at, TrainCar car, TrainCar tender, ResourceGameParams prices, float dt)
        {
            var u = new PowerUnit { Car = car, Tender = tender, At = at };
            var f = train.Facts[at];
            u.Id = f.Id;
            u.Type = f.Type;
            // The distance run, for the rate by distance.
            runs.TryGetValue(car, out var run);
            // Not across a gap, whose speed is not known: the samples start over then (UseRate.MaxGap).
            if (dt <= UseRate.MaxGap)
                run += Math.Abs(car.GetForwardSpeed()) * dt;
            runs[car] = run;

            // Realistic Firing's oil-burning S282 keeps its oil in the tender's coal space, a litre a unit, and the
            // pit stop sells it as fuel: counted as fuel oil, not coal.
            u.OilFired = OilFired(car);
            Containers(car, u);
            if (tender != null)
                Containers(tender, u);
            u.Supplies.Sort((a, b) => a.Kind.CompareTo(b.Kind));
            if (!rates.TryGetValue(car, out var mine))
                rates[car] = mine = new Dictionary<Supply, UseRate>();
            foreach (var s in u.Supplies)
            {
                if (!mine.TryGetValue(s.Kind, out var rate))
                    mine[s.Kind] = rate = new UseRate();
                rate.Add(Time.time, s.Amount, run);
                if (ServiceRules.HasRange(s.Kind))
                {
                    s.RateKnown = rate.Known;
                    s.SecondsLeft = rate.SecondsLeft(s.Amount);
                    s.MetersLeft = rate.MetersLeft(s.Amount);
                }
                if (prices != null)
                    u.TopUpCost += PitStopCost.TopUp(s.Amount, s.Capacity, ResourceTypes.GetFullUnitPriceOfResource(Dv(s.Kind), car.carLivery, null, prices));
            }

            var damage = car.GetComponent<DamageController>();
            if (car.CarDamage != null)
                u.Body = car.CarDamage.EffectiveHealthPercentage;
            if (damage != null)
            {
                if (damage.wheels != null)
                    u.Wheels = damage.wheels.HealthPercentage;
                if (damage.mechanicalPT != null)
                    u.Engine = damage.mechanicalPT.HealthPercentage;
                if (damage.electricalPT != null)
                    u.Electrics = damage.electricalPT.HealthPercentage;
            }
            if (prices != null)
            {
                u.RepairCost += PitStopCost.Repair(u.Body, ResourceTypes.GetFullUnitPriceOfResource(ResourceType.Car_DMG, car.carLivery, null, prices));
                u.RepairCost += PitStopCost.Repair(u.Wheels, ResourceTypes.GetFullUnitPriceOfResource(ResourceType.Wheels_DMG, car.carLivery, null, prices));
                u.RepairCost += PitStopCost.Repair(u.Engine, ResourceTypes.GetFullUnitPriceOfResource(ResourceType.MechanicalPowertrain_DMG, car.carLivery, null, prices));
                u.RepairCost += PitStopCost.Repair(u.Electrics, ResourceTypes.GetFullUnitPriceOfResource(ResourceType.ElectricalPowertrain_DMG, car.carLivery, null, prices));
                if (tender != null && tender.CarDamage != null)
                    u.RepairCost += PitStopCost.Repair(tender.CarDamage.EffectiveHealthPercentage, ResourceTypes.GetFullUnitPriceOfResource(ResourceType.Car_DMG, tender.carLivery, null, prices));
            }
            Simulation(car, u);
            var hasFuel = u.Supplies.Exists(x => x.Kind == Supply.Fuel);
            var hasBattery = u.Supplies.Exists(x => x.Kind == Supply.Battery);
            if (CarTypes.IsTender(car.carLivery))
                u.Shape = LocoShape.Tender;
            else if (u.Steam || CarTypes.IsSteamLocomotive(car.carLivery))
                // By what it carries, not by what is coupled to it: an S282 without its tender is still a tender engine.
                u.Shape = u.OwnWater ? LocoShape.TankEngine : LocoShape.Steam;
            else if (hasBattery && !hasFuel)
                u.Shape = LocoShape.Electric;
            else
                u.Shape = LocoShape.Diesel;
            foreach (var s in u.Supplies)
                s.Name = Name(u, s.Kind);
            return u;
        }

        /// <summary>A supply's name for this loco.</summary>
        internal static string Name(PowerUnit u, Supply kind)
        {
            var steam = u.Shape == LocoShape.Steam || u.Shape == LocoShape.TankEngine || u.Shape == LocoShape.Tender;
            switch (kind)
            {
                case Supply.Fuel: return u.OilFired ? "Fuel oil" : "Fuel";
                // The steam engine's oil is what its lubricator and oiling points are filled from; a diesel's oils its engine.
                case Supply.Oil: return steam ? "Valve oil" : "Engine oil";
                default: return ServiceRules.Name(kind);
            }
        }

        private static readonly Dictionary<TrainCar, (float At, bool Oil)> oilFired = new Dictionary<TrainCar, (float, bool)>();

        /// <summary>Whether Realistic Firing burns oil in this engine (its API's "fuel"), asked every few seconds.</summary>
        private static bool OilFired(TrainCar car)
        {
            if (!FiringLink.Present || car == null || !CarTypes.IsSteamLocomotive(car.carLivery))
                return false;
            if (oilFired.TryGetValue(car, out var known) && Time.unscaledTime - known.At < 5f)
                return known.Oil;
            var oil = FiringLink.Text(FiringLink.Read(car), "fuel") == "Oil";
            oilFired[car] = (Time.unscaledTime, oil);
            return oil;
        }

        private static void Containers(TrainCar car, PowerUnit u)
        {
            var rcc = car.SimController != null ? car.SimController.resourceContainerController : null;
            if (rcc == null)
                return;
            foreach (var c in rcc.resourceContainers)
            {
                if (c == null)
                    continue;
                var kind = Kind(c.resourceType);
                if (kind == Supply.Water && car == u.Car)
                    u.OwnWater = true;
                if (kind == Supply.Coal && u.OilFired)
                    kind = Supply.Fuel;
                SupplyLevel level = null;
                foreach (var s in u.Supplies)
                    if (s.Kind == kind)
                        level = s;
                if (level == null)
                    u.Supplies.Add(level = new SupplyLevel { Kind = kind });
                level.Amount += c.amountReadOut.Value;
                level.Capacity += c.capacity;
            }
        }

        internal static Supply Kind(ResourceContainerType t)
        {
            switch (t)
            {
                case ResourceContainerType.WATER: return Supply.Water;
                case ResourceContainerType.COAL: return Supply.Coal;
                case ResourceContainerType.FUEL: return Supply.Fuel;
                case ResourceContainerType.SAND: return Supply.Sand;
                case ResourceContainerType.OIL: return Supply.Oil;
                default: return Supply.Battery;
            }
        }

        private static ResourceType Dv(Supply s)
        {
            switch (s)
            {
                case Supply.Water: return ResourceType.Water;
                case Supply.Coal: return ResourceType.Coal;
                case Supply.Fuel: return ResourceType.Fuel;
                case Supply.Sand: return ResourceType.Sand;
                case Supply.Oil: return ResourceType.Oil;
                default: return ResourceType.ElectricCharge;
            }
        }

        /// <summary>The stock simulation's read-outs: boiler, lubricator, oiling points, temperatures.</summary>
        private static void Simulation(TrainCar car, PowerUnit u)
        {
            var flow = car.SimController != null ? car.SimController.SimulationFlow : null;
            if (flow == null)
                return;
            foreach (var comp in flow.OrderedSimComps)
            {
                switch (comp)
                {
                    case Boiler boiler:
                        u.Steam = true;
                        u.BoilerPressure = boiler.pressureReadOut.Value;
                        u.BoilerWater = boiler.waterLevelReadOut.Value;
                        u.CrownSheet = boiler.normalizedCrownSheetTemperatureReadOut.Value;
                        u.BoilerBroken = boiler.isBrokenReadOut.Value > 0.5f;
                        break;
                    case MechanicalLubricator lubricator:
                        if (LubricationField?.GetValue(lubricator) is Port port)
                            u.Lubricator = port.Value;
                        break;
                    case ManualOilingPoints oiling:
                        u.OilingPoints = oiling.lowestOilLevelNormalizedReadOut.Value;
                        break;
                    case HeatReservoir heat:
                        u.Heats.Add(new Heat { Name = HeatName(heat.id), Celsius = heat.temperature.Value, Overheat = heat.overheatingTemperatureThreshold });
                        break;
                }
            }
        }

        /// <summary>A heat reservoir's name by its id: the traction motors', else the engine's.</summary>
        internal static string HeatName(string id)
        {
            var s = (id ?? "").ToLowerInvariant();
            if (s.Contains("tm") || s.Contains("traction") || s.Contains("motor"))
                return "traction motors";
            if (s.Contains("transmission") || s.Contains("gear") || s.Contains("hydraulic"))
                return "transmission";
            return "engine";
        }

        // ---- The nearest service -------------------------------------------------------

        private static readonly Dictionary<int, ServiceWay> ways = new Dictionary<int, ServiceWay>();
        private static readonly List<(Core.Tracks.TrackPosition, Core.Tracks.TrackDirection)> starts = new List<(Core.Tracks.TrackPosition, Core.Tracks.TrackDirection)>(2);
        private static readonly List<(int Track, double From, double To)> standsOn = new List<(int, double, double)>();
        private static float searchedAt = float.NegativeInfinity;
        private static TrainView searchedFor;
        private static int searchedRevision;

 private static void Nearest(TrainView train, ServiceView v, bool firstOuterFront)
        {
            var network = Map.MapWorld.Network;
            if (network == null)
                return;
            Map.ServiceStops.Refresh(network);
            var stops = Map.ServiceStops.All;
            if (stops.Count == 0)
            {
                foreach (var u in v.Units)
                    u.NearWhy = "no pit stops are known";
                return;
            }
            // Searched again every two seconds, or at once for another train (a TrainView can be reused for one).
            if (searchedFor != train || searchedRevision != train.Revision || Time.unscaledTime - searchedAt > 2f)
            {
                searchedFor = train;
                searchedRevision = train.Revision;
                searchedAt = Time.unscaledTime;
                starts.Clear();
                var cars = train.Cars;
                var last = cars[cars.Count - 1];
                var lastOuterFront = cars.Count > 1 && !(last.frontCoupler != null && last.frontCoupler.coupledTo != null && last.frontCoupler.coupledTo.train == cars[cars.Count - 2]);
                // Start 0 is the first end; a train off the network has none.
                if (Map.TrainSpans.CouplerEnd(network, cars[0], firstOuterFront, out var a0, out var o0))
                    starts.Add((a0, o0));
                else
                    starts.Add((new Core.Tracks.TrackPosition(-1, 0), o0));
                if (Map.TrainSpans.CouplerEnd(network, last, lastOuterFront, out var a1, out var o1))
                    starts.Add((a1, o1));
                if (starts[0].Item1.Track < 0)
                    starts[0] = starts.Count > 1 ? starts[1] : starts[0];
                ways.Clear();
                if (starts[0].Item1.Track >= 0)
                    NearestService.Search(network.Graph, starts, Map.ServiceStops.Spans, Map.TrainSpans.SelectedBranch(network), Map.ServiceStops.Reach, ways);
                standsOn.Clear();
                foreach (var car in cars)
                    Map.TrainSpans.SpansOf(network, car, standsOn);
                NearestService.Under(standsOn, Map.ServiceStops.Spans, ways);
            }
            foreach (var u in v.Units)
            {
                foreach (var what in Needs(u))
                {
                    ServiceWay? best = null;
                    foreach (var way in ways.Values)
                        if (Sells(stops[way.Target], what) && (best == null || way.Distance < best.Value.Distance))
                            best = way;
                    if (best == null)
                        continue;
                    var near = new NearStop
                    {
                        What = what,
                        Stop = stops[best.Value.Target],
                        Meters = best.Value.Distance,
                        Throws = best.Value.Throws,
                        Ahead = (best.Value.Start == 0) == u.FrontTowardFirst,
                    };
                    var supply = SupplyFor(what);
                    var level = supply.HasValue ? u.Supplies.Find(x => x.Kind == supply.Value) : null;
                    // Sand goes in bursts: its rate says nothing of the way there (ServiceRules.HasRange).
                    if (level != null && ServiceRules.HasRange(level.Kind) && level.Capacity > 0 && rates.TryGetValue(u.Car, out var mine) && mine.TryGetValue(level.Kind, out var rate) && !double.IsNaN(rate.PerMeter))
                        near.ArriveWith = Math.Max(-1, (level.Amount - rate.PerMeter * near.Meters) / level.Capacity);
                    u.Near.Add(near);
                }
                u.Near.Sort((a, b) => a.What.CompareTo(b.What));
                if (u.Near.Count == 0)
                    u.NearWhy = $"none within {Core.Units.UnitFormat.Reach(Map.ServiceStops.Reach, TabletUnits.Lengths)}";
            }
        }

        /// <summary>What a loco is served with: what it runs on, its sand, and repairs.</summary>
        private static IEnumerable<Refill> Needs(PowerUnit u)
        {
            foreach (var s in u.Supplies)
            {
                switch (s.Kind)
                {
                    case Supply.Water: yield return Refill.Water; break;
                    case Supply.Coal: yield return Refill.Coal; break;
                    case Supply.Fuel: yield return Refill.Fuel; break;
                    case Supply.Sand: yield return Refill.Sand; break;
                    case Supply.Battery:
                        if (u.Shape == LocoShape.Electric)
                            yield return Refill.Charge;
                        break;
                }
            }
            if (u.Shape != LocoShape.Tender)
                yield return Refill.Repair;
        }

        private static Supply? SupplyFor(Refill r)
        {
            switch (r)
            {
                case Refill.Water: return Supply.Water;
                case Refill.Coal: return Supply.Coal;
                case Refill.Fuel: return Supply.Fuel;
                case Refill.Sand: return Supply.Sand;
                case Refill.Charge: return Supply.Battery;
                default: return null;
            }
        }

        private static bool Sells(Map.ServiceStop stop, Refill r)
        {
            switch (r)
            {
                case Refill.Water: return stop.Sells.Contains(ResourceType.Water);
                case Refill.Coal: return stop.Sells.Contains(ResourceType.Coal);
                case Refill.Fuel: return stop.Sells.Contains(ResourceType.Fuel);
                case Refill.Sand: return stop.Sells.Contains(ResourceType.Sand);
                case Refill.Charge: return stop.Sells.Contains(ResourceType.ElectricCharge);
                default: return stop.Sells.Contains(ResourceType.MechanicalPowertrain_DMG) || stop.Sells.Contains(ResourceType.Car_DMG);
            }
        }

        // ---- Warnings ------------------------------------------------------------

        internal static void Warn(ServiceView v)
        {
            if (v.Brakes != null)
                v.Warnings.Add(new ServiceWarning(Urgency.Watch, v.Brakes));
            // The engine the tab opens on unnamed, the rest by their numbers.
            for (var k = 0; k < v.Units.Count; k++)
            {
                var u = v.Units[k];
                var w = u.Warnings;
                // Build the lamps alongside their warnings. A fault can never be lost
                // because the footer repeated only a subset of the warning rules.
                foreach (var s in u.Supplies)
                {
                    var warning = ServiceRules.Level(s.Kind, s.Normalized, s.SecondsLeft, s.Name);
                    Add(w, warning);
                    if (s.Kind != Supply.Battery || u.Shape == LocoShape.Electric || warning.HasValue)
                        u.Checks.Add((s.Name.ToLowerInvariant(), !warning.HasValue));
                }
                var before = w.Count;
                Add(w, ServiceRules.Part("Engine", u.Engine));
                Add(w, ServiceRules.Part("Wheels", u.Wheels));
                Add(w, ServiceRules.Part("Electrics", u.Electrics));
                Add(w, ServiceRules.Part("Body", u.Body));
                u.Checks.Add(("parts", before == w.Count));
                before = w.Count;
                Add(w, ServiceRules.Oiling("Lubricator", u.Lubricator));
                Add(w, ServiceRules.Oiling("Oiling points", u.OilingPoints));
                if (!double.IsNaN(u.Lubricator) || !double.IsNaN(u.OilingPoints))
                    u.Checks.Add(("oiling", before == w.Count));
                before = w.Count;
                if (u.BoilerBroken)
                    w.Add(new ServiceWarning(Urgency.Act, "The boiler is broken"));
                else if (u.CrownSheet >= ServiceRules.CrownHot)
                    w.Add(new ServiceWarning(Urgency.Act, "Crown sheet overheating: water over it now"));
                else if (u.CrownSheet >= ServiceRules.CrownWarm)
                    w.Add(new ServiceWarning(Urgency.Watch, "Crown sheet hot: low water"));
                foreach (var h in u.Heats)
                    if (h.Overheat > 0 && h.Celsius >= h.Overheat)
                        w.Add(new ServiceWarning(Urgency.Act, $"The {h.Name} {(h.Name.EndsWith("s") ? "are" : "is")} overheating, {Core.Units.UnitFormat.Temperature(h.Celsius, TabletUnits.Weights)}"));
                foreach (var n in u.Near)
                    if (!double.IsNaN(n.ArriveWith) && n.ArriveWith <= 0.02)
                        w.Add(new ServiceWarning(Urgency.Act, $"{Name(u, SupplyFor(n.What) ?? Supply.Fuel)} runs out before the nearest {Refills.Name(n.What).ToLowerInvariant()} ({ServiceRules.Distance(n.Meters, TabletUnits.Lengths)})"));
                if (u.Firing != null)
                {
                    var boiler = FiringLink.Section(u.Firing, "boiler");
                    if (FiringLink.Flag(FiringLink.Section(boiler, "lowWaterAlarm"), "sounding"))
                        w.Add(new ServiceWarning(Urgency.Act, "Low-water alarm sounding"));
                    if (FiringLink.Flag(FiringLink.Section(boiler, "plug"), "melted"))
                        w.Add(new ServiceWarning(Urgency.Act, "The fusible plug has melted"));
                    if (FiringLink.Flag(FiringLink.Section(u.Firing, "grate"), "ashpanFull"))
                        w.Add(new ServiceWarning(Urgency.Watch, "The ash pan is full"));
                }
                if (before != w.Count)
                    u.Checks.Add(("alerts", false));
                u.Checks.Add(("brakes", v.Brakes == null));
                // The acted-on first.
                w.Sort((a, b) => b.Urgency.CompareTo(a.Urgency));
                var who = k == v.Preferred ? "" : u.Id + ": ";
                foreach (var x in w)
                    v.Warnings.Add(new ServiceWarning(x.Urgency, who + x.Text));
            }
        }

        private static void Add(List<ServiceWarning> into, ServiceWarning? w)
        {
            if (w.HasValue)
                into.Add(w.Value);
        }

        /// <summary>Forgets the rates of cars no longer about (deleted, or another train's for long).</summary>
        private static void Prune(List<TrainCar> cars)
        {
            if (rates.Count < 32)
                return;
            gone.Clear();
            foreach (var car in rates.Keys)
                if (car == null || !cars.Contains(car))
                    gone.Add(car);
            foreach (var car in gone)
            {
                rates.Remove(car);
                runs.Remove(car);
                oilFired.Remove(car);
            }
        }
    }
}
