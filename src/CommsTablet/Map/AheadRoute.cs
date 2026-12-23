using System;
using System.Collections.Generic;
using CommsTablet.Core.Ahead;
using CommsTablet.Core.Routing;
using CommsTablet.Core.Tracks;
using UnityEngine;

namespace CommsTablet.Map
{
    /// <summary>
    /// Keeps a route for the train and its goal. Searches run in the
    /// background from a copy of the switches and standing cars; meanwhile the
    /// last route stays up, for as long as the train is on it. The route is
    /// searched again when the goal changes, when the train leaves it, when
    /// the train has stopped to reverse or sets off the other way, and when
    /// cars come to stand on it (#487).
    /// </summary>
    internal static class AheadRoute
    {
        /// <summary>How far off its route the train's leading end may stand, in meters.</summary>
        private const double OnRoute = 5;

        /// <summary>How near a reversal's place counts as there, in meters.</summary>
        private const double AtReversal = 25;

        /// <summary>The speed under which a train has stopped, in m/s.</summary>
        private const double Stopped = RouteLead.Stopped;

        /// <summary>The least time between searches for one goal, in seconds.</summary>
        private const float SearchGap = 3;

        /// <summary>How far in past the whole train a destination's stop lies, in meters.</summary>
        private const double ArrivalMargin = 5;

        private const float MovingCar = 1;

        private static AheadGoal goal;
        private static AheadGoal destination;
        private static Route route;

        /// <summary>Whether the route in hand runs through standing cars, there being no clear way.</summary>
        internal static bool ThroughCars { get; private set; }
        private static RouteSearch search;
        private static ConsistEnd? searchLeader;
        private static float nextSearch;
        private static Dictionary<int, List<(double Low, double High)>> traffic;
        private static List<MovingSpan> moving = new List<MovingSpan>();
        private static float trafficAt;
        private static TrainCar trafficFront, trafficRear;
        private static int trafficCount;
        private static TrainCar routedFront, routedRear;
        private static int routedCount;
        // The standing cars the route in hand, and the search now running, were found with (#487).
        private static Dictionary<int, List<(double Low, double High)>> routeTraffic, searchTraffic;
        private static bool searchRound;
        private const float RoundSeconds = 8;
        private static bool warned;

        /// <summary>The tracks the player keeps routes off (#500).</summary>
        private static readonly AvoidedTracks avoided = new AvoidedTracks();
        // What was avoided when the search now running, or the last one, set out.
        private static int avoidedSearched;

        internal static AvoidedTracks Avoided => avoided;

        /// <summary>Keeps routes off a track, or lets them take it again; the route in hand is looked for anew.</summary>
        internal static void Avoid(int track, string name, bool avoid)
        {
            if (avoid)
                avoided.Add(track, name);
            else
                avoided.Remove(track);
            AheadMemory.KeepAvoided(avoided);
            CancelSearch();
            nextSearch = 0;
            Revision++;
        }
        private static bool lastStale = true;

        /// <summary>Monotonic revision bumped whenever the route, note, or destination state changes.</summary>
        internal static int Revision { get; private set; }

        /// <summary>Whether a valid route is held with no search running and the last follow did not need a new search.</summary>
        internal static bool Stable => route != null && search == null && !lastStale;

        /// <summary>A destination the player set: it comes before any job, until the train is there or the player clears it.</summary>
        internal static AheadGoal Destination
        {
            get => destination;
            set
            {
                if (ReferenceEquals(destination, value))
                    return;
                var wasActive = destination != null && destination.SameAs(goal);
                destination = value;
                AheadMemory.KeepDestination(value);
                if (goal != null && !goal.SameAs(destination))
                {
                    CancelSearch();
                    if (wasActive && destination == null)
                        nextSearch = 0;
                }
            }
        }

        /// <summary>Until when to say that the route now goes round cars that came to stand on the last one.</summary>
        internal static float WentRoundUntil { get; private set; }

        /// <summary>Whether cars stand on the rest of this route that were not there when it was found: it is worth another search.</summary>
        internal static bool CarsCameOnto(AheadPath path, TrackNetwork network, AheadTrain train) =>
            routeTraffic != null && RouteSpace.NewCars(path, path.RouteStart, Traffic(network, train), routeTraffic);

        /// <summary>Why there is no route to show, or null.</summary>
        internal static string Note { get; private set; }

        // A search retains its original immutable snapshot. Refresh the displayed
        // distances even when the train and every switch have stayed still.
        internal static Dictionary<int, List<(double Low, double High)>> Traffic(TrackNetwork network, AheadTrain train)
        {
            if (traffic == null || Time.unscaledTime - trafficAt >= 2f || trafficCount != train.Cars
                || trafficFront != train.LocoFrontEnd.Car || trafficRear != train.LocoRearEnd.Car)
            {
                traffic = StandingCars(network, train);
                moving = MovingCars(network, train);
                trafficAt = Time.unscaledTime;
                trafficFront = train.LocoFrontEnd.Car;
                trafficRear = train.LocoRearEnd.Car;
                trafficCount = train.Cars;
            }
            return traffic;
        }

        /// <summary>The cars that move, read with the standing ones (#501).</summary>
        internal static IReadOnlyList<MovingSpan> Moving(TrackNetwork network, AheadTrain train)
        {
            Traffic(network, train);
            return moving;
        }

        internal static void Forget()
        {
            moving = new List<MovingSpan>();
            CancelSearch();
            goal = null;
            destination = null;
            route = null;
            searchLeader = null;
            nextSearch = 0;
            traffic = routeTraffic = searchTraffic = null;
            searchRound = false;
            WentRoundUntil = 0;
            trafficFront = trafficRear = routedFront = routedRear = null;
            lastStale = true;
            Note = null;
            avoided.Clear();
            avoidedSearched = avoided.Revision;
            Revision++;
        }

        private static void CancelSearch()
        {
            if (search == null)
                return;
            search.Cancel();
            search = null;
        }

        /// <summary>The goal for this train now, or null: the aligned tracks are all there is to show.</summary>
        internal static AheadGoal GoalFor(TrackNetwork network, AheadTrain train)
        {
            // Coupled to the cars it went to fetch, the train is done there: their job says where next.
            if (Destination != null && Destination.Fetched(train.CarsFromFarthest))
                Destination = null;
            return Destination ?? AheadGoal.ForCars(network, train.CarsFromFarthest);
        }

        /// <summary>The way to the goal from where the train stands, or null with <see cref="Note"/> saying why.</summary>
        internal static AheadPath Follow(TrackNetwork network, AheadTrain train, AheadGoal wanted)
        {
            if (!wanted.SameAs(goal) || routedFront != train.LocoFrontEnd.Car || routedRear != train.LocoRearEnd.Car
                || routedCount != train.Cars)
            {
                CancelSearch();
                goal = wanted;
                route = null;
                searchLeader = null;
                nextSearch = 0;
                routedFront = train.LocoFrontEnd.Car;
                routedRear = train.LocoRearEnd.Car;
                routedCount = train.Cars;
                lastStale = true;
                WentRoundUntil = 0;
                Note = "Finding the route to " + wanted.Name;
                Revision++;
            }
            TakeResult();

            var selected = network.Junctions;
            AheadPath path = null;
            ConsistEnd? leadNext = null;
            var round = false;
            var stale = route == null || avoidedSearched != avoided.Revision;
            if (route != null)
            {
                var leg = route.Legs[0];
                var leader = EndOf(train, leg.Leader);
                var towardLeader = SpeedToward(train, leg.Leader);
                if (!RouteLead.Shown(leg.Leader, train.SpeedTowardLocoFront))
                {
                    // Led by the end the train runs away from: not the way it goes, however near that end stands.
                    leadNext = RouteLead.ForSearch(train.SpeedTowardLocoFront);
                    stale = true;
                }
                else if (leg.TryLocate(leader.At, 0, OnRoute, out var along, out var piece)
                    && (leg.Pieces[piece].Length < 1e-6 || leg.Pieces[piece].Direction == leader.Outward))
                {
                    var tail = EndOf(train, leg.Leader.Other());
                    // The route ends at the stop it was searched for (GoalIntoTrack), which is not always on
                    // the goal's track: backing onto it, the leader runs on past.
                    path = AheadPath.Routed(network.Graph, tail.At, tail.Outward.Reverse(), train.Length, route, along, null, j => selected[j].selectedBranch);
                    if (ReferenceEquals(wanted, Destination) && route.Legs.Count == 1 && path.Length - path.RouteStart < AtReversal && Math.Abs(towardLeader) < Stopped)
                    {
                        Destination = null;
                        Revision++;
                    }
                    var atReversal = leg.EndsInReversal && leg.Length - along < AtReversal && Math.Abs(towardLeader) < Stopped;
                    if (atReversal)
                    {
                        leadNext = leg.Leader.Other();
                        stale = true;
                    }
                    else if (CarsCameOnto(path, network, train))
                        stale = round = true;
                }
                else
                    stale = true;
            }
            // A moving train's route is led by the end it moves toward; a standing one may set off either way.
            if (stale && !leadNext.HasValue)
                leadNext = RouteLead.ForSearch(train.SpeedTowardLocoFront);
            lastStale = stale;
            if (stale && search == null && Time.realtimeSinceStartup >= nextSearch)
                Start(network, train, wanted, leadNext, round);
            return path;
        }

        private static void TakeResult()
        {
            if (search == null || !search.Done)
                return;
            var done = search;
            search = null;
            if (done.Cancelled || done.Failure == RouteFailure.Cancelled)
                return;
            if (done.Error != null)
            {
                if (!warned)
                    Main.Mod?.Logger.LogException("Track Ahead: a route search failed", done.Error);
                warned = true;
            }
            // Whatever it found, it knew of these cars: only others call for another search.
            routeTraffic = searchTraffic;
            if (done.Route != null)
            {
                route = done.Route;
                ThroughCars = done.ThroughCars;
                if (searchRound && !done.ThroughCars)
                    WentRoundUntil = Time.unscaledTime + RoundSeconds;
                Note = null;
                Revision++;
                return;
            }
            // With the leading end asked for and no way from it, the route in hand stands.
            if (searchLeader.HasValue && route != null)
                return;
            route = null;
            var there = done.Failure == RouteFailure.GoalUnderTrain;
            if (there && goal.SameAs(Destination))
                Destination = null;
            Note = there ? "The train is on " + goal.Name : "No way found to " + goal.Name;
            Revision++;
        }

        private static void Start(TrackNetwork network, AheadTrain train, AheadGoal wanted, ConsistEnd? leader, bool round)
        {
            CancelSearch();
            searchRound = round;
            nextSearch = Time.realtimeSinceStartup + SearchGap;
            searchLeader = leader;
            var request = RequestFor(network, train, wanted, leader);
            searchTraffic = traffic;
            avoidedSearched = avoided.Revision;
            search = new RouteSearch(network.Graph, request);
        }

        /// <summary>What to search for, with copies of what the search must not read from the game itself. Main thread.</summary>
        internal static RouteRequest RequestFor(TrackNetwork network, AheadTrain train, AheadGoal wanted, ConsistEnd? leader)
        {
            var junctions = network.Junctions;
            var lie = new int[junctions.Length];
            for (var i = 0; i < lie.Length; i++)
                lie[i] = junctions[i].selectedBranch;
            var standing = Traffic(network, train);
            var front = train.LocoFrontEnd;
            var rear = train.LocoRearEnd;
            ConsistEnd? shoving = null;
            if (front.Car.IsLoco != rear.Car.IsLoco)
                shoving = front.Car.IsLoco ? ConsistEnd.B : ConsistEnd.A;
            return new RouteRequest
            {
                EndA = front.At,
                OutwardA = front.Outward,
                EndB = rear.At,
                OutwardB = rear.Outward,
                TrainLength = train.Length,
                Goal = new TrackPosition(wanted.Track, wanted.Offset ?? network.Graph.Length(wanted.Track) / 2),
                GoalIntoTrack = wanted.Offset.HasValue ? (double?)null : train.Length + ArrivalMargin,
                FirstLeader = leader,
                // Cars to fetch are run up to, not backed onto from beyond.
                GoalCarSpan = wanted.CarsSpan,
                AllowBackOnto = !wanted.CarsSpan.HasValue,
                ShovingEnd = shoving,
                TrackPenalty = avoided.Penalty(),
                SwitchLie = j => lie[j],
                Blocked = (track, from, to) => IsBlocked(standing, track, from, to),
            };
        }

        // Every car at a stand that is not this train's, by track.
        private static Dictionary<int, List<(double Low, double High)>> StandingCars(TrackNetwork network, AheadTrain train)
        {
            var own = new HashSet<TrainCar>(train.CarsFromFarthest);
            var result = new Dictionary<int, List<(double, double)>>();
            var spans = new List<(int Track, double From, double To)>();
            foreach (var car in DV.Utils.SingletonBehaviour<CarSpawner>.Instance.AllCars)
            {
                if (car == null || own.Contains(car) || Mathf.Abs(car.GetForwardSpeed()) > MovingCar)
                    continue;
                spans.Clear();
                TrainSpans.SpansOf(network, car, spans);
                foreach (var (track, from, to) in spans)
                {
                    if (!result.TryGetValue(track, out var list))
                        result[track] = list = new List<(double, double)>();
                    list.Add((Math.Min(from, to), Math.Max(from, to)));
                }
            }
            return result;
        }

        // Every car that moves and is not this train's.
        private static List<MovingSpan> MovingCars(TrackNetwork network, AheadTrain train)
        {
            var own = new HashSet<TrainCar>(train.CarsFromFarthest);
            var result = new List<MovingSpan>();
            var spans = new List<(int Track, double From, double To)>();
            foreach (var car in DV.Utils.SingletonBehaviour<CarSpawner>.Instance.AllCars)
            {
                if (car == null || own.Contains(car))
                    continue;
                var speed = car.GetForwardSpeed();
                if (Mathf.Abs(speed) <= MovingCar)
                    continue;
                spans.Clear();
                TrainSpans.SpansOf(network, car, spans);
                foreach (var (track, from, to) in spans)
                {
                    // Which way its front points along the track is the bogie's on it to say; where only its end hangs over, nothing is.
                    var rail = network.Tracks[track];
                    var bogie = car.FrontBogie != null && car.FrontBogie.track == rail ? car.FrontBogie
                        : car.RearBogie != null && car.RearBogie.track == rail ? car.RearBogie : null;
                    if (bogie != null)
                        result.Add(new MovingSpan(track, from, to, bogie.TrackDirectionSign < 0 ? -speed : speed));
                }
            }
            return result;
        }

        private static bool IsBlocked(Dictionary<int, List<(double Low, double High)>> standing, int track, double from, double to)
        {
            if (!standing.TryGetValue(track, out var cars))
                return false;
            var low = Math.Min(from, to);
            var high = Math.Max(from, to);
            foreach (var (carLow, carHigh) in cars)
            {
                if (carLow <= high && carHigh >= low)
                    return true;
            }
            return false;
        }

        private static TrainEnd EndOf(AheadTrain train, ConsistEnd end) => end == ConsistEnd.A ? train.LocoFrontEnd : train.LocoRearEnd;

        /// <summary>The train's speed toward this end, in m/s.</summary>
        internal static double SpeedToward(AheadTrain train, ConsistEnd end) =>
            end == ConsistEnd.A ? train.SpeedTowardLocoFront : -train.SpeedTowardLocoFront;

        /// <summary>The end leading the route now, if there is a route.</summary>
        internal static ConsistEnd? Leader => route?.Legs[0].Leader;
    }
}
