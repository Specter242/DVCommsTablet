using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Ahead
{
    /// <summary>
    /// The tracks the player keeps routes off (#500). A route takes one only
    /// where there is no other way, or where the train or its destination is
    /// on it.
    /// </summary>
    public sealed class AvoidedTracks
    {
        /// <summary>What running onto one costs, in meters of running: more than any way round on a map.</summary>
        public const double Cost = 100000;

        private readonly SortedDictionary<int, string> names = new SortedDictionary<int, string>();

        /// <summary>Counts up with every change.</summary>
        public int Revision { get; private set; }

        public int Count => names.Count;

        public IEnumerable<int> Tracks => names.Keys;

        public bool Contains(int track) => names.ContainsKey(track);

        public string NameOf(int track) => names.TryGetValue(track, out var name) ? name : null;

        public void Add(int track, string name)
        {
            if (names.ContainsKey(track))
                return;
            names[track] = name;
            Revision++;
        }

        public void Remove(int track)
        {
            if (names.Remove(track))
                Revision++;
        }

        public void Clear()
        {
            if (names.Count == 0)
                return;
            names.Clear();
            Revision++;
        }

        /// <summary>The cost of each track for a search, from a copy: the search runs on its own thread. Null with none to avoid.</summary>
        public Func<int, double> Penalty()
        {
            if (names.Count == 0)
                return null;
            var copy = new HashSet<int>(names.Keys);
            return track => copy.Contains(track) ? Cost : 0;
        }

        /// <summary>
        /// The name of the first avoided track still ahead on a route, past
        /// the one the train's front is on and short of the one it ends on;
        /// null when it keeps off them all.
        /// </summary>
        public string FirstOn(AheadPath path)
        {
            if (names.Count == 0 || path.Legs.Count == 0)
                return null;
            var last = path.Legs[path.Legs.Count - 1].Track;
            var under = -1;
            foreach (var leg in path.Legs)
            {
                if (leg.Start < path.RouteStart)
                    under = leg.Track;
                // At the very end of its track, the front's next leg starts where it stands.
                else if ((leg.Start > path.RouteStart || (under >= 0 && leg.Track != under)) && leg.Track != last && names.TryGetValue(leg.Track, out var name))
                    return name;
            }
            return null;
        }
    }
}
