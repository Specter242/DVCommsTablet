using CommsTablet.Status;
using CommsTablet.Tablet;
using DV;

namespace CommsTablet.Pages
{
    /// <summary>
    /// A tab of the Train Status app (decision 25): CARS, the train drawn side
    /// on with each car's brakes and job and the picked car's details under
    /// it, or JOBS (CUTS until 1.1.0), a card for each taken job's next step and each cut. Both have the train's totals along the top. Drawn by <see cref="TabletTrainStatus"/>
    /// on the screen's layer for pages that draw themselves; it only reads.
    /// </summary>
    internal sealed class TrainStatusPage : TabletPage
    {
        internal enum Kind
        {
            Cars,
            Cuts,
            /// <summary>The approach to a cut and the spot on the job's track (#193).</summary>
            Spot,
            /// <summary>Supplies, condition and the pit stop (#200).</summary>
            Service,
            Overview,
        }

        internal readonly Kind Shows;

        /// <summary>The page of the list (JOBS) or of the drawn train (CARS) shown.</summary>
        internal int ListPage;

        /// <summary>How many pages it had at the last pass.</summary>
        internal int ListPages = 1;

        /// <summary>CARS: the car whose details are shown, one on the page shown; null until the first pass picks one.</summary>
        internal TrainCar Picked;
        internal TrainCar ServiceEngine;

        // Only pages belonging to this tablet may be opened by its overview.
        internal void Open(Kind? tab)
        {
            foreach (var page in Radio.Pages)
            {
                if ((tab.HasValue ? page is TrainStatusPage status && status.Shows == tab.Value : page is AheadPage)
                    && page.Available)
                {
                    Radio.Show(page);
                    return;
                }
            }
        }

        internal TrainStatusPage(TabletRadio radio, Kind shows) : base(radio) => Shows = shows;

        internal override string Name => "TRAIN STATUS";

        internal override string Tab => Shows == Kind.Cars ? "CARS" : Shows == Kind.Spot ? "SPOT" : Shows == Kind.Service ? "SERVICE" : Shows == Kind.Overview ? "OVERVIEW" : "JOBS";

        internal override string Label => "Train Status";

        internal override ICommsRadioMode Mode => null;

        internal override bool Available => WorldStreamingInit.IsLoaded && !UnloadWatcher.isUnloading;

        internal override int Selected => -1;

        internal override bool DrawsItself => true;

        internal override void Draw() => TabletTrainStatus.Draw(this);

 internal override float RefreshSeconds => Shows == Kind.Cuts ? 0f : Shows == Kind.Service || Shows == Kind.Overview ? 0.5f : 0.2f;

        internal string LastStatus = "";
        internal override string Status => LastStatus;

        /// <summary>The scroll wheel turns the pages.</summary>
        internal override bool Scrolled(bool forward) => TabletTrainStatus.Turn(this, forward ? 1 : -1);

        internal override void Refresh() { }

        internal override void Press(int tile) { }

        internal override void Capture() { }

        internal override void Reapply() { }
    }
}
