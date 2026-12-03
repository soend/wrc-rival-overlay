using System;
using System.IO;
using System.Threading.Tasks;

namespace WrcRivalOverlay.Web
{
    /// <summary>
    /// Accepts HTTP requests on <c>127.0.0.1</c>. <see cref="OverlayServer"/> does the routing and the event stream
    /// on top of it, so a plain TCP listener can replace <see cref="HttpListenerOverlayListener"/> if
    /// <c>HttpListener</c> turns out to need administrator rights on the gaming PC.
    /// </summary>
    public interface IOverlayListener : IDisposable
    {
        /// <summary>The port actually bound, which differs from the one asked for when that was 0.</summary>
        int Port { get; }

        /// <summary>Waits for the next request. Throws once the listener is disposed.</summary>
        Task<IOverlayExchange> AcceptAsync();
    }

    /// <summary>One request and its response. Disposing it ends the response and closes the connection.</summary>
    public interface IOverlayExchange : IDisposable
    {
        /// <summary>The request path without the query, such as <c>/events</c>.</summary>
        string Path { get; }

        /// <summary>
        /// Sends the status line and headers, with <c>Cache-Control: no-cache</c>, and returns the body stream. With no
        /// length the body runs until the exchange is disposed, as an event stream does.
        /// </summary>
        Stream Respond(int statusCode, string contentType, long? contentLength);
    }
}
