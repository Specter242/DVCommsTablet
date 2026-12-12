using System;

namespace CommsTablet.Core.Ahead
{
    /// <summary>Spaces switch markers on the Track Ahead chart (#309).</summary>
    public static class GlyphRow
    {
        private const double Step = 2;

        /// <summary>
        /// Preserve order and center each cluster on its original positions.
        /// Reduce spacing within a cluster if the requested gap would move
        /// a mark more than <paramref name="most"/> pixels or exceed the row.
        /// </summary>
        /// <param name="at">The original marker positions in ascending order.</param>
        public static double[] Spread(double[] at, double gap, double most, double low, double high)
        {
            if (at.Length > 1)
                gap = Math.Min(gap, (high - low) / (at.Length - 1));
            var placed = Fit(at, 0, at.Length, gap, low, high);
            for (var first = 0; first < at.Length;)
            {
                var next = first + 1;
                while (next < at.Length && placed[next] - placed[next - 1] < gap + 1e-6)
                    next++;
                // A smaller gap only contracts the cluster, leaving its neighbors alone.
                var spacing = gap;
                while (spacing > 0 && Shift(at, placed, first, next) > most)
                {
                    spacing = Math.Max(0, spacing - Step);
                    Array.Copy(Fit(at, first, next - first, spacing, low, high), 0, placed, first, next - first);
                }
                first = next;
            }
            return placed;
        }

        private static double Shift(double[] at, double[] placed, int first, int next)
        {
            var most = 0.0;
            for (var i = first; i < next; i++)
                most = Math.Max(most, Math.Abs(placed[i] - at[i]));
            return most;
        }

        /// <summary>Least-squares fit with a minimum gap, using the pool adjacent violators algorithm.</summary>
        private static double[] Fit(double[] at, int first, int count, double gap, double low, double high)
        {
            // Subtract the cumulative gap to turn minimum spacing into a nondecreasing sequence.
            var means = new double[count];
            var sizes = new int[count];
            var pools = 0;
            for (var i = 0; i < count; i++)
            {
                means[pools] = at[first + i] - i * gap;
                sizes[pools++] = 1;
                while (pools > 1 && means[pools - 2] >= means[pools - 1])
                {
                    var size = sizes[pools - 2] + sizes[pools - 1];
                    means[pools - 2] = (means[pools - 2] * sizes[pools - 2] + means[pools - 1] * sizes[pools - 1]) / size;
                    sizes[pools - 2] = size;
                    pools--;
                }
            }
            var placed = new double[count];
            var n = 0;
            for (var p = 0; p < pools; p++)
                for (var k = 0; k < sizes[p]; k++, n++)
                    placed[n] = Math.Max(low, Math.Min(high - (count - 1) * gap, means[p])) + n * gap;
            return placed;
        }
    }
}
