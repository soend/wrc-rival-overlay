using System.Text.RegularExpressions;
using WrcRivalOverlay.Core.Overlay;

namespace WrcRivalOverlay.Core.Tests;

public class OverlayPageTests
{
    [Fact]
    public void The_page_is_one_file_that_loads_nothing_else()
    {
        var html = OverlayPage.Html;

        Assert.StartsWith("<!doctype html>", html);
        Assert.DoesNotContain("<link", html);
        Assert.DoesNotMatch(new Regex(@"<script[^>]*\bsrc="), html);
        // Every url() in the CSS is inline data, so the typeface needs no network or second request.
        Assert.All(Regex.Matches(html, @"url\(\s*[""']?([^""')]*)").Select(m => m.Groups[1].Value),
            target => Assert.StartsWith("data:font/woff2;base64,", target));
        Assert.Equal(4, Regex.Count(html, "@font-face"));
    }

    [Fact]
    public void The_page_listens_for_state_events_on_the_event_stream()
    {
        Assert.Contains("new EventSource(\"/events\")", OverlayPage.Html);
        Assert.Contains("addEventListener(\"state\"", OverlayPage.Html);
    }
}
