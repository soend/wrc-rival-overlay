using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace WrcRivalOverlay.Core.Overlay
{
    public enum OverlayPhase
    {
        [EnumMember(Value = "hidden")] Hidden,
        [EnumMember(Value = "before-first-split")] BeforeFirstSplit,
        [EnumMember(Value = "running")] Running,
        [EnumMember(Value = "finished")] Finished,

        /// <summary>Between stages: the rally standings, or a stage's times, in place of the tower.</summary>
        [EnumMember(Value = "standings")] Standings,
    }

    /// <summary>What a standings board ranks.</summary>
    public enum OverlayStandingsOf
    {
        /// <summary>Rally totals after a stage.</summary>
        [EnumMember(Value = "rally")] Rally,

        /// <summary>One stage's times, before the Driver has a rally total.</summary>
        [EnumMember(Value = "stage")] Stage,
    }

    public enum OverlaySource
    {
        [EnumMember(Value = "live")] Live,
        [EnumMember(Value = "test")] Test,
    }

    public enum OverlayMode
    {
        [EnumMember(Value = "club")] Club,
        [EnumMember(Value = "time-trial")] TimeTrial,
    }

    /// <summary>What a club rally tower's rows are sorted by.</summary>
    public enum OverlayOrder
    {
        [EnumMember(Value = "rally")] Rally,
        [EnumMember(Value = "stage")] Stage,
    }

    /// <summary>Who a Time Trial place is among.</summary>
    public enum OverlayAmong
    {
        [EnumMember(Value = "friends")] Friends,
        [EnumMember(Value = "everyone")] Everyone,
    }

    /// <summary>A place known only as a limit, at the end of the page of the board held.</summary>
    public enum OverlayBound
    {
        [EnumMember(Value = "or-better")] OrBetter,
        [EnumMember(Value = "or-worse")] OrWorse,
    }

    public enum OverlayCorner
    {
        [EnumMember(Value = "top-left")] TopLeft,
        [EnumMember(Value = "top-right")] TopRight,
        [EnumMember(Value = "bottom-left")] BottomLeft,
        [EnumMember(Value = "bottom-right")] BottomRight,
    }

    /// <summary>
    /// Everything the overlay page draws, pushed whole on every change. The JSON shape is the one in the
    /// spec's Overlay state section. Null fields are left out, except blank gaps, which are written as null.
    /// </summary>
    public sealed class OverlayState
    {
        public const int CurrentVersion = 1;

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Converters = { new StringEnumConverter() },
        };

        public OverlayState(
            OverlayPhase phase,
            OverlaySource source,
            OverlayStage? stage,
            IReadOnlyList<OverlayRow>? rows,
            OverlayPositionLine? positionLine,
            int splitSeq,
            OverlayAppearance? appearance,
            OverlayMode mode = OverlayMode.Club,
            string? notice = null,
            OverlayOrder order = OverlayOrder.Rally,
            OverlayStandings? standings = null)
        {
            Standings = standings;
            Notice = notice;
            Order = order == OverlayOrder.Rally ? (OverlayOrder?)null : order;
            Mode = mode == OverlayMode.Club ? (OverlayMode?)null : mode;
            Phase = phase;
            Source = source;
            Stage = stage;
            Rows = rows;
            PositionLine = positionLine;
            SplitSeq = splitSeq;
            Appearance = appearance;
        }

        /// <summary>The standings board drawn between stages, in the tower's place and look.</summary>
        public static OverlayState ShowStandings(OverlaySource source, OverlayStage stage, OverlayStandings standings,
            OverlayAppearance? appearance, int splitSeq = 0) =>
            new OverlayState(OverlayPhase.Standings, source, stage, null, null, splitSeq, appearance, standings: standings);

        /// <summary>A state that draws nothing.</summary>
        public static OverlayState Hidden(OverlaySource source, int splitSeq = 0) =>
            new OverlayState(OverlayPhase.Hidden, source, null, null, null, splitSeq, null);

        /// <summary>A hidden state with a short message drawn in the tower's place, in the tower's look.</summary>
        public static OverlayState WithNotice(OverlaySource source, string notice, OverlayAppearance? appearance, int splitSeq = 0) =>
            new OverlayState(OverlayPhase.Hidden, source, null, null, null, splitSeq, appearance, notice: notice);

        [SuppressMessage("Performance", "CA1822:Mark members as static",
            Justification = "Newtonsoft writes instance properties only, and the page reads version from the JSON.")]
        public int Version => CurrentVersion;

        public OverlayPhase Phase { get; }

        public OverlaySource Source { get; }

        /// <summary>
        /// Left out for a club rally, so that state reads as it always has. In a Time Trial the page draws one gap
        /// column and words the position line for a friends board.
        /// </summary>
        public OverlayMode? Mode { get; }

        /// <summary>
        /// <c>stage</c> when a club rally tower's rows are sorted by stage gap. Left out for rally order and in a Time
        /// Trial, so those states read as they always have. The page marks the column the rows are sorted by.
        /// </summary>
        public OverlayOrder? Order { get; }

        public OverlayStage? Stage { get; }

        /// <summary>In display order: by overall gap, or by stage gap when the Driver chose that, with the Driver's row among the rivals.</summary>
        public IReadOnlyList<OverlayRow>? Rows { get; }

        /// <summary>Only with the standings phase: the board drawn in the tower's place.</summary>
        public OverlayStandings? Standings { get; }

        /// <summary>Null when the standings it needs are not held. The tower then shows without the line.</summary>
        public OverlayPositionLine? PositionLine { get; }

        /// <summary>Rises by one at every split crossing, the finish included.</summary>
        public int SplitSeq { get; }

        public OverlayAppearance? Appearance { get; }

        /// <summary>
        /// Only with the hidden phase: a short message the page draws where the tower would be, such as why the tower is
        /// missing when the Driver has to act. Left out when there is none.
        /// </summary>
        public string? Notice { get; }

        public string ToJson() => JsonConvert.SerializeObject(this, Settings);
    }

    public sealed class OverlayStage
    {
        public OverlayStage(string label, int splitsTotal, int splitsDone)
        {
            Label = label;
            SplitsTotal = splitsTotal;
            SplitsDone = splitsDone;
        }

        /// <summary>Such as "SS2 Metsalaane".</summary>
        public string Label { get; }

        public int SplitsTotal { get; }

        /// <summary>Splits crossed so far. Equals <see cref="SplitsTotal"/> at the finish.</summary>
        public int SplitsDone { get; }
    }

    /// <summary>
    /// One row of the tower. A rival's row carries its two gaps, the Driver's row the Driver's own time
    /// at the last split. A gap is the Driver's time minus the rival's, so negative means the Driver is ahead.
    /// </summary>
    public sealed class OverlayRow
    {
        private OverlayRow(int position, string name, bool isDriver, long? stageGapMs, long? overallGapMs, long? stageTimeMs)
        {
            Position = position;
            Name = name;
            IsDriver = isDriver;
            StageGapMs = stageGapMs;
            OverallGapMs = overallGapMs;
            StageTimeMs = stageTimeMs;
        }

        public static OverlayRow Rival(int position, string name, long? stageGapMs, long? overallGapMs) =>
            new OverlayRow(position, name, false, stageGapMs, overallGapMs, null);

        /// <param name="stageTimeMs">The Driver's time at the last split, or null before the first split.</param>
        public static OverlayRow Driver(int position, string name, long? stageTimeMs) =>
            new OverlayRow(position, name, true, null, null, stageTimeMs);

        /// <summary>The place in the rally implied by the row order and the going-in standings.</summary>
        public int Position { get; }

        /// <summary>As RaceNet gives it. The page inserts it as text, never as HTML.</summary>
        public string Name { get; }

        public bool IsDriver { get; }

        [JsonProperty(NullValueHandling = NullValueHandling.Include)]
        public long? StageGapMs { get; }

        [JsonProperty(NullValueHandling = NullValueHandling.Include)]
        public long? OverallGapMs { get; }

        [JsonProperty(NullValueHandling = NullValueHandling.Include)]
        public long? StageTimeMs { get; }

        // Newtonsoft calls these by name: gaps belong to rival rows, the stage time to the Driver's row.
        public bool ShouldSerializeStageGapMs() => !IsDriver;

        public bool ShouldSerializeOverallGapMs() => !IsDriver;

        public bool ShouldSerializeStageTimeMs() => IsDriver;
    }

    /// <summary>A standings board: the top of a board, and the Driver's own row after them when the Driver is lower.</summary>
    public sealed class OverlayStandings
    {
        public OverlayStandings(OverlayStandingsOf of, IReadOnlyList<OverlayStandingsRow> rows)
        {
            Of = of;
            Rows = rows;
        }

        public OverlayStandingsOf Of { get; }

        /// <summary>In place order.</summary>
        public IReadOnlyList<OverlayStandingsRow> Rows { get; }
    }

    /// <summary>One driver on a standings board. Times are whole milliseconds.</summary>
    public sealed class OverlayStandingsRow
    {
        public OverlayStandingsRow(int position, string name, bool isDriver, long timeMs, long? gapMs)
        {
            Position = position;
            Name = name;
            IsDriver = isDriver;
            TimeMs = timeMs;
            GapMs = gapMs;
        }

        public int Position { get; }

        /// <summary>As RaceNet gives it. The page inserts it as text, never as HTML.</summary>
        public string Name { get; }

        public bool IsDriver { get; }

        /// <summary>The rally total, or the stage time on a board of one stage's times.</summary>
        public long TimeMs { get; }

        /// <summary>Behind the leader. Null on the leader's row.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Include)]
        public long? GapMs { get; }
    }

    public sealed class OverlayPositionLine
    {
        public OverlayPositionLine(int position, int? goingIn, int? outOf = null, OverlayAmong? among = null, OverlayBound? bound = null)
        {
            Position = position;
            GoingIn = goingIn;
            OutOf = outOf;
            Among = among;
            Bound = bound;
        }

        /// <summary>In a Time Trial, the number of drivers the place is among. Left out in a club rally.</summary>
        public int? OutOf { get; }

        /// <summary>"everyone" in a Time Trial against every player. Left out for friends and in a club rally.</summary>
        public OverlayAmong? Among { get; }

        /// <summary>Set when the place is only a limit. Left out when it is exact.</summary>
        public OverlayBound? Bound { get; }

        /// <summary>The Driver's projected place in the rally.</summary>
        public int Position { get; }

        /// <summary>The Driver's place after the previous stage. Null on a rally's first stage.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Include)]
        public int? GoingIn { get; }
    }

    /// <summary>The tower's look, from the appearance settings.</summary>
    public sealed class OverlayAppearance
    {
        public OverlayAppearance(
            OverlayCorner corner,
            int offsetX,
            int offsetY,
            double scale,
            string aheadColor,
            string behindColor,
            string highlightColor,
            double panelOpacity,
            OverlayTextSizes? textSizes = null)
        {
            TextSizes = textSizes ?? OverlayTextSizes.Default;
            Corner = corner;
            OffsetX = offsetX;
            OffsetY = offsetY;
            Scale = scale;
            AheadColor = aheadColor;
            BehindColor = behindColor;
            HighlightColor = highlightColor;
            PanelOpacity = panelOpacity;
        }

        /// <summary>The defaults in the spec's Settings table.</summary>
        public static readonly OverlayAppearance Default =
            new OverlayAppearance(OverlayCorner.TopRight, 40, 40, 1.0, "#3ddc84", "#ff5a4d", "#f84800", 0.88);

        public OverlayCorner Corner { get; }

        /// <summary>Pixels from the corner's side edge, on a 1920 by 1080 canvas.</summary>
        public int OffsetX { get; }

        /// <summary>Pixels from the corner's top or bottom edge, on a 1920 by 1080 canvas.</summary>
        public int OffsetY { get; }

        /// <summary>1.0 is 100%.</summary>
        public double Scale { get; }

        /// <summary>For negative gaps.</summary>
        public string AheadColor { get; }

        /// <summary>For positive gaps.</summary>
        public string BehindColor { get; }

        /// <summary>The Driver's row and the tower's edge.</summary>
        public string HighlightColor { get; }

        /// <summary>0 to 1.</summary>
        public double PanelOpacity { get; }

        public OverlayTextSizes TextSizes { get; }
    }

    /// <summary>
    /// Font sizes as factors of the page's own, 1.0 for the default look. Rows, columns and the panel grow and shrink
    /// with them, so nothing clips. <see cref="OverlayAppearance.Scale"/> then scales the whole tower on top.
    /// </summary>
    public sealed class OverlayTextSizes
    {
        public OverlayTextSizes(double title, double headings, double names, double positions, double times, double bottomLine)
        {
            Title = title;
            Headings = headings;
            Names = names;
            Positions = positions;
            Times = times;
            BottomLine = bottomLine;
        }

        public static readonly OverlayTextSizes Default = new OverlayTextSizes(1.0, 1.0, 1.0, 1.0, 1.0, 1.0);

        /// <summary>The stage or rally name in the header.</summary>
        public double Title { get; }

        /// <summary>The line under the header: split progress or the standings line, and the column headings.</summary>
        public double Headings { get; }

        /// <summary>Driver names in the rows.</summary>
        public double Names { get; }

        /// <summary>The place numbers in the white boxes.</summary>
        public double Positions { get; }

        /// <summary>Times and gaps in the rows, and the columns that hold them.</summary>
        public double Times { get; }

        /// <summary>The position line under the rows, and notices drawn in the tower's place.</summary>
        public double BottomLine { get; }
    }
}
