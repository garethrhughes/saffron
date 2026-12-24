using Saffron.Contracts.Threads;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

/// <summary>
/// The saves of New thread drafts, kept past the form that asked for them. For one source they run in the order they were asked for, and a
/// form opened again waits for the last one before it reads the stored draft: it would show the text from before that save, and the first
/// key typed would write over the newer one. A save that fails is reported and has ended like any other, so nothing waits on it for ever;
/// one that never ends would hold that source back: its later saves, and any form opened for it.
/// </summary>
public sealed class DraftSaves
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ThreadSource, Task> _last = [];

    /// <summary>The latest save for <paramref name="source"/>: complete when nothing is on its way to the store. It never fails.</summary>
    public Task Last(ThreadSource source)
    {
        lock (_gate)
        {
            return _last.GetValueOrDefault(source, Task.CompletedTask);
        }
    }

    /// <summary>Runs <paramref name="save"/> off the UI thread, after the saves for that source before it.</summary>
    public Task Run(ThreadSource source, Func<Task> save)
    {
        lock (_gate)
        {
            Task before = _last.GetValueOrDefault(source, Task.CompletedTask);
            Task run = Task.Run(() => SaveAfterAsync(before, save));
            _last[source] = run;
            return run;
        }
    }

    private static async Task SaveAfterAsync(Task before, Func<Task> save)
    {
        await before.ConfigureAwait(false);
        try
        {
            await save().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever the store throws, the form must outlive it: the failure's type is reported, never the text.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Subscription.Faulted?.Invoke(exception);
        }
    }
}
