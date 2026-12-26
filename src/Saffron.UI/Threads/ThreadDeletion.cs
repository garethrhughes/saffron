using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Terminal;

namespace Saffron.UI.Threads;

/// <summary>
/// Deleting a thread: from the thread header's ⋯ menu, the side-panel row's context menu, or Delete with the row focused
/// (DQ-23). It always asks first, in the window's dialog, what the engine says the question must offer (feature 0004,
/// section 4.5); only the answer chosen there deletes anything. The removal itself arrives as a batch.
/// </summary>
public static class ThreadDeletion
{
    /// <summary>Asks about <paramref name="thread"/>, titled <paramref name="title"/>, and deletes it if the answer says so. Callable from any thread.</summary>
    public static async Task AskAndDeleteAsync(ThreadServices services, ThreadId thread, string title)
    {
        ArgumentNullException.ThrowIfNull(services);
        DeletionPrompt prompt = await Task.Run(() => services.Threads.DescribeDeletionAsync(thread, CancellationToken.None)).ConfigureAwait(false);
        string shells = services.Shells is { IsSupported: true } open
            ? ShellSentences.DeleteText(await Task.Run(() => open.ReadRunningAsync(thread, CancellationToken.None)).ConfigureAwait(false))
            : string.Empty;
        DialogRequest question = PlaceSentences.DeleteDialog(title, prompt, shells) with { IsAskedFor = true };
        int answer = await services.Dialogs.ShowFromAnyThreadAsync(services.Ui, question).ConfigureAwait(false);
        if (RemovalFor(prompt, answer) is { } removal)
        {
            DeletionResult done = await Task.Run(() => services.Threads.DeleteAsync(thread, removal, CancellationToken.None)).ConfigureAwait(false);
            if (done.StillRunning.Any)
            {
                // The thread is gone, and what Saffron may not end with it isn't: always said (feature 0045, AC-5b). The worktree stays until then.
                string sentence = removal == WorkspaceRemoval.Remove ? ShellSentences.KeptFolder(done.StillRunning) : ShellSentences.StillRunning(done.StillRunning);
                services.Ui.Post(() => _ = services.Dialogs.TellAsync(ShellDialogs.StillRunning(sentence, ShellSentences.LeftTitle(done.StillRunning))));
            }
        }
    }

    /// <summary>
    /// What the button chosen does, by its place in <see cref="PlaceSentences.DeleteDialog"/>: Cancel nothing; Delete,
    /// and "Delete thread, keep worktree", keep a worktree and its branch; "Delete thread and worktree" removes both.
    /// </summary>
    public static WorkspaceRemoval? RemovalFor(DeletionPrompt prompt, int answer)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return (prompt.HasWorktree, answer) switch
        {
            (false, 1) => WorkspaceRemoval.Keep,
            (true, 1) => WorkspaceRemoval.Keep,
            (true, 2) when !prompt.RemovalRefused => WorkspaceRemoval.Remove,
            _ => null,
        };
    }
}
