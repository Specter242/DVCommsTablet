using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Boards;
using CommsTablet.Core.Spot;
using CommsTablet.Core.Tracks;
using CommsTablet.Map;
using DV.Logic.Job;
using DV.Utils;
using UnityEngine;

namespace CommsTablet.Status
{
    /// <summary>A car of the shown train as the SPOT card draws it: how far back from the measured end, and its bogies on the track or not.</summary>
    internal struct SpotCar
    {
        /// <summary>The car in train order.</summary>
        internal int At;
        /// <summary>Its couplers' and bogies' distances back from the measured end, in meters; near is the nearer.</summary>
        internal double Near, Far, NearBogie, FarBogie;
        internal bool NearOn, FarOn;
        /// <summary>Whether the task moves it to the track.</summary>
        internal bool Job;
    }

    /// <summary>A switch near the train as the SPOT card draws it (#202), in the drawing's distances back from the measured end.</summary>
    internal struct SpotSwitch
    {
        internal int Junction;
        /// <summary>Where its points are, and its fouling zone along the leg the train uses: from the points to the clearance point.</summary>
        internal double Points, Lo, Hi;
        /// <summary>How the train stands to it, the way it moves (standing, toward the measured end).</summary>
        internal ClearCall Call;
        /// <summary>The side the switch is lined for ("left", "right", "straight"), or null when unknown.</summary>
        internal string LinedSide;
        /// <summary>Whether it is lined for the leg the train is on or comes to.</summary>
        internal bool LinedForTrain;
        /// <summary>Whether the clearance point came from the legs parting, else the fallback length.</summary>
        internal bool Measured;
    }

    /// <summary>One read of the SPOT tab: the gap to the first car ahead, and the job's track and how the train stands to it.</summary>
    internal sealed class SpotView
    {
        /// <summary>Why nothing could be measured (a derailed train, one off the network), else null.</summary>
        internal string Why;

        // ---- COUPLE ----
        /// <summary>Whether the gap is measured from the train's first end in train order (the loco end), else its last.</summary>
        internal bool CoupleFromFirst;
        /// <summary>The train's speed toward that end, in m/s; negative moving away.</summary>
        internal double Closing;
        /// <summary>To the first car's coupler, in meters; NaN with none within reach.</summary>
        internal double Gap = double.NaN;
        internal TrainCar Target;
        /// <summary>The target car's taken job, or null.</summary>
        internal string TargetJob;
        /// <summary>The target's cars from its coupler outward, the first being the target, as many as fit the drawing.</summary>
        internal readonly List<TrainCar> TargetCut = new List<TrainCar>();
        internal int TargetCutCount;
        /// <summary>A dead end nearer than any car, in meters; NaN otherwise.</summary>
        internal double Buffer = double.NaN;
        /// <summary>The cars drawn behind the measured end: the end car's length, the next's.</summary>
        internal TrainCar EndCar, NextCar;
        /// <summary>ZCouplers' safe coupling speed in m/s, above which it will not latch; NaN without it (#199).</summary>
        internal double Latch = double.NaN;
        /// <summary>Whether ZCouplers needs both couplers open to couple (on, auto-coupling off).</summary>
        internal bool NeedsOpen;
        /// <summary>What ZCouplers' profile calls the coupler: "knuckle" or "coupler".</summary>
        internal string Part;
        /// <summary>With <see cref="NeedsOpen"/>, whether our end's coupler, and the target's facing one, is closed.</summary>
        internal bool OursClosed, TheirsClosed;

        // ---- SPOT ----
        internal AheadGoal Goal;
        /// <summary>Whether the job's marks apply (N of M on, LINED UP): a job's track or the player's pick; else the train's place alone.</summary>
        internal bool Marks;
        /// <summary>The job's or the pick's track when it is not where the train is, so the train's own track is shown instead; else null.</summary>
        internal string Aside;
        /// <summary>Room ahead of the measured end to the track's far end, and from the train's other end back to the track's switch end (negative: still off the track); NaN unless reached.</summary>
        internal double Ahead = double.NaN, Behind = double.NaN;
        /// <summary>Whether the track's end behind the train is a buffer, not a switch.</summary>
        internal bool EntryBuffer;
        /// <summary>Whether the goal's track is ahead of one of the train's ends on the switches as they lie.</summary>
        internal bool Reached;
        internal bool SpotFromFirst;
        internal SpotLine Line;
        /// <summary>The job's cars on the track (both bogies, the game's own test), of those it moves; how many of them are not in this train.</summary>
        internal int On, Total, Elsewhere;
        internal bool Lined;
        /// <summary>How much farther to move toward the measured end, and how much room there is; NaN unless reached.</summary>
        internal double More = double.NaN, Room = double.NaN;
        internal readonly List<SpotCar> Cars = new List<SpotCar>();
        internal double TrainLength;
        /// <summary>How far out of the measured end the line ends, with a waybill's spot; NaN where it runs on.</summary>
        internal double Stop = double.NaN;
        /// <summary>The waybill spots on the track shown, in distances out of the measured end, each with its codes (#298).</summary>
        internal readonly List<(SpotZone Zone, string Code)> Zones = new List<(SpotZone, string)>();

        // ---- SWITCHES (#202) ----
        /// <summary>The switches the train stands on and those within reach of either end, nearest the measured end first.</summary>
        internal readonly List<SpotSwitch> Switches = new List<SpotSwitch>();
        /// <summary>Whether the clearance calls are for moving toward the measured end (the drawing's right, or its left when that is the first end).</summary>
        internal bool ClearTowardSpot;
        /// <summary>Whether the train stands: a switch not fouled is in the clear, a fouled one called the shorter way out.</summary>
        internal bool ClearStanding;
    }

    /// <summary>
    /// Reads the SPOT tab (#193) for the train Train Status shows. COUPLE: from
    /// the end the train moves toward (standing, the end nearer a car), along
    /// the switches as they lie, Track Ahead's way, to the first other car's
    /// coupler. SPOT: the track Track Ahead's goal is (the player's pick, else
    /// the job of the car farthest from the loco), the job's cars on it by the
    /// game's own test (both bogies on, <c>Car.CurrentTrack</c>, the test the
    /// warehouse machine and the job use), and how far the train has still to
    /// go along the path from one of its ends. It only reads.
    /// </summary>
    internal static class SpotReader
    {
        /// <summary>How far ahead a car is looked for: twenty car lengths.</summary>
        internal const double Reach = 20 * CarLengths.Meters;
        /// <summary>How far ahead of an end a job's track is looked for.</summary>
        private const double SpotReach = 1500;
        /// <summary>Under this a train counts as standing, in m/s.</summary>
        private const double Standing = 0.3;
        private const float ReadSeconds = 0.15f;

        private static readonly SpotView view = new SpotView();
        private static readonly List<TrainCar> others = new List<TrainCar>();
        private static readonly Dictionary<int, List<CarSpan>> spans = new Dictionary<int, List<CarSpan>>();
        private static readonly List<List<CarSpan>> spareSpans = new List<List<CarSpan>>();
        private static readonly List<(int Track, double From, double To)> carSpans = new List<(int, double, double)>();
        private static float readAt = float.NegativeInfinity;
        private static TrainView readFor;
        private static int readRevision;

#if !PUBLIC_RELEASE
        internal static SpotView ShownForTest => view;
        internal static void ReadNowForTest() => readAt = float.NegativeInfinity;
#endif

        internal static void Forget()
        {
            readAt = float.NegativeInfinity;
            readFor = null;
            others.Clear();
            Clear(view);
        }

        internal static SpotView Read(TrainView train)
        {
            if (Time.unscaledTime - readAt < ReadSeconds && readFor == train && readRevision == train.Revision)
                return view;
            readAt = Time.unscaledTime;
            readFor = train;
            readRevision = train.Revision;
            Clear(view);
            try
            {
                Fill(train, view);
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.LogException("Train Status: the SPOT tab could not be read", e);
                Clear(view);
                view.Why = "The train's place could not be read";
            }
            return view;
        }

        private static void Clear(SpotView v)
        {
            v.Why = null;
            v.Gap = double.NaN;
            v.Buffer = double.NaN;
            v.Target = null;
            v.TargetJob = null;
            v.TargetCut.Clear();
            v.TargetCutCount = 0;
            v.EndCar = v.NextCar = null;
            v.Latch = double.NaN;
            v.NeedsOpen = false;
            v.Part = null;
            v.OursClosed = v.TheirsClosed = false;
            v.Closing = 0;
            v.Goal = null;
            v.Marks = false;
            v.Aside = null;
            v.Ahead = v.Behind = double.NaN;
            v.EntryBuffer = false;
            v.Reached = false;
            v.On = v.Total = v.Elsewhere = 0;
            v.Lined = false;
            v.More = v.Room = double.NaN;
            v.Cars.Clear();
            v.TrainLength = 0;
            v.Stop = double.NaN;
            v.Zones.Clear();
            v.Switches.Clear();
            v.ClearTowardSpot = true;
            v.ClearStanding = false;
        }

        private static void Fill(TrainView train, SpotView v)
        {
            var network = MapWorld.Network;
            if (network == null)
            {
                v.Why = "The track network is not read yet";
                return;
            }
            var cars = train.Cars;
            var count = cars.Count;
            var first = cars[0];
            var last = cars[count - 1];
            var firstOuterFront = count == 1 || !CoupledTo(first.frontCoupler, cars[1]);
            var lastOuterFront = count > 1 && !CoupledTo(last.frontCoupler, cars[count - 2]);
            if (!TrainSpans.CouplerEnd(network, first, firstOuterFront, out var firstAt, out var firstOut)
                || !TrainSpans.CouplerEnd(network, last, lastOuterFront, out var lastAt, out var lastOut))
            {
                v.Why = first.derailed || last.derailed ? "The train is derailed" : "The train is not on the track network";
                return;
            }
            var towardFirst = first.GetForwardSpeed() * (firstOuterFront ? 1.0 : -1.0);
            foreach (var c in cars)
                v.TrainLength += c.InterCouplerDistance;
            var branch = TrainSpans.SelectedBranch(network);

            Couple(network, train, v, branch, firstAt, firstOut, firstOuterFront, lastAt, lastOut, lastOuterFront, towardFirst);
            Spot(network, train, v, branch, firstAt, firstOut, firstOuterFront, lastAt, lastOut, lastOuterFront, towardFirst);
            Switches(network, train, v, branch, firstAt, firstOut, towardFirst);
        }

        private static bool CoupledTo(Coupler coupler, TrainCar other) =>
            coupler != null && coupler.coupledTo != null && coupler.coupledTo.train == other;

        // ---- COUPLE ----------------------------------------------------------

        private static void Couple(TrackNetwork network, TrainView train, SpotView v, Func<int, int> branch,
            TrackPosition firstAt, TrackDirection firstOut, bool firstOuterFront, TrackPosition lastAt, TrackDirection lastOut, bool lastOuterFront,
            double towardFirst)
        {
            var z = ZCouplersLink.Read();
            v.Latch = z.SafeSpeed;
            v.NeedsOpen = z.On && z.NeedsOpen;
            v.Part = z.On ? ZCouplersLink.Part(z.ProfileId) : null;
            OtherCars(network, train);
            var pathFirst = AheadPath.Aligned(network.Graph, firstAt, firstOut, Reach, branch);
            var pathLast = AheadPath.Aligned(network.Graph, lastAt, lastOut, Reach, branch);
            var hitFirst = Approach.FirstCar(pathFirst, spans, out var gapFirst, out var carFirst) && gapFirst <= Reach;
            var hitLast = Approach.FirstCar(pathLast, spans, out var gapLast, out var carLast) && gapLast <= Reach;
            bool fromFirst;
            if (towardFirst > Standing)
                fromFirst = true;
            else if (towardFirst < -Standing)
                fromFirst = false;
            else if (hitFirst != hitLast)
                fromFirst = hitFirst;
            else if (hitFirst)
                fromFirst = gapFirst <= gapLast;
            else
                fromFirst = DeadEndAt(pathFirst) <= DeadEndAt(pathLast);
            v.CoupleFromFirst = fromFirst;
            v.Closing = fromFirst ? towardFirst : -towardFirst;
            var cars = train.Cars;
            v.EndCar = fromFirst ? cars[0] : cars[cars.Count - 1];
            v.NextCar = cars.Count > 1 ? (fromFirst ? cars[1] : cars[cars.Count - 2]) : null;
            var hit = fromFirst ? hitFirst : hitLast;
            var path = fromFirst ? pathFirst : pathLast;
            var gap = fromFirst ? gapFirst : gapLast;
            var dead = DeadEndAt(path);
            if (!hit || dead < gap)
            {
                if (dead <= Reach)
                    v.Buffer = dead;
                if (!hit)
                    return;
            }
            v.Gap = gap;
            var target = others[fromFirst ? carFirst : carLast];
            v.Target = target;
            var jobs = SingletonBehaviour<JobsManager>.Instance;
            var job = jobs != null && target.logicCar != null ? jobs.GetJobOfCar(target.logicCar, true) : null;
            v.TargetJob = job?.ID;
            TargetCut(target, path, gap, v);
            if (v.NeedsOpen)
            {
                var end = v.EndCar;
                var outerFront = fromFirst ? firstOuterFront : lastOuterFront;
                v.OursClosed = ZCouplersLink.Closed(outerFront ? end.frontCoupler : end.rearCoupler);
                v.TheirsClosed = ZCouplersLink.Closed(NearerCoupler(target, end) ? target.frontCoupler : target.rearCoupler);
            }
        }

        private static double DeadEndAt(AheadPath path) => path.End == AheadEnd.DeadEnd ? path.Length : double.PositiveInfinity;

        /// <summary>The target's cars from the coupler the path meets outward, enough to fill the drawing.</summary>
        private static void TargetCut(TrainCar target, AheadPath path, double gap, SpotView v)
        {
            var set = target.trainset;
            v.TargetCutCount = set != null ? set.cars.Count : 1;
            v.TargetCut.Add(target);
            // The coupler the path meets is the one nearer our end: walk out from the other.
            var facing = NearerCoupler(target, v.EndCar);
            var outer = facing ? target.rearCoupler : target.frontCoupler;
            for (var i = 0; i < 6 && outer != null && outer.coupledTo != null && outer.coupledTo.train != null; i++)
            {
                var next = outer.coupledTo.train;
                v.TargetCut.Add(next);
                outer = outer.coupledTo.isFrontCoupler ? next.rearCoupler : next.frontCoupler;
            }
        }

        /// <summary>Whether the target's front coupler is the nearer to our end car (in the world).</summary>
        private static bool NearerCoupler(TrainCar target, TrainCar ours)
        {
            if (target.frontCoupler == null || target.rearCoupler == null || ours == null)
                return true;
            var at = ours.transform.position;
            return (target.frontCoupler.transform.position - at).sqrMagnitude <= (target.rearCoupler.transform.position - at).sqrMagnitude;
        }

        /// <summary>Every car not of the shown train within reach of it, by track, an index into <see cref="others"/> each.</summary>
        private static void OtherCars(TrackNetwork network, TrainView train)
        {
            foreach (var list in spans.Values)
            {
                list.Clear();
                spareSpans.Add(list);
            }
            spans.Clear();
            others.Clear();
            var spawner = SingletonBehaviour<CarSpawner>.Instance;
            if (spawner == null)
                return;
            var set = train.Cars[0].trainset;
            var a = train.Cars[0].transform.position;
            var b = train.Cars[train.Cars.Count - 1].transform.position;
            var near = (float)(Reach + 40);
            var nearSqr = near * near;
            var all = spawner.AllCars;
            for (var i = 0; i < all.Count; i++)
            {
                var car = all[i];
                if (car == null || car.trainset == set || car.derailed)
                    continue;
                var p = car.transform.position;
                if ((p - a).sqrMagnitude > nearSqr && (p - b).sqrMagnitude > nearSqr)
                    continue;
                carSpans.Clear();
                TrainSpans.SpansOf(network, car, carSpans);
                if (carSpans.Count == 0)
                    continue;
                var index = others.Count;
                others.Add(car);
                foreach (var (track, from, to) in carSpans)
                {
                    if (!spans.TryGetValue(track, out var list))
                    {
                        if (spareSpans.Count > 0)
                        {
                            list = spareSpans[spareSpans.Count - 1];
                            spareSpans.RemoveAt(spareSpans.Count - 1);
                        }
                        else
                            list = new List<CarSpan>();
                        spans[track] = list;
                    }
                    list.Add(new CarSpan(from, to, index));
                }
            }
        }

        // ---- SPOT ------------------------------------------------------------

        private static void Spot(TrackNetwork network, TrainView train, SpotView v, Func<int, int> branch,
            TrackPosition firstAt, TrackDirection firstOut, bool firstOuterFront, TrackPosition lastAt, TrackDirection lastOut, bool lastOuterFront, double towardFirst)
        {
            var cars = train.Cars;
            var pathFirst = AheadPath.Aligned(network.Graph, firstAt, firstOut, SpotReach, branch);
            var pathLast = AheadPath.Aligned(network.Graph, lastAt, lastOut, SpotReach, branch);
            var length = (Func<int, double>)network.Graph.Length;

            AheadGoal chosen = null;
            // The player's own pick on the Switches map is for their train, not one they only stand by.
            if (train.Where != TrainWhere.Nearby)
                chosen = AheadRoute.Destination;
            if (chosen == null)
            {
                var fromFarthest = new List<TrainCar>(cars.Count);
                for (var i = cars.Count - 1; i >= 0; i--)
                    fromFarthest.Add(cars[i]);
                chosen = AheadGoal.ForCars(network, fromFarthest, true);
            }
            AheadGoal goal = null;
            string billed = null;
            var applies = chosen != null && (Under(network, cars, chosen.Track) > 0 || SpotLine.Find(pathFirst, chosen.Track, length, out _) || SpotLine.Find(pathLast, chosen.Track, length, out _));
            // On the Murphy Branch the cars go by waybill, not by job (#298).
            if (!applies && Waybills(network, train, v, pathFirst, pathLast, firstAt, firstOut, firstOuterFront, lastOuterFront, towardFirst, out billed))
                return;
            if (applies)
                goal = chosen;
            else
            {
                if (chosen != null || billed != null)
                    v.Aside = chosen?.Name ?? billed;
                var track = MostUnder(network, cars);
                var why = "The track you are on";
                if (track < 0)
                {
                    track = NamedAhead(network, towardFirst, pathFirst, pathLast);
                    why = "The track ahead";
                }
                if (track >= 0)
                    goal = AheadGoal.ForTrack(network, track, why);
            }
            v.Goal = goal;
            if (goal == null)
            {
                // No track to spot on: the train alone, drawn from the end it moves toward, for its switches (#202).
                v.SpotFromFirst = towardFirst > Standing || (towardFirst >= -Standing && v.CoupleFromFirst);
                PlaceCars(train, v, null, null, firstOuterFront, lastOuterFront);
                return;
            }
            // The job's marks (N of M on, LINED UP) for a job's track or the player's pick; else the train's place alone.
            v.Marks = goal == chosen;
            var rail = network.Tracks[goal.Track];
            var logic = rail != null ? rail.LogicTrack() : null;

            // The cars the task moves: the job's, or, for the player's pick, the whole train.
            var mine = new HashSet<Car>();
            foreach (var c in cars)
                if (c.logicCar != null)
                    mine.Add(c.logicCar);
            if (goal.Cars != null)
            {
                foreach (var car in goal.Cars)
                {
                    v.Total++;
                    if (!mine.Contains(car))
                        v.Elsewhere++;
                    if (car.CurrentTrack == logic && logic != null)
                        v.On++;
                }
            }
            else
            {
                foreach (var c in cars)
                {
                    v.Total++;
                    if (c.logicCar != null && c.logicCar.CurrentTrack == logic && logic != null)
                        v.On++;
                }
            }
            v.Lined = v.Marks && v.Total > 0 && v.On == v.Total;

            var onFirst = SpotLine.Find(pathFirst, goal.Track, length, out var lineFirst);
            var onLast = SpotLine.Find(pathLast, goal.Track, length, out var lineLast);
            bool fromFirst;
            if (onFirst && onLast)
            {
                // Both ends see it (the train stands on it, or across it): the way it moves, else toward a buffer, else the loco end.
                if (towardFirst > Standing)
                    fromFirst = true;
                else if (towardFirst < -Standing)
                    fromFirst = false;
                else
                    fromFirst = lineFirst.Buffer || !lineLast.Buffer;
            }
            else
                fromFirst = onFirst;
            v.Reached = onFirst || onLast;
            v.Line = fromFirst ? lineFirst : lineLast;
            var inward = Inward(network, train, firstAt, firstOut, SpotReach);
            if (!v.Reached && v.Marks)
            {
                // Both ends are past it, the job's cars on it or near: measured from the end the train moves toward.
                var trainLength = 0.0;
                foreach (var c in cars)
                    trainLength += c.InterCouplerDistance;
                fromFirst = towardFirst > Standing || (towardFirst >= -Standing && v.CoupleFromFirst);
                v.Reached = SpotLine.Within(inward, goal.Track, trainLength, fromFirst, out v.Line);
            }
            v.SpotFromFirst = fromFirst;

            // Each car back from the measured end, and its bogies on the track or not.
            var back = PlaceCars(train, v, goal, logic, firstOuterFront, lastOuterFront);
            var farthest = double.NegativeInfinity;
            var nearest = double.PositiveInfinity;
            foreach (var sc in v.Cars)
            {
                if (!sc.Job)
                    continue;
                farthest = Math.Max(farthest, sc.FarBogie);
                nearest = Math.Min(nearest, sc.NearBogie);
            }
            if (v.Reached && !double.IsInfinity(farthest))
            {
                v.More = v.Line.More(farthest);
                v.Room = v.Line.Room(nearest);
            }
            if (v.Reached)
            {
                v.Ahead = v.Line.Exit;
                v.Behind = -back - v.Line.Entry;
                // Behind the train, the track's switch, or a buffer when the measured end stands on it facing its open end.
                var path = fromFirst ? pathFirst : pathLast;
                var leg0 = path.Legs[0];
                if (leg0.Track == goal.Track)
                {
                    var entryEnd = leg0.RunsForward ? TrackEnd.Start : TrackEnd.End;
                    v.EntryBuffer = network.Graph.Links(goal.Track, entryEnd).Length == 0;
                }
            }
            MarkZones(network, v, goal.Track, pathFirst, inward);
        }

        // ---- Waybills (#298) ---------------------------------------------------

        private static TrackNetwork namesOf;
        private static readonly Dictionary<string, int> trackByName = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>The network's track of that name, as MurphyOps names them; -1 if none.</summary>
        private static int TrackNamed(TrackNetwork network, string name)
        {
            if (namesOf != network)
            {
                namesOf = network;
                trackByName.Clear();
                for (var t = 0; t < network.Tracks.Length; t++)
                    if (network.Tracks[t] != null)
                        trackByName[network.Tracks[t].name] = t;
            }
            return name != null && trackByName.TryGetValue(name, out var index) ? index : -1;
        }

        /// <summary>From the train's first end back along it, on the tracks it stands on, and on past its last end.</summary>
        private static AheadPath Inward(TrackNetwork network, TrainView train, TrackPosition firstAt, TrackDirection firstOut, double beyond)
        {
            ReadUnder(network, train);
            var length = 0.0;
            foreach (var c in train.Cars)
                length += c.InterCouplerDistance;
            return AheadPath.Aligned(network.Graph, firstAt, firstOut.Reverse(), length + beyond, Along(network));
        }

        private static List<SpotStretch> Stretches(TrackNetwork network, LineTrack track, List<SpotStretch> into)
        {
            var index = TrackNamed(network, track.Track);
            if (index >= 0)
                foreach (var (from, to) in track.Spots)
                    into.Add(new SpotStretch(index, from, to));
            return into;
        }

        /// <summary>
        /// The spot the train's waybill cars are billed to, where one is under
        /// the train or ahead of one of its ends on the switches as they lie:
        /// the one with the most cars on it, else the nearest. Fills the view
        /// and returns true; otherwise false, with the destination of the car
        /// farthest from the loco that is billed anywhere, if any. A car is on
        /// its spot as MurphyOps judges it: either bogie within a stretch.
        /// </summary>
        private static bool Waybills(TrackNetwork network, TrainView train, SpotView v, AheadPath pathFirst, AheadPath pathLast,
            TrackPosition firstAt, TrackDirection firstOut, bool firstOuterFront, bool lastOuterFront, double towardFirst, out string billed)
        {
            billed = null;
            if (!MurphyOpsLink.TryEngine(out _, out _, out _))
                return false;
            var line = LineReader.Read(out _);
            if (line == null)
                return false;
            var byGuid = new Dictionary<string, LineCar>(StringComparer.Ordinal);
            foreach (var c in line.Cars)
                if (c.Guid != null && c.DestId != null && (c.State == "Open" || c.State == "Servicing"))
                    byGuid[c.Guid] = c;
            // The train's cars by destination, the car farthest from the loco first.
            var order = new List<string>();
            var carsFor = new Dictionary<string, List<TrainCar>>(StringComparer.Ordinal);
            for (var i = train.Cars.Count - 1; i >= 0; i--)
            {
                var car = train.Cars[i];
                if (car == null || string.IsNullOrEmpty(car.CarGUID) || !byGuid.TryGetValue(car.CarGUID, out var bill))
                    continue;
                billed = billed ?? bill.DestCode;
                if (!carsFor.TryGetValue(bill.DestId, out var list))
                {
                    carsFor[bill.DestId] = list = new List<TrainCar>();
                    order.Add(bill.DestId);
                }
                list.Add(car);
            }
            if (order.Count == 0)
                return false;

            var inward = Inward(network, train, firstAt, firstOut, SpotReach);
            string best = null;
            var bestZone = default(SpotZone);
            List<SpotStretch> bestSpots = null;
            var bestOn = 0;
            var bestAway = double.PositiveInfinity;
            foreach (var dest in order)
            {
                var spots = new List<SpotStretch>();
                foreach (var t in line.Tracks)
                    if (t.DestId == dest)
                        Stretches(network, t, spots);
                var zones = WaybillSpot.Zones(pathFirst, inward, spots);
                if (zones.Count == 0)
                    continue;
                var on = 0;
                foreach (var car in carsFor[dest])
                    if (OnSpot(network, car, spots))
                        on++;
                // Of its zones, the nearest, on the way the train moves before one behind it.
                foreach (var zone in zones)
                {
                    var away = zone.Away(v.TrainLength);
                    if (away > 0 && (towardFirst > Standing && zone.Lo <= 0 || towardFirst < -Standing && zone.Lo > 0))
                        away += SpotReach;
                    if (best != null && (on < bestOn || on == bestOn && away >= bestAway))
                        continue;
                    best = dest;
                    bestZone = zone;
                    bestSpots = spots;
                    bestOn = on;
                    bestAway = away;
                }
            }
            if (best == null)
                return false;

            var cars = carsFor[best];
            var track = -1;
            foreach (var t in line.Tracks)
                if (t.DestId == best && (track < 0 || Under(network, train.Cars, TrackNamed(network, t.Track)) > 0))
                    track = TrackNamed(network, t.Track);
            LineTrack named = null;
            foreach (var t in line.Tracks)
                if (t.DestId == best)
                    named = named ?? t;
            var goal = new AheadGoal { Track = track, Name = named.Code, Why = named.Name, Waybill = true, Cars = new List<Car>() };
            foreach (var car in cars)
                if (car.logicCar != null)
                    goal.Cars.Add(car.logicCar);
            v.Goal = goal;
            v.Marks = true;
            v.Reached = true;
            v.Total = cars.Count;
            v.On = bestOn;
            v.Lined = v.On == v.Total;

            // Measured from the end that meets it: the way the train moves, else the way its cars have still to go.
            if (bestZone.Lo > 0)
                v.SpotFromFirst = true;
            else if (bestZone.Hi < -v.TrainLength)
                v.SpotFromFirst = false;
            else if (Math.Abs(towardFirst) > Standing)
                v.SpotFromFirst = towardFirst > 0;
            else
            {
                v.SpotFromFirst = true;
                PlaceCars(train, v, goal, null, firstOuterFront, lastOuterFront);
                v.SpotFromFirst = WaybillSpot.Moves(bestZone, double.NaN, JobBogies(v)).More > 0;
                v.Cars.Clear();
            }
            var path = v.SpotFromFirst ? pathFirst : pathLast;
            v.Stop = path.End == AheadEnd.DeadEnd ? path.Length : double.NaN;
            var zoneHere = v.SpotFromFirst ? bestZone : bestZone.FromLast(v.TrainLength);
            v.Line = new SpotLine(zoneHere.Lo, zoneHere.Hi, false);
            PlaceCars(train, v, goal, null, firstOuterFront, lastOuterFront);
            for (var i = 0; i < v.Cars.Count; i++)
            {
                // Green once the car is on its spot: one bogie is enough.
                var sc = v.Cars[i];
                sc.NearOn = sc.FarOn = sc.Job && OnSpot(network, train.Cars[sc.At], bestSpots);
                v.Cars[i] = sc;
            }
            (v.More, v.Room) = WaybillSpot.Moves(zoneHere, v.Stop, JobBogies(v));
            return true;
        }

        private static List<(double, double)> JobBogies(SpotView v)
        {
            var bogies = new List<(double, double)>();
            foreach (var sc in v.Cars)
                if (sc.Job)
                    bogies.Add((sc.NearBogie, sc.FarBogie));
            return bogies;
        }

        /// <summary>MurphyOps' own test, but for its standing still: either bogie within one of the stretches.</summary>
        private static bool OnSpot(TrackNetwork network, TrainCar car, List<SpotStretch> spots)
        {
            if (car == null || car.derailed || car.Bogies == null)
                return false;
            foreach (var bogie in car.Bogies)
            {
                if (bogie == null || bogie.track == null || bogie.traveller == null || !network.TryGetTrack(bogie.track, out var track))
                    continue;
                foreach (var s in spots)
                    if (s.Track == track && bogie.traveller.Span >= s.From && bogie.traveller.Span <= s.To)
                        return true;
            }
            return false;
        }

        /// <summary>The waybill spots on the track shown, marked on the drawing; none off the Murphy Branch.</summary>
        private static void MarkZones(TrackNetwork network, SpotView v, int track, AheadPath outward, AheadPath inward)
        {
            if (LineReader.CodesOn(network.Tracks[track].name) == null)
                return;
            foreach (var t in LineReader.Read(out _).Tracks)
            {
                if (t.Track != network.Tracks[track].name)
                    continue;
                foreach (var found in WaybillSpot.Zones(outward, inward, Stretches(network, t, new List<SpotStretch>())))
                {
                    var zone = v.SpotFromFirst ? found : found.FromLast(v.TrainLength);
                    // Two loads spotted at one place share its mark.
                    var same = v.Zones.FindIndex(z => Math.Abs(z.Zone.Lo - zone.Lo) < 1 && Math.Abs(z.Zone.Hi - zone.Hi) < 1);
                    if (same >= 0)
                        v.Zones[same] = (v.Zones[same].Zone, v.Zones[same].Code + " · " + t.Code);
                    else
                        v.Zones.Add((zone, t.Code));
                }
            }
        }

        /// <summary>
        /// Each car back from the measured end (<see cref="SpotView.SpotFromFirst"/>),
        /// its bogies on the goal's track or not; with no goal, none is the job's.
        /// The train's length.
        /// </summary>
        private static double PlaceCars(TrainView train, SpotView v, AheadGoal goal, Track logic, bool firstOuterFront, bool lastOuterFront)
        {
            var cars = train.Cars;
            var fromFirst = v.SpotFromFirst;
            var back = 0.0;
            TrainCar previous = null;
            for (var k = 0; k < cars.Count; k++)
            {
                var at = fromFirst ? k : cars.Count - 1 - k;
                var car = cars[at];
                var frontFaces = previous == null ? (fromFirst ? firstOuterFront : lastOuterFront) : CoupledTo(car.frontCoupler, previous);
                var len = (double)car.InterCouplerDistance;
                var (front, rear) = TrainSpans.Overhangs(car);
                var lc = car.logicCar;
                var frontOn = lc != null && logic != null && lc.FrontBogieTrack == logic;
                var rearOn = lc != null && logic != null && lc.RearBogieTrack == logic;
                var job = goal != null && (!v.Marks || goal.Cars == null || (lc != null && goal.Cars.Contains(lc)));
                v.Cars.Add(new SpotCar
                {
                    At = at,
                    Near = back,
                    Far = back + len,
                    NearBogie = back + (frontFaces ? front : rear),
                    FarBogie = back + len - (frontFaces ? rear : front),
                    NearOn = frontFaces ? frontOn : rearOn,
                    FarOn = frontFaces ? rearOn : frontOn,
                    Job = job,
                });
                back += len;
                previous = car;
            }
            return back;
        }

        // ---- SWITCHES (#202) ------------------------------------------------------

        /// <summary>How far beyond either end of the train switches are shown.</summary>
        internal const double SwitchReach = 6 * CarLengths.Meters;

        private static readonly HashSet<int> under = new HashSet<int>();
        private static readonly HashSet<int> seenJunctions = new HashSet<int>();

        /// <summary>
        /// The switches the train stands on, and those within reach of its ends:
        /// along the way out of its first end, and from that end in along the
        /// train and on past its last, taking at each switch the leg the train
        /// stands on. Each with its fouling zone (the points to the clearance
        /// point on that leg) and how the train stands to it.
        /// </summary>
        private static void Switches(TrackNetwork network, TrainView train, SpotView v, Func<int, int> selected,
            TrackPosition firstAt, TrackDirection firstOut, double towardFirst)
        {
            var graph = network.Graph;
            var length = v.TrainLength;
            ReadUnder(network, train);
            var outward = AheadPath.Aligned(graph, firstAt, firstOut, SwitchReach, selected);
            var inward = AheadPath.Aligned(graph, firstAt, firstOut.Reverse(), length + SwitchReach, Along(network));

            // The way the calls are made: as it moves, standing toward the measured end; in first-end terms.
            bool towardFirstEnd;
            if (towardFirst > Standing)
                towardFirstEnd = true;
            else if (towardFirst < -Standing)
                towardFirstEnd = false;
            else
                towardFirstEnd = v.SpotFromFirst;
            v.ClearTowardSpot = towardFirstEnd == v.SpotFromFirst;
            v.ClearStanding = Math.Abs(towardFirst) <= Standing;

            seenJunctions.Clear();
            Add(network, v, inward, false, length);
            Add(network, v, outward, true, length);
            v.Switches.Sort((a, b) => Math.Abs(a.Points).CompareTo(Math.Abs(b.Points)));
        }

        /// <summary>The tracks the train stands on, into <see cref="under"/>.</summary>
        private static void ReadUnder(TrackNetwork network, TrainView train)
        {
            under.Clear();
            foreach (var car in train.Cars)
            {
                if (car == null || car.Bogies == null)
                    continue;
                foreach (var bogie in car.Bogies)
                    if (bogie != null && bogie.track != null && network.TryGetTrack(bogie.track, out var t))
                        under.Add(t);
            }
        }

        /// <summary>Along the train, the leg it stands on (<see cref="ReadUnder"/>); elsewhere, the switch as it lies.</summary>
        private static Func<int, int> Along(TrackNetwork network)
        {
            var graph = network.Graph;
            var selected = TrainSpans.SelectedBranch(network);
            return j =>
            {
                var info = graph.Junction(j);
                for (var b = 0; b < info.Branches.Length; b++)
                    if (under.Contains(info.Branches[b].Track))
                        return b;
                return selected(j);
            };
        }

        /// <summary>Each switch along a path from the first end, forward (out of the train) or back (into it), in the drawing's distances.</summary>
        private static void Add(TrackNetwork network, SpotView v, AheadPath path, bool forward, double length)
        {
            foreach (var sw in path.Switches)
            {
                if (!seenJunctions.Add(sw.Junction))
                    continue;
                var info = SwitchGeometry.Of(network, sw.Junction);
                var leg = sw.Branch >= 0 && sw.Branch < info.Fouling.Length ? sw.Branch : 0;
                var facing = sw.Meeting == SwitchMeeting.Facing;
                // In first-end terms: out of the train positive, the train on [-length, 0].
                var (lo, hi) = SwitchClearance.Zone(sw.Distance, facing, info.Fouling[leg], forward);
                var points = forward ? sw.Distance : -sw.Distance;
                if (hi < -length - SwitchReach || lo > SwitchReach)
                    continue;
                // To the drawing's: back from the measured end.
                if (!v.SpotFromFirst)
                {
                    (lo, hi) = (-length - hi, -length - lo);
                    points = -length - points;
                }
                var game = sw.Junction < network.Junctions.Length ? network.Junctions[sw.Junction] : null;
                var lined = game != null ? game.selectedBranch : -1;
                v.Switches.Add(new SpotSwitch
                {
                    Junction = sw.Junction,
                    Points = points,
                    Lo = lo,
                    Hi = hi,
                    Call = v.ClearStanding ? SwitchClearance.CallStanding(lo, hi, length) : SwitchClearance.Call(lo, hi, length, v.ClearTowardSpot),
                    LinedSide = lined >= 0 && lined < info.Sides.Length ? info.Sides[lined] : null,
                    LinedForTrain = lined == sw.Branch,
                    Measured = info.Measured[leg],
                });
            }
        }

        /// <summary>How many of the train's bogies stand on the track.</summary>
        private static int Under(TrackNetwork network, List<TrainCar> cars, int track)
        {
            var n = 0;
            foreach (var car in cars)
            {
                if (car == null || car.Bogies == null)
                    continue;
                foreach (var bogie in car.Bogies)
                    if (bogie != null && bogie.track != null && network.TryGetTrack(bogie.track, out var t) && t == track)
                        n++;
            }
            return n;
        }

        /// <summary>The named track holding most of the train's bogies, or -1 when it stands on none.</summary>
        private static int MostUnder(TrackNetwork network, List<TrainCar> cars)
        {
            var counts = new Dictionary<int, int>();
            foreach (var car in cars)
            {
                if (car == null || car.Bogies == null)
                    continue;
                foreach (var bogie in car.Bogies)
                {
                    var t = -1;
                    if (bogie == null || bogie.track == null || !network.TryGetTrack(bogie.track, out t) || !AheadGoal.IsNamed(network, t))
                        continue;
                    counts.TryGetValue(t, out var n);
                    counts[t] = n + 1;
                }
            }
            var best = -1;
            var most = 0;
            foreach (var pair in counts)
            {
                if (pair.Value > most)
                {
                    most = pair.Value;
                    best = pair.Key;
                }
            }
            return best;
        }

        /// <summary>The first named track within reach ahead of the end the train moves toward; standing, the nearer of the two ends'.</summary>
        private static int NamedAhead(TrackNetwork network, double towardFirst, AheadPath pathFirst, AheadPath pathLast)
        {
            var first = FirstNamed(network, pathFirst, out var atFirst);
            var last = FirstNamed(network, pathLast, out var atLast);
            if (towardFirst > Standing)
                return first;
            if (towardFirst < -Standing)
                return last;
            return atFirst <= atLast ? first : last;
        }

        private static int FirstNamed(TrackNetwork network, AheadPath path, out double at)
        {
            foreach (var leg in path.Legs)
            {
                if (leg.Start > Reach)
                    break;
                if (AheadGoal.IsNamed(network, leg.Track))
                {
                    at = leg.Start;
                    return leg.Track;
                }
            }
            at = double.PositiveInfinity;
            return -1;
        }
    }
}
