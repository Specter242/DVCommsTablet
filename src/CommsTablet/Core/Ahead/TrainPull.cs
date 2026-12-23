using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Ahead
{
    /// <summary>
    /// How hard one type of loco has been seen to pull at full throttle, by
    /// speed (#499). Diesel, electric, steam, geared and modded locos share
    /// no figure for it, so it is measured as they run.
    /// </summary>
    public sealed class PullCurve
    {
        /// <summary>The width of a step of speed, in m/s, and how many there are (to 180 km/h).</summary>
        private const double Band = 2;
        private const int Bands = 25;

        /// <summary>A loco that barely moves shows nothing of its power: slower than this, in m/s, a reading is not kept.</summary>
        private const double Slowest = 1;

        /// <summary>Until it has been seen this fast, in m/s, its power may still be growing, and says nothing of higher speeds.</summary>
        private const double Telling = 3;

        private double fastest = -1;

        // The best reading in each step, and the speed it was made at: put at the step's middle it would read too strong.
        private readonly double[] newtons = new double[Bands], speeds = new double[Bands];

        /// <summary>Whether it has been measured fast enough to tell a speed by.</summary>
        public bool Known => fastest >= Telling;

        /// <summary>Counts up when what is known has changed enough to matter.</summary>
        public int Revision { get; private set; }

        /// <summary>Takes a pull held at full throttle, in N at m/s; the one of most power in each step of speed is kept.</summary>
        public void Add(double speed, double force)
        {
            if (!(speed >= Slowest) || !(force > 0) || double.IsInfinity(force))
                return;
            var i = (int)(speed / Band);
            if (i >= Bands)
                return;
            double power = force * speed, best = Power(i);
            if (power <= best)
                return;
            var known = Known;
            newtons[i] = force;
            speeds[i] = speed;
            fastest = -1;
            for (var k = 0; k < Bands; k++)
            {
                if (newtons[k] > 0)
                    fastest = speeds[k];
            }
            if (power > best * 1.03 || known != Known)
                Revision++;
        }

        /// <summary>
        /// The pull at a speed: between two speeds seen, between their powers,
        /// which holds for a loco at the end of its power and for one at the
        /// end of its pull; past the fastest or below the slowest, that one's power.
        /// Without end where nothing is known: only the rails limit it then.
        /// </summary>
        public double At(double speed)
        {
            if (fastest < 0 || (speed > fastest && !Known))
                return double.PositiveInfinity;
            int low = -1, high = -1;
            for (var i = 0; i < Bands; i++)
            {
                if (newtons[i] <= 0)
                    continue;
                if (speeds[i] <= speed)
                    low = i;
                else if (high < 0)
                    high = i;
            }
            var power = Power(low >= 0 ? low : high);
            if (low >= 0 && high >= 0)
                power += (Power(high) - power) * (speed - speeds[low]) / (speeds[high] - speeds[low]);
            return power / Math.Max(0.1, speed);
        }

        private double Power(int band) => newtons[band] * speeds[band];

        /// <summary>For the save: each reading's speed in m/s and its pull in kN, one after the other.</summary>
        public double[] Written()
        {
            var pairs = new List<double>();
            for (var i = 0; i < Bands; i++)
            {
                if (newtons[i] <= 0)
                    continue;
                pairs.Add(Math.Round(speeds[i], 2));
                pairs.Add(Math.Round(newtons[i] / 1000, 1));
            }
            return pairs.ToArray();
        }

        /// <summary>Back from the save; what does not read as a pull is left out.</summary>
        public static PullCurve From(IReadOnlyList<double> pairs)
        {
            var curve = new PullCurve();
            for (var i = 0; pairs != null && i + 1 < pairs.Count; i += 2)
            {
                if (pairs[i + 1] < 5000)
                    curve.Add(pairs[i], pairs[i + 1] * 1000);
            }
            return curve;
        }
    }

    /// <summary>A loco at work in the train: what it has been seen to pull, and what its wheels can put on the rails.</summary>
    public readonly struct LocoPull
    {
        public readonly PullCurve Curve;

        /// <summary>The most its wheels hold on the level before they slip, in N, in the weather there is, without sand.</summary>
        public readonly double Grip;

        /// <summary>How much more they hold with sand, 1 without a sander or any sand left.</summary>
        public readonly double Sand;

        public LocoPull(PullCurve curve, double grip, double sand)
        {
            Curve = curve;
            Grip = grip;
            Sand = Math.Max(1, sand);
        }
    }

    /// <summary>What moves a train and what holds it back: its locos' pull, its mass and its rolling resistance.</summary>
    public sealed class TrainPull
    {
        /// <summary>
        /// The game rolls every car at 0.002 of the weight on its bogies, half
        /// the car's, and more on curves that strain the track; twice the
        /// plain figure is allowed for those.
        /// </summary>
        public const double RollingAllowance = 2;

        private readonly IReadOnlyList<LocoPull> locos;
        private readonly double mass, rolling;

        /// <param name="mass">The whole train's, in kg.</param>
        /// <param name="rolling">Its rolling resistance on straight track, in N.</param>
        public TrainPull(IReadOnlyList<LocoPull> locos, double mass, double rolling)
        {
            this.locos = locos;
            this.mass = mass;
            this.rolling = rolling * RollingAllowance;
        }

        /// <summary>Whether every loco at work has been measured, so a speed can be given and not only what the rails hold.</summary>
        public bool Known
        {
            get
            {
                foreach (var loco in locos)
                {
                    if (!loco.Curve.Known)
                        return false;
                }
                return locos.Count > 0;
            }
        }

        /// <summary>
        /// How much of the grip on the level is left on a grade: next to all
        /// of it. The game means to take 5/90 for each degree the loco is
        /// tipped, but reads the angle in radians (AdhesionControllerSystem;
        /// Unity's math.Euler gives them): 0.1 % at 2 %, not 6 %.
        /// </summary>
        public static double GripOn(double rise) => Math.Max(0, 1 - 5 * Math.Abs(Math.Atan(rise)) / 90);

        /// <summary>The most the train can speed up at, in m/s², on a grade (<paramref name="rise"/>, up positive); below zero where it slows whatever the driver does.</summary>
        public double Acceleration(double speed, double rise, bool sand)
        {
            double pull = 0;
            var held = GripOn(rise);
            foreach (var loco in locos)
                pull += Math.Min(loco.Grip * held * (sand ? loco.Sand : 1), loco.Curve.At(speed));
            return (pull - rolling) / mass - 9.81 * rise;
        }
    }

    public enum HillCall : byte
    {
        /// <summary>Nothing in the way read so far stops it, as far as is known.</summary>
        Clear,

        /// <summary>It stalls without sand on the rails, and not with it.</summary>
        NeedsSand,

        /// <summary>It comes to a stand, sand or not.</summary>
        Stalls,
    }

    /// <summary>Whether the train makes the climbs ahead (#499), and where not.</summary>
    public readonly struct HillCheck
    {
        /// <summary>Once it says a train stalls, it has to make climbs this much steeper (0.1 %) before that is taken back, so it does not flicker.</summary>
        public const double Held = 0.001;

        public readonly HillCall Call;

        /// <summary>Where the front comes to a stand, along the path.</summary>
        public readonly double At;

        /// <summary>Where it does without sand: before <see cref="At"/> when a train that stalls anyway needs sand on a climb before that.</summary>
        public readonly double SandAt;

        public HillCheck(HillCall call, double at, double sandAt)
        {
            Call = call;
            At = at;
            SandAt = Math.Min(at, sandAt);
        }

        /// <summary>What there is to say of the way up to a distance: the stall if it is on it, else where sand is needed.</summary>
        public HillCheck Before(double distance)
        {
            if (Call == HillCall.Clear || At <= distance)
                return this;
            return SandAt <= distance && SandAt < At ? new HillCheck(HillCall.NeedsSand, SandAt, SandAt) : default;
        }
    }
}
