using WrcRivalOverlay.Host;

namespace WrcRivalOverlay.Core.Tests.Host;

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

    /// <summary>When true, the window or silent run stays open until it is cancelled, as a Driver who never signs in.</summary>
    public bool StayOpen { get; set; }

    /// <summary>Completes once a run has opened.</summary>
    public TaskCompletionSource Opened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<BrowserOutcome> SignInAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken) =>
        Run(WindowCookies, WindowEnd, accept, cancellationToken);

    public Task<BrowserOutcome> RenewSilentlyAsync(Func<string, Task<bool>> accept, CancellationToken cancellationToken)
    {
        SilentRuns++;
        return Run(SilentCookies, SilentEnd, accept, cancellationToken);
    }

    public Task<string?> ClearAsync(CancellationToken cancellationToken)
    {
        Clears++;
        return Task.FromResult(ClearProblem);
    }

    private async Task<BrowserOutcome> Run(Queue<string> cookies, BrowserOutcome end, Func<string, Task<bool>> accept,
        CancellationToken cancellationToken)
    {
        if (Throw != null)
            throw Throw;
        Opened.TrySetResult();
        if (StayOpen)
            await Task.Delay(Timeout.Infinite, cancellationToken);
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
