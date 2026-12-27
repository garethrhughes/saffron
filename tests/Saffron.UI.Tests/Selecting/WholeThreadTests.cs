using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-3 and AC-9: Ctrl+A in a thread of which only the newest rows are loaded.</summary>
public sealed class WholeThreadTests
{
    [Fact]
    public async Task Ctrl_A_and_copy_have_the_rows_that_were_not_loaded_each_once_and_in_order()
    {
        const int messages = (ThreadViewModel.PageSize * 3) + 7;
        Harness harness = new();
        ThreadId id = new("long");
        harness.World.Threads.AddThread(
            new ThreadHeader(id, "Long", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [.. Enumerable.Range(1, messages).Select(seq => new UserMessageItem(seq, "message " + seq))],
            new ComposerState(SendBlock.None, []));
        using ThreadViewModel thread = new(harness.Services, id);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Count == ThreadViewModel.PageSize);
        harness.Ui.Run(() =>
        {
            thread.Selection.Width = 900;
            return true;
        });

        await harness.Ui.RunAsync(() => thread.Selection.SelectAllAsync());
        await harness.Ui.RunAsync(() => thread.Selection.CopyAsync(isMoreThanShown: true));
        await harness.Ui.Until(() => harness.Copied.Count > 0);

        harness.Copied.ShouldHaveSingleItem().ShouldBe(string.Join("\n\n", Enumerable.Range(1, messages).Select(seq => "message " + seq)));
        harness.Ui.Run(() => (thread.Rows.Count, thread.HasOlder)).ShouldBe((messages, false));
    }
}
