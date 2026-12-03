using System.Net;
using WrcRivalOverlay.Core.RaceNet;

namespace WrcRivalOverlay.Core.Tests;

/// <summary>The HttpClient adapter, run against a handler in memory. Nothing goes over the network.</summary>
public class HttpTransportTests
{
    private sealed class Handler : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public Func<HttpResponseMessage> Answer { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(Answer());
        }
    }

    [Fact]
    public async Task Sends_a_GET_to_the_RaceNet_api_with_the_bearer_token()
    {
        var handler = new Handler();
        var transport = new HttpRaceNetTransport(new HttpClient(handler));

        var response = await transport.GetAsync(Paths.Board("scandiaSS2", true), "abc", CancellationToken.None);

        Assert.Equal(HttpMethod.Get, handler.Request!.Method);
        Assert.Equal("https://web-api.racenet.com/api/" + Paths.Board("scandiaSS2", true), handler.Request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer abc", handler.Request.Headers.Authorization!.ToString());
        Assert.Equal(200, response.StatusCode);
        Assert.Equal("{}", response.Body);
        Assert.Null(response.RetryAfter);
    }

    [Fact]
    public async Task Passes_on_the_status_and_a_Retry_After_in_seconds()
    {
        var answer = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("") };
        answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(9));
        var transport = new HttpRaceNetTransport(new HttpClient(new Handler { Answer = () => answer }));

        var response = await transport.GetAsync(Paths.Memberships, "abc", CancellationToken.None);

        Assert.Equal(429, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(9), response.RetryAfter);
    }
}
