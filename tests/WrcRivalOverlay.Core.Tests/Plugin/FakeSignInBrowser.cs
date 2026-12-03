using WrcRivalOverlay.Plugin.Logic;

namespace WrcRivalOverlay.Core.Tests.Plugin;

/// <summary>A sign-in window that offers scripted cookies and never shows anything.</summary>
internal sealed class FakeSignInBrowser : ISignInBrowser
{
    public Queue<string> WindowCookies { get; } = new();

    public Queue<string> SilentCookies { get; } = new();

    public BrowserOutcome WindowEnd { get; set; } = BrowserOutcome.Closed;

    public BrowserOutcome SilentEnd { get; set; } = BrowserOutcome.Failed("no cookie");

    public List<bool> Answers { get; } = new();

    public Exception? Throw { get; set; }

    public string? ClearProblem { get; set; }

    public int SilentRuns { get; private set; }

    /// <summary>Runs before each cookie is offered, while the window counts as open.</summary>
    public Action? BeforeEachCookie { get; set; }

    public int Clears { get; private set; }

    public Task<BrowserOutcome> SignInAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken) =>
        Run(WindowCookies, WindowEnd, accept);

    public Task<BrowserOutcome> RenewSilentlyAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken)
    {
        SilentRuns++;
        return Run(SilentCookies, SilentEnd, accept);
    }

    public Task<string?> ClearAsync(CancellationToken cancellationToken)
    {
        Clears++;
        return Task.FromResult(ClearProblem);
    }

    private async Task<BrowserOutcome> Run(Queue<string> cookies, BrowserOutcome end, Func<string, Task<bool>> accept)
    {
        if (Throw != null)
            throw Throw;
        while (cookies.Count > 0)
        {
            BeforeEachCookie?.Invoke();
            var accepted = await accept(cookies.Dequeue());
            Answers.Add(accepted);
            if (accepted)
                return BrowserOutcome.Done;
        }
        return end;
    }
}
