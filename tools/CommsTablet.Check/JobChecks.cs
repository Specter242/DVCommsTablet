using System;
using System.Collections.Generic;
using System.Linq;
using CommsTablet.Core.Jobs;

namespace CommsTablet.Check
{
    /// <summary>The job guide's steps (#497), from tasks made by hand.</summary>
    internal static class JobChecks
    {
        internal static void Run(Action<bool, string, string> check)
        {
            string Words(IEnumerable<JobStep> steps) => string.Join("; ", steps.Select(s => $"{s.Kind} {string.Join(",", s.Cars)} on {s.Track} to {s.To}"));
            void Expect(string what, string wanted, bool allDone, params JobMove[] moves)
            {
                var got = Words(JobSteps.Of(moves, allDone));
                check(got == wanted, "JOBS: " + what, got);
            }
            JobMove Move(int to, JobStepKind? machine, params JobCar[] cars)
            {
                var move = new JobMove { To = to, Machine = machine };
                move.Cars.AddRange(cars);
                return move;
            }

            Expect("a haul's cars standing together are one fetch", "Fetch 0,1 on 5 to 9", false,
                Move(9, null, new JobCar(0, 5, false), new JobCar(1, 5, false)));
            Expect("cars already in the train, or on the track they go to, are no step", "Fetch 2 on 5 to 9", false,
                Move(9, null, new JobCar(0, 5, true), new JobCar(1, 9, false), new JobCar(2, 5, false)));
            Expect("a shunting job's pickups are a step for each track", "Fetch 0 on 5 to 9; Fetch 1,2 on 6 to 9", false,
                Move(9, null, new JobCar(0, 5, false)), Move(9, null, new JobCar(1, 6, false), new JobCar(2, 6, false)));
            Expect("cars at the machine are to load, in the train or not, before any fetch", "Load 1,2 on 9 to 9; Fetch 0 on 5 to 9", false,
                Move(9, JobStepKind.Load, new JobCar(0, 5, false), new JobCar(1, 9, true), new JobCar(2, 9, false)));
            Expect("a car between two tracks is still to be fetched", "Fetch 0 on -1 to 9", false, Move(9, null, new JobCar(0, -1, false)));
            Expect("a track that is not known is not one the car stands on", "Fetch 0 on -1 to -1", false, Move(-1, JobStepKind.Unload, new JobCar(0, -1, false)));
            Expect("a car with one end on the track is to be moved all the way on, in the train or not", "Load 0 on 9 to 9; MoveOn 1 on 9 to 9", false,
                Move(9, JobStepKind.Load, new JobCar(0, 9, true), new JobCar(1, 9, true, partly: true)));
            Expect("a derailed car is to be rerailed, not fetched", "Rerail 0 on -1 to 9; Fetch 1 on 5 to 9", false,
                Move(9, null, new JobCar(0, -1, false, derailed: true), new JobCar(1, 5, false)));
            var last = Move(9, null, new JobCar(0, 9, true), new JobCar(1, 9, true));
            Expect("cars where the job ends are no step while it waits for nothing", "", false, last);
            last.Wants = JobStepKind.HandBrake;
            Expect("where the job ends, a hand brake is still to be set", "HandBrake 0,1 on 9 to 9", false, last);
            last.Wants = JobStepKind.Couple;
            Expect("or its cars coupled", "Couple 0,1 on 9 to 9", false, last);
            Expect("with every task done, the booklet is left to hand in", "HandIn  on -1 to -1", true);
            check(JobSteps.TimeLeft(1100) == "18 min left" && JobSteps.TimeLeft(-5) == "last minute" && JobSteps.TimeLeft(-61) == "bonus time over" && JobSteps.TimeLeft(double.NaN) == null,
                "JOBS: the time left in words, none for a job without a limit", JobSteps.TimeLeft(1100));
        }
    }
}
