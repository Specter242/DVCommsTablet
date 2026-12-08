using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;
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
            if (Time.unscaledTime - readAt < ReadSeconds && readFor == train)
                return view;
            readAt = Time.unscaledTime;
            readFor = train;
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

            Couple(network, train, v, branch, firstAt, firstOut, lastAt, lastOut, towardFirst);
            Spot(network, train, v, branch, firstAt, firstOut, firstOuterFront, lastAt, lastOut, lastOuterFront, towardFirst);
        }

        private static bool CoupledTo(Coupler coupler, TrainCar other) =>
            coupler != null && coupler.coupledTo != null && coupler.coupledTo.train == other;

        // ---- COUPLE ----------------------------------------------------------

        private static void Couple(TrackNetwork network, TrainView train, SpotView v, Func<int, int> branch,
            TrackPosition firstAt, TrackDirection firstOut, TrackPosition lastAt, TrackDirection lastOut, double towardFirst)
        {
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
            if (chosen != null && (Under(network, cars, chosen.Track) > 0 || SpotLine.Find(pathFirst, chosen.Track, length, out _) || SpotLine.Find(pathLast, chosen.Track, length, out _)))
                goal = chosen;
            else
            {
                if (chosen != null)
                    v.Aside = chosen.Name;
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
                return;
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
            v.SpotFromFirst = fromFirst;
            v.Line = fromFirst ? lineFirst : lineLast;

            // Each car back from the measured end, and its bogies on the track or not.
            var back = 0.0;
            var farthest = double.NegativeInfinity;
            var nearest = double.PositiveInfinity;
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
                var job = !v.Marks || goal.Cars == null || (lc != null && goal.Cars.Contains(lc));
                var sc = new SpotCar
                {
                    At = at,
                    Near = back,
                    Far = back + len,
                    NearBogie = back + (frontFaces ? front : rear),
                    FarBogie = back + len - (frontFaces ? rear : front),
                    NearOn = frontFaces ? frontOn : rearOn,
                    FarOn = frontFaces ? rearOn : frontOn,
                    Job = job,
                };
                v.Cars.Add(sc);
                if (job)
                {
                    farthest = Math.Max(farthest, sc.FarBogie);
                    nearest = Math.Min(nearest, sc.NearBogie);
                }
                back += len;
                previous = car;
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
