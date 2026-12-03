using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace WrcRivalOverlay.Web
{
    /// <summary>
    /// <see cref="IOverlayListener"/> over <see cref="HttpListener"/>, bound to <c>http://127.0.0.1:port/</c> only.
    /// On Windows that goes through http.sys, which may need a URL reservation without administrator rights.
    /// </summary>
    public sealed class HttpListenerOverlayListener : IOverlayListener
    {
        private readonly HttpListener _listener = new HttpListener();

        /// <param name="port">The port to bind, or 0 for any free one.</param>
        public HttpListenerOverlayListener(int port)
        {
            Port = port == 0 ? FreePort() : port;
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
        }

        public int Port { get; }

        public async Task<IOverlayExchange> AcceptAsync() => new Exchange(await _listener.GetContextAsync().ConfigureAwait(false));

        public void Dispose() => _listener.Close();

        // HttpListener can't bind port 0, so ask the system for a free port first. Another program could take it in
        // between, which only matters to tests.
        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private sealed class Exchange : IOverlayExchange
        {
            private readonly HttpListenerContext _context;

            public Exchange(HttpListenerContext context)
            {
                _context = context;
            }

            public string Path => _context.Request.Url?.AbsolutePath ?? "/";

            public Stream Respond(int statusCode, string contentType, long? contentLength)
            {
                var response = _context.Response;
                response.StatusCode = statusCode;
                response.ContentType = contentType;
                response.Headers["Cache-Control"] = "no-cache";
                if (contentLength is long length)
                    response.ContentLength64 = length;
                else
                    response.SendChunked = true;
                return response.OutputStream;
            }

            public void Dispose()
            {
                try
                {
                    _context.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException || e is IOException || e is ObjectDisposedException)
                {
                    // The browser has already gone.
                }
            }
        }
    }
}
