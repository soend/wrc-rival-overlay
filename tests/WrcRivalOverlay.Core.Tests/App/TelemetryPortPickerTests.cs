using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

public class TelemetryPortPickerTests
{
    [Fact]
    public void The_first_choice_is_20888()
    {
        var picker = new TelemetryPortPicker(_ => true);

        Assert.Equal(20888, picker.Pick(Array.Empty<int>()));
    }

    [Fact]
    public void Ports_other_entries_use_and_ports_that_cannot_be_opened_are_skipped()
    {
        var tried = new List<int>();
        var picker = new TelemetryPortPicker(port =>
        {
            tried.Add(port);
            return port != 20889;
        });

        Assert.Equal(20891, picker.Pick(new[] { 20888, 20890, 29888 }));
        Assert.Equal(new[] { 20889, 20891 }, tried);
    }

    [Fact]
    public void Running_out_of_ports_is_an_error()
    {
        var picker = new TelemetryPortPicker(_ => false);

        Assert.Throws<InvalidOperationException>(() => picker.Pick(Array.Empty<int>()));
    }
}
