using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// A UDP socket on <c>127.0.0.1</c> that hands every datagram it receives to a callback, on a thread of its own.
    /// The game sends to this address only, so no other machine can reach it.
    /// </summary>
    public sealed class TelemetryListener : IDisposable
    {
        private readonly Socket _socket;
        private readonly Action<byte[]> _received;
        private readonly Thread _thread;
        private int _disposed;

        private TelemetryListener(Socket socket, Action<byte[]> received)
        {
            _socket = socket;
            _received = received;
            Port = ((IPEndPoint)socket.LocalEndPoint!).Port;
            _thread = new Thread(Receive) { IsBackground = true, Name = "Telemetry listener" };
            _thread.Start();
        }

        /// <summary>The port it listens on. The one asked for, or the one picked when 0 was asked for.</summary>
        public int Port { get; }

        /// <summary>
        /// Opens the port and starts receiving. Returns null when the port cannot be opened, with the reason in
        /// <paramref name="error"/>, such as another program using it.
        /// </summary>
        /// <param name="port">1 to 65535, or 0 for any free port.</param>
        /// <param name="received">
        /// Gets each datagram whole, in the order they arrive, on the listener's thread. An exception from it ends the app,
        /// as on any thread, so it must handle its own.
        /// </param>
        public static TelemetryListener? TryOpen(int port, Action<byte[]> received, out string? error)
        {
            // Checked before the socket exists: the end point would throw for it, past the catch below.
            if (port < IPEndPoint.MinPort || port > IPEndPoint.MaxPort)
            {
                error = $"Port {port} could not be opened: it is not between {IPEndPoint.MinPort} and {IPEndPoint.MaxPort}.";
                return null;
            }
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                // Stops another program from taking the same port alongside this one, which Windows otherwise allows.
                socket.ExclusiveAddressUse = true;
                socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            }
            catch (SocketException e)
            {
                socket.Dispose();
                error = $"Port {port} could not be opened: {e.Message}";
                return null;
            }
            error = null;
            return new TelemetryListener(socket, received);
        }

        private void Receive()
        {
            // The largest datagram UDP carries, so none is cut short.
            var buffer = new byte[65535];
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            while (Volatile.Read(ref _disposed) == 0)
            {
                int length;
                try
                {
                    length = _socket.ReceiveFrom(buffer, ref from);
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset && Volatile.Read(ref _disposed) == 0)
                {
                    // Windows reports a failed earlier send to this socket here. Nothing was lost.
                    continue;
                }
                catch (Exception e) when (e is SocketException || e is ObjectDisposedException)
                {
                    // Dispose closed the socket.
                    return;
                }
                if (Volatile.Read(ref _disposed) != 0)
                    return;
                var datagram = new byte[length];
                Buffer.BlockCopy(buffer, 0, datagram, 0, length);
                _received(datagram);
            }
        }

        /// <summary>
        /// Closes the port. Once this returns, the callback is not called again, unless this is called from the callback
        /// itself, which may then finish.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _socket.Dispose();
            if (Thread.CurrentThread != _thread)
                _thread.Join();
        }
    }
}
