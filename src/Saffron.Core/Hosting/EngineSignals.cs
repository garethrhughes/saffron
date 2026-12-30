using Saffron.Contracts.Threads;

namespace Saffron.Core.Hosting;

/// <summary>
/// Moments at which the engine starts to wait for something a test cannot otherwise see it wait for (feature 0014). A test
/// waits on one of these, or on the thing that would happen if the engine did not wait, and so never sleeps to give a
/// broken engine time to go ahead. Each is called synchronously, on the engine's own flow, just before it waits; none
/// carries any data but a thread's id. The heads set none.
/// <para>
/// A hook must return at once and must not throw: it runs on the engine's flow, and <see cref="PreflightShared"/> runs
/// under the provider settings' lock. A test's hook only completes a <see cref="TaskCompletionSource"/>.
/// </para>
/// </summary>
public sealed class EngineSignals
{
    /// <summary>A step of the Git line (Check again, Use this git anyway, Stop using it) found another under way and waits for it (L-1).</summary>
    public Action? GitStepQueued { get; set; }

    /// <summary>A caller found a folder held by a running command and waits for it to end (feature 0006, section 3.4; infosec 3e, M-1).</summary>
    public Action? FolderQueued { get; set; }

    /// <summary>A turn found the snapshot of the turn before still owed and waits for it before it is given the folder (feature 0005, section 6.3). Called only when the await really suspends.</summary>
    public Action? OwedSnapshotAwaited { get; set; }

    /// <summary>
    /// A turn found a commit under way in the folder it is to be given and waits for it to end (infosec re-review of slice 5a
    /// stream A, L-4). Called only when the await really suspends.
    /// </summary>
    public Action? CommitInFolderAwaited { get; set; }

    /// <summary>
    /// Saving a report into the project found a commit under way in that work tree and waits for it to end (infosec re-check of
    /// slice 5a stream B, N-2). Called only when the await really suspends.
    /// </summary>
    public Action? ReportSaveFolderAwaited { get; set; }

    /// <summary>
    /// A turn's snapshot of the folder before it is given to the provider is still being taken, and the turn awaits it
    /// (feature 0005, section 6.1, O-9). Called only when the await really suspends.
    /// </summary>
    public Action? BeforeTurnSnapshotAwaited { get; set; }

    /// <summary>
    /// Pause, delete or quit has stopped a running turn and awaits its end, which is the provider's own (AC-12). Called only
    /// when the await really suspends.
    /// </summary>
    public Action? TurnEndAwaited { get; set; }

    /// <summary>A deletion found a snapshot or a diff of the thread still holding its gate and waits for it, up to its bound (feature 0005, section 11.1).</summary>
    public Action? DeletionGateAwaited { get; set; }

    /// <summary>A caller found the preflight for its pin already running and shares that run rather than starting another.</summary>
    public Action? PreflightShared { get; set; }

    /// <summary>
    /// A thread's title call (feature 0029) is over, however it ended: its title is stored and shown if it gave one, and its folders
    /// are gone. Called once per call with that thread's id, last, so a test that waits on it sees everything the call did, or that it changed nothing.
    /// </summary>
    public Action<ThreadId>? TitleSettled { get; set; }

    /// <summary>
    /// What a thread's coming to rest, its question or its workflow's answer meant for its notification (feature 0037, AC-14) is
    /// over, whatever it was: sent, not sent, or the state was never stored. Called once each time, last. The engine does not
    /// wait here.
    /// </summary>
    public Action? NotificationSettled { get; set; }

    /// <summary>
    /// A request the store refused is off its thread, and its notification is about to be dropped (issue #55): the thread's lock is free in
    /// between. Only a test sets it, to have the thread's two minutes end there (feature 0049, AC-6).
    /// </summary>
    public Action? RequestTakenBack { get; set; }

    /// <summary>
    /// A command is about to run without anyone being asked, and the rules are looked at once more under the thread's lock (feature 0056, AC-12). Awaited, so a test can turn the
    /// switch off or answer another request in between.
    /// </summary>
    public Func<Task>? BeforeUnasked { get; set; }

    /// <summary>
    /// A thread's notification is reserved and about to be sent, unless the switch is off or it was withdrawn meanwhile (feature 0037,
    /// AC-14): the engine waits for the task first. Only a test sets it, to answer, quit or turn the switch off in that window.
    /// </summary>
    public Func<Task>? BeforeNotification { get; set; }

    /// <summary>
    /// A thread's two minutes are over and the thread is about to be looked at again for its reminder (feature 0049, AC-6). Only a test sets
    /// it, to answer, delete or turn the switch off in that window.
    /// </summary>
    public Action? BeforeReminder { get; set; }

    /// <summary>
    /// A turn's end was not made and memory is put back, and the end made in its place is about to be (ADR 0069, amendment 8). Awaited,
    /// so a test can act between the two.
    /// </summary>
    public Func<Task>? BeforeEndMadeAgain { get; set; }

    /// <summary>
    /// A new thread is made and in the catalog, and its title call (feature 0029) is about to be recorded on it. Unlike the hooks
    /// above, the engine does not wait here: this is the one moment between the start's own check that the engine is ready and
    /// the call's check under the thread's lock, so a test can begin quit there (infosec re-check of 0029, 2026-12-21).
    /// </summary>
    public Action? NamingStarting { get; set; }

    /// <summary>
    /// The detection a project's adding began (feature 0034, AC-1) is over, however it ended: its commands are stored, or it
    /// failed and stored nothing. Called once per added project, last. The engine does not wait here: adding never waits on it.
    /// </summary>
    public Action? CommandsDetected { get; set; }

    /// <summary>
    /// One read of a pull request's checks (feature 0036, AC-10) is over and its line is shown, however it ended. Called once per read,
    /// last. The engine does not wait here.
    /// </summary>
    public Action? ChecksRead { get; set; }

    /// <summary>
    /// One round of the merge watch (feature 0036, AC-11) is over, every thread it checked recorded, however each ended. Called once per
    /// round, last, also for a round that found nothing to check. The engine does not wait here.
    /// </summary>
    public Action? MergeRoundEnded { get; set; }

    /// <summary>A round has looked at a thread, and goes on to the next one or to its end.</summary>
    public Func<Task>? AfterMergeLooked { get; set; }

    /// <summary>Awaited once the merge watch has found a shell of the thread open, before that is shown (feature 0045, AC-5a).</summary>
    public Func<Task>? AfterMergeFoundShell { get; set; }

    /// <summary>
    /// A removal after a pull request's merge (feature 0036, AC-12) has made its first checks and is about to take the commit folder: the
    /// engine waits for the task before taking it. Only a test sets it, to delete the thread in that window (review of stream B).
    /// </summary>
    public Func<Task>? BeforeMergeRemovalHold { get; set; }

    /// <summary>
    /// A removal after a pull request's merge (feature 0036, AC-12) has made every check of its own (the branch's tip, the work tree's
    /// changes, a deletion) and is about to ask git to remove the worktree: the engine waits for the task first. Only a test sets it, to
    /// change the worktree or its configuration in that window (infosec over feature 0036, M-1).
    /// </summary>
    public Func<Task>? BeforeMergeRemovalGit { get; set; }

    /// <summary>
    /// A checks wait the user started (feature 0036, AC-10) found no token and has shown the line that asks for one, and is about to end:
    /// the engine waits for the task first. Only a test sets it, to save a token in that window (re-review of stream B).
    /// </summary>
    public Func<Task>? ChecksAskedForToken { get; set; }

    /// <summary>The app is closing and waits for the queue's loop to end, a write of its on its way among it (feature 0037, AC-6).</summary>
    public Action? QueueEndAwaited { get; set; }

    /// <summary>
    /// One pass of the queue's loop (feature 0037, AC-4) is over, whatever it did: it began threads, held, or found nothing to do.
    /// Called once per pass, last. The engine does not wait here.
    /// </summary>
    public Action? QueuePassEnded { get; set; }

    /// <summary>
    /// The queue's loop was woken by a change to the provider's settings that could not let a thread go, and makes no pass for it
    /// (feature 0037, AC-4): a pass whose own look changed them wakes the loop once and no more. Called after it is decided.
    /// </summary>
    public Action? QueueWakePassedOver { get; set; }

    /// <summary>
    /// A new thread is made ready and is about to claim a slot or a place in the queue (feature 0037, AC-1): the engine waits for the
    /// task first. Only a test sets it, to bring two starts to their claim together.
    /// </summary>
    public Func<Task>? BeforeSlotClaim { get; set; }

    /// <summary>
    /// The checker (feature 0046) is about to be asked of a request that is its to answer: the engine waits for the task first. Only a test sets it, to stop, delete, quit or
    /// turn the switch off in that window.
    /// </summary>
    public Func<Task>? BeforeCheck { get; set; }

    /// <summary>A request for the checker (feature 0046, AC-12b) found the thread's one before it not over, its process among it, and waits. Called only when the await really suspends.</summary>
    public Action? CheckQueued { get; set; }

    /// <summary>A call to the checker (feature 0046) is started, whether or not anything of it is sent. Given what completes when it is over, its process and its folders gone. Called under the thread's lock.</summary>
    public Action<Task>? CheckStarted { get; set; }

    /// <summary>
    /// A command's wait for the user ended (a stop, or the runtime gave up) after its answer was taken, and waits for that answer to be
    /// written. Called as it starts to wait.
    /// </summary>
    public Action? TakenAnswerAwaited { get; set; }
}
