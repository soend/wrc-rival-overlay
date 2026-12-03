namespace WrcRivalOverlay.Core.Tests;

/// <summary>One thing read from a server-sent event stream: an event with its name and data, or a comment line.</summary>
internal sealed record StreamItem(string? Event, string? Data, string? Comment);

/// <summary>Reads <c>/events</c> the way the spec describes it, line by line, without EventSource's reconnects.</summary>
internal sealed class EventStreamReader : IDisposable
{
    private readonly HttpResponseMessage _response;
    private readonly StreamReader _reader;

    private EventStreamReader(HttpResponseMessage response, Stream body)
    {
        _response = response;
        _reader = new StreamReader(body);
    }

    public string? ContentType => _response.Content.Headers.ContentType?.MediaType;

    public static async Task<EventStreamReader> OpenAsync(HttpClient http, Uri url)
    {
        var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        return new EventStreamReader(response, await response.Content.ReadAsStreamAsync());
    }

    /// <summary>The next event or comment, or null when the stream ends. Gives up after <paramref name="timeout"/>.</summary>
    public async Task<StreamItem?> NextAsync(TimeSpan timeout)
    {
        using var cancel = new CancellationTokenSource(timeout);
        string? name = null, data = null;
        while (true)
        {
            var line = await _reader.ReadLineAsync(cancel.Token);
            if (line == null)
                return null;
            if (line.Length == 0)
            {
                if (data != null)
                    return new StreamItem(name ?? "message", data, null);
                continue;
            }
            if (line.StartsWith(':'))
                return new StreamItem(null, null, line[1..]);
            var colon = line.IndexOf(':');
            var field = colon < 0 ? line : line[..colon];
            var value = colon < 0 ? "" : line[(colon + 1)..].TrimStart(' ');
            if (field == "event")
                name = value;
            else if (field == "data")
                data = data == null ? value : data + "\n" + value;
        }
    }

    /// <summary>The data of the next <c>state</c> event, skipping comments.</summary>
    public async Task<string> NextStateAsync(TimeSpan timeout)
    {
        while (true)
        {
            var item = await NextAsync(timeout) ?? throw new EndOfStreamException("The event stream ended.");
            if (item.Event == "state")
                return item.Data!;
        }
    }

    public void Dispose()
    {
        _reader.Dispose();
        _response.Dispose();
    }
}
