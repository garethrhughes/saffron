using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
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
            int cap = SavedRunSettings.RunningCap;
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
                if (SavedRunSettings.RunningCap is int now && now != cap)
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
            WaitingFor asks = AsksOf(entry);
            FailureCard? failure = entry.State == ThreadState.Failed ? entry.Failure : null;
            return new AllThreadsRow(
                new ThreadId(entry.Id), entry.ShownTitle, entry.ProjectId, entry.State, entry.Reason, entry.State == ThreadState.Queued ? entry.CreatedAt : entry.LatestActivity,
                asks == WaitingFor.ProjectCommands ? null : StepOf(entry), failure?.Kind, failure?.CanRetry == true, QueueBlockOf(entry), asks, entry.StoppedByUser);
        }
    }

    /// <summary>
    /// Feature 0047, DQ-261: whether a thread stored as stopped, with no reason, was stopped by the user. The store does not say, but its
    /// events do. The user stops a thread that failed, or one held at a question: the gate's or the publish step's end, or the answer to
    /// a loop's question, comes right before the change of state. Saffron stops one that cannot go on to its next step: from working, or
    /// after a publish step whose handoff comes first. Anything else reads as not the user's, which keeps the thread under Needs you.
    /// </summary>
    private async Task<bool> StoppedByUserAsync(string threadId, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredEvent> changes = await store.ReadEventsAsync(threadId, long.MaxValue, 1, [EventKinds.StateChanged], cancellationToken).ConfigureAwait(false);
        if (changes.Count == 0 || ReadPayload(changes[0].PayloadJson, EventJson.Default.StateChangedPayload) is not { Reason: null } change
            || change.To != ThreadStateNames.Of(ThreadState.Stopped))
        {
            return false;
        }

        if (change.From == ThreadStateNames.Of(ThreadState.Failed))
        {
            return true;
        }

        if (change.From != ThreadStateNames.Of(ThreadState.NeedsYou))
        {
            return false;
        }

        IReadOnlyList<StoredEvent> before = await store.ReadEventsAsync(
            threadId, changes[0].Seq, 1, [EventKinds.Decision, EventKinds.StepFinished, EventKinds.Handoff], cancellationToken).ConfigureAwait(false);
        return before.Count > 0 && before[0].Kind != EventKinds.Handoff;
    }

    /// <summary>
    /// What a thread that needs the user asks for: its oldest waiting call's effect, or Saffron's own card about its project's
    /// commands, which comes before the step at the cursor has begun. A workflow's gate is told by its reason and step.
    /// </summary>
    private static WaitingFor AsksOf(ThreadEntry entry) =>
        entry.State != ThreadState.NeedsYou ? WaitingFor.None
        : entry.Pending.Count > 0 ? AsksOf(entry.Pending[0].Effect)
        : entry is { Reason: ThreadStateReason.Gate, GateCard.Kind: GateCardKind.ProjectCommands } ? WaitingFor.ProjectCommands
        : WaitingFor.None;

    internal static WaitingFor AsksOf(ToolEffect effect) => effect switch
    {
        ToolEffect.Runs => WaitingFor.Command,
        ToolEffect.Writes => WaitingFor.Edit,
        _ => WaitingFor.OtherTool,
    };

    /// <summary>The step at the cursor as the strip counts and names it; null past the end, and at one the strip does not count.</summary>
    private static AllThreadsStep? StepOf(ThreadEntry entry) =>
        entry.Workflow is ThreadWorkflow workflow && workflow.Walker.Place(workflow.Frames)?.Step is string step && StagesFold.PillOf(workflow.Definition, step) is var (number, name)
            ? new AllThreadsStep(number, name)
            : null;

    /// <summary>
    /// For a queued thread, what holds it besides a slot; none for any other. What the provider's card says now, or what the last pass
    /// met that the card does not say, such as the check in a worktree this thread was passed over for. A thread whose first step
    /// Saffron runs itself does not need the provider, so only a queue held in front of it holds it.
    /// </summary>
    private SendBlock QueueBlockOf(ThreadEntry entry)
    {
        if (entry.State != ThreadState.Queued)
        {
            return SendBlock.None;
        }

        if (Slots.IsPaused(entry))
        {
            // Before what the provider says: until it is resumed nothing is asked for it, and nothing put right would begin it (AC-18).
            return SendBlock.PausedSinceReopened;
        }

        QueueHold? hold = _queueHold;
        if (hold is null && AtOwnStep(entry))
        {
            return SendBlock.None;
        }

        SendBlock card = settings.Block;
        return card != SendBlock.None ? card
            : Slots.IsPassedOver(entry) ? SendBlock.IsolationNotChecked
            : hold is { Block: SendBlock.RuntimeNotTrusted } ? hold.Block
            : SendBlock.None;
    }
}
