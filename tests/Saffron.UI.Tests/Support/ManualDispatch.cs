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
    private static Queue<Action>? _queue;

    private static readonly AsyncLocal<Queue<Action>?> Flowing = new();
    private static readonly Lock Gate = new();
    private static bool _installed;

    /// <summary>Makes every view built from now on dispatch to a queue the test pumps.</summary>
    public static void Install()
    {
        lock (Gate)
        {
            if (_installed)
            {
                return;
            }

            DispatcherProvider.SetCurrent(new ManualDispatch());
            _installed = true;
        }
    }

    /// <summary>From here, what the test and the tasks it starts dispatch waits in one queue, whatever thread they run on.</summary>
    public static void Begin() => Flowing.Value = new Queue<Action>();

    /// <summary>Runs what has been dispatched, and what that dispatches, until nothing waits.</summary>
    public static void Pump()
    {
        Queue<Action> queue = Current();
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

    public bool IsDispatchRequired => false;

    public IDispatcher GetForCurrentThread() => this;

    public bool Dispatch(Action action)
    {
        Queue<Action> queue = Current();
        lock (queue)
        {
            queue.Enqueue(action);
        }

        return true;
    }

    public bool DispatchDelayed(TimeSpan delay, Action action) => Dispatch(action);

    public IDispatcherTimer CreateTimer() => throw new NotSupportedException("A test pumps the queue by hand.");

    private static Queue<Action> Current() => Flowing.Value ?? (_queue ??= new());
}
