using Saffron.Contracts.Shells;
using Saffron.Core.Shells;

namespace Saffron.Terminal.Tests;

/// <summary>A terminal over a <see cref="ScriptedProcess"/>, or over a real shell.</summary>
internal sealed class TerminalHarness : IAsyncDisposable
{
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TerminalHarness(IShellProcess process, TimeProvider? time = null, ShellSize? size = null, int scrollback = ShellLimits.ScrollbackLines)
    {
        ShellTerminalStart start = new(size ?? new ShellSize(80, 24), scrollback, null, () =>
        {
            Changes++;
            if (Terminal!.HowEnded is not null)
            {
                _ended.TrySetResult();
            }
        });
        Terminal = new ShellTerminal(process, start, time ?? TimeProvider.System);
    }

    public ShellTerminal Terminal { get; }

    public int Changes { get; private set; }

    public Task Ended => _ended.Task.WaitAsync(TimeSpan.FromSeconds(60));

    /// <summary>The first frame that is as asked.</summary>
    public async Task<ShellFrame> FrameUntil(Predicate<ShellFrame> isMet, CancellationToken token)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        ShellFrame? last = null;
        try
        {
            await foreach (ShellFrame frame in Terminal.ObserveAsync(limit.Token))
            {
                last = frame;
                if (isMet(frame))
                {
                    return frame;
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
        }

        throw new InvalidOperationException("The screen never came to it: " + (last is null ? "no frame" : Text(last)));
    }

    public Task<ShellFrame> ScreenUntil(string text, CancellationToken token) => FrameUntil(frame => Text(frame).Contains(text, StringComparison.Ordinal), token);

    public static string Text(ShellFrame frame) => string.Join('\n', frame.Rows.Select(ScreenProbe.Text));

    /// <summary>All that was asked of the terminal before this is done, and the turn after it: what there was room for is written. The second question is answered only after the first one's turn.</summary>
    public async Task Settled(CancellationToken token)
    {
        await Terminal.ReadSelectionAsync(-1, ShellTextFor.Clipboard, token);
        await Terminal.ReadSelectionAsync(-1, ShellTextFor.Clipboard, token);
    }

    public ValueTask DisposeAsync() => Terminal.DisposeAsync();
}
