using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WrcRivalOverlay.Core.Overlay;

namespace WrcRivalOverlay.Web
{
    /// <summary>
    /// The local web server from the spec: the page at <c>/</c>, the state as server-sent events at <c>/events</c>
    /// and as JSON at <c>/state</c>. The plugin and the replay host each start one and publish every state to it.
    /// </summary>
    public sealed class OverlayServer : IDisposable
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private readonly IOverlayListener _listener;
        private readonly byte[] _page;
        private readonly string _pageVersion;
        private readonly TimeSpan _keepAlive;
        private readonly object _lock = new object();
        private readonly List<Listener> _listeners = new List<Listener>();
        private readonly CancellationTokenSource _stopping = new CancellationTokenSource();
        private string _state = OverlayState.Hidden(OverlaySource.Live).ToJson();

        private OverlayServer(IOverlayListener listener, string page, TimeSpan keepAlive)
        {
            _listener = listener;
            _page = Utf8.GetBytes(page);
            using (var sha = System.Security.Cryptography.SHA256.Create())
                _pageVersion = BitConverter.ToString(sha.ComputeHash(_page), 0, 8).Replace("-", "").ToLowerInvariant();
            _keepAlive = keepAlive;
        }

        /// <summary>How long an event stream may stay quiet before it gets a comment line, from the spec.</summary>
        public static readonly TimeSpan DefaultKeepAlive = TimeSpan.FromSeconds(15);

        public int Port => _listener.Port;

        /// <summary>
        /// A short hash of the page this server serves. Every event stream starts with it, so a page left open in
        /// Streamlabs across a plugin update can tell it is out of date and reload itself.
        /// </summary>
        public string PageVersion => _pageVersion;

        /// <summary>Starts answering requests on the listener, which the server then owns.</summary>
        /// <param name="page">The overlay page, normally <see cref="OverlayPage.Html"/>.</param>
        /// <param name="keepAlive">The longest quiet time on an event stream, <see cref="DefaultKeepAlive"/> if null.</param>
        public static OverlayServer Start(IOverlayListener listener, string page, TimeSpan? keepAlive = null)
        {
            var server = new OverlayServer(listener, page, keepAlive ?? DefaultKeepAlive);
            _ = server.AcceptLoop();
            return server;
        }

        /// <summary>Makes <paramref name="state"/> the current state. It returns at once, so it can be called under the tower's lock.</summary>
        public void Publish(OverlayState state)
        {
            var json = state.ToJson();
            lock (_lock)
            {
                _state = json;
                foreach (var listener in _listeners)
                    listener.Enqueue(json);
            }
        }

        public void Dispose()
        {
            _stopping.Cancel();
            _listener.Dispose();
        }

        private async Task AcceptLoop()
        {
            while (true)
            {
                IOverlayExchange exchange;
                try
                {
                    exchange = await _listener.AcceptAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }
                _ = Task.Run(() => Answer(exchange));
            }
        }

        private async Task Answer(IOverlayExchange exchange)
        {
            using (exchange)
            {
                try
                {
                    switch (exchange.Path)
                    {
                        case "/":
                            await Send(exchange, 200, "text/html; charset=utf-8", _page).ConfigureAwait(false);
                            break;
                        case "/events":
                            await Stream(exchange).ConfigureAwait(false);
                            break;
                        case "/state":
                            string state;
                            lock (_lock)
                                state = _state;
                            await Send(exchange, 200, "application/json; charset=utf-8", Utf8.GetBytes(state)).ConfigureAwait(false);
                            break;
                        default:
                            await Send(exchange, 404, "text/plain; charset=utf-8", Utf8.GetBytes("Not found")).ConfigureAwait(false);
                            break;
                    }
                }
                catch (Exception)
                {
                    // The browser went away mid-answer.
                }
            }
        }

        // The page's version first, then one state event on connect and one per published state, in order. Each listener has its own queue, so a
        // slow browser holds up only itself.
        private async Task Stream(IOverlayExchange exchange)
        {
            var listener = new Listener();
            lock (_lock)
            {
                listener.Enqueue(_state);
                _listeners.Add(listener);
            }
            try
            {
                var body = exchange.Respond(200, "text/event-stream; charset=utf-8", null);
                await Write(body, "event: page\ndata: " + _pageVersion + "\n\n").ConfigureAwait(false);
                while (true)
                {
                    var json = await listener.NextAsync(_keepAlive, _stopping.Token).ConfigureAwait(false);
                    // A comment line keeps proxies and the browser from dropping a quiet connection. It is also how
                    // a closed connection is noticed when nothing else is being sent.
                    await Write(body, json == null ? ":\n\n" : "event: state\ndata: " + json + "\n\n").ConfigureAwait(false);
                }
            }
            finally
            {
                lock (_lock)
                    _listeners.Remove(listener);
            }
        }

        private static async Task Write(Stream body, string text)
        {
            var bytes = Utf8.GetBytes(text);
            await body.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            await body.FlushAsync().ConfigureAwait(false);
        }

        private static async Task Send(IOverlayExchange exchange, int statusCode, string contentType, byte[] body)
        {
            var stream = exchange.Respond(statusCode, contentType, body.Length);
            await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
        }

        [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
            Justification = "The only disposable field is a SemaphoreSlim. It has nothing to free unless something reads AvailableWaitHandle, and nothing does.")]
        private sealed class Listener
        {
            private readonly ConcurrentQueue<string> _queue = new ConcurrentQueue<string>();
            private readonly SemaphoreSlim _ready = new SemaphoreSlim(0);

            public void Enqueue(string json)
            {
                _queue.Enqueue(json);
                _ready.Release();
            }

            /// <summary>The next state, or null if none came within <paramref name="timeout"/>.</summary>
            public async Task<string?> NextAsync(TimeSpan timeout, CancellationToken cancellationToken)
            {
                if (!await _ready.WaitAsync(timeout, cancellationToken).ConfigureAwait(false))
                    return null;
                _queue.TryDequeue(out var json);
                return json;
            }
        }
    }
}
