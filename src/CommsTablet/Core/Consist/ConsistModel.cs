using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Consist
{
    /// <summary>What a brake reading is measured in: air brakes in bar, vacuum brakes in inches of mercury.</summary>
    public enum BrakeUnit
    {
        Bar,
        InchesHg,
    }

    /// <summary>Whether a car's reservoir is charged from the brake pipe.</summary>
    public enum ChargeState
    {
        /// <summary>No reading (the stock game on a Multiplayer client, or a car without the part).</summary>
        Unknown,
        /// <summary>The pipe has no air (or no vacuum) to charge it from.</summary>
        NoAir,
        /// <summary>The reservoir is still filling from the pipe.</summary>
        Charging,
        Charged,
    }

    /// <summary>Why the air stops at a joint between two cars.</summary>
    public enum AirStop
    {
        None,
        /// <summary>The cars are not coupled.</summary>
        Uncoupled,
        /// <summary>Coupled, the hoses apart.</summary>
        HosesApart,
        /// <summary>The hoses joined, an angle cock closed.</summary>
        CockClosed,
    }

 public sealed class CarFacts
    {
        public string Id = "", Type = "";
        /// <summary>The cargo's name, or null when empty.</summary>
        public string Cargo;
        public bool Loco;
        /// <summary>The outline the car is drawn with.</summary>
        public CarShape Shape;

        /// <summary>Coupler to coupler, in meters.</summary>
        public double Length;

        /// <summary>The whole vehicle's mass, cargo and stores included, and the cargo's part of it, in kilograms.</summary>
        public double Mass, CargoMass;

        public bool HasHandbrake;
        /// <summary>How far the hand brake is wound on, 0 to 1.</summary>
        public double Handbrake;

        public BrakeUnit Unit;
        public double Cylinder = double.NaN, Pipe = double.NaN, Reservoir = double.NaN;
        /// <summary><see cref="Reservoir"/> is a loco's main reservoir, which its brake runs from, not an auxiliary one.</summary>
        public bool MainReservoir;

        /// <summary>The car's own brake cut out by its isolating cock (Realistic Brakes); null where unknown.</summary>
        public bool? CutOut;
        /// <summary>A loco's brake valve cut out, so its handle does not work the train's pipe (as a trailing loco's).</summary>
        public bool ValveCutOut;
        /// <summary>A European car's G or P setting (Realistic Brakes), or null.</summary>
        public string Mode;

        /// <summary>Body and cargo condition, 0 to 1; NaN where unknown or not carried.</summary>
        public double Health = double.NaN, CargoHealth = double.NaN;

        /// <summary>The job the car belongs to, taken or not; null for none. Cars group into cuts by it.</summary>
        public string JobId;

        public void Clear()
        {
            Id = Type = "";
            Cargo = Mode = JobId = null;
            Loco = HasHandbrake = ValveCutOut = MainReservoir = false;
            Shape = CarShape.Other;
            Length = Mass = CargoMass = Handbrake = 0;
            Unit = BrakeUnit.Bar;
            Cylinder = Pipe = Reservoir = Health = CargoHealth = double.NaN;
            CutOut = null;
        }
    }

    /// <summary>The joint between a car and the next one toward the rear of the train.</summary>
    public struct JointFacts
    {
        public bool Coupled, HosesJoined, CocksOpen;

        public AirStop Stop => !Coupled ? AirStop.Uncoupled : !HosesJoined ? AirStop.HosesApart : !CocksOpen ? AirStop.CockClosed : AirStop.None;
    }

    /// <summary>
    /// A run of cars next to each other that belong to the same job, or to
    /// none: one cut. <see cref="First"/> and <see cref="Count"/> are in train
    /// order. The job's words are filled in by the reader from the game.
    /// </summary>
    public sealed class Cut
    {
        public int First, Count;
        public string JobId;
        /// <summary>Every car of a jobless cut is a loco.</summary>
        public bool AllLocos;
        public double Mass, CargoMass, Length;

        /// <summary>The job's kind ("Freight haul"), its state ("taken"), and where its cars go next, as the reader finds them.</summary>
        public string Kind, State, To;

        /// <summary>A taken job's bonus time left, in seconds; NaN without one (#497).</summary>
        public double SecondsLeft = double.NaN;

        public int Last => First + Count - 1;
    }

 public sealed class ConsistSummary
    {
        public int Cars, Locos;
        public double Mass, CargoMass, Length;

        /// <summary>Cars with their brake off (no cylinder pressure and no hand brake), on, wound on by hand, and cut out.</summary>
        public int Released, Applied, Handbrakes, CutOut, Unknown;

        /// <summary>Cars whose reservoir is still charging, or that have no air to charge from.</summary>
        public int Charging, NoAir;

        /// <summary>The actual endpoint readings. A missing reading stays unknown even if the next car has one.</summary>
        public double HeadPipe = double.NaN, RearPipe = double.NaN;
        public BrakeUnit HeadUnit, RearUnit;
        public int MissingPipes;

        /// <summary>The first joint from the lead where the air stops: between car <see cref="AirStopsAfter"/> and the next (train order); -1 for none.</summary>
        public int AirStopsAfter = -1;
        public AirStop AirStop;

        /// <summary>An angle cock left open at the lead or rear end, venting the pipe.</summary>
        public bool LeadCockOpen, RearCockOpen;

        public void Clear()
        {
            Cars = Locos = Released = Applied = Handbrakes = CutOut = Unknown = Charging = NoAir = 0;
            Mass = CargoMass = Length = 0;
            HeadPipe = RearPipe = double.NaN;
            HeadUnit = RearUnit = BrakeUnit.Bar;
            MissingPipes = 0;
            AirStopsAfter = -1;
            AirStop = AirStop.None;
            LeadCockOpen = RearCockOpen = false;
        }
    }

    /// <summary>The rules the app reads brakes by.</summary>
    public static class BrakeRules
    {
        /// <summary>Cylinder pressure from which a car's brake counts as on: 0.2 bar (the stock cylinder's full application is 3.5).</summary>
        public const double AppliedBar = 0.2;

        /// <summary>The vacuum differential across a cylinder's piston from which it counts as on, in inches of mercury.</summary>
        public const double AppliedInches = 2;

        /// <summary>From how far a hand brake is wound on it counts as on.</summary>
        public const double HandbrakeOn = 0.05;

        /// <summary>The least pipe reading there is air (or vacuum) in it to charge from.</summary>
        public const double PipeAirBar = 0.5, PipeVacuumInches = 3;

        /// <summary>How far under the pipe a reservoir may stand and still be charged.</summary>
        public const double ChargedWithinBar = 0.3, ChargedWithinInches = 1.5;

        public static bool Applied(CarFacts car) =>
            !double.IsNaN(car.Cylinder) && car.Cylinder >= (car.Unit == BrakeUnit.InchesHg ? AppliedInches : AppliedBar);

        /// <summary>
        /// An air-braked car's cylinder, gauge bar, where Realistic Brakes runs
        /// it: the API's reading. Where it has none (NaN, whatever the version)
        /// for a tender or slug copying its engine (no compressor, and a cylinder not worked
        /// out from its own valve), the pressure the game copied to it, which
        /// it brakes by: <paramref name="stockAbsolute"/> (tracker #156). Any
        /// other missing reading stays missing.
        /// </summary>
        public static double CopiedCylinder(double api, bool hasCompressor, bool ownValve, double stockAbsolute) =>
            double.IsNaN(api) && !hasCompressor && !ownValve ? stockAbsolute - 1.0 : api;

        public static string Problem(ConsistSummary s, IReadOnlyList<CarFacts> cars)
        {
            if (s.AirStopsAfter >= 0)
            {
                var between = $"between cars {s.AirStopsAfter + 1} and {s.AirStopsAfter + 2}";
                switch (s.AirStop)
                {
                    case AirStop.HosesApart:
                        return $"The air stops {between}: their hoses are not joined";
                    case AirStop.CockClosed:
                        return $"The air stops {between}: an angle cock is closed";
                    default:
                        return $"The air stops {between}: they are not coupled";
                }
            }
            if (s.LeadCockOpen || s.RearCockOpen)
                return $"The {(s.LeadCockOpen ? "lead" : "rear")} end's angle cock is open: the brake pipe vents";
            if (s.Handbrakes > 0)
            {
                var words = new System.Text.StringBuilder();
                var listed = 0;
                for (var i = 0; i < cars.Count && listed < 4; i++)
                {
                    if (!BrakeRules.HandbrakeApplied(cars[i]))
                        continue;
                    words.Append(listed == 0 ? "" : ", ").Append(i + 1);
                    listed++;
                }
                if (s.Handbrakes > listed)
                    words.Append(", …");
                return $"{Count(s.Handbrakes, "hand brake", "hand brakes")} on: car{(s.Handbrakes == 1 ? "" : "s")} {words}";
            }
            if (s.NoAir > 0)
                return $"{Count(s.NoAir, "car has", "cars have")} no brake pipe pressure or vacuum";
            if (s.Unknown > 0)
                return $"{Count(s.Unknown, "brake reading", "brake readings")} unknown";
            if (s.MissingPipes > 0)
                return $"{Count(s.MissingPipes, "pipe reading", "pipe readings")} unknown";
            if (s.CutOut > 0)
                return $"{Count(s.CutOut, "brake", "brakes")} cut out";
            if (s.Charging > 0)
                return $"{Count(s.Charging, "car is", "cars are")} still charging";
            return null;
        }

        private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

        public static bool HandbrakeApplied(CarFacts car) => car.HasHandbrake && car.Handbrake >= HandbrakeOn;

        public static ChargeState Charge(CarFacts car)
        {
            if (double.IsNaN(car.Pipe) || double.IsNaN(car.Reservoir))
                return ChargeState.Unknown;
            var vacuum = car.Unit == BrakeUnit.InchesHg;
            if (car.Pipe < (vacuum ? PipeVacuumInches : PipeAirBar))
                return ChargeState.NoAir;
            return car.Reservoir >= car.Pipe - (vacuum ? ChargedWithinInches : ChargedWithinBar) ? ChargeState.Charged : ChargeState.Charging;
        }
    }

    /// <summary>
    /// The train in order from its lead end. The lead end is the end nearer
    /// the loco the player drives (or the train's first loco): cars are counted
    /// from the engine, as a consist list is. A loco exactly in the middle
    /// leads the way its front faces.
    /// </summary>
    public static class TrainOrder
    {
        /// <summary>
        /// Whether the train reads from its first car in the game's list
        /// (index 0), else from its last. <paramref name="anchor"/> is the
        /// loco's index, or -1 without one (the game's first car leads);
        /// <paramref name="anchorFrontTowardFirst"/>, whether that loco's
        /// front coupler faces index 0.
        /// </summary>
        public static bool FromFirst(int count, int anchor, bool anchorFrontTowardFirst)
        {
            if (count <= 1 || anchor < 0 || anchor >= count)
                return true;
            var before = anchor;
            var after = count - 1 - anchor;
            if (before != after)
                return before < after;
            return anchorFrontTowardFirst;
        }

        /// <summary>The game list's index of the car at <paramref name="position"/> in train order.</summary>
        public static int IndexAt(int count, bool fromFirst, int position) => fromFirst ? position : count - 1 - position;
    }

    /// <summary>The cuts and the train's totals, from its cars in train order.</summary>
    public static class ConsistMath
    {
        /// <summary>
        /// Cars next to each other with the same job are one cut; so are cars
        /// next to each other with no job. Reuses <paramref name="pool"/>'s cuts.
        /// </summary>
        public static void GroupCuts(IReadOnlyList<CarFacts> cars, List<Cut> into, List<Cut> pool)
        {
            foreach (var c in into)
                pool.Add(c);
            into.Clear();
            Cut current = null;
            for (var i = 0; i < cars.Count; i++)
            {
                var car = cars[i];
                if (current == null || !string.Equals(current.JobId, car.JobId, StringComparison.Ordinal))
                {
                    current = Take(pool);
                    current.First = i;
                    current.JobId = car.JobId;
                    current.AllLocos = car.JobId == null;
                    into.Add(current);
                }
                current.Count++;
                current.Mass += car.Mass;
                current.CargoMass += car.CargoMass;
                current.Length += car.Length;
                if (!car.Loco)
                    current.AllLocos = false;
            }
        }

        private static Cut Take(List<Cut> pool)
        {
            Cut cut;
            if (pool.Count > 0)
            {
                cut = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
            }
            else
                cut = new Cut();
            cut.First = cut.Count = 0;
            cut.Mass = cut.CargoMass = cut.Length = 0;
            cut.JobId = cut.Kind = cut.State = cut.To = null;
            cut.SecondsLeft = double.NaN;
            cut.AllLocos = false;
            return cut;
        }

        /// <summary>
        /// The totals and brake counts. <paramref name="joints"/>[i] joins car i
        /// and car i + 1 in train order; <paramref name="leadCockOpen"/> and
        /// <paramref name="rearCockOpen"/>, whether the outer ends' angle cocks
        /// stand open with no hose on them.
        /// </summary>
        public static void Summarize(IReadOnlyList<CarFacts> cars, IReadOnlyList<JointFacts> joints, bool leadCockOpen, bool rearCockOpen, ConsistSummary into)
        {
            into.Clear();
            into.Cars = cars.Count;
            if (cars.Count > 0)
            {
                var rear = cars[cars.Count - 1];
                into.HeadPipe = cars[0].Pipe;
                into.HeadUnit = cars[0].Unit;
                into.RearPipe = rear.Pipe;
                into.RearUnit = rear.Unit;
            }
            for (var i = 0; i < cars.Count; i++)
            {
                var car = cars[i];
                if (car.Loco)
                    into.Locos++;
                into.Mass += car.Mass;
                into.CargoMass += car.CargoMass;
                into.Length += car.Length;
                if (double.IsNaN(car.Pipe))
                    into.MissingPipes++;
                var hand = BrakeRules.HandbrakeApplied(car);
                if (hand)
                    into.Handbrakes++;
                if (car.CutOut == true)
                    into.CutOut++;
                else if (BrakeRules.Applied(car))
                    into.Applied++;
                else if (double.IsNaN(car.Cylinder))
                    into.Unknown++;
                else if (!hand)
                    into.Released++;
                switch (BrakeRules.Charge(car))
                {
                    case ChargeState.Charging:
                        into.Charging++;
                        break;
                    case ChargeState.NoAir:
                        into.NoAir++;
                        break;
                }
            }
            if (joints != null)
            {
                for (var i = 0; i < joints.Count && i < cars.Count - 1; i++)
                {
                    var stop = joints[i].Stop;
                    if (stop == AirStop.None)
                        continue;
                    into.AirStopsAfter = i;
                    into.AirStop = stop;
                    break;
                }
            }
            into.LeadCockOpen = leadCockOpen;
            into.RearCockOpen = rearCockOpen;
        }
    }

    /// <summary>A list shown a page at a time.</summary>
    public static class StatusPages
    {
        /// <summary>The page of a list of <paramref name="items"/> shown <paramref name="perPage"/> at a time, clamped, and how many pages there are.</summary>
        public static int Clamp(int items, int perPage, ref int page)
        {
            var pages = Math.Max(1, (items + Math.Max(1, perPage) - 1) / Math.Max(1, perPage));
            page = Math.Max(0, Math.Min(page, pages - 1));
            return pages;
        }
    }
}
