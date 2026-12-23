using System.Collections.Generic;

namespace CommsTablet.Core.Jobs
{
    /// <summary>What a taken job wants next of some of its cars that the train's own cuts do not say.</summary>
    public enum JobStepKind
    {
        /// <summary>Cars standing somewhere, not in the train: go and get them.</summary>
        Fetch,
        /// <summary>Cars on the machine's track, to be loaded there.</summary>
        Load,
        /// <summary>Cars on the machine's track, to be unloaded there.</summary>
        Unload,
        /// <summary>Cars with only one end on the track they go to: the machine, or the job, wants them all the way on.</summary>
        MoveOn,
        /// <summary>Cars where the job ends, not all in one train: it wants them coupled.</summary>
        Couple,
        /// <summary>Cars where the job ends, no hand brake set on them: it wants one.</summary>
        HandBrake,
        /// <summary>Cars off the track.</summary>
        Rerail,
        /// <summary>Every task done: only the booklet is left.</summary>
        HandIn,
    }

    /// <summary>A car of a job's task: the track it stands on (-1 if between two), and whether it is in the player's train.</summary>
    public readonly struct JobCar
    {
        /// <summary>The caller's own number for the car.</summary>
        public readonly int Id;
        public readonly int Track;
        public readonly bool InTrain;
        /// <summary>One end stands on the track the task takes it to, the other not.</summary>
        public readonly bool Partly;
        public readonly bool Derailed;

        public JobCar(int id, int track, bool inTrain, bool partly = false, bool derailed = false)
        {
            Partly = partly;
            Derailed = derailed;
            Id = id;
            Track = track;
            InTrain = inTrain;
        }
    }

    /// <summary>A task a job works now: its cars, the track they go to, and what is done to them there.</summary>
    public sealed class JobMove
    {
        public int To = -1;
        /// <summary>Load or Unload for a loading machine's task; null for one that is done once the cars stand on the track.</summary>
        public JobStepKind? Machine;
        /// <summary>Couple or HandBrake while the job's last task waits for that, its cars all there.</summary>
        public JobStepKind? Wants;
        public readonly List<JobCar> Cars = new List<JobCar>();
    }

    /// <summary>One row of the job guide: these cars, where they stand, and where they go.</summary>
    public sealed class JobStep
    {
        public JobStepKind Kind;
        public int Track = -1, To = -1;
        public readonly List<int> Cars = new List<int>();
    }

    /// <summary>
    /// A taken job's next steps (#497), from the tasks it works now. A job is a
    /// tree of tasks; the caller finds the ones being worked. Cars in the
    /// train and still to be moved are left out: their cut's card has LINE UP.
    /// Engine-free.
    /// </summary>
    public static class JobSteps
    {
        /// <summary>The steps, those at a loading machine first; just <see cref="JobStepKind.HandIn"/> when no task is left.</summary>
        public static List<JobStep> Of(IReadOnlyList<JobMove> current, bool allDone)
        {
            var steps = new List<JobStep>();
            if (allDone)
            {
                steps.Add(new JobStep { Kind = JobStepKind.HandIn });
                return steps;
            }
            foreach (var move in current)
            {
                foreach (var car in move.Cars)
                {
                    if (car.Derailed)
                        Add(steps, JobStepKind.Rerail, car, -1, move.To);
                    else if (car.Partly)
                        Add(steps, JobStepKind.MoveOn, car, move.To, move.To);
                    else if (car.Track >= 0 && car.Track == move.To)
                    {
                        var kind = move.Machine ?? move.Wants;
                        if (kind.HasValue)
                            Add(steps, kind.Value, car, move.To, move.To);
                    }
                    else if (!car.InTrain)
                        Add(steps, JobStepKind.Fetch, car, car.Track, move.To);
                }
            }
            // A stable order: what is to do where the cars are, then the fetches as the job lists their cars.
            var sorted = steps.FindAll(s => s.Kind != JobStepKind.Fetch);
            sorted.AddRange(steps.FindAll(s => s.Kind == JobStepKind.Fetch));
            return sorted;
        }

        private static void Add(List<JobStep> steps, JobStepKind kind, JobCar car, int track, int to)
        {
            var step = steps.Find(s => s.Kind == kind && s.Track == track && s.To == to);
            if (step == null)
                steps.Add(step = new JobStep { Kind = kind, Track = track, To = to });
            step.Cars.Add(car.Id);
        }

        /// <summary>The game still pays the bonus this many seconds past the limit (<c>Job.GetBonusPaymentForTheJob</c>).</summary>
        public const double Grace = 60;

        /// <summary>The time left for the bonus, as the cards say it; null for a job without a time limit.</summary>
        public static string TimeLeft(double seconds) =>
            double.IsNaN(seconds) ? null : seconds < -Grace ? "bonus time over" : seconds <= 0 ? "last minute" : Service.ServiceRules.Duration(seconds) + " left";
    }
}
