using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// What All threads is told (feature 0037, AC-11; ADR 0077 point 12): a reset, then each row that changed, while the screen is open.
/// The changes come as ticks that name a thread; the row is read here, from the thread as it is by then, so the last one told is
/// always the thread as it is. Codes and names only: no message, command, path or tool input.
/// </summary>
internal sealed partial class ThreadEngine
{
    public async IAsyncEnumerable<AllThreadsDeltaBatch> ObserveAllThreadsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Before anything is read: a change made meanwhile is told again, never missed.
        Channel<ThreadEntry?> ticks = catalog.AllRowsChanged.Add();
        try
        {
            int cap = CapSettings.RunningCap;
            Dictionary<string, AllThreadsRow> shown = catalog.All().ToDictionary(entry => entry.Id, AllThreadsRowOf, StringComparer.Ordinal);
            yield return new AllThreadsDeltaBatch([new AllThreadsReset([.. shown.Values], cap)]);

            HashSet<ThreadEntry> changed = [];
            while (await ticks.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                changed.Clear();
                while (ticks.Reader.TryRead(out ThreadEntry? thread))
                {
                    changed.UnionWith(thread is null ? catalog.All() : [thread]);
                }

                List<AllThreadsDelta> deltas = [];
                if (CapSettings.RunningCap is int now && now != cap)
                {
                    cap = now;
                    deltas.Add(new RunningCapChanged(cap));
                }

                foreach (ThreadEntry thread in changed)
                {
                    if (!ReferenceEquals(catalog.Find(new ThreadId(thread.Id)), thread))
                    {
                        if (shown.Remove(thread.Id))
                        {
                            deltas.Add(new AllThreadsRowRemoved(new ThreadId(thread.Id)));
                        }

                        continue;
                    }

                    AllThreadsRow row = AllThreadsRowOf(thread);
                    if (!shown.TryGetValue(thread.Id, out AllThreadsRow? last) || last != row)
                    {
                        shown[thread.Id] = row;
                        deltas.Add(new AllThreadsRowChanged(row));
                    }
                }

                if (deltas.Count > 0)
                {
                    yield return new AllThreadsDeltaBatch(deltas);
                }
            }
        }
        finally
        {
            catalog.AllRowsChanged.Remove(ticks);
        }
    }

    private AllThreadsRow AllThreadsRowOf(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            bool queued = entry.State == ThreadState.Queued;
            FailureCard? failure = entry.State == ThreadState.Failed ? entry.Failure : null;
            return new AllThreadsRow(
                new ThreadId(entry.Id), entry.Title, entry.ProjectId, entry.State, entry.Reason, queued ? entry.CreatedAt : entry.LatestActivity, StepOf(entry), failure?.Kind,
                failure?.CanRetry == true, queued ? QueueBlockOf(entry) : SendBlock.None);
        }
    }

    /// <summary>The step at the cursor as the strip counts and names it; null past the end, and at one the strip does not count.</summary>
    private static AllThreadsStep? StepOf(ThreadEntry entry) =>
        entry.Workflow is ThreadWorkflow workflow && workflow.Walker.Place(workflow.Frames)?.Step is string step && StagesFold.PillOf(workflow.Definition, step) is var (number, name)
            ? new AllThreadsStep(number, name)
            : null;

    /// <summary>
    /// What holds the queue: what the provider's card says now, or what the last pass met that the card does not say. A thread whose
    /// first step Saffron runs itself does not need the provider, so only a queue held in front of it holds it.
    /// </summary>
    private SendBlock QueueBlockOf(ThreadEntry entry)
    {
        QueueHold? hold = _queueHold;
        if (hold is null && AtOwnStep(entry))
        {
            return SendBlock.None;
        }

        SendBlock card = settings.Block;
        return card != SendBlock.None ? card
            : hold is { Block: SendBlock.IsolationNotChecked or SendBlock.RuntimeNotTrusted } ? hold.Block
            : SendBlock.None;
    }
}
