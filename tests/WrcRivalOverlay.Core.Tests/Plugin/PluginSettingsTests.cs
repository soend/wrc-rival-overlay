using Newtonsoft.Json;
using WrcRivalOverlay.Core.Gaps;
using WrcRivalOverlay.Core.Overlay;
using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

public class PluginSettingsTests
{
    [Fact]
    public void Defaults_are_the_specs()
    {
        var s = new PluginSettings();

        Assert.True(s.TowerOn);
        Assert.Equal(2, s.RivalsPerSide);
        Assert.Null(s.PinnedClubId);
        Assert.Equal(15, s.ResultHoldSeconds);
        Assert.Equal(8889, s.Port);
        Assert.False(s.SaveRaceNetData);
        Assert.Equal(TowerOrder.RallyTime, s.TowerOrder);
        Assert.False(s.AlwaysShow);
        Assert.False(s.StandingsOn);
        Assert.Equal(10, s.StandingsRows);
        Assert.Equal(OverlayAppearance.Default.ToJsonish(), s.ToAppearance().ToJsonish());
    }

    [Fact]
    public void Out_of_range_values_are_brought_into_range()
    {
        var s = new PluginSettings
        {
            RivalsPerSide = 9,
            OffsetX = -5,
            OffsetY = 5000,
            SizePercent = 10,
            PanelOpacityPercent = 140,
            ResultHoldSeconds = 500,
            Port = 80,
            Corner = (OverlayCorner)42,
            TowerOrder = (TowerOrder)42,
            StandingsRows = 50,
            PinnedClubId = "  ",
            PinnedClubName = "Old",
        }.Normalized();

        Assert.Equal(3, s.RivalsPerSide);
        Assert.Equal(0, s.OffsetX);
        Assert.Equal(1080, s.OffsetY);
        Assert.Equal(50, s.SizePercent);
        Assert.Equal(100, s.PanelOpacityPercent);
        Assert.Equal(120, s.ResultHoldSeconds);
        Assert.Equal(1024, s.Port);
        Assert.Equal(OverlayCorner.TopRight, s.Corner);
        Assert.Equal(TowerOrder.RallyTime, s.TowerOrder);
        Assert.Equal(20, s.StandingsRows);
        Assert.Equal(3, new PluginSettings { StandingsRows = 0 }.Normalized().StandingsRows);
        Assert.Null(s.PinnedClubId);
        Assert.Null(s.PinnedClubName);
        Assert.Equal(1, new PluginSettings { RivalsPerSide = 0, Port = 70000 }.Normalized().RivalsPerSide);
        Assert.Equal(65535, new PluginSettings { Port = 70000 }.Normalized().Port);
    }

    [Theory]
    [InlineData("#ABCDEF", "#abcdef")]
    [InlineData(" #abc ", "#abc")]
    [InlineData("red", "#3ddc84")]
    [InlineData("#12345", "#3ddc84")]
    [InlineData("#3ddc84;background:url(x)", "#3ddc84")]
    [InlineData(null, "#3ddc84")]
    public void A_colour_must_be_hex_or_it_goes_back_to_the_default(string? given, string kept)
    {
        Assert.Equal(kept, new PluginSettings { AheadColor = given! }.Normalized().AheadColor);
    }

    [Fact]
    public void Reset_appearance_leaves_the_other_settings_alone()
    {
        var s = new PluginSettings
        {
            TowerOn = false,
            RivalsPerSide = 3,
            PinnedClubId = "10002",
            ResultHoldSeconds = 30,
            Port = 9000,
            Corner = OverlayCorner.BottomLeft,
            OffsetX = 1,
            OffsetY = 2,
            SizePercent = 150,
            AheadColor = "#000000",
            BehindColor = "#111111",
            HighlightColor = "#222222",
            PanelOpacityPercent = 10,
        };

        s.ResetAppearance();

        Assert.Equal(OverlayAppearance.Default.ToJsonish(), s.ToAppearance().ToJsonish());
        Assert.False(s.TowerOn);
        Assert.Equal(3, s.RivalsPerSide);
        Assert.Equal("10002", s.PinnedClubId);
        Assert.Equal(30, s.ResultHoldSeconds);
        Assert.Equal(9000, s.Port);
    }

    [Fact]
    public void The_tower_gets_the_settings_it_reads()
    {
        var tower = new PluginSettings
        {
            TowerOn = false,
            RivalsPerSide = 1,
            PinnedClubId = "10002",
            ResultHoldSeconds = 5,
            Corner = OverlayCorner.BottomRight,
            SizePercent = 125,
            PanelOpacityPercent = 50,
            SaveRaceNetData = true,
            TowerOrder = TowerOrder.StageTime,
            AlwaysShow = true,
            StandingsOn = true,
            StandingsRows = 7,
        }.ToTowerSettings();

        Assert.False(tower.TowerOn);
        Assert.Equal(1, tower.RivalsPerSide);
        Assert.Equal("10002", tower.PinnedClubId);
        Assert.Equal(TimeSpan.FromSeconds(5), tower.ResultHold);
        Assert.Equal(OverlayCorner.BottomRight, tower.Appearance.Corner);
        Assert.Equal(1.25, tower.Appearance.Scale);
        Assert.Equal(0.5, tower.Appearance.PanelOpacity);
        Assert.True(tower.SaveRaceNetData);
        Assert.Equal(TowerOrder.StageTime, tower.TowerOrder);
        Assert.True(tower.AlwaysShow);
        Assert.True(tower.StandingsOn);
        Assert.Equal(7, tower.StandingsRows);
    }

    [Fact]
    public void Json_NET_round_trips_the_settings_as_SimHub_saves_them()
    {
        var s = new PluginSettings { TowerOn = false, PinnedClubId = "10002", PinnedClubName = "Club 02", Corner = OverlayCorner.BottomLeft, Port = 9100 };

        var json = JsonConvert.SerializeObject(s);
        var back = JsonConvert.DeserializeObject<PluginSettings>(json)!;

        Assert.Equal(JsonConvert.SerializeObject(back), json);
        Assert.DoesNotContain("Test", json);
        Assert.DoesNotContain("oken", json);
    }

    [Fact]
    public void A_settings_file_from_an_older_build_keeps_the_defaults_it_lacks()
    {
        var s = JsonConvert.DeserializeObject<PluginSettings>("""{"TowerOn":false}""")!;

        Assert.False(s.TowerOn);
        Assert.Equal(8889, s.Port);
        Assert.Equal("#f84800", s.HighlightColor);
    }
}

internal static class AppearanceText
{
    public static string ToJsonish(this OverlayAppearance a) =>
        $"{a.Corner} {a.OffsetX} {a.OffsetY} {a.Scale} {a.AheadColor} {a.BehindColor} {a.HighlightColor} {a.PanelOpacity}";
}
