using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-3 and AC-9: Ctrl+A in a thread of which only the newest rows are loaded.</summary>
public sealed class WholeThreadTests : IDisposable
{
    private const int Messages = (ThreadViewModel.PageSize * 3) + 7;

    private readonly Harness _harness = new();
    private readonly List<string> _said = [];

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task Ctrl_A_and_copy_have_the_rows_that_were_not_loaded_each_once_and_in_order()
    {
        using ThreadViewModel thread = await OpenedAsync();

        await _harness.Ui.RunAsync(() => thread.Selection.SelectAllAsync());
        await _harness.Ui.RunAsync(() => thread.Selection.CopyAsync(isMoreThanShown: true));
        await _harness.Ui.Until(() => _harness.Copied.Count > 0);

        _harness.Copied.ShouldHaveSingleItem().ShouldBe(All);
        _harness.Ui.Run(() => (thread.Rows.Count, thread.HasOlder)).ShouldBe((Messages, false));
    }

    /// <summary>DQ-465: "the whole thread" only after Ctrl+A, while it is that.</summary>
    [Theory]
    [InlineData("nothing", true)]
    [InlineData("an end was moved", false)]
    [InlineData("a message came", false)]
    [InlineData("taken by hand", false)]
    public async Task A_copy_of_the_whole_thread_says_that_it_is(string since, bool saysWhole)
    {
        using ThreadViewModel thread = await OpenedAsync();
        await _harness.Ui.RunAsync(() => thread.Selection.SelectAllAsync());
        _harness.Ui.Run(() =>
        {
            TranscriptRow last = thread.Rows[thread.Rows.Count - 1];
            switch (since)
            {
                case "an end was moved":
                    thread.Selection.Extend(new SelectionEnd(last, new TextPlace(0, 2)));
                    break;
                case "a message came":
                    thread.Apply(new ThreadDeltaBatch([new ItemsAppended([new UserMessageItem(last.Seq + 1, "another")])]));
                    break;
                case "taken by hand":
                    thread.Selection.Select(new SelectionEnd(thread.Rows[0], TextPlace.Start), new SelectionEnd(last, TextPlace.End));
                    break;
                default:
                    break;
            }

            return 0;
        });

        await _harness.Ui.RunAsync(() => thread.Selection.CopyAsync(isMoreThanShown: true));
        await _harness.Ui.Until(() => _harness.Copied.Count > 0);

        int lines = _harness.Copied[0].Split('\n').Length;
        thread.Selection.Notice.ShouldBe(saysWhole ? SelectionSentences.CopiedWholeThread(lines) : SelectionSentences.CopiedMoreThanShown(lines));
        SelectionSentences.CopiedWholeThread(5120).ShouldBe("Copied the whole thread, 5,120 lines.");
    }

    /// <summary>What was loaded isn't all of the thread: it is neither copied nor counted, and the next Ctrl+C asks again for what didn't come.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_page_that_can_not_be_read_copies_nothing_and_says_so(int failing)
    {
        int reads = 0;
        _harness.World.Threads.ReadingOlder = _ => ++reads == failing ? Task.FromException(new InvalidOperationException(Canary)) : Task.CompletedTask;
        using ThreadViewModel thread = await OpenedAsync();

        await _harness.Ui.RunAsync(() => thread.Selection.SelectAllAsync());

        _said.ShouldBe([SelectionSentences.NotAllLoaded]);
        thread.Selection.Notice.ShouldBe(SelectionSentences.NotAllLoaded);

        failing = reads + 1;
        await _harness.Ui.RunAsync(() => thread.Selection.CopyAsync(isMoreThanShown: true));

        _harness.Copied.ShouldBeEmpty();
        _said[^1].ShouldBe("Couldn't copy. The clipboard is unchanged.");
        _said.ShouldNotContain(SelectionSentences.Copied);
        _harness.Failures.ShouldBe([nameof(InvalidOperationException), nameof(InvalidOperationException)]);

        await _harness.Ui.RunAsync(() => thread.Selection.CopyAsync(isMoreThanShown: true));

        _harness.Copied.ShouldHaveSingleItem().ShouldBe(All);
    }

    [Fact]
    public async Task A_page_cancelled_as_saffron_closes_copies_nothing()
    {
        using ThreadViewModel thread = await OpenedAsync();
        _harness.World.Threads.IsClosing = true;

        await _harness.Ui.RunAsync(() => thread.Selection.SelectAllAsync());
        await _harness.Ui.RunAsync(() => thread.Selection.CopyAsync(isMoreThanShown: true));

        _harness.Copied.ShouldBeEmpty();
        _harness.Failures.ShouldBeEmpty();
    }

    /// <summary>A thread that is let go of isn't loaded to its first row for nothing.</summary>
    [Fact]
    public async Task Older_pages_stop_coming_once_the_selection_is_let_go_of()
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource goesOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.ReadingOlder = _ =>
        {
            asked.TrySetResult();
            return goesOn.Task;
        };
        using ThreadViewModel thread = await OpenedAsync();

        Task selecting = _harness.Ui.Run(() => thread.Selection.SelectAllAsync());
        await asked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        Task copying = _harness.Ui.Run(() => thread.Selection.CopyAsync(isMoreThanShown: true));
        _harness.Ui.Run(() =>
        {
            thread.Selection.LetGo();
            return true;
        });
        goesOn.SetResult();
        await selecting.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await copying.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.Ui.Run(() => (thread.Rows.Count, thread.HasOlder)).ShouldBe((ThreadViewModel.PageSize * 2, true));
        _harness.Copied.ShouldBeEmpty();
        _said.ShouldBeEmpty("it was let go of: there is nothing to say");
    }

    /// <summary>
    /// Shift moves the other end while the older rows still come, by a key or by a press: the selection still begins where the thread does, and all of that is what is copied.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_can_be_moved_while_the_older_rows_come(bool isByPress)
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource goesOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.ReadingOlder = _ =>
        {
            asked.TrySetResult();
            return goesOn.Task;
        };
        using ThreadViewModel thread = await OpenedAsync();
        Task selecting = _harness.Ui.Run(() => thread.Selection.SelectAllAsync());
        await asked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.Ui.Run(() =>
        {
            SelectionEnd to = new(thread.Rows[^2], TextPlace.End);
            if (isByPress)
            {
                thread.Selection.MoveNearer(to);
            }
            else
            {
                thread.Selection.Extend(to);
            }

            return true;
        });
        Task copying = _harness.Ui.Run(() => thread.Selection.CopyAsync(isMoreThanShown: true));
        goesOn.SetResult();
        await selecting.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await copying.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.Copied.ShouldHaveSingleItem().ShouldBe(All[..All.LastIndexOf("\n\n", StringComparison.Ordinal)]);
    }

    /// <summary>Shift moves the first end: from there on it is all loaded, and nothing older is wanted.</summary>
    [Fact]
    public async Task Nothing_older_is_wanted_once_the_first_end_is_moved()
    {
        TaskCompletionSource goesOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.ReadingOlder = _ => goesOn.Task;
        using ThreadViewModel thread = await OpenedAsync();
        Task selecting = _harness.Ui.Run(() => thread.Selection.SelectAllAsync());

        _harness.Ui.Run(() =>
        {
            thread.Selection.MoveNearer(new SelectionEnd(thread.Rows[1], TextPlace.Start));
            return thread.Selection.WantsAll;
        }).ShouldBeFalse();

        goesOn.SetResult();
        await selecting.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.RunAsync(() => thread.Selection.CopyAsync(isMoreThanShown: true));
        _harness.Copied.ShouldHaveSingleItem().ShouldStartWith($"message {Messages - ThreadViewModel.PageSize + 2}\n");
    }

    /// <summary>What fails as a page is shown doesn't have it put in a second time.</summary>
    [Fact]
    public async Task A_page_whose_showing_fails_is_not_put_in_twice()
    {
        using ThreadViewModel thread = await OpenedAsync();
        bool fails = true;
        thread.Rows.Inserted += (_, _) =>
        {
            if (fails)
            {
                fails = false;
                throw new InvalidOperationException(Canary);
            }
        };

        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());
        _harness.Failures.ShouldBe([nameof(InvalidOperationException)]);
        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());

        _harness.Ui.Run(() => Enumerable.Range(0, thread.Rows.Count).Select(index => thread.Rows[index].Seq).ToArray())
            .ShouldBe([.. Enumerable.Range(Messages - (ThreadViewModel.PageSize * 3) + 1, ThreadViewModel.PageSize * 3).Select(seq => (long)seq)]);
    }

    /// <summary>The thread can be scrolled further up after a page that didn't come.</summary>
    [Fact]
    public async Task A_page_that_can_not_be_read_is_asked_for_again()
    {
        bool fails = true;
        _harness.World.Threads.ReadingOlder = _ => fails ? Task.FromException(new InvalidOperationException(Canary)) : Task.CompletedTask;
        using ThreadViewModel thread = await OpenedAsync();
        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());

        fails = false;
        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());

        _harness.Ui.Run(() => thread.Rows.Count).ShouldBe(ThreadViewModel.PageSize * 2);
    }

    private const string Canary = "canary-selected-text-7741";

    private static string All => string.Join("\n\n", Enumerable.Range(1, Messages).Select(seq => "message " + seq));

    private async Task<ThreadViewModel> OpenedAsync()
    {
        ThreadId id = new("long");
        _harness.World.Threads.AddThread(
            new ThreadHeader(id, "Long", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [.. Enumerable.Range(1, Messages).Select(seq => new UserMessageItem(seq, "message " + seq))],
            new ComposerState(SendBlock.None, []));
        ThreadViewModel thread = new(_harness.Services with { PrimarySelection = new PrimaryDouble() }, id);
        thread.Selection.Announced += _said.Add;
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count == ThreadViewModel.PageSize);
        _harness.Ui.Run(() =>
        {
            thread.Selection.Width = 900;
            return true;
        });
        return thread;
    }
}
