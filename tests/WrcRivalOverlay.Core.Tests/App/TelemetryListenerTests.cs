using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using WrcRivalOverlay.App.Logic;

namespace WrcRivalOverlay.Core.Tests.App;

/// <summary>The listener on a real loopback socket. The tests send it packets themselves.</summary>
public sealed class TelemetryListenerTests : IDisposable
{
    private readonly BlockingCollection<byte[]> _received = new();
    private readonly UdpClient _sender = new(new IPEndPoint(IPAddress.Loopback, 0));

    public void Dispose()
    {
        _sender.Dispose();
        _received.Dispose();
    }

    private TelemetryListener Open(int port = 0)
    {
        var listener = TelemetryListener.TryOpen(port, _received.Add, out var error);
        Assert.Null(error);
        return listener!;
    }

    private void Send(int port, params byte[] bytes) => _sender.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Loopback, port));

    private byte[]? Next(int milliseconds = 5000) => _received.TryTake(out var bytes, milliseconds) ? bytes : null;

    [Fact]
    public void Each_datagram_reaches_the_callback_whole_and_in_order()
    {
        using var listener = Open();
        Assert.NotEqual(0, listener.Port);

        Send(listener.Port, 1, 2, 3);
        Send(listener.Port, new byte[35]);
        Send(listener.Port, 9);

        Assert.Equal(new byte[] { 1, 2, 3 }, Next());
        Assert.Equal(new byte[35], Next());
        Assert.Equal(new byte[] { 9 }, Next());
    }

    [Fact]
    public void A_port_another_socket_holds_cannot_be_opened_and_says_why()
    {
        using var first = Open();

        var second = TelemetryListener.TryOpen(first.Port, _ => { }, out var error);

        Assert.Null(second);
        Assert.StartsWith($"Port {first.Port} could not be opened: ", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void A_port_out_of_range_is_refused_before_any_socket_is_made(int port)
    {
        var listener = TelemetryListener.TryOpen(port, _ => { }, out var error);

        Assert.Null(listener);
        Assert.Equal($"Port {port} could not be opened: it is not between 0 and 65535.", error);
    }

    [Fact]
    public void After_dispose_nothing_more_arrives_and_the_port_is_free_again()
    {
        var listener = Open();
        var port = listener.Port;
        Send(port, 1);
        Assert.NotNull(Next());

        listener.Dispose();
        Send(port, 2);

        Assert.Null(Next(300));
        using var again = Open(port);
        Assert.Equal(port, again.Port);
    }

    [Fact]
    public void Dispose_can_be_called_from_the_callback_and_twice()
    {
        TelemetryListener? listener = null;
        using var done = new ManualResetEventSlim();
        listener = TelemetryListener.TryOpen(0, _ =>
        {
            listener!.Dispose();
            done.Set();
        }, out _)!;

        Send(listener.Port, 1);

        Assert.True(done.Wait(5000));
        listener.Dispose();
    }
}
