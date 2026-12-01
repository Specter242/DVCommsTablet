using System;
using System.Collections.Generic;

namespace CommsTablet.Core.Consist
{
    /// <summary>The outline a car is drawn with on the CARS tab's picture of the train.</summary>
    public enum CarShape
    {
        /// <summary>Anything not recognized: a plain box.</summary>
        Other,
        SteamLoco,
        /// <summary>Any loco without a firebox: diesel, electric, or battery.</summary>
        DieselLoco,
        Tender,
        /// <summary>Closed cars: boxcars, refrigerator and stock cars, autoracks.</summary>
        Boxcar,
        /// <summary>Open-topped bulk cars: hoppers and gondolas.</summary>
        Hopper,
        /// <summary>Flatbeds, and the nuclear flask car on its flat.</summary>
        Flatcar,
        Tank,
        /// <summary>Coaches and cabooses: a body with windows.</summary>
        Passenger,
    }

    /// <summary>Which outline a car gets, from what the game says it is.</summary>
    public static class CarShapes
    {
        /// <summary>
        /// The outline for a vehicle: a loco by whether it has a firebox, a
        /// tender as itself, any other car by words in its type's ID
        /// ("FlatbedStakes", "HopperCovered"), else <see cref="CarShape.Other"/>.
        /// </summary>
        public static CarShape Of(string typeId, bool loco, bool steam, bool tender)
        {
            if (loco)
                return steam ? CarShape.SteamLoco : CarShape.DieselLoco;
            if (tender)
                return CarShape.Tender;
            if (string.IsNullOrEmpty(typeId))
                return CarShape.Other;
            if (Has(typeId, "tender"))
                return CarShape.Tender;
            if (Has(typeId, "hopper") || Has(typeId, "gondola"))
                return CarShape.Hopper;
            if (Has(typeId, "tank"))
                return CarShape.Tank;
            if (Has(typeId, "flat") || Has(typeId, "flask"))
                return CarShape.Flatcar;
            if (Has(typeId, "box") || Has(typeId, "refrigerator") || Has(typeId, "reefer") || Has(typeId, "stock") || Has(typeId, "autorack"))
                return CarShape.Boxcar;
            if (Has(typeId, "passenger") || Has(typeId, "coach") || Has(typeId, "caboose"))
                return CarShape.Passenger;
            return CarShape.Other;
        }

        private static bool Has(string id, string word) => id.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }

 public static class TrainStrip
    {
        public const float PixelsPerMeter = 8f, MinWidth = 104f, MaxWidth = 176f;

        /// <summary>The coupler's gap between two cars, and the wider one where the air stops between them.</summary>
        public const float Gap = 14f, BrokenGap = 34f;

        public static float CarWidth(double length)
        {
            var w = double.IsNaN(length) ? MinWidth : length * PixelsPerMeter;
            return (float)Math.Max(MinWidth, Math.Min(MaxWidth, w));
        }

        /// <summary>The gap after car i: <paramref name="joints"/>[i] joins it to the next.</summary>
        public static float GapAfter(IReadOnlyList<JointFacts> joints, int i) =>
            joints != null && i >= 0 && i < joints.Count && joints[i].Stop != AirStop.None ? BrokenGap : Gap;

        /// <summary>
        /// Each car's width into <paramref name="widths"/> and the first car of
        /// each page into <paramref name="starts"/>: as many cars as fit in
        /// <paramref name="width"/>, at least one a page. Returns the pages
        /// (one, empty, for no cars).
        /// </summary>
        public static int Layout(IReadOnlyList<CarFacts> cars, IReadOnlyList<JointFacts> joints, float width, List<float> widths, List<int> starts)
        {
            widths.Clear();
            starts.Clear();
            starts.Add(0);
            var used = 0f;
            for (var i = 0; i < cars.Count; i++)
            {
                var w = CarWidth(cars[i].Length);
                widths.Add(w);
                var first = i == starts[starts.Count - 1];
                var need = first ? w : GapAfter(joints, i - 1) + w;
                if (!first && used + need > width)
                {
                    starts.Add(i);
                    used = w;
                }
                else
                    used += need;
            }
            return starts.Count;
        }

        /// <summary>The page car <paramref name="car"/> is on.</summary>
        public static int PageOf(IReadOnlyList<int> starts, int car)
        {
            var page = 0;
            for (var p = 1; p < starts.Count; p++)
                if (starts[p] <= car)
                    page = p;
            return page;
        }

        /// <summary>The last car on page <paramref name="page"/> of a train of <paramref name="count"/>.</summary>
        public static int LastOn(IReadOnlyList<int> starts, int page, int count) => page + 1 < starts.Count ? starts[page + 1] - 1 : count - 1;
    }
}
