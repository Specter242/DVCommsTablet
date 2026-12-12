using CommsTablet.Status;
using CommsTablet.Tablet;
using DV;

namespace CommsTablet.Pages
{
 internal sealed class StationBoardPage : TabletPage
    {
        internal enum Kind
        {
            Board,
            Incoming,
        }

        internal readonly Kind Shows;

        /// <summary>The page of lanes (BOARD) or rows (INCOMING) shown.</summary>
        internal int ListPage;

        internal int ListPages = 1;

        internal StationBoardPage(TabletRadio radio, Kind shows) : base(radio) => Shows = shows;

        internal override string Name => "STATIONS";

        internal override string Tab => Shows == Kind.Board ? "BOARD" : "INCOMING";

        internal override string Label => "Stations";

        internal override ICommsRadioMode Mode => null;

        internal override bool Available => WorldStreamingInit.IsLoaded && !UnloadWatcher.isUnloading && MurphyOpsLink.TryEngine(out _, out _, out _);

        internal override int Selected => -1;

        internal override bool DrawsItself => true;

        internal override void Draw() => TabletStationBoard.Draw(this);

        /// <summary>Twice a second, so a car set out or serviced shows soon; the line itself is read once a second.</summary>
        internal override float RefreshSeconds => 0.5f;

        internal string LastStatus = "";
        internal override string Status => LastStatus;

        internal override void Opened() => TabletStationBoard.Opened(this);

        /// <summary>The scroll wheel turns the pages.</summary>
        internal override bool Scrolled(bool forward) => TabletStationBoard.Turn(this, forward ? 1 : -1);

        internal override void Refresh() { }

        internal override void Press(int tile) { }

        internal override void Capture() { }

        internal override void Reapply() { }
    }
}
