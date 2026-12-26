using Saffron.Core.Diagnostics;

namespace Saffron.Core.Commands;

/// <summary>
/// Lets one command at a time run in a folder or any folder inside or around it (feature 0006, section 3.4; infosec
/// F-3). A command can write only its working folder, so while it holds the folder no other command can swap a protected
/// path there for a link between the sandbox's check and bwrap's mount.
/// </summary>
/// <param name="signals">Told when a caller finds the folder held and waits, for tests (feature 0014).</param>
internal sealed class FolderGate(Hosting.EngineSignals? signals = null)
{
    private readonly Lock _lock = new();
    private readonly List<string> _busy = [];
    private readonly List<string> _working = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<IDisposable> EnterAsync(string folder, CancellationToken cancellationToken)
    {
        string key = KeyOf(folder);
        while (true)
        {
            Task changed;
            lock (_lock)
            {
                if (!_busy.Any(busy => Overlaps(busy, key)))
                {
                    _busy.Add(key);
                    return new Lease(() => Leave(key));
                }

                changed = _changed.Task;
            }

            signals?.FolderQueued?.Invoke();
            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A command has begun, or ended, in a folder (feature 0045, AC-21). Called with no lock held.</summary>
    public Action? WorkingChanged { get; set; }

    /// <summary>A command works in <paramref name="folder"/> until what this returns is disposed.</summary>
    public IDisposable Working(string folder)
    {
        string key = KeyOf(folder);
        lock (_lock)
        {
            _working.Add(key);
        }

        WorkingChanged?.Invoke();
        return new Lease(() =>
        {
            lock (_lock)
            {
                _working.Remove(key);
            }

            WorkingChanged?.Invoke();
        });
    }

    /// <summary>A command works in <paramref name="folder"/>, whose links are resolved, or in one inside or around it.</summary>
    public bool IsWorkingAround(string folder)
    {
        lock (_lock)
        {
            return _working.Any(working => Overlaps(working, folder));
        }
    }

    private static string KeyOf(string folder) => Path.TrimEndingDirectorySeparator(FolderPaths.Resolved(folder) ?? folder);

    private static bool Overlaps(string one, string other) =>
        string.Equals(one, other, StringComparison.Ordinal)
        || one.StartsWith(other + "/", StringComparison.Ordinal)
        || other.StartsWith(one + "/", StringComparison.Ordinal);

    private void Leave(string key)
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            _busy.Remove(key);
            changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.TrySetResult();
    }

    private sealed class Lease(Action leave) : IDisposable
    {
        private int _left;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                leave();
            }
        }
    }
}
