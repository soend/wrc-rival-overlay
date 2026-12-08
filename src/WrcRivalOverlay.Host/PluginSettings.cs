using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Core.Stages;
using WrcRivalOverlay.Core.Tower;

namespace WrcRivalOverlay.Host
{
    /// <summary>
    /// The settings from the spec's Settings table, as both hosts save them with Json.NET. "Show test tower" is not
    /// here, because it is never saved as on. The RaceNet token is not here either: it never goes into the settings.
    /// </summary>
    public sealed class PluginSettings
    {
        public const int DefaultPort = 8889;

        private Dictionary<string, JToken?> _unknownKeys = new Dictionary<string, JToken?>();

        /// <summary>
        /// Keys in the settings file that this build does not know, written by a newer host. They are kept as they
        /// were and saved again, so an older host does not throw away a newer one's settings.
        /// </summary>
        [JsonExtensionData]
        public IDictionary<string, JToken?> UnknownKeys => _unknownKeys;

        public bool TowerOn { get; set; } = true;

        public int RivalsPerSide { get; set; } = 2;

        /// <summary>Sort a club rally tower's rows by rally time or by stage time.</summary>
        public TowerOrder TowerOrder { get; set; } = TowerOrder.RallyTime;

        /// <summary>The club to search alone, or null for all the Driver's clubs.</summary>
        public string? PinnedClubId { get; set; }

        /// <summary>Whether the tower follows Time Trial runs.</summary>
        public bool TimeTrialOn { get; set; } = true;

        /// <summary>Compare against the wet Time Trial board when true, the dry one otherwise.</summary>
        public bool TimeTrialWet { get; set; }

        /// <summary>Compare a Time Trial run against friends or against every player.</summary>
        public TimeTrialBoard TimeTrialBoard { get; set; } = TimeTrialBoard.Friends;

        /// <summary>The pinned club's name when it was pinned, so the screen can show it before RaceNet answers.</summary>
        public string? PinnedClubName { get; set; }

        /// <summary>
        /// The club of the rally matched last, so a tie between clubs can be settled after SimHub restarts. Not on the
        /// screen. Set by the tower, with <see cref="LastRallyId"/>.
        /// </summary>
        public string? LastClubId { get; set; }

        /// <summary>The rally matched last, in <see cref="LastClubId"/>.</summary>
        public string? LastRallyId { get; set; }

        /// <summary>The rally matched last, or null when either half is missing. Not saved: the two ids are.</summary>
        [JsonIgnore]
        public PreviousRally? LastRally => LastClubId != null && LastRallyId != null ? new PreviousRally(LastClubId, LastRallyId) : null;

        public OverlayCorner Corner { get; set; } = OverlayCorner.TopRight;

        public int OffsetX { get; set; } = 40;

        public int OffsetY { get; set; } = 40;

        /// <summary>50 to 200.</summary>
        public int SizePercent { get; set; } = 100;

        public string AheadColor { get; set; } = "#3ddc84";

        public string BehindColor { get; set; } = "#ff5a4d";

        public string HighlightColor { get; set; } = "#f84800";

        /// <summary>0 to 100.</summary>
        public int PanelOpacityPercent { get; set; } = 88;

        // Text sizes, each 50 to 200, as percentages of the page's own font sizes.

        public int TitleSizePercent { get; set; } = 100;

        public int HeadingsSizePercent { get; set; } = 100;

        public int NamesSizePercent { get; set; } = 100;

        public int PositionsSizePercent { get; set; } = 100;

        public int TimesSizePercent { get; set; } = 100;

        public int BottomLineSizePercent { get; set; } = 100;

        public const int MinTextSizePercent = 50;

        public const int MaxTextSizePercent = 200;

        /// <summary>0 to 120.</summary>
        public int ResultHoldSeconds { get; set; } = 15;

        /// <summary>Keep the finished tower up until the next run.</summary>
        public bool AlwaysShow { get; set; }

        /// <summary>Show the rally standings between club rally stages.</summary>
        public bool StandingsOn { get; set; }

        /// <summary>3 to 20.</summary>
        public int StandingsRows { get; set; } = 10;

        /// <summary>1024 to 65535.</summary>
        public int Port { get; set; } = DefaultPort;

        /// <summary>Whether RaceNet answers are saved for making test fixtures. Under Advanced.</summary>
        public bool SaveRaceNetData { get; set; }

        /// <summary>Drops the copy of <see cref="LastRally"/> that older builds saved. The two ids it was made from are loaded anyway.</summary>
        [OnDeserialized]
        internal void OnDeserialized(StreamingContext context) => _unknownKeys.Remove(nameof(LastRally));

        /// <summary>A copy that shares nothing with this one, unknown keys included.</summary>
        public PluginSettings Clone()
        {
            var copy = (PluginSettings)MemberwiseClone();
            copy._unknownKeys = _unknownKeys.ToDictionary(pair => pair.Key, pair => pair.Value?.DeepClone());
            return copy;
        }

        /// <summary>
        /// Brings every value into its range, so a hand-edited or old settings file can't break the tower. A colour
        /// that is not <c>#rgb</c> or <c>#rrggbb</c> goes back to its default.
        /// </summary>
        public PluginSettings Normalized()
        {
            var defaults = new PluginSettings();
            var s = Clone();
            s.RivalsPerSide = Clamp(s.RivalsPerSide, 1, 3);
            s.PinnedClubId = string.IsNullOrWhiteSpace(s.PinnedClubId) ? null : s.PinnedClubId!.Trim();
            if (s.PinnedClubId == null)
                s.PinnedClubName = null;
            s.LastClubId = string.IsNullOrWhiteSpace(s.LastClubId) ? null : s.LastClubId!.Trim();
            s.LastRallyId = string.IsNullOrWhiteSpace(s.LastRallyId) ? null : s.LastRallyId!.Trim();
            if (s.LastClubId == null || s.LastRallyId == null)
                (s.LastClubId, s.LastRallyId) = (null, null);
            if (!Enum.IsDefined(typeof(OverlayCorner), s.Corner))
                s.Corner = defaults.Corner;
            if (!Enum.IsDefined(typeof(TowerOrder), s.TowerOrder))
                s.TowerOrder = defaults.TowerOrder;
            if (!Enum.IsDefined(typeof(TimeTrialBoard), s.TimeTrialBoard))
                s.TimeTrialBoard = defaults.TimeTrialBoard;
            s.OffsetX = Clamp(s.OffsetX, 0, 1920);
            s.OffsetY = Clamp(s.OffsetY, 0, 1080);
            s.SizePercent = Clamp(s.SizePercent, 50, 200);
            s.AheadColor = ColorOr(s.AheadColor, defaults.AheadColor);
            s.BehindColor = ColorOr(s.BehindColor, defaults.BehindColor);
            s.HighlightColor = ColorOr(s.HighlightColor, defaults.HighlightColor);
            s.PanelOpacityPercent = Clamp(s.PanelOpacityPercent, 0, 100);
            s.TitleSizePercent = Clamp(s.TitleSizePercent, MinTextSizePercent, MaxTextSizePercent);
            s.HeadingsSizePercent = Clamp(s.HeadingsSizePercent, MinTextSizePercent, MaxTextSizePercent);
            s.NamesSizePercent = Clamp(s.NamesSizePercent, MinTextSizePercent, MaxTextSizePercent);
            s.PositionsSizePercent = Clamp(s.PositionsSizePercent, MinTextSizePercent, MaxTextSizePercent);
            s.TimesSizePercent = Clamp(s.TimesSizePercent, MinTextSizePercent, MaxTextSizePercent);
            s.BottomLineSizePercent = Clamp(s.BottomLineSizePercent, MinTextSizePercent, MaxTextSizePercent);
            s.ResultHoldSeconds = Clamp(s.ResultHoldSeconds, 0, 120);
            s.StandingsRows = Clamp(s.StandingsRows, TowerSettings.MinStandingsRows, TowerSettings.MaxStandingsRows);
            s.Port = Clamp(s.Port, 1024, 65535);
            return s;
        }

        /// <summary>The "Reset appearance" button: corner, distances, sizes, colours and opacity back to the defaults.</summary>
        public void ResetAppearance()
        {
            var d = new PluginSettings();
            Corner = d.Corner;
            OffsetX = d.OffsetX;
            OffsetY = d.OffsetY;
            SizePercent = d.SizePercent;
            AheadColor = d.AheadColor;
            BehindColor = d.BehindColor;
            HighlightColor = d.HighlightColor;
            PanelOpacityPercent = d.PanelOpacityPercent;
            TitleSizePercent = d.TitleSizePercent;
            HeadingsSizePercent = d.HeadingsSizePercent;
            NamesSizePercent = d.NamesSizePercent;
            PositionsSizePercent = d.PositionsSizePercent;
            TimesSizePercent = d.TimesSizePercent;
            BottomLineSizePercent = d.BottomLineSizePercent;
        }

        public OverlayAppearance ToAppearance() =>
            new OverlayAppearance(Corner, OffsetX, OffsetY, SizePercent / 100.0, AheadColor, BehindColor, HighlightColor,
                PanelOpacityPercent / 100.0, new OverlayTextSizes(TitleSizePercent / 100.0, HeadingsSizePercent / 100.0,
                    NamesSizePercent / 100.0, PositionsSizePercent / 100.0, TimesSizePercent / 100.0, BottomLineSizePercent / 100.0));

        public TowerSettings ToTowerSettings() => new TowerSettings
        {
            TowerOn = TowerOn,
            RivalsPerSide = RivalsPerSide,
            TowerOrder = TowerOrder,
            PinnedClubId = PinnedClubId,
            TimeTrialOn = TimeTrialOn,
            TimeTrialWet = TimeTrialWet,
            TimeTrialBoard = TimeTrialBoard,
            ResultHold = TimeSpan.FromSeconds(ResultHoldSeconds),
            AlwaysShow = AlwaysShow,
            StandingsOn = StandingsOn,
            StandingsRows = StandingsRows,
            Appearance = ToAppearance(),
            SaveRaceNetData = SaveRaceNetData,
        };

        public static bool IsColor(string? text) => text != null && ColorPattern.IsMatch(text);

        private static readonly Regex ColorPattern = new Regex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$");

        private static string ColorOr(string? text, string fallback) => IsColor(text?.Trim()) ? text!.Trim().ToLowerInvariant() : fallback;

        private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    }
}
