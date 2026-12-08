using System.Net;
using System.Text;

namespace WrcRivalOverlay.Core.Tests.Host;

/// <summary>Answers HTTP requests from a script and keeps what was sent, bodies included.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    public Queue<Func<HttpRequestMessage, HttpResponseMessage>> Answers { get; } = new();

    public List<(HttpRequestMessage Request, string? Body)> Sent { get; } = new();

    /// <summary>When set, each request waits for it before it is answered, as a slow RaceNet would.</summary>
    public Task? HoldAnswers { get; set; }

    public void Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        Answers.Enqueue(_ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    public void Status(HttpStatusCode status) => Answers.Enqueue(_ => new HttpResponseMessage(status));

    public void Throw(Exception e) => Answers.Enqueue(_ => throw e);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Sent.Add((request, body));
        if (HoldAnswers != null)
            await HoldAnswers;
        if (Answers.Count == 0)
            throw new InvalidOperationException("No answer scripted for " + request.RequestUri);
        return Answers.Dequeue()(request);
    }

    public static string Tokens(string access, string? refresh = null, int? expiresIn = 14399) =>
        "{\"access_token\":\"" + access + "\"" +
        (refresh == null ? "" : ",\"refresh_token\":\"" + refresh + "\"") +
        (expiresIn == null ? "" : ",\"expires_in\":" + expiresIn) +
        ",\"token_type\":\"Bearer\",\"id_token\":null}";
}
