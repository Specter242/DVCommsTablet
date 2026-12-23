using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Ahead
{
    /// <summary>How hard a train can be counted on to brake on the level, and how long before the brakes bite.</summary>
    public readonly struct BrakeRate
    {
        /// <summary>
        /// The rate planned for with every car braked, in m/s²: about 0.4 of
        /// the 0.65 the stock brake makes full on (15 kN a bogie, on half the
        /// car's mass), so an ordinary application will do. AI Engineer plans
        /// its stops with cars at 0.25 and 4 s, tuned in game.
        /// </summary>
        public const double Stock = 0.26;

        /// <summary>The same with Realistic Brakes, whose loaded cars make about 0.18 at full service; AI Engineer plans 0.12 and 10 s.</summary>
        public const double SlowAir = 0.12, SlowAirDelay = 10;

        /// <summary>The least a train is planned to slow at while its brakes full on can make it.</summary>
        public const double Least = 0.03;

        /// <summary>What the brakes make full on, in m/s²: the stock brake, and Realistic Brakes at full service with loaded cars.</summary>
        public const double StockFull = 0.65, SlowAirFull = 0.18;

        public readonly double Deceleration, Delay, Full;

        /// <param name="full">What they make full on, for a grade the planned rate does not hold; the planned rate if not given.</param>
        public BrakeRate(double deceleration, double delay, double full = 0)
        {
            Deceleration = deceleration;
            Delay = delay;
            Full = Math.Max(deceleration, full);
        }

        /// <summary>
        /// How fast the train slows on a grade (<paramref name="rise"/>, up
        /// positive), in m/s²: at the planned rate; where that all but fails,
        /// <see cref="Least"/> if the brakes full on make it, else what they
        /// make, below zero where they cannot hold the train.
        /// </summary>
        public double On(double rise)
        {
            var planned = Deceleration + 9.81 * rise;
            return planned >= Least ? planned : Math.Min(Least, Full + 9.81 * rise);
        }

        /// <summary>For a train of <paramref name="mass"/> with <paramref name="braked"/> of it on cars the driver's air reaches.</summary>
        public static BrakeRate For(double braked, double mass, double length, bool slowAir)
        {
            var share = mass > 0 ? Math.Max(0, braked / mass) : 1;
            return slowAir
                ? new BrakeRate(SlowAir * share, SlowAirDelay, SlowAirFull * share)
                : new BrakeRate(Stock * share, Math.Min(8, 2 + length / 100), StockFull * share);
        }
    }

    public enum BrakeCall : byte
    {
        /// <summary>Nothing to brake for yet.</summary>
        None,
        Soon,
        Now,
    }

    /// <summary>
    /// When to brake for what is ahead (#498): each lower limit, the first
    /// stop, the track's end, and standing cars on a route, whichever has to
    /// be braked for first. Worked back from each at the train's planned
    /// rate, with the grade its whole length is on.
    /// </summary>
    public readonly struct BrakeCue
    {
        /// <summary>No cue below this, in m/s: shunting speeds are the driver's own.</summary>
        public const double Slowest = 2.5;

        /// <summary>The driver is told this many seconds before the brake is needed.</summary>
        public const double Notice = 15;

        /// <summary>Once told to brake, the word stays until this many seconds are in hand, so it does not flicker.</summary>
        private const double Held = 5;

        /// <summary>Speeds within this of a limit are on it, in km/h (a limit shown in whole 5 mph is up to 2.7 over the sign's).</summary>
        private const double Tolerance = 3;

        private const double Step = 10, Farthest = 5000, ShortOfCars = 5;

        public readonly BrakeCall Call;

        /// <summary>What for: Slow, Reverse, Stop, TrackEnd or StandingCars.</summary>
        public readonly DrivingAction For;

        /// <summary>How far the train may still run before braking.</summary>
        public readonly double InMeters;

        /// <summary>The limit to slow to, for Slow.</summary>
        public readonly int Kmh;

        private BrakeCue(BrakeCall call, DrivingAction what, double inMeters, int kmh)
        {
            Call = call;
            For = what;
            InMeters = inMeters;
            Kmh = kmh;
        }

        private readonly struct Target
        {
            public readonly double At, Speed;
            public readonly DrivingAction For;
            public readonly int Kmh;

            public Target(double at, double speed, DrivingAction what, int kmh = 0)
            {
                At = at;
                Speed = speed;
                For = what;
                Kmh = kmh;
            }
        }

        /// <param name="cars">How far ahead of the front the first standing car on the route is, if any.</param>
        /// <param name="told">Whether the driver was last told to brake now.</param>
        public static BrakeCue Find(AheadProfile profile, double nose, double trainLength, double speed, BrakeRate rate, double? cars, bool told = false)
        {
            if (!(speed > Slowest))
                return default;
            // Over the limit it is on, the train is told to brake for that one until it is within it, past its board too.
            var over = OverLimit(profile, nose, trainLength, speed);
            var ahead = Ahead(profile, nose, trainLength, speed, rate, cars, told);
            return over > 0 && !(ahead.Call == BrakeCall.Now && ahead.Kmh < over) ? new BrakeCue(BrakeCall.Now, DrivingAction.Slow, 0, over) : ahead;
        }

        private static BrakeCue Ahead(AheadProfile profile, double nose, double trainLength, double speed, BrakeRate rate, double? cars, bool told)
        {
            var path = profile.Path;
            var end = Math.Min(path.Length, nose + Farthest);
            var targets = new List<Target>();
            // Past the first stop the train starts again: nothing beyond it is braked for yet.
            if (path.Stops.Count > 0 && path.Stops[0].Distance <= end)
            {
                end = path.Stops[0].Distance;
                targets.Add(new Target(end, 0, path.Stops[0].Kind == AheadStopKind.Reversal ? DrivingAction.Reverse : DrivingAction.Stop));
            }
            else if (path.End == AheadEnd.DeadEnd && path.Length <= end)
                targets.Add(new Target(end, 0, DrivingAction.TrackEnd));
            // Cars beyond that stop wait as well.
            if (cars.HasValue && nose + cars.Value <= end)
                targets.Add(new Target(Math.Max(nose, nose + cars.Value - ShortOfCars), 0, DrivingAction.StandingCars));
            var before = profile.KmhAt(nose);
            foreach (var run in profile.Limits)
            {
                if (run.From <= nose)
                    continue;
                if (run.From > end)
                    break;
                if (run.Kmh > 0 && run.Kmh < before)
                    targets.Add(new Target(run.From, (run.Kmh + Tolerance) / 3.6, DrivingAction.Slow, run.Kmh));
                before = run.Kmh;
            }
            if (targets.Count == 0)
                return default;
            targets.Sort((a, b) => a.At.CompareTo(b.At));
            double RiseAt(double d)
            {
                var rear = Math.Max(0, d - Math.Max(Step, trainLength));
                return d - rear > 0 ? (profile.HeightAt(d) - profile.HeightAt(rear)) / (d - rear) : 0;
            }

            // The most speed that can still be braked off in time, from the farthest target back to the front.
            var most = double.PositiveInfinity;
            var next = targets.Count - 1;
            var governs = -1;
            var brakeAt = double.NaN;
            var brakeSlows = BrakeRate.Least;
            var brakeFor = -1;
            for (var d = end; ;)
            {
                for (; next >= 0 && targets[next].At >= d; next--)
                {
                    if (targets[next].Speed >= most)
                        continue;
                    most = targets[next].Speed;
                    governs = next;
                }
                if (most < speed)
                {
                    brakeAt = d;
                    brakeFor = governs;
                }
                if (d <= nose)
                    break;
                var to = Math.Max(nose, d - Step);
                if (governs >= 0)
                {
                    var slows = rate.On(RiseAt(d));
                    if (brakeAt == d)
                        brakeSlows = Math.Max(BrakeRate.Least, slows);
                    // Where the brakes cannot hold it, the train has to be down to the speed before the grade.
                    var slowest = targets[governs].Speed;
                    most = Math.Sqrt(Math.Max(slowest * slowest, most * most + 2 * slows * (d - to)));
                }
                d = to;
            }
            if (brakeFor < 0)
                return default;
            // Until the brakes bite it runs on, and down a grade gains speed that has to come off too.
            var gain = Math.Max(0, -9.81 * RiseAt(nose)) * rate.Delay;
            var room = brakeAt - nose - (speed + gain / 2) * rate.Delay - gain * (2 * speed + gain) / (2 * brakeSlows);
            var call = room <= (told ? speed * Held : 0) ? BrakeCall.Now : room <= speed * Notice ? BrakeCall.Soon : BrakeCall.None;
            var target = targets[brakeFor];
            return call == BrakeCall.None ? default : new BrakeCue(call, target.For, Math.Max(0, room), target.Kmh);
        }

        /// <summary>The limit the train is over, in km/h, anywhere under it; 0 when it is within them.</summary>
        public static int OverLimit(AheadProfile profile, double nose, double trainLength, double speed)
        {
            var limit = profile.LowestKmh(Math.Max(0, nose - trainLength), nose);
            return limit > 0 && speed * 3.6 > limit + Tolerance ? limit : 0;
        }
    }
}
