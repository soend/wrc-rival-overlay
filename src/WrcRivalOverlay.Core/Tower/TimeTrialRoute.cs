namespace WrcRivalOverlay.Core.Tower
{
    /// <summary>The Time Trial route, surface and board a run is compared on, for the status line.</summary>
    public sealed class TimeTrialRoute
    {
        public TimeTrialRoute(int routeId, string? routeName, bool wet, bool everyone)
        {
            RouteId = routeId;
            RouteName = routeName;
            Wet = wet;
            Everyone = everyone;
        }

        public int RouteId { get; }

        /// <summary>Null until RaceNet's route names are held.</summary>
        public string? RouteName { get; }

        public bool Wet { get; }

        /// <summary>True against the board of everyone, false against the friends board.</summary>
        public bool Everyone { get; }

        internal bool SameAs(TimeTrialRoute? other) =>
            other != null && RouteId == other.RouteId && RouteName == other.RouteName && Wet == other.Wet && Everyone == other.Everyone;
    }
}
