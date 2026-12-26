using System.Runtime.CompilerServices;
using Microsoft.Maui.Dispatching;

namespace Saffron.UI.Tests.Support;

/// <summary>
/// A dispatcher a test pumps by hand: what a view dispatches waits in a queue until <see cref="Pump"/>, as it waits for the
/// next turn of the UI thread. By default one queue per thread, so tests running side by side keep their own; a test that
/// fills a view from a background read calls <see cref="Begin"/> so that what the read's thread dispatches lands in its queue.
/// </summary>
internal sealed class ManualDispatch : IDispatcherProvider, IDispatcher
{
    [ThreadStatic]
    private static Turns? _queue;

    private static readonly AsyncLocal<Turns?> Flowing = new();

    /// <summary>
    /// Every view in this assembly's tests dispatches to a queue the test pumps. Set before the first test: MAUI makes a provider of its own when one is read
    /// and none is set, with no lock, so one read while this was set could put it out of use for the rest of the run.
    /// </summary>
    [ModuleInitializer]
    internal static void Install() => DispatcherProvider.SetCurrent(new ManualDispatch());

    /// <summary>From here, what the test and the tasks it starts dispatch waits in one queue, whatever thread they run on.</summary>
    public static void Begin() => Flowing.Value = new Turns();

    /// <summary>Runs what has been dispatched, and what that dispatches, until nothing waits.</summary>
    public static void Pump()
    {
        Turns queue = Current();
        while (true)
        {
            Action next;
            lock (queue)
            {
                if (queue.Count == 0)
                {
                    return;
                }

                next = queue.Dequeue();
            }

            next();
        }
    }

    /// <summary>Completes when something waits to be pumped, or fails after ten seconds. After <see cref="Begin"/>: a view's background work dispatches from its own thread.</summary>
    public static Task Queued()
    {
        Turns queue = Current();
        lock (queue)
        {
            return queue.Count > 0
                ? Task.CompletedTask
                : (queue.Came ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    public bool IsDispatchRequired => false;

    public IDispatcher GetForCurrentThread() => this;

    public bool Dispatch(Action action)
    {
        Turns queue = Current();
        lock (queue)
        {
            queue.Enqueue(action);
            queue.Came?.TrySetResult();
            queue.Came = null;
        }

        return true;
    }

    public bool DispatchDelayed(TimeSpan delay, Action action) => Dispatch(action);

    public IDispatcherTimer CreateTimer() => throw new NotSupportedException("A test pumps the queue by hand.");

    private static Turns Current() => Flowing.Value ?? (_queue ??= new());

    private sealed class Turns : Queue<Action>
    {
        public TaskCompletionSource? Came { get; set; }
    }
}
