using System;
using System.Collections.Generic;
using CommsTablet.Core.Jobs;
using CommsTablet.Map;
using DV.Logic.Job;
using DV.ThingTypes;
using DV.Utils;

namespace CommsTablet.Status
{
    /// <summary>A card of the job guide: a taken job's step, in the game's own objects.</summary>
    internal sealed class JobCard
    {
        internal string JobId, Kind, From, To;
        internal JobStepKind Step;
        /// <summary>The time left for the bonus in seconds; NaN without a limit.</summary>
        internal double SecondsLeft;
        internal int Track;
        internal double Mass, Length;
        internal readonly List<TrainCar> Cars = new List<TrainCar>();
        internal readonly List<Car> LogicCars = new List<Car>();
    }

    /// <summary>
    /// The taken jobs' next steps that the train's cuts do not show (#497): the
    /// cars to fetch and where they stand, those to load or unload where they
    /// are, and the booklets ready to hand in. Read from the game's job
    /// manager; it changes nothing.
    /// </summary>
    internal static class JobGuide
    {
        private static readonly List<Task> tasks = new List<Task>();
        private static readonly List<Car> numbered = new List<Car>();

        /// <summary>The bonus time left on a taken job in seconds; NaN for one not taken or without a limit.</summary>
        internal static double SecondsLeft(Job job) =>
            job == null || job.State != JobState.InProgress || job.TimeLimit <= 0f ? double.NaN : job.TimeLimit - job.GetTimeOnJob();

        /// <summary>The cards for every taken job, into <paramref name="cards"/>. <paramref name="train"/> is the train shown, or null.</summary>
        internal static void Read(TrainView train, List<JobCard> cards)
        {
            cards.Clear();
            var manager = SingletonBehaviour<JobsManager>.Instance;
            if (manager == null || manager.currentJobs == null)
                return;
            foreach (var job in manager.currentJobs)
            {
                if (job == null || job.State != JobState.InProgress)
                    continue;
                try
                {
                    Read(job, train, cards);
                }
                catch (Exception e)
                {
                    // One job another mod built its own way does not take the rest with it.
                    if (reported.Add(job.ID))
                        Main.Mod?.Logger.LogException($"Job guide: could not read {job.ID}", e);
                }
            }
        }

        private static readonly HashSet<string> reported = new HashSet<string>();

        /// <summary>Lets the world's jobs and cars go, at unload.</summary>
        internal static void Forget()
        {
            tasks.Clear();
            numbered.Clear();
            reported.Clear();
        }

        private static void Read(Job job, TrainView train, List<JobCard> cards)
        {
            tasks.Clear();
            numbered.Clear();
            AheadGoal.Working(job, tasks);
            var registry = SingletonBehaviour<TrainCarRegistry>.Instance;
            var moves = new List<JobMove>();
            var tracks = new List<Track>();
            int Number(Track track)
            {
                if (track == null)
                    return -1;
                var at = tracks.IndexOf(track);
                if (at < 0)
                {
                    at = tracks.Count;
                    tracks.Add(track);
                }
                return at;
            }
            foreach (var task in tasks)
            {
                var type = task.InstanceTaskType;
                if (type != TaskType.Transport && type != TaskType.Warehouse)
                    continue;
                var data = task.GetTaskData();
                if (data.cars == null)
                    continue;
                var move = new JobMove { To = Number(data.destinationTrack) };
                if (type == TaskType.Warehouse)
                    move.Machine = data.warehouseTaskType == WarehouseTaskType.Loading ? JobStepKind.Load : JobStepKind.Unload;
                else if (data.couplingRequiredAndNotDone)
                    move.Wants = JobStepKind.Couple;
                else if (data.anyHandbrakeRequiredAndNotDone)
                    move.Wants = JobStepKind.HandBrake;
                foreach (var car in data.cars)
                {
                    if (car == null)
                        continue;
                    registry.logicCarToTrainCar.TryGetValue(car, out var made);
                    // On a track only with both bogies, as the game counts it for its tasks.
                    var to = data.destinationTrack;
                    var partly = to != null && car.CurrentTrack == null && (car.FrontBogieTrack == to || car.RearBogieTrack == to);
                    move.Cars.Add(new JobCar(numbered.Count, Number(car.CurrentTrack ?? car.FrontBogieTrack), made != null && train != null && train.Cars.Contains(made),
                        partly, made != null && made.derailed));
                    numbered.Add(car);
                }
                moves.Add(move);
            }
            var network = MapWorld.Network;
            foreach (var step in JobSteps.Of(moves, tasks.Count == 0))
            {
                var card = new JobCard
                {
                    JobId = job.ID,
                    Kind = TrainStatusReader.Kind(job.jobType),
                    Step = step.Kind,
                    SecondsLeft = SecondsLeft(job),
                    Track = -1,
                    To = step.To >= 0 ? Name(tracks[step.To]) : null,
                };
                if (step.Track >= 0)
                {
                    card.From = Name(tracks[step.Track]);
                    var rail = tracks[step.Track].RailTrack();
                    if (rail != null && network != null && network.TryGetTrack(rail, out var index))
                        card.Track = index;
                }
                foreach (var n in step.Cars)
                {
                    card.LogicCars.Add(numbered[n]);
                    if (!registry.logicCarToTrainCar.TryGetValue(numbered[n], out var made) || made == null)
                        continue;
                    card.Cars.Add(made);
                    card.Length += made.InterCouplerDistance;
                    if (made.massController != null)
                        card.Mass += made.massController.TotalMass;
                }
                cards.Add(card);
            }
        }

        /// <summary>A track's name on the booklets; null for one with only an internal ID.</summary>
        private static string Name(Track track)
        {
            var name = AheadGoal.TrackName(track);
            return string.IsNullOrEmpty(name) || name == "?" || name.IndexOf('#') >= 0 ? null : name;
        }

        /// <summary>The goal that brings the train up to a card's cars; null when there is nothing to route to.</summary>
        internal static AheadGoal GoalFor(JobCard card)
        {
            var network = MapWorld.Network;
            if (network == null || card.Step != JobStepKind.Fetch || card.Track < 0)
                return null;
            return AheadGoal.ForFetch(network, card.Track, card.From ?? "the cars", card.JobId, card.Cars, card.LogicCars);
        }
    }
}
