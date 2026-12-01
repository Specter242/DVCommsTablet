using CommsTablet.Core.Routing;

namespace CommsTablet.Core.Ahead
{
    /// <summary>
    /// Which end of a train may lead the route Track Ahead shows (Ace on
    /// Discord, 2026-11-28: the view "flipflopping when traveling"). A
    /// search left free to pick either end can find the way leading off from
    /// the train's back end, the cheapest when the goal lies behind it. A
    /// train running the other way is not on that route; the search is made
    /// again every few seconds, and its rear end stands at the route's start
    /// for a moment after each, so the view turned to the route behind for
    /// that moment and back. A moving train's route is led by the end it
    /// moves toward, and a route led by the end it moves away from is not
    /// shown.
    /// </summary>
    public static class RouteLead
    {
        /// <summary>The speed under which a train counts as standing, in m/s.</summary>
        public const double Stopped = 1;

        /// <summary>
        /// The end a new search must let lead: the one a moving train moves
        /// toward, or null for a standing train, which may set off either way.
        /// </summary>
        public static ConsistEnd? ForSearch(double speedTowardA) =>
            speedTowardA > Stopped ? ConsistEnd.A : speedTowardA < -Stopped ? ConsistEnd.B : (ConsistEnd?)null;

        /// <summary>Whether a route led by this end can be shown: not while the train moves away from it.</summary>
        public static bool Shown(ConsistEnd leader, double speedTowardA) =>
            (leader == ConsistEnd.A ? speedTowardA : -speedTowardA) >= -Stopped;
    }
}
