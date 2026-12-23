using System;
using System.Collections.Generic;
using CommsTablet.Core.Consist;
using DV.Localization;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using UnityEngine;

namespace CommsTablet.Status
{
    /// <summary>Where the player is, for the train the Train Status app shows.</summary>
    internal enum TrainWhere
    {
        /// <summary>In or on one of its cars.</summary>
        Aboard,
        /// <summary>Off it; it holds the last loco they were in.</summary>
        LastLoco,
        /// <summary>Off it; it is the nearest train to them.</summary>
        Nearby,
    }

    /// <summary>One read of the train the app shows: its cars in train order, their cuts, and the totals.</summary>
    internal sealed class TrainView
    {
        internal readonly List<TrainCar> Cars = new List<TrainCar>();
        internal readonly List<CarFacts> Facts = new List<CarFacts>();
        internal readonly List<JointFacts> Joints = new List<JointFacts>();
        internal readonly List<Cut> Cuts = new List<Cut>();
        internal readonly ConsistSummary Summary = new ConsistSummary();

        // Readers keep this view across refreshes. An equal car count can still mean
        // a different train, a different leading end, or a replacement cut.
        internal int Revision { get; private set; }

        internal void SetCars(IReadOnlyList<TrainCar> cars, bool fromFirst)
        {
            var changed = Cars.Count != cars.Count;
            for (var p = 0; p < cars.Count; p++)
            {
                var car = cars[TrainOrder.IndexAt(cars.Count, fromFirst, p)];
                if (p == Cars.Count)
                    Cars.Add(car);
                else if (!ReferenceEquals(Cars[p], car))
                {
                    changed = true;
                    Cars[p] = car;
                }
            }
            if (Cars.Count > cars.Count)
                Cars.RemoveRange(cars.Count, Cars.Count - cars.Count);
            if (changed)
                Revision++;
        }

        internal void UpdateReadings(bool guest, int playerAt, string brakeIssue)
        {
            if (Guest != guest || PlayerAt != playerAt || BrakeIssue != brakeIssue)
                Revision++;
            Guest = guest;
            PlayerAt = playerAt;
            BrakeIssue = brakeIssue;
        }

        internal string BrakeIssue;
        internal TrainWhere Where;
        /// <summary>The player's car in train order (0 is the lead), or -1 when off the train.</summary>
        internal int PlayerAt = -1;
        /// <summary>How far the nearest car is, in meters, for a train nearby.</summary>
        internal float Distance;
        /// <summary>The first loco from the lead end, or null for a train without one.</summary>
        internal TrainCar Lead;
        /// <summary>Realistic Brakes' equipment when it runs the brakes ("European"), else null.</summary>
        internal string Equipment;
        internal bool RealisticBrakes, Guest;
    }

    /// <summary>
    /// Reads the train for the Train Status app (decision 25): the train of the
    /// car the player is in or on; else the train holding the last loco they
    /// were in; else the nearest within <see cref="NearbyMeters"/>. It only
    /// reads: nothing in the game is changed. A read is kept for
    /// <see cref="ReadSeconds"/>, so the screen's refreshes (five a second on
    /// CARS) and a mounted tablet's share a read, into lists kept from read to
    /// read.
    /// </summary>
    internal static class TrainStatusReader
    {
        internal const float NearbyMeters = 50f;
        private const float ReadSeconds = 0.15f;
        /// <summary>How long a job's words for a car are kept before they are read again.</summary>
        private const float JobSeconds = 2f;

        private static readonly TrainView view = new TrainView();
        private static readonly List<CarFacts> spare = new List<CarFacts>();
        private static readonly List<Cut> spareCuts = new List<Cut>();
        private static readonly Dictionary<TrainCarLivery, string> typeNames = new Dictionary<TrainCarLivery, string>();
        private static readonly Dictionary<TrainCarLivery, CarShape> shapes = new Dictionary<TrainCarLivery, CarShape>();
        private static readonly Dictionary<CargoType, string> cargoNames = new Dictionary<CargoType, string>();
        private static readonly Dictionary<Car, (Job job, string to, float at)> jobTo = new Dictionary<Car, (Job, string, float)>();
        private static readonly List<Task> leaves = new List<Task>();
        private static float readAt = float.NegativeInfinity;
        private static bool hasView;
        private static string why = "";

#if !PUBLIC_RELEASE
        /// <summary>Reads at once on the next pass, for the self-test.</summary>
        internal static void ReadNowForTest() => readAt = float.NegativeInfinity;
#endif

        /// <summary>At unload: every car is gone.</summary>
        internal static void Forget()
        {
            view.Cars.Clear();
            spare.AddRange(view.Facts);
            view.Facts.Clear();
            view.Joints.Clear();
            spareCuts.AddRange(view.Cuts);
            view.Cuts.Clear();
            view.Lead = null;
            jobTo.Clear();
            MurphyOpsLink.Forget();
            hasView = false;
            readAt = float.NegativeInfinity;
        }

        /// <summary>The train now, or null with what to tell the player.</summary>
        internal static TrainView Read(out string reason)
        {
            if (Time.unscaledTime - readAt < ReadSeconds)
            {
                reason = why;
                return hasView ? view : null;
            }
            readAt = Time.unscaledTime;
            hasView = Fill(out why);
            reason = why;
            return hasView ? view : null;
        }

        private static bool Fill(out string reason)
        {
            var car = Alive(PlayerManager.Car);
            var where = TrainWhere.Aboard;
            var distance = 0f;
            if (car == null)
            {
                car = Alive(PlayerManager.LastLoco);
                where = TrainWhere.LastLoco;
            }
            if (car == null)
            {
                car = Nearest(out distance);
                where = TrainWhere.Nearby;
            }
            if (car == null)
            {
                reason = "Board a train, or stand by one, to see its status";
                return false;
            }
            var set = car.trainset;
            var count = set.cars.Count;
            var anchor = Anchor(set, where == TrainWhere.Aboard ? car : null);
            var anchorIndex = anchor != null ? set.cars.IndexOf(anchor) : -1;
            var fromFirst = TrainOrder.FromFirst(count, anchorIndex, anchorIndex >= 0 && FrontTowardFirst(set, anchorIndex));

            var rb = BrakesLink.Active;
            view.Where = where;
            view.Distance = distance;
            view.RealisticBrakes = rb;
            var follows = false;
            view.Equipment = null;
            view.Lead = null;
            var playerAt = -1;
            view.SetCars(set.cars, fromFirst);
            spare.AddRange(view.Facts);
            view.Facts.Clear();
            view.Joints.Clear();
            for (var p = 0; p < count; p++)
            {
                var c = view.Cars[p];
                var facts = Take();
                // Another game's train (a Multiplayer host's; under DvMp, its driver's): only what it sends.
                var guest = Session.Follows(c);
                follows |= guest;
                Read(c, facts, rb, guest);
                view.Facts.Add(facts);
                if (view.Lead == null && facts.Loco)
                    view.Lead = c;
                if (c == car && where == TrainWhere.Aboard)
                    playerAt = p;
                if (rb && view.Equipment == null && !facts.Loco)
                    view.Equipment = BrakesLink.Equipment(c);
            }
            for (var p = 0; p + 1 < count; p++)
                view.Joints.Add(Joint(view.Cars[p], view.Cars[p + 1]));
            var leadOpen = count > 1 && EndOpen(view.Cars[0], view.Cars[1]);
            var rearOpen = count > 1 && EndOpen(view.Cars[count - 1], view.Cars[count - 2]);
            ConsistMath.Summarize(view.Facts, view.Joints, leadOpen, rearOpen, view.Summary);
            view.UpdateReadings(follows, playerAt, BrakeRules.Problem(view.Summary, view.Facts));
            ConsistMath.GroupCuts(view.Facts, view.Cuts, spareCuts);
            foreach (var cut in view.Cuts)
                Describe(cut);
            reason = null;
            return true;
        }

        private static TrainCar Alive(TrainCar car) => car != null && car.trainset != null && car.trainset.cars.Count > 0 ? car : null;

        // The nearest car within reach, its train the one shown.
        private static TrainCar Nearest(out float distance)
        {
            distance = 0f;
            var player = PlayerManager.PlayerTransform;
            var spawner = SingletonBehaviour<CarSpawner>.Instance;
            if (player == null || spawner == null)
                return null;
            var at = player.position;
            TrainCar best = null;
            var bestSqr = NearbyMeters * NearbyMeters;
            var all = spawner.AllCars;
            for (var i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (c == null || c.trainset == null)
                    continue;
                var sqr = (c.transform.position - at).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = c;
                }
            }
            distance = best != null ? Mathf.Sqrt(bestSqr) : 0f;
            return best;
        }

        /// <summary>The loco the train is counted from: the one the player is in, else their last loco if it is in this train, else the loco nearest an end.</summary>
        private static TrainCar Anchor(Trainset set, TrainCar aboard)
        {
            if (aboard != null && aboard.IsLoco)
                return aboard;
            var last = PlayerManager.LastLoco;
            if (last != null && last.trainset == set)
                return last;
            TrainCar best = null;
            var bestEnd = int.MaxValue;
            var count = set.cars.Count;
            foreach (var i in set.locoIndices)
            {
                var end = Math.Min(i, count - 1 - i);
                if (end < bestEnd)
                {
                    bestEnd = end;
                    best = set.cars[i];
                }
            }
            return best;
        }

        private static bool FrontTowardFirst(Trainset set, int index)
        {
            var car = set.cars[index];
            if (index > 0)
                return car.frontCoupler != null && car.frontCoupler.coupledTo != null && car.frontCoupler.coupledTo.train == set.cars[index - 1];
            return !(car.frontCoupler != null && car.frontCoupler.coupledTo != null && set.cars.Count > 1 && car.frontCoupler.coupledTo.train == set.cars[1]);
        }

        private static CarFacts Take()
        {
            CarFacts facts;
            if (spare.Count > 0)
            {
                facts = spare[spare.Count - 1];
                spare.RemoveAt(spare.Count - 1);
            }
            else
                facts = new CarFacts();
            facts.Clear();
            return facts;
        }

        private static void Read(TrainCar car, CarFacts f, bool rb, bool guest)
        {
            var logic = car.logicCar;
            f.Id = logic != null ? logic.ID : car.name;
            f.Type = TypeName(car.carLivery);
            f.Loco = car.IsLoco;
            // A loco by its firebox, read each time: its sim may not be built yet the first time it is seen.
            f.Shape = f.Loco ? CarShapes.Of(null, true, car.SimController != null && car.SimController.firebox != null, false) : Shape(car.carLivery);
            f.Length = car.InterCouplerDistance;
            var mass = car.massController;
            if (mass != null)
            {
                f.Mass = mass.TotalMass;
                f.CargoMass = mass.CargoMass;
            }
            var cargo = logic != null ? logic.CurrentCargoTypeInCar : CargoType.None;
            f.Cargo = cargo != CargoType.None ? CargoName(cargo) : null;
            if (car.CarDamage != null)
                f.Health = car.CarDamage.EffectiveHealthPercentage;
            if (cargo != CargoType.None && car.CargoDamage != null)
                f.CargoHealth = car.CargoDamage.HealthPercentage;
            // A car with no job of the game's may be on a MurphyOps waybill (#212): its destination's code groups it.
            f.JobId = JobOf(logic)?.ID ?? MurphyOpsLink.Of(car)?.Code;

            var brakes = car.brakeSystem;
            if (brakes == null)
                return;
            f.HasHandbrake = brakes.hasHandbrake;
            f.Handbrake = brakes.handbrakePosition;
            if (rb && ReadRealistic(car, f))
                return;
            // The stock brake: absolute bar, the atmosphere 1. Only a car's own control valve charges its auxiliary
            // reservoir (BrakeSystem.Tick): a loco's brake runs from its main reservoir, so that is the one read for it,
            // and a car copying its neighbor's cylinder has none of its own. A Multiplayer guest's reservoir is not sent
            // by the host.
            f.Unit = BrakeUnit.Bar;
            f.Cylinder = brakes.brakeCylinderPressure - 1.0;
            f.Pipe = brakes.brakePipePressure - 1.0;
            var ownValve = !brakes.hasCompressor && brakes.brakeCylinderPressureCalculation == DV.Simulation.Brake.BrakeSystem.BrakeCylinderPressureCalculation.Regular;
            if (guest)
                f.Reservoir = double.NaN;
            else if (ownValve)
                f.Reservoir = brakes.auxReservoirPressure - 1.0;
            else if (brakes.hasCompressor)
            {
                f.Reservoir = brakes.mainReservoirPressure - 1.0;
                f.MainReservoir = true;
            }
            else
                f.Reservoir = double.NaN;
            f.ValveCutOut = f.Loco && brakes.hasTrainBrake && !brakes.trainBrakeCutout;
        }

        // Realistic Brakes' API, where it runs the car's brake; false to read the stock brake instead.
        private static bool ReadRealistic(TrainCar car, CarFacts f)
        {
            var equipment = BrakesLink.Equipment(car);
            if (equipment == null)
                return false;
            if (equipment == "Vacuum")
            {
                f.Unit = BrakeUnit.InchesHg;
                f.Cylinder = BrakesLink.VacuumInches(car, "BrakeCylinder");
                f.Pipe = BrakesLink.VacuumInches(car, "BrakePipe");
                f.Reservoir = BrakesLink.VacuumInches(car, "VacuumChamber");
            }
            else
            {
                f.Unit = BrakeUnit.Bar;
                var brakes = car.brakeSystem;
                f.Cylinder = BrakeRules.CopiedCylinder(BrakesLink.Pressure(car, "BrakeCylinder"), brakes.hasCompressor,
                    brakes.brakeCylinderPressureCalculation == DV.Simulation.Brake.BrakeSystem.BrakeCylinderPressureCalculation.Regular, brakes.brakeCylinderPressure);
                f.Pipe = BrakesLink.Pressure(car, "BrakePipe");
                f.Reservoir = BrakesLink.Pressure(car, "AuxiliaryReservoir");
            }
            f.CutOut = BrakesLink.CutOut(car);
            f.ValveCutOut = f.Loco && BrakesLink.BrakeValveCutOut(car) == true;
            var mode = BrakesLink.BrakeMode(car);
            f.Mode = mode == "Goods" ? "G" : mode == "Passenger" ? "P" : null;
            return true;
        }

        // The hoses between two cars next to each other: each car's own hose on the side facing the other.
        private static JointFacts Joint(TrainCar a, TrainCar b)
        {
            var coupled = Coupled(a, b);
            var ha = Hose(a, b);
            var hb = Hose(b, a);
            var joined = ha != null && hb != null && ha.connectedTo == hb;
            return new JointFacts { Coupled = coupled, HosesJoined = joined, CocksOpen = joined && ha.cockOpen && hb.cockOpen };
        }

        private static bool Coupled(TrainCar a, TrainCar b) =>
            (a.frontCoupler != null && a.frontCoupler.coupledTo != null && a.frontCoupler.coupledTo.train == b)
            || (a.rearCoupler != null && a.rearCoupler.coupledTo != null && a.rearCoupler.coupledTo.train == b);

        private static DV.Simulation.Brake.HoseAndCock Hose(TrainCar car, TrainCar toward)
        {
            var brakes = car.brakeSystem;
            if (brakes == null)
                return null;
            var front = car.frontCoupler != null && car.frontCoupler.coupledTo != null && car.frontCoupler.coupledTo.train == toward;
            return front ? brakes.Front : brakes.Rear;
        }

        // An outer end's angle cock open with no hose on it vents the pipe.
        private static bool EndOpen(TrainCar end, TrainCar inner)
        {
            var brakes = end.brakeSystem;
            if (brakes == null)
                return false;
            var innerIsFront = inner != null && end.frontCoupler != null && end.frontCoupler.coupledTo != null && end.frontCoupler.coupledTo.train == inner;
            // A car standing alone is no train's end: its cocks are its own business.
            if (inner == null)
                return false;
            var outer = innerIsFront ? brakes.Rear : brakes.Front;
            return outer != null && outer.IsOpenToAtmosphere;
        }

        private static string TypeName(TrainCarLivery livery)
        {
            if (livery == null)
                return "";
            if (!typeNames.TryGetValue(livery, out var name))
            {
                try
                {
                    name = LocalizationAPI.L(livery.localizationKey);
                }
                catch (Exception)
                {
                    name = null;
                }
                typeNames[livery] = name = string.IsNullOrEmpty(name) ? livery.id : name;
            }
            return name;
        }

        private static CarShape Shape(TrainCarLivery livery)
        {
            if (livery == null)
                return CarShape.Other;
            if (!shapes.TryGetValue(livery, out var shape))
            {
                var type = livery.parentType;
                // The game's own test for a tender, by its kind; guarded, as CarTypes logs a livery without one.
                var tender = type != null && type.kind != null && type.kind.id != null && CarTypes.IsTender(livery);
                shapes[livery] = shape = CarShapes.Of(type != null ? type.id : livery.id, false, false, tender);
            }
            return shape;
        }

        private static string CargoName(CargoType cargo)
        {
            if (!cargoNames.TryGetValue(cargo, out var name))
            {
                try
                {
                    var v2 = cargo.ToV2();
                    name = v2 != null ? LocalizationAPI.L(v2.localizationKeyShort) : null;
                }
                catch (Exception)
                {
                    name = null;
                }
                cargoNames[cargo] = name = string.IsNullOrEmpty(name) ? cargo.ToString() : name;
            }
            return name;
        }

        // ---- Jobs ------------------------------------------------------------

        private static Job JobOf(Car car)
        {
            var jobs = car != null ? SingletonBehaviour<JobsManager>.Instance : null;
            // A car's job is the one that holds it, taken or still on offer.
            return jobs != null ? jobs.GetJobOfCar(car, false) : null;
        }

        /// <summary>A cut's job in words: its kind, whether it is taken, and where its first car goes next.</summary>
        private static void Describe(Cut cut)
        {
            if (cut.JobId == null)
                return;
            var first = view.Cars[cut.First].logicCar;
            var job = JobOf(first);
            if (job == null)
            {
                Waybill(cut);
                return;
            }
            cut.Kind = Kind(job.jobType);
            cut.State = State(job.State);
            cut.SecondsLeft = JobGuide.SecondsLeft(job);
            if (jobTo.TryGetValue(first, out var known) && known.job == job && Time.unscaledTime - known.at < JobSeconds)
            {
                cut.To = known.to;
                return;
            }
            string to;
            try
            {
                to = Destination(job, first);
            }
            catch (Exception)
            {
                to = null;
            }
            jobTo[first] = (job, to, Time.unscaledTime);
            cut.To = to;
        }

        /// <summary>A MurphyOps cut (#212): its first car's waybill; the cut is the cars next to it bound for the same place.</summary>
        private static void Waybill(Cut cut)
        {
            var wb = MurphyOpsLink.Of(view.Cars[cut.First]);
            if (wb == null || wb.Code != cut.JobId)
                return;
            cut.Kind = WaybillKind;
            cut.State = wb.State;
            cut.To = "to " + wb.Name;
        }

        /// <summary>The kind a MurphyOps cut shows, and the color it is drawn in.</summary>
        internal const string WaybillKind = "Waybill";

        internal static string Kind(JobType type)
        {
            // AI Engineer's names for the kinds, as its Jobs page shows them.
            switch (type)
            {
                case JobType.Transport:
                case JobType.ComplexTransport:
                    return "Freight haul";
                case JobType.EmptyHaul:
                    return "Logistical haul";
                case JobType.ShuntingLoad:
                    return "Shunting load";
                case JobType.ShuntingUnload:
                    return "Shunting unload";
                default:
                    return "Job";
            }
        }

        private static string State(JobState state)
        {
            switch (state)
            {
                case JobState.InProgress:
                    return "taken";
                case JobState.Available:
                    return "on offer";
                case JobState.Completed:
                    return "done";
                default:
                    return state.ToString().ToLowerInvariant();
            }
        }

        /// <summary>
        /// Where the car goes next for its job: the destination track of the
        /// job's current task that holds it (a sequence works its first task
        /// not done, a parallel all of them, as Track Ahead's goal is found),
        /// else the station the job ends at.
        /// </summary>
        private static string Destination(Job job, Car car)
        {
            leaves.Clear();
            foreach (var task in job.tasks)
                Current(task, leaves);
            foreach (var task in leaves)
            {
                var type = task.InstanceTaskType;
                if (type != TaskType.Transport && type != TaskType.Warehouse)
                    continue;
                var data = task.GetTaskData();
                if (data.cars == null || !data.cars.Contains(car) || data.destinationTrack == null)
                    continue;
                var track = data.destinationTrack.ID != null ? data.destinationTrack.ID.FullDisplayID : null;
                if (string.IsNullOrEmpty(track))
                    continue;
                if (type == TaskType.Warehouse)
                    return (data.warehouseTaskType == WarehouseTaskType.Loading ? "load at " : "unload at ") + track;
                return "to " + track;
            }
            var yard = job.chainData != null ? job.chainData.chainDestinationYardId : null;
            if (string.IsNullOrEmpty(yard))
                return null;
            var station = StationController.GetStationByYardID(yard);
            var name = station != null && station.stationInfo != null ? station.stationInfo.Name : null;
            return "to " + (string.IsNullOrEmpty(name) ? yard : name);
        }

        private static void Current(Task task, List<Task> into)
        {
            if (task == null || task.state == TaskState.Done)
                return;
            switch (task.InstanceTaskType)
            {
                case TaskType.Sequential:
                    foreach (var t in task.GetTaskData().nestedTasks)
                    {
                        if (t != null && t.state != TaskState.Done)
                        {
                            Current(t, into);
                            return;
                        }
                    }
                    return;
                case TaskType.Parallel:
                    foreach (var t in task.GetTaskData().nestedTasks)
                        Current(t, into);
                    return;
                default:
                    into.Add(task);
                    return;
            }
        }
    }
}
