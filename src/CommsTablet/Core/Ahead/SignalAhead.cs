using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Ahead
{
    /// <summary>A signal beside the line: where, and which way the trains that read it run.</summary>
    public readonly struct LineSignal
    {
        public readonly int Track;
        public readonly double Offset;
        public readonly bool Forward;

        /// <param name="forward">Whether it is read by trains running toward the track's End.</param>
        public LineSignal(int track, double offset, bool forward)
        {
            Track = track;
            Offset = offset;
            Forward = forward;
        }
    }

    /// <summary>The next signal the train will read (#501).</summary>
    public readonly struct SignalAhead
    {
        /// <summary>From the front of the train, in meters.</summary>
        public readonly double Meters;

        /// <summary>Whether it forbids passing.</summary>
        public readonly bool Stop;

        /// <summary>Its place in the list.</summary>
        public readonly int Index;

        public SignalAhead(double meters, bool stop, int index)
        {
            Index = index;
            Meters = meters;
            Stop = stop;
        }

        /// <summary>DV Signals keeps those within 1,500 m of the player up to date: one farther on may show what is no longer so.</summary>
        public const double Farthest = 1500;

        /// <param name="shows">Whether a signal, by its place in the list, forbids passing; null for one that is off, which is passed over.</param>
        public static SignalAhead? First(AheadPath path, double nose, IReadOnlyList<LineSignal> signals, Func<int, bool?> shows)
        {
            foreach (var leg in path.Legs)
            {
                if (leg.End <= nose)
                    continue;
                if (leg.Start > nose + Farthest)
                    break;
                var from = Math.Max(nose, leg.Start);
                var at = leg.OffsetAt(from);
                var passed = new List<(double Meters, int Index)>();
                for (var i = 0; i < signals.Count; i++)
                {
                    var s = signals[i];
                    if (s.Track != leg.Track || s.Forward != leg.RunsForward)
                        continue;
                    var gap = leg.RunsForward ? s.Offset - at : at - s.Offset;
                    if (gap >= 0 && gap <= leg.End - from && from - nose + gap <= Farthest)
                        passed.Add((from - nose + gap, i));
                }
                passed.Sort((a, b) => a.Meters.CompareTo(b.Meters));
                foreach (var (meters, index) in passed)
                {
                    if (shows(index) is bool stop)
                        return new SignalAhead(meters, stop, index);
                }
            }
            return null;
        }
    }
}
