using System.Threading.Channels;
using Saffron.Providers.ClaudeCode.Processes;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>A program made of the lines it writes, for a run of the live check with no program (feature 0046).</summary>
internal sealed class StandInChild : IChildProcess
{
    private readonly Channel<string> _output = Channel.CreateUnbounded<string>();
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string[] _lines;
    private readonly bool _stalls;
    private readonly string? _error;
    private bool _asked;
    private bool _errorSaid;

    /// <param name="waits">It writes when it is asked something, not at once.</param>
    /// <param name="stalls">After its lines it says nothing more until it is asked to stop.</param>
    public StandInChild(string[] lines, bool waits, bool stalls = false, string? error = null)
    {
        (_lines, _stalls, _error) = (lines, stalls, error);
        if (!waits)
        {
            Answer();
            _exit.SetResult(0);
        }
    }

    /// <summary>Everything it wrote was taken, and more is waited for.</summary>
    public Task Stalled => _stalled.Task;

    public bool HasExited => _exit.Task.IsCompleted;

    public int Id => int.MaxValue;

    public ValueTask WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        if (_asked)
        {
            _output.Writer.TryComplete();
        }
        else
        {
            Answer();
        }

        return ValueTask.CompletedTask;
    }

    public void CloseInput() => _exit.TrySetResult(0);

    public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        if (_asked && !_output.Reader.TryPeek(out _))
        {
            _stalled.TrySetResult();
        }

        return await _output.Reader.WaitToReadAsync(cancellationToken) && _output.Reader.TryRead(out string? line) ? line : null;
    }

    public ValueTask<string?> ReadErrorLineAsync(CancellationToken cancellationToken)
    {
        string? line = _errorSaid ? null : _error;
        _errorSaid = true;
        return ValueTask.FromResult(line);
    }

    public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => _exit.Task.WaitAsync(cancellationToken);

    public void KillTree() => _exit.TrySetResult(137);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Answer()
    {
        foreach (string line in _lines)
        {
            _output.Writer.TryWrite(line);
        }

        _asked = true;
        if (!_stalls)
        {
            _output.Writer.TryComplete();
        }
    }
}
