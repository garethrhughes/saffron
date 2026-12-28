using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-12: All threads' groups, rows, filters, buttons and footer, on the fakes.</summary>
public sealed class AllThreadsViewModelTests : IDisposable
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.WsAll)!);
    private readonly List<ThreadId> _opened = [];
    private readonly AllThreadsViewModel _all;

    public AllThreadsViewModelTests()
    {
        _all = new AllThreadsViewModel(
            _harness.World.Workspace,
            _harness.Services,
            id =>
            {
                _opened.Add(id);
                return Task.CompletedTask;
            },
            new RelayCommand(() => { }));
        _harness.Ui.Post(() => _all.Update(_harness.World.Workspace.Snapshot.NeedsYou, _harness.World.Workspace.Snapshot.Projects));
    }

    public void Dispose()
    {
        _all.Dispose();
        _harness.Dispose();
    }

    private Task ShowAsync()
    {
        _harness.Ui.Post(_all.Activate);
        return _harness.Ui.Until(() => _all.CapText.Length > 0);
    }

    private void Apply(params AllThreadsDelta[] deltas) => _harness.Ui.Post(() => _all.Apply(new AllThreadsDeltaBatch(deltas)));

    private string Lines() => _harness.Ui.Run(() => string.Join("|", _all.Rows.Rows.Select(entry => entry is AllThreadsHeading heading ? "# " + heading.Name : ((AllThreadsThread)entry).Title)));

    private AllThreadsThread Thread(ThreadId id) => _harness.Ui.Run(() => _all.Rows.Rows.OfType<AllThreadsThread>().Single(row => row.Id == id));

    private void Choose(AllThreadsFilter filter) => _harness.Ui.Post(() =>
    {
        AllThreadsFilterItem item = _all.Filters.Single(candidate => candidate.Filter == filter);
        item.SelectCommand.Execute(item);
    });

    [Fact]
    public async Task The_groups_come_in_the_frames_order_with_the_frames_rows()
    {
        await ShowAsync();

        Lines().ShouldBe(
            "# Needs you|Model calls behind a Provider|Cover photo for the spring issue|Tighten the storage meter copy"
            + "|# Working|Document the workflow file|# Queued|Infosec sweep of the provider layer|# Done|Print order question");
    }

    [Fact]
    public async Task A_row_has_the_frames_mark_project_sentence_and_button()
    {
        await ShowAsync();

        _harness.Ui.Run(() => _all.Rows.Rows.OfType<AllThreadsThread>().Select(row => (row.Mark, row.MarkName, row.Project, row.Sentence, row.ActionText)).ToList()).ShouldBe(
        [
            (StatusMarkKind.NeedsYou, "Needs you", "saffron", "Step 2 · developer wants to run a command", "Review"),
            (StatusMarkKind.NeedsYou, "Needs you", "Scratchpad", "Reply drafted, waiting to send", "Review"),
            (StatusMarkKind.Stopped, "Stopped", "squirrel-notes", "Step 1 · stopped, the provider dropped out", "Retry"),
            (StatusMarkKind.Working, "Working", "saffron", "Step 1 · technical-writer", "Open"),
            (StatusMarkKind.Queued, "Queued", "saffron", "Starts when a running thread finishes", "Start now"),
            (StatusMarkKind.Done, "Done", "Scratchpad", "Finished", "Open"),
        ]);
    }

    [Fact]
    public async Task A_row_and_its_button_are_named_with_the_threads_title()
    {
        await ShowAsync();

        AllThreadsThread row = Thread(Fixtures.QueuedThread);
        row.AccessibleName.ShouldBe("Infosec sweep of the provider layer, Queued: Starts when a running thread finishes, saffron");
        row.ActionLabel.ShouldBe("Start now Infosec sweep of the provider layer");
    }

    [Fact]
    public async Task An_empty_group_is_not_drawn_and_the_first_heading_has_no_gap_above_it()
    {
        await ShowAsync();

        Apply(new AllThreadsRowRemoved(Fixtures.MainThread), new AllThreadsRowRemoved(Fixtures.CoverPhotoThread), new AllThreadsRowRemoved(Fixtures.StorageMeterThread));

        Lines().ShouldStartWith("# Working|");
        _harness.Ui.Run(() => string.Join(",", _all.Rows.Rows.OfType<AllThreadsHeading>().Select(heading => heading.Height))).ShouldBe("20.5,44.5,44.5");
    }

    [Fact]
    public async Task A_heading_that_becomes_the_first_is_given_its_new_height()
    {
        await ShowAsync();
        List<int> invalidated = [];
        _harness.Ui.Post(() => _all.Rows.Invalidated += invalidated.Add);

        Apply(new AllThreadsRowRemoved(Fixtures.MainThread), new AllThreadsRowRemoved(Fixtures.CoverPhotoThread), new AllThreadsRowRemoved(Fixtures.StorageMeterThread));

        invalidated.ShouldBe([0]);
    }

    [Theory]
    [InlineData(AllThreadsFilter.NeedsYou, "# Needs you|Model calls behind a Provider|Cover photo for the spring issue|Tighten the storage meter copy")]
    [InlineData(AllThreadsFilter.Working, "# Working|Document the workflow file")]
    [InlineData(AllThreadsFilter.Done, "# Done|Print order question")]
    public async Task A_filter_leaves_its_own_group(AllThreadsFilter filter, string lines)
    {
        await ShowAsync();

        Choose(filter);

        Lines().ShouldBe(lines);
        _harness.Ui.Run(() => _all.Filters.Single(item => item.IsSelected).Filter).ShouldBe(filter);
    }

    [Fact]
    public async Task The_filters_are_the_frames_four_and_say_which_is_selected()
    {
        await ShowAsync();

        _harness.Ui.Run(() => string.Join("|", _all.Filters.Select(item => item.AccessibleName))).ShouldBe("All, selected|Needs you|Working|Done");
    }

    [Fact]
    public async Task A_filter_with_nothing_in_it_says_so()
    {
        await ShowAsync();
        Apply(new AllThreadsRowRemoved(Fixtures.PrintOrderThread));
        _harness.Ui.Run(() => _all.IsEmpty).ShouldBeFalse();

        Choose(AllThreadsFilter.Done);

        _harness.Ui.Run(() => (_all.IsEmpty, _all.EmptyText)).ShouldBe((true, "No thread has finished or been stopped yet."));
    }

    [Fact]
    public void Nothing_is_called_empty_before_the_engine_has_answered()
    {
        _harness.Ui.Run(() => _all.IsEmpty).ShouldBeFalse();
    }

    [Theory]
    [InlineData(1, " thread at once. Change it in ")]
    [InlineData(3, " threads at once. Change it in ")]
    public async Task The_footer_says_the_real_cap_and_follows_it(int cap, string tail)
    {
        await ShowAsync();
        _harness.Ui.Run(() => (_all.CapText, _all.FooterTail)).ShouldBe(("2", " threads at once. Change it in "));

        await _harness.World.RunSettings.SetRunningCapAsync(cap, TestContext.Current.CancellationToken);

        await _harness.Ui.Until(() => _all.CapText != "2");
        _harness.Ui.Run(() => (_all.CapText, _all.FooterTail)).ShouldBe((cap.ToString(System.Globalization.CultureInfo.InvariantCulture), tail));
    }

    [Fact]
    public async Task A_thread_the_user_stopped_is_drawn_under_done_with_a_square_and_open()
    {
        // Feature 0047, DQ-261.
        await ShowAsync();
        AllThreadsRow done = Thread(Fixtures.PrintOrderThread).Row!;

        Apply(new AllThreadsRowChanged(done with { State = ThreadState.Stopped, StoppedByUser = true }));

        Lines().ShouldEndWith("|# Done|Print order question");
        AllThreadsThread row = Thread(Fixtures.PrintOrderThread);
        (row.Mark, row.MarkName, row.Sentence, row.ActionText).ShouldBe((StatusMarkKind.StoppedByUser, "Stopped", "Stopped by you", "Open"));
        row.AccessibleName.ShouldBe("Print order question, Stopped: Stopped by you, Scratchpad");
        Choose(AllThreadsFilter.NeedsYou);
        Lines().ShouldNotContain("Print order question");
        Choose(AllThreadsFilter.Done);
        Lines().ShouldBe("# Done|Print order question");
    }

    [Fact]
    public async Task A_press_on_a_row_and_review_and_open_open_the_thread()
    {
        await ShowAsync();

        await _harness.Ui.RunAsync(() => Thread(Fixtures.QueuedThread).OpenCommand.ExecuteAsync(null));
        await _harness.Ui.RunAsync(() => Thread(Fixtures.MainThread).ActCommand.ExecuteAsync(null));
        await _harness.Ui.RunAsync(() => Thread(Fixtures.PrintOrderThread).ActCommand.ExecuteAsync(null));

        _opened.ShouldBe([Fixtures.QueuedThread, Fixtures.MainThread, Fixtures.PrintOrderThread]);
        _harness.World.Threads.NowStarts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Retry_runs_the_thread_again_and_stays_on_all_threads()
    {
        await ShowAsync();

        await _harness.Ui.RunAsync(() => Thread(Fixtures.StorageMeterThread).ActCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _all.Rows.Rows.OfType<AllThreadsThread>().Single(row => row.Id == Fixtures.StorageMeterThread).ActionText == "Open");

        _harness.World.Threads.Retries.ShouldBe([(Fixtures.StorageMeterThread, (string?)null)]);
        _opened.ShouldBeEmpty();
    }

    [Fact]
    public async Task Start_now_begins_the_queued_thread_and_stays_on_all_threads()
    {
        await ShowAsync();

        await _harness.Ui.RunAsync(() => Thread(Fixtures.QueuedThread).ActCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _all.Rows.Rows.OfType<AllThreadsThread>().Single(row => row.Id == Fixtures.QueuedThread).ActionText == "Open");

        _harness.World.Threads.NowStarts.ShouldBe([Fixtures.QueuedThread]);
        _opened.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refused_start_now_says_why_in_the_row_until_the_thread_changes()
    {
        await ShowAsync();
        _harness.World.Threads.StartNowResult = SendBlock.SecretStoreLocked;
        List<string> announced = [];
        _harness.Ui.Post(() => _all.Announced += announced.Add);
        AllThreadsThread row = Thread(Fixtures.QueuedThread);

        await _harness.Ui.RunAsync(() => row.ActCommand.ExecuteAsync(null));
        _harness.Ui.Run(() => row.Sentence).ShouldBe("Your keychain is locked.");
        _harness.Ui.Run(() => row.AccessibleName).ShouldContain("Your keychain is locked.");
        announced.ShouldBe(["Your keychain is locked."]);

        Apply(new AllThreadsRowChanged(row.Row! with { Title = "Infosec sweep" }));
        _harness.Ui.Run(() => row.Sentence).ShouldBe("Starts when a running thread finishes");
    }

    [Fact]
    public async Task A_thread_that_began_by_itself_as_start_now_was_pressed_is_not_called_refused()
    {
        await ShowAsync();
        _harness.World.Threads.StartNowResult = SendBlock.ThreadBusy;
        AllThreadsThread row = Thread(Fixtures.QueuedThread);

        await _harness.Ui.RunAsync(() => row.ActCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => row.Sentence).ShouldBe("Starts when a running thread finishes");
    }

    [Fact]
    public async Task A_refused_retry_says_so_in_the_row()
    {
        await ShowAsync();
        _harness.World.Threads.RetryResult = SendBlock.WorktreeRemoved;
        AllThreadsThread row = Thread(Fixtures.StorageMeterThread);

        await _harness.Ui.RunAsync(() => row.ActCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => row.Sentence).ShouldBe(AllThreadsSentences.ForRefusal(SendBlock.WorktreeRemoved, _harness.Services.Providers.Words));
        _harness.Ui.Run(() => row.Sentence).ShouldNotBe("Step 1 · stopped, the provider dropped out");
    }

    [Fact]
    public async Task A_retry_that_finds_the_thread_already_working_is_not_called_refused()
    {
        await ShowAsync();
        _harness.World.Threads.RetryResult = SendBlock.ThreadBusy;
        AllThreadsThread row = Thread(Fixtures.StorageMeterThread);

        await _harness.Ui.RunAsync(() => row.ActCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => row.Sentence).ShouldBe("Step 1 · stopped, the provider dropped out");
    }

    [Fact]
    public async Task A_refusal_that_arrives_after_the_thread_changed_is_dropped()
    {
        await ShowAsync();
        _harness.World.Threads.StartNowResult = SendBlock.SecretStoreLocked;
        List<string> announced = [];
        _harness.Ui.Post(() => _all.Announced += announced.Add);
        AllThreadsThread row = Thread(Fixtures.QueuedThread);
        AllThreadsRow working = row.Row! with { State = ThreadState.Working };

        // The answer waits its turn behind the thread's own change, which the loop made meanwhile.
        Task pressed;
        using (_harness.Ui.Hold())
        {
            _harness.Ui.Post(() => _all.Apply(new AllThreadsDeltaBatch([new AllThreadsRowChanged(working)])));
            pressed = row.ActCommand.ExecuteAsync(null);
            await pressed;
        }

        _harness.Ui.Run(() => row.Sentence).ShouldBe("Working");
        announced.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refusal_is_gone_when_the_screen_is_shown_again()
    {
        AllThreadsThread row = await RefusedAsync();

        _harness.Ui.Post(_all.Deactivate);
        _harness.Ui.Post(_all.Activate);

        _harness.Ui.Run(() => row.Sentence).ShouldBe("Starts when a running thread finishes");
    }

    [Fact]
    public async Task A_refusal_is_gone_when_the_providers_card_shows_its_cause_gone()
    {
        await ShowAsync();
        Provider(ProviderConnection.SecretStoreLocked);
        AllThreadsThread row = await RefusedAsync();

        Provider(ProviderConnection.Connected);

        _harness.Ui.Run(() => row.Sentence).ShouldBe("Starts when a running thread finishes");
    }

    [Fact]
    public async Task A_refusal_whose_cause_reaches_the_card_only_afterwards_stays_until_the_card_shows_it_gone()
    {
        // The engine refuses, then publishes what it found: the card here still says Connected.
        AllThreadsThread row = await RefusedAsync();

        Provider(ProviderConnection.Connected);
        _harness.Ui.Run(() => row.Sentence).ShouldBe("Your keychain is locked.");
        Provider(ProviderConnection.SecretStoreLocked);
        _harness.Ui.Run(() => row.Sentence).ShouldBe("Your keychain is locked.");
        Provider(ProviderConnection.SecretStoreLocked);
        _harness.Ui.Run(() => row.Sentence).ShouldBe("Your keychain is locked.");

        Provider(ProviderConnection.NotConnected);
        _harness.Ui.Run(() => row.Sentence).ShouldBe("Starts when a running thread finishes");
    }

    [Fact]
    public async Task A_refusal_stays_while_a_problem_checked_before_its_cause_hides_it()
    {
        await ShowAsync();
        Provider(ProviderConnection.RuntimeMissing);
        AllThreadsThread row = await RefusedAsync(SendBlock.RuntimeMissing);
        string refused = _harness.Ui.Run(() => row.Sentence);

        Provider(ProviderConnection.SecretStoreLocked);
        _harness.Ui.Run(() => row.Sentence).ShouldBe(refused);

        Provider(ProviderConnection.Connected);
        _harness.Ui.Run(() => row.Sentence).ShouldBe("Starts when a running thread finishes");
    }

    [Fact]
    public async Task A_refusal_no_card_can_show_stays_when_the_provider_changes()
    {
        AllThreadsThread row = await RefusedAsync(SendBlock.WorktreeRemoved);
        string refused = _harness.Ui.Run(() => row.Sentence);

        Provider(ProviderConnection.SecretStoreLocked);
        Provider(ProviderConnection.Connected);

        _harness.Ui.Run(() => row.Sentence).ShouldBe(refused);
    }

    private void Provider(ProviderConnection connection) =>
        _harness.Ui.Post(() => _harness.Providers.Apply([_harness.Providers.Cards[0] with { Connection = connection }]));

    [Fact]
    public async Task A_refusal_stays_while_other_threads_change()
    {
        AllThreadsThread row = await RefusedAsync();

        Apply(new AllThreadsRowRemoved(Fixtures.PrintOrderThread));

        _harness.Ui.Run(() => row.Sentence).ShouldBe("Your keychain is locked.");
    }

    private async Task<AllThreadsThread> RefusedAsync(SendBlock block = SendBlock.SecretStoreLocked)
    {
        await ShowAsync();
        _harness.World.Threads.StartNowResult = block;
        AllThreadsThread row = Thread(Fixtures.QueuedThread);
        await _harness.Ui.RunAsync(() => row.ActCommand.ExecuteAsync(null));
        _harness.Ui.Run(() => row.Sentence).ShouldBe(AllThreadsSentences.ForRefusal(block, _harness.Services.Providers.Words));
        return row;
    }

    [Fact]
    public async Task A_filter_change_gives_the_list_other_rows_to_read_from_their_top()
    {
        await ShowAsync();
        Choose(AllThreadsFilter.NeedsYou);
        List<string> moves = Moves();

        Choose(AllThreadsFilter.Done);
        Choose(AllThreadsFilter.Done);

        moves.ShouldBe(["reset"]);
        Lines().ShouldBe("# Done|Print order question");
    }

    [Fact]
    public async Task Threads_that_come_together_go_in_as_one_run()
    {
        await ShowAsync();
        List<string> moves = Moves();
        AllThreadsRow done = Thread(Fixtures.PrintOrderThread).Row!;

        Apply([.. Enumerable.Range(0, 200).Select(number => new AllThreadsRowChanged(
            done with { Id = new ThreadId("more" + number), Title = "More " + number, LatestActivity = DateTimeOffset.MinValue.AddMinutes(number) }))]);

        moves.ShouldBe(["+10x200"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Whatever_changes_together_the_list_ends_as_the_groups_say(int seed)
    {
        await ShowAsync();
        List<object> mirror = _harness.Ui.Run(() => _all.Rows.Rows.ToList<object>());
        _harness.Ui.Post(() =>
        {
            _all.Rows.Inserted += (index, count) => mirror.InsertRange(index, _all.Rows.Rows.Skip(index).Take(count));
            _all.Rows.Removed += (index, count) => mirror.RemoveRange(index, count);
        });
        AllThreadsRow any = Thread(Fixtures.PrintOrderThread).Row!;
        ThreadState[] states = [ThreadState.NeedsYou, ThreadState.Working, ThreadState.Queued, ThreadState.Done, ThreadState.Failed];

        for (int round = 0; round < 10; round++)
        {
            Apply([.. Enumerable.Range(0, 30).Select(number => new AllThreadsRowChanged(any with
            {
                Id = new ThreadId("x" + number),
                Title = "X" + number,
                State = states[((number * 7) + (round * (seed + 3)) + (number * round)) % states.Length],
                LatestActivity = DateTimeOffset.UnixEpoch.AddMinutes((number * 37 * (round + seed + 1)) % 101),
            }))]);

            List<AllThreadsEntry> shown = _harness.Ui.Run(() => _all.Rows.Rows.ToList());
            shown.OfType<AllThreadsThread>().Select(thread => thread.Id).ShouldBe(Enum.GetValues<AllThreadsGroup>()
                .SelectMany(group => AllThreadsGroups.InOrder(group, shown.OfType<AllThreadsThread>().Select(thread => thread.Row!), _harness.World.Workspace.Snapshot.NeedsYou)).Select(row => row.Id));
        }

        // Each run was announced where it was: a list that follows the changes has the same lines.
        _harness.Ui.Run(() => mirror.SequenceEqual(_all.Rows.Rows)).ShouldBeTrue();
    }

    private List<string> Moves()
    {
        List<string> moves = [];
        _harness.Ui.Post(() =>
        {
            _all.Rows.WasReset += () => moves.Add("reset");
            _all.Rows.Inserted += (index, count) => moves.Add($"+{index}x{count}");
            _all.Rows.Removed += (index, count) => moves.Add($"-{index}x{count}");
        });
        return moves;
    }

    [Fact]
    public async Task No_row_is_worked_on_while_the_screen_is_hidden()
    {
        await ShowAsync();
        _harness.Ui.Post(_all.Deactivate);
        AllThreadsThread row = _harness.Ui.Run(() => _all.Rows.Rows.OfType<AllThreadsThread>().First());
        int changes = 0;
        _harness.Ui.Post(() => row.PropertyChanged += (_, _) => changes++);

        _harness.Ui.Post(() => _all.Update([], [.. _harness.World.Workspace.Snapshot.Projects.Select(project => project with { Name = "The " + project.Name })]));
        changes.ShouldBe(0);

        _harness.Ui.Post(_all.Activate);
        _harness.Ui.Run(() => row.Project).ShouldBe("The saffron");
    }

    [Fact]
    public async Task A_change_that_moves_no_thread_changes_the_row_in_place()
    {
        await ShowAsync();
        AllThreadsThread row = Thread(Fixtures.WorkflowFileThread);
        int moved = 0;
        _harness.Ui.Post(() =>
        {
            _all.Rows.WasReset += () => moved++;
            _all.Rows.Inserted += (_, _) => moved++;
            _all.Rows.Removed += (_, _) => moved++;
        });

        Apply(new AllThreadsRowChanged(row.Row! with { Step = new AllThreadsStep(2, "reviewer") }));

        _harness.Ui.Run(() => row.Sentence).ShouldBe("Step 2 · reviewer");
        Thread(Fixtures.WorkflowFileThread).ShouldBeSameAs(row);
        moved.ShouldBe(0);
    }

    [Fact]
    public async Task A_thread_that_changes_group_is_the_only_row_moved()
    {
        await ShowAsync();
        List<string> moves = Moves();

        Apply(new AllThreadsRowChanged(Thread(Fixtures.CoverPhotoThread).Row! with { State = ThreadState.Working, LatestActivity = DateTimeOffset.MaxValue }));

        Lines().ShouldBe(
            "# Needs you|Model calls behind a Provider|Tighten the storage meter copy"
            + "|# Working|Cover photo for the spring issue|Document the workflow file|# Queued|Infosec sweep of the provider layer|# Done|Print order question");
        moves.ShouldBe(["-2x1", "+4x1"]);
    }

    [Fact]
    public async Task The_waiting_list_orders_the_threads_that_need_the_user()
    {
        await ShowAsync();

        _harness.Ui.Post(() => _all.Update([Fixtures.CoverPhotoThread, Fixtures.MainThread], _harness.World.Workspace.Snapshot.Projects));

        Lines().ShouldStartWith("# Needs you|Cover photo for the spring issue|Model calls behind a Provider|");
    }

    [Fact]
    public async Task A_project_is_called_by_its_name()
    {
        await ShowAsync();
        IReadOnlyList<ProjectRow> projects = [.. _harness.World.Workspace.Snapshot.Projects.Select(project => project with { Name = "The " + project.Name })];

        _harness.Ui.Post(() => _all.Update([], projects));

        _harness.Ui.Run(() => Thread(Fixtures.MainThread).Project).ShouldBe("The saffron");
        _harness.Ui.Run(() => Thread(Fixtures.PrintOrderThread).Project).ShouldBe("Scratchpad");
    }

    [Fact]
    public async Task A_queue_the_provider_blocks_uses_the_providers_words_when_they_arrive()
    {
        await ShowAsync();
        Apply(new AllThreadsRowChanged(Thread(Fixtures.QueuedThread).Row! with { QueueBlock = SendBlock.CredentialMissing }));
        _harness.Ui.Run(() => Thread(Fixtures.QueuedThread).Sentence).ShouldBe("Waits: add your Claude token in Settings");

        _harness.Ui.Post(() =>
        {
            ProviderCard card = _harness.Providers.Cards[0];
            _harness.Providers.Apply([card with { Credential = card.Credential with { Label = "API key" } }]);
        });

        _harness.Ui.Run(() => Thread(Fixtures.QueuedThread).Sentence).ShouldBe("Waits: add your API key in Settings");
    }

    [Fact]
    public async Task A_screen_left_is_told_nothing_more_and_catches_up_when_it_is_shown_again()
    {
        await ShowAsync();
        _harness.Ui.Post(_all.Deactivate);
        await _harness.World.Workspace.AllThreadsLeft.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _harness.World.Workspace.PublishAllThreads(new AllThreadsRowRemoved(Fixtures.PrintOrderThread), new RunningCapChanged(5));
        _harness.Ui.Run(() => _all.CapText).ShouldBe("2");

        _harness.Ui.Post(_all.Activate);
        await _harness.Ui.Until(() => _all.CapText == "5");

        Lines().ShouldNotContain("Print order question");
    }
}
