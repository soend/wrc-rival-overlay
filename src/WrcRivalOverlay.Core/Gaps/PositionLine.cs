namespace WrcRivalOverlay.Core.Gaps
{
    /// <summary>Whether a place is known, or only known to be at most or at least that.</summary>
    public enum PlaceBound
    {
        Exact,

        /// <summary>Faster than every time on the page held, so the place is this one or higher.</summary>
        OrBetter,

        /// <summary>Slower than every time on the page held, with more of the board after it.</summary>
        OrWorse,
    }

    /// <summary>The Driver's projected place in the rally, and the place going into the stage.</summary>
    public sealed class PositionLine
    {
        public PositionLine(int position, int? goingIn, int? outOf = null, PlaceBound bound = PlaceBound.Exact)
        {
            Position = position;
            GoingIn = goingIn;
            OutOf = outOf;
            Bound = bound;
        }

        public int Position { get; }

        /// <summary>The Driver's place after the previous stage. Null on a rally's first stage.</summary>
        public int? GoingIn { get; }

        /// <summary>In a Time Trial, how many drivers the place is among: everyone on the board and the Driver. Null in a club rally.</summary>
        public int? OutOf { get; }

        /// <summary>Exact on a friends board, which is whole. On one page of the board of everyone, a time off either end is a bound.</summary>
        public PlaceBound Bound { get; }
    }
}
