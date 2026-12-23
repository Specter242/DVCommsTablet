using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommsTablet.Core.Ahead;
using DV;
using DV.Utils;
using DV.WeatherSystem;
using DV.Wheels;
using LocoSim.Definitions;
using LocoSim.DVExtensions.Slugs;
using UnityEngine;

namespace CommsTablet.Map
{
    /// <summary>
    /// What the player's train can pull (#499): each type of loco's pull is
    /// measured twice a second while it runs at full throttle, whether or not
    /// the tablet is out, and kept in the save; what its wheels hold on the
    /// rails is the game's own figure, with the weather in it.
    /// </summary>
    internal static class AheadPull
    {
        private const float Interval = 0.5f;

        /// <summary>The throttle counted as full, how long it has to have been, and the readings averaged, in seconds.</summary>
        private const float Full = 0.9f, FullFor = 6f, AverageOver = 3f;

        /// <summary>A pull this near what the rails hold says nothing about the loco.</summary>
        private const double AtGrip = 0.95;

        /// <summary>A loco that has pulled this lately is at work, whatever its engine reads, in seconds.</summary>
        private const float LatelyFor = 300f;

        /// <summary>The least pull that counts as pulling, in N.</summary>
        private const double Pulling = 5000;

        private sealed class Seen
        {
            public float FullSince = -1f, PulledAt = float.NegativeInfinity;
            public double Speeds, Powers;
            public int Readings;
            public float SandMost = -1f;
            public bool? Slug, Feeds;

            public void Clear()
            {
                Speeds = Powers = 0;
                Readings = 0;
            }
        }

        private static readonly Dictionary<string, PullCurve> curves = new Dictionary<string, PullCurve>();
        private static readonly Dictionary<TrainCar, Seen> seen = new Dictionary<TrainCar, Seen>();
        private static bool warned;

        internal static void Forget()
        {
            curves.Clear();
            seen.Clear();
        }

        /// <summary>Runs for as long as the world is loaded.</summary>
        internal static IEnumerator Watch()
        {
            AheadMemory.RestorePull(curves);
            var wait = new WaitForSeconds(Interval);
            while (!UnloadWatcher.isUnloading)
            {
                yield return wait;
                try
                {
                    Sample();
                }
                catch (Exception e)
                {
                    if (!warned)
                        Main.Mod?.Logger.LogException("Track Ahead: could not measure what the locos pull", e);
                    warned = true;
                }
            }
        }

        private static void Sample()
        {
            var car = PlayerManager.Car != null ? PlayerManager.Car : PlayerManager.LastLoco;
            if (car == null || car.trainset == null)
                return;
            var set = car.trainset;
            foreach (var loco in set.cars)
            {
                var sim = loco.SimController;
                // The game does not count a slug among a train's locos.
                if (sim == null || sim.drivingForce == null || loco.derailed || !(loco.IsLoco || IsSlug(loco)))
                    continue;
                var of = Of(loco);
                var speed = (double)loco.GetForwardSpeed();
                var force = (double)sim.drivingForce.generatedForce;
                // Pulling the way it goes: a dynamic brake pushes the other way.
                var pulling = Math.Abs(force) > Pulling && (Math.Abs(speed) < 0.1 || speed * force > 0);
                if (pulling)
                    of.PulledAt = Time.time;
                // A slug has no throttle: it works as hard as the loco that feeds it.
                var leads = IsSlug(loco) ? Feeders(loco).FirstOrDefault(Runs) : loco;
                var leading = leads != null ? leads.SimController.controlsOverrider : null;
                var throttle = leading != null ? leading.Throttle : null;
                var slip = sim.wheelslipController;
                if (!pulling || throttle == null || throttle.Value < Full || (slip != null && (slip.wheelslip > 0 || Math.Abs(force) > slip.TotalForceLimit * AtGrip)))
                {
                    if (throttle == null || throttle.Value < Full)
                        of.FullSince = -1f;
                    of.Clear();
                    continue;
                }
                if (of.FullSince < 0)
                    of.FullSince = Time.time;
                if (Time.time - of.FullSince < FullFor)
                    continue;
                of.Speeds += Math.Abs(speed);
                of.Powers += Math.Abs(speed * force);
                if (++of.Readings * Interval < AverageOver)
                    continue;
                var curve = CurveOf(loco);
                var before = curve.Revision;
                // By the power, not the force: averaged over speeds, the force would come out too high.
                if (of.Speeds > 0)
                    curve.Add(of.Speeds / of.Readings, of.Powers / of.Speeds);
                of.Clear();
                if (curve.Revision != before)
                    AheadMemory.KeepPull(curves);
            }
        }

        private static Seen Of(TrainCar loco)
        {
            if (seen.TryGetValue(loco, out var of))
                return of;
            // Locos come and go: those the game has let go of are dropped as a new one is met.
            var gone = new List<TrainCar>();
            foreach (var known in seen.Keys)
            {
                if (known == null)
                    gone.Add(known);
            }
            foreach (var known in gone)
                seen.Remove(known);
            return seen[loco] = new Seen();
        }

        // By type, and apart by the slugs a loco feeds, as they draw on its generator; a slug's by what each loco that feeds it has to feed.
        private static PullCurve CurveOf(TrainCar loco)
        {
            var type = loco.carLivery != null && loco.carLivery.parentType != null ? loco.carLivery.parentType.id : loco.name;
            if (IsSlug(loco))
                type += string.Concat(Feeders(loco).Select(Fed).OrderBy(f => f).Select(f => "+" + f.ToString("0.#", CultureInfo.InvariantCulture)));
            else if (Fed(loco) is double fed && fed > 0)
                type += "+" + fed.ToString("0.#", CultureInfo.InvariantCulture);
            if (!curves.TryGetValue(type, out var curve))
                curves[type] = curve = new PullCurve();
            return curve;
        }

        /// <summary>The train's pull with the locos at work in it; null where the game gives nothing to go by (a multiplayer guest).</summary>
        internal static TrainPull For(AheadTrain train, out int key)
        {
            key = 0;
            double mass = 0, rolling = 0;
            var locos = new List<LocoPull>();
            var working = Working(train);
            foreach (var car in train.CarsFromFarthest)
            {
                if (car.massController == null)
                    continue;
                var own = (double)car.massController.TotalMass;
                mass += own;
                // Half a car's weight is on its bogies, which are what rolls.
                rolling += own * 0.5 * 9.81 * (car.carLivery != null && car.carLivery.parentType != null ? car.carLivery.parentType.RollingResistanceCoef : 0.002);
                var sim = car.SimController;
                var slip = sim != null ? sim.wheelslipController : null;
                if (slip == null || sim.drivingForce == null || !working.Contains(car))
                    continue;
                var grip = Grip(car, slip);
                if (!(grip > 0))
                    continue;
                var curve = CurveOf(car);
                locos.Add(new LocoPull(curve, grip, SandOf(car)));
                key = key * 31 + curve.Revision;
                key = key * 31 + (locos[locos.Count - 1].Sand > 1 ? 1 : 0);
                // By the share it changes: 5 kN is little to a DE6 and much to a shunter.
                key = key * 31 + (int)(Math.Log(grip) * 50);
            }
            key = key * 31 + (int)(Math.Log(Math.Max(1, mass)) * 100);
            return locos.Count > 0 && mass > 0 ? new TrainPull(locos, mass, rolling) : null;
        }

        /// <summary>
        /// The locos that pull when the driver does: the driver's own or one on
        /// a hand remote, and those that follow it by cable or radio, with their
        /// engines on, the slugs these feed, and any other that has pulled
        /// lately. With none of them running, as before setting out, the
        /// driver's own is taken as if it were.
        /// </summary>
        private static HashSet<TrainCar> Working(AheadTrain train)
        {
            var working = new HashSet<TrainCar>();
            if (train.Loco == null)
                return working;
            var led = new HashSet<TrainCar> { train.Loco };
            foreach (var car in train.CarsFromFarthest)
            {
                var remote = car.SimController != null ? car.SimController.remoteController : null;
                if (remote != null && remote.IsPaired)
                    led.Add(car);
            }
            var next = new Queue<TrainCar>(led);
            while (next.Count > 0)
            {
                foreach (var car in Led(next.Dequeue()))
                {
                    if (led.Add(car))
                        next.Enqueue(car);
                }
            }
            foreach (var car in train.CarsFromFarthest)
            {
                if (car.SimController == null || car.SimController.drivingForce == null || !Runs(car))
                    continue;
                if (led.Contains(car) || (seen.TryGetValue(car, out var of) && Time.time - of.PulledAt < LatelyFor))
                    working.Add(car);
            }
            if (working.Count == 0)
            {
                working.Add(train.Loco);
                if (Feeds(train.Loco))
                    working.UnionWith(Cabled(train.Loco).Where(IsSlug));
            }
            return working;
        }

        // Whether it would pull with its throttle open: a slug if a loco that feeds it runs, one with no reading of its engine always.
        private static bool Runs(TrainCar car)
        {
            if (IsSlug(car))
                return Feeders(car).Any(Runs);
            var controls = car.SimController != null ? car.SimController.controlsOverrider : null;
            var engine = controls != null ? controls.EngineOnReader : null;
            return engine == null || engine.IsOn;
        }

        // The cars that do as this one's controls do: by cable, and by radio from the one that sends, which hands it on down its cables.
        private static IEnumerable<TrainCar> Led(TrainCar car)
        {
            foreach (var next in Cabled(car))
                yield return next;
            var module = car.muModule;
            if (module == null || !module.IsTransmitter)
                yield break;
            foreach (var device in module.RemoteChannel.devices)
            {
                if (device != null && device != module && device.train != null)
                    yield return device.train;
            }
        }

        // The cars joined to this one by a multiple-unit cable.
        private static IEnumerable<TrainCar> Cabled(TrainCar car)
        {
            var module = car.muModule;
            if (module == null)
                yield break;
            var front = module.FrontCable?.connectedTo?.muModule;
            if (front != null && front.train != null)
                yield return front.train;
            var rear = module.RearCable?.connectedTo?.muModule;
            if (rear != null && rear.train != null)
                yield return rear.train;
        }

        private static bool IsSlug(TrainCar car)
        {
            var of = Of(car);
            return of.Slug ?? (of.Slug = car.GetComponentInChildren<SlugModule>(true) != null).Value;
        }

        // Whether it has a generator for slugs: of the game's own, only the DE6 has.
        private static bool Feeds(TrainCar car)
        {
            var of = Of(car);
            return of.Feeds ?? (of.Feeds = car.GetComponentInChildren<SlugsPowerProviderModule>(true) != null).Value;
        }

        private static IEnumerable<TrainCar> Feeders(TrainCar slug) => Cabled(slug).Where(Feeds);

        // How many slugs' worth it feeds: one between two locos draws half on each.
        private static double Fed(TrainCar loco) => Feeds(loco) ? Cabled(loco).Where(IsSlug).Sum(s => 1.0 / Math.Max(1, Feeders(s).Count())) : 0;

        /// <summary>
        /// The most the loco's driving wheels hold on the level without sand, in
        /// N: worked out as the game does it (AdhesionControllerSystem), since
        /// its own figure is only kept up while the loco moves.
        /// </summary>
        private static double Grip(TrainCar car, WheelslipController slip)
        {
            if (car.carLivery == null || car.carLivery.parentType == null)
                return 0;
            var weather = Globals.G.GameParams.AdhesionInfluencedByWeather ? SingletonBehaviour<WeatherDriver>.Instance : null;
            var wet = weather != null && weather.WetnessValue != null ? Mathf.Clamp(weather.WetnessValue.CurrentValue, 0f, 0.5f) : 0f;
            var grip = (double)car.carLivery.parentType.WheelslipFrictionCoef * (1 - wet) * car.massController.WeightPerAxle * slip.NumberOfPoweredAxles;
#if !PUBLIC_RELEASE
            grip *= GripScaleForTest;
#endif
            return grip;
        }

        // The sander's most, where there is one with sand in it.
        private static double SandOf(TrainCar car)
        {
            var of = Of(car);
            if (of.SandMost < 0)
            {
                var sander = car.GetComponentInChildren<SanderDefinition>(true);
                of.SandMost = sander != null ? sander.sandCoeficientMax : 1f;
            }
            var stores = car.SimController.resourceContainerController;
            if (of.SandMost > 1 && stores != null && stores.resourceContainers != null)
            {
                foreach (var store in stores.resourceContainers)
                {
                    if (store.resourceType == LocoSim.Resources.ResourceContainerType.SAND && store.amountReadOut.Value <= 0)
                        return 1;
                }
            }
            return of.SandMost;
        }

#if !PUBLIC_RELEASE
        /// <summary>As if the rails held this much of what they do, for the self-test.</summary>
        internal static double GripScaleForTest = 1;

        internal static PullCurve CurveForTest(TrainCar loco) => CurveOf(loco);

        /// <summary>What a moving loco's wheels hold where it stands, by this reckoning and by the game's.</summary>
        internal static (double Own, double Game) GripForTest(TrainCar loco)
        {
            var slip = loco.SimController.wheelslipController;
            var rise = Math.Tan(Math.Asin(Mathf.Clamp(loco.transform.forward.y, -0.5f, 0.5f)));
            var drop = slip.wheelslip > 0 ? slip.wheelslipToAdhesionDrop.Evaluate(slip.wheelslip) : 1f;
            return (Grip(loco, slip) * TrainPull.GripOn(rise) * slip.SandCoef * drop, slip.TotalForceLimit);
        }
#endif
    }
}
