using System;

namespace CommsTablet.Core.Ahead
{
    /// <summary>
    /// A track kept in a save (#503): its number in the world's list, and
    /// its name and length to know it by, as another map, or one a mod has
    /// changed, numbers its tracks otherwise.
    /// </summary>
    public readonly struct SavedPlace
    {
        /// <summary>Two lengths this near are one track's, in meters.</summary>
        private const double Near = 1;

        public readonly int Track;
        public readonly string Name;
        public readonly double Length;

        public SavedPlace(int track, string name, double length)
        {
            Track = track;
            Name = name;
            Length = length;
        }

        /// <summary>
        /// The track's number in this world: the one saved if it is still that
        /// track, else the only one of its name and length; null if there is
        /// none, or no telling which.
        /// </summary>
        public int? Find(int count, Func<int, string> name, Func<int, double> length)
        {
            var place = this;
            bool Is(int t) => string.Equals(name(t), place.Name, StringComparison.Ordinal) && Math.Abs(length(t) - place.Length) <= Near;
            if (Track >= 0 && Track < count && Is(Track))
                return Track;
            int? found = null;
            for (var t = 0; t < count; t++)
            {
                if (!Is(t))
                    continue;
                if (found.HasValue)
                    return null;
                found = t;
            }
            return found;
        }
    }
}
