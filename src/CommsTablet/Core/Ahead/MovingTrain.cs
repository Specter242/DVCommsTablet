using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Ahead
{
    /// <summary>A stretch of track under a car that moves, and its speed toward the track's End, in m/s.</summary>
    public readonly struct MovingSpan
    {
        public readonly int Track;
        public readonly double Low, High, Speed;

        public MovingSpan(int track, double from, double to, double speed)
        {
            Track = track;
            Low = Math.Min(from, to);
            High = Math.Max(from, to);
            Speed = speed;
        }
    }

    /// <summary>The first train that moves on the line ahead (#501).</summary>
    public readonly struct MovingTrain
    {
        /// <summary>From the front of the player's train to its nearest car, in meters.</summary>
        public readonly double Meters;

        /// <summary>Its speed along the way ahead, in m/s: below zero, it comes this way.</summary>
        public readonly double Speed;

        public MovingTrain(double meters, double speed)
        {
            Meters = meters;
            Speed = speed;
        }

        public bool Coming => Speed < 0;

        /// <summary>The nearest on a path past its front, or null. A route may cross a track twice: the first time counts.</summary>
        public static MovingTrain? First(AheadPath path, double nose, IReadOnlyList<MovingSpan> moving)
        {
            MovingTrain? first = null;
            foreach (var leg in path.Legs)
            {
                if (leg.End <= nose)
                    continue;
                var from = Math.Max(nose, leg.Start);
                if (first.HasValue && first.Value.Meters <= from - nose)
                    break;
                var at = leg.OffsetAt(from);
                foreach (var span in moving)
                {
                    if (span.Track != leg.Track || (leg.RunsForward ? span.High < at : span.Low > at))
                        continue;
                    var gap = Math.Max(0, leg.RunsForward ? span.Low - at : at - span.High);
                    if (gap <= leg.End - from && !(first?.Meters <= from - nose + gap))
                        first = new MovingTrain(from - nose + gap, leg.RunsForward ? span.Speed : -span.Speed);
                }
            }
            return first;
        }
    }
}
