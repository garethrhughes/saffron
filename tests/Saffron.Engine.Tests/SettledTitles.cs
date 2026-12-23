using System.Collections.Concurrent;
using Saffron.Contracts.Threads;
using Saffron.Core.Hosting;
using Saffron.Engine.Testing;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Which threads' title calls are over (<see cref="EngineSignals.TitleSettled"/>). Each thread has a call of its own, so a test waits for
/// the one it asserts on, by its id; another thread's may end at any time. Made before the threads whose titles it is asked about.
/// </summary>
internal sealed class SettledTitles
{
    private readonly ConcurrentDictionary<ThreadId, TaskCompletionSource> _settled = new();

    public SettledTitles(EngineSignals signals) => signals.TitleSettled = thread => Of(thread).TrySetResult();

    /// <summary>Until the title call of <paramref name="thread"/> is over; at once if it is.</summary>
    public Task WaitAsync(ThreadId thread) => Of(thread).Task.WaitAsync(Patience.Limit, TestContext.Current.CancellationToken);

    public bool Has(ThreadId thread) => Of(thread).Task.IsCompleted;

    private TaskCompletionSource Of(ThreadId thread) => _settled.GetOrAdd(thread, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
}
