using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The failure card, Retry and Stop the thread (feature 0002, sections 5.2 and 5.3). AC-16 and AC-17's view-model parts.</summary>
public sealed class FailureCardTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private static readonly ThreadHeader Failed = new(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Failed, ThreadStateReason.None, CanPause: false);

    private readonly Harness _harness = new();

    public FailureCardTests() => _harness.World.Threads.AddThread(Failed, [new UserMessageItem(1, "Tidy my notes")], Free);

    public void Dispose() => _harness.Dispose();

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static FailureCard Card(RunErrorKind kind = RunErrorKind.ProcessExited, bool canRetry = true, int finished = 2, DateTimeOffset? retryAfter = null) =>
        new(kind, canRetry, retryAfter, finished);

    private ThreadViewModel Shown(FailureCard? card, params ThreadItem[] items)
    {
        ThreadViewModel thread = new(_harness.Services, Id);
        ThreadItem[] all = items.Length > 0 ? items : [new UserMessageItem(1, "Tidy my notes"), new ToolCallItem(2, "Edit", ToolKind.File, "notes.md", ToolCallStatus.Succeeded, null), new RunErrorItem(3, card?.Kind ?? RunErrorKind.ProcessExited, card?.CanRetry ?? true, card?.RetryAfter)];
        _harness.Ui.Post(() => thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(Failed, all, all[0].Seq, HasOlder: false, Free, card)))));
        return thread;
    }

    private static FailureCardRow CardRow(ThreadViewModel thread) => thread.Rows.Rows.OfType<FailureCardRow>().Single();

    [Fact]
    public void The_card_is_the_last_row_after_the_errors_own_row()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeOfType<FailureCardRow>();
        _harness.Ui.Run(() => thread.Rows[^2]).ShouldBeOfType<RunErrorRow>();
        _harness.Ui.Run(() => CardRow(thread).Title).ShouldBe("The run stopped");
    }

    [Fact]
    public void A_second_miss_offers_retry_open_the_agent_and_stop_and_open_the_agent_opens_it()
    {
        // AgentsSheet, "When the second reply doesn't match" (DQ-86).
        DefinitionRef developer = new(DefinitionKind.Agent, "developer", AgentOrigin.Project);
        List<DefinitionRef> opened = [];
        ThreadViewModel thread = new(_harness.Services, Id) { OpenAgent = opened.Add };
        FailureCard card = new(RunErrorKind.OutputInvalid, CanRetry: true, null, 0, developer);
        _harness.Ui.Post(() => thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(Failed, [new UserMessageItem(1, "Tidy my notes")], 1, HasOlder: false, Free, card)))));
        FailureCardRow row = _harness.Ui.Run(() => CardRow(thread));

        _harness.Ui.Run(() => row.ButtonLabels.ToList()).ShouldBe(["Retry", "Open the agent", "Stop the thread"]);
        _harness.Ui.Post(() => row.OpenAgentCommand.Execute(null));

        opened.ShouldBe([developer]);
    }

    [Fact]
    public void Any_other_failure_does_not_offer_open_the_agent()
    {
        ThreadViewModel thread = new(_harness.Services, Id) { OpenAgent = _ => { } };
        _harness.Ui.Post(() => thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(Failed, [new UserMessageItem(1, "Tidy my notes")], 1, HasOlder: false, Free, Card())))));

        _harness.Ui.Run(() => CardRow(thread).OffersAgent).ShouldBeFalse();
    }

    [Fact]
    public void Without_a_card_there_is_no_card_row()
    {
        Shown(null).Rows.Rows.OfType<FailureCardRow>().ShouldBeEmpty();
    }

    [Fact]
    public void The_body_is_the_kinds_sentence_then_that_what_finished_is_saved()
    {
        // ThreadCards, DQ-32: "The run stopped responding. Everything up to the last tool call is saved."
        CardRow(Shown(Card(RunErrorKind.TimedOut, finished: 2))).Body.ShouldBe("The run stopped responding. Everything up to the last tool call is saved.");
    }

    [Fact]
    public void The_cards_sentence_never_says_to_send_a_message()
    {
        CardRow(Shown(Card(RunErrorKind.ProcessExited, finished: 1))).Body.ShouldBe("The run stopped unexpectedly. Everything up to the last tool call is saved.");
    }

    [Fact]
    public void With_nothing_finished_the_body_is_the_kinds_sentence_alone()
    {
        CardRow(Shown(Card(RunErrorKind.TimedOut, finished: 0))).Body.ShouldBe("The run stopped responding.");
    }

    [Fact]
    public void A_card_closed_while_waiting_says_retry_asks_again()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(RunErrorKind.ClosedWhileWaiting, finished: 3))));

        _harness.Ui.Run(() => card.Body).ShouldBe("Saffron was closed while the agent was waiting for you. Retry asks again.");
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Retry", "Stop the thread"]);
    }

    [Fact]
    public void A_retryable_card_offers_retry_and_stop_and_never_switch_provider()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));

        _harness.Ui.Run(() => card.OffersRetry).ShouldBeTrue();
        _harness.Ui.Run(() => card.IsRetryEnabled).ShouldBeTrue();
        _harness.Ui.Run(() => card.OffersProviders).ShouldBeFalse();
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Retry", "Stop the thread"]);
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldNotContain("Switch provider");
    }

    [Theory]
    [InlineData(RunErrorKind.CredentialRejected)]
    [InlineData(RunErrorKind.RuntimeIncompatible)]
    [InlineData(RunErrorKind.RuntimeNotTrusted)]
    [InlineData(RunErrorKind.ModelUnavailable)]
    [InlineData(RunErrorKind.RuntimeManaged)]
    public void A_card_that_cannot_be_retried_offers_open_providers_in_retrys_place(RunErrorKind kind)
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(kind, canRetry: false))));

        _harness.Ui.Run(() => card.OffersRetry).ShouldBeFalse();
        _harness.Ui.Run(() => card.OffersProviders).ShouldBeTrue();
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Open Providers", "Stop the thread"]);
        _harness.Ui.Run(() => card.Body).ShouldNotContain("Retry");
    }

    /// <summary>
    /// The second review (pending the owner's review): a thread whose folder holds a file Saffron won't run next to
    /// cannot be fixed on the Providers page or by Retry; the card offers Stop the thread only, and its sentence says
    /// to delete the thread or start a new one.
    /// </summary>
    [Fact]
    public void A_card_for_an_unsafe_folder_offers_only_stop()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(RunErrorKind.FolderUnsafe, canRetry: false, finished: 0))));

        _harness.Ui.Run(() => card.OffersRetry).ShouldBeFalse();
        _harness.Ui.Run(() => card.OffersProviders).ShouldBeFalse();
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Stop the thread"]);
        _harness.Ui.Run(() => card.Body).ShouldStartWith("This thread's folder holds a file Saffron won't run");
    }

    /// <summary>X2b-I6: commands cannot run on this machine; the card points at the setup notes and offers Stop the thread only.</summary>
    [Fact]
    public void A_card_for_a_sandbox_that_cannot_run_commands_offers_only_stop()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(RunErrorKind.SandboxUnavailable, canRetry: false, finished: 0))));

        _harness.Ui.Run(() => (card.OffersRetry, card.OffersProviders)).ShouldBe((false, false));
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Stop the thread"]);
        _harness.Ui.Run(() => card.Body).ShouldBe("The agent runtime's sandbox couldn't run commands on this machine. Commands now run in Saffron's own sandbox: send a new message to carry on.");
    }

    /// <summary>Feature 0004, Z-3: commands never start in the user's own checkout with this CLI; the card points to New worktree and offers Stop only.</summary>
    [Fact]
    public void A_card_for_commands_that_cannot_run_in_a_checkout_points_to_a_new_worktree_and_offers_only_stop()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(RunErrorKind.SandboxCheckoutGit, canRetry: false, finished: 0))));

        _harness.Ui.Run(() => (card.OffersRetry, card.OffersProviders)).ShouldBe((false, false));
        _harness.Ui.Run(() => card.ButtonLabels.ToList()).ShouldBe(["Stop the thread"]);
        _harness.Ui.Run(() => card.Body).ShouldBe("The agent runtime can't run commands in your own checkout with this version. Start a New worktree thread to run commands.");
    }

    [Fact]
    public void Open_providers_on_the_card_opens_the_providers_page()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(RunErrorKind.CredentialRejected, canRetry: false))));

        _harness.Ui.Post(() => card.OpenProvidersCommand.Execute(null));

        _harness.ProvidersOpened.ShouldBe(1);
    }

    [Fact]
    public void A_usage_limit_offers_retry_at_once_and_its_sentence_ends_at_the_reset_time()
    {
        // DQ-18: "You've reached your plan's usage limit. It resets at 12:30." with Retry enabled.
        DateTimeOffset resets = _harness.Time.GetUtcNow().AddMinutes(30);
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card(RunErrorKind.UsageLimit, retryAfter: resets, finished: 2)));
        FailureCardRow card = _harness.Ui.Run(() => CardRow(thread));

        _harness.Ui.Run(() => card.OffersRetry).ShouldBeTrue();
        _harness.Ui.Run(() => card.IsRetryEnabled).ShouldBeTrue();
        _harness.Ui.Run(() => card.RetryCommand.CanExecute(null)).ShouldBeTrue();
        _harness.Ui.Post(() => thread.Composer.Text = "Go on");
        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeTrue();
        string at = TimeZoneInfo.ConvertTime(resets, _harness.Time.LocalTimeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        _harness.Ui.Run(() => card.Body).ShouldBe($"You've reached your plan's usage limit. It resets at {at}.");
    }

    [Fact]
    public void A_usage_limit_already_past_its_reset_can_be_retried_at_once()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card(RunErrorKind.UsageLimit, retryAfter: _harness.Time.GetUtcNow().AddMinutes(-1)))));

        _harness.Ui.Run(() => card.IsRetryEnabled).ShouldBeTrue();
    }

    [Fact]
    public async Task Retry_from_here_retries_with_no_note()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));

        await _harness.Ui.RunAsync(() => card.RetryCommand.ExecuteAsync(null));

        _harness.World.Threads.Retries.ShouldBe([(Id, (string?)null)]);
        _harness.World.Threads.Sends.ShouldBeEmpty();
    }

    [Fact]
    public async Task Stop_the_thread_stops_it()
    {
        FailureCardRow card = _harness.Ui.Run(() => CardRow(Shown(Card())));

        await _harness.Ui.RunAsync(() => card.StopCommand.ExecuteAsync(null));

        _harness.World.Threads.Stops.ShouldBe([Id]);
        _harness.World.Threads.Retries.ShouldBeEmpty();
    }

    [Fact]
    public async Task While_the_card_shows_the_composer_takes_a_note_and_sending_it_is_a_retry()
    {
        _harness.World.Threads.AddThread(Failed, [new UserMessageItem(1, "Tidy my notes")], Free, failure: Card());
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe("Add a note for when it resumes");
        _harness.Ui.Post(() => thread.Composer.Text = "Skip the archive folder");
        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());

        _harness.World.Threads.Retries.ShouldBe([(Id, (string?)"Skip the archive folder")]);
        _harness.World.Threads.Sends.ShouldBeEmpty();
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe(string.Empty);
    }

    [Fact]
    public async Task A_card_that_cannot_be_retried_leaves_the_composer_sending_messages()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card(RunErrorKind.ModelUnavailable, canRetry: false)));

        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe("Reply to the agent");
        _harness.Ui.Post(() => thread.Composer.Text = "Use another model");
        await _harness.Ui.RunAsync(() => thread.Composer.SubmitAsync());

        _harness.World.Threads.Sends.Select(send => send.Text).ShouldBe(["Use another model"]);
        _harness.World.Threads.Retries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refused_retry_says_why_above_the_composer()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));
        _harness.World.Threads.RetryResult = SendBlock.RuntimeNotTrusted;

        await _harness.Ui.RunAsync(() => CardRow(thread).RetryCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => thread.Composer.Block).ShouldBe(SendBlock.RuntimeNotTrusted);
        _harness.Ui.Run(() => thread.Composer.OffersProviders).ShouldBeTrue();
    }

    [Fact]
    public void The_card_arrives_and_goes_with_failure_changed()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(null));

        _harness.Ui.Post(() => thread.Apply(Batch(new FailureChanged(Card()))));
        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeOfType<FailureCardRow>();
        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe("Add a note for when it resumes");

        _harness.Ui.Post(() => thread.Apply(Batch(new FailureChanged(null))));
        _harness.Ui.Run(() => thread.Rows.Rows.OfType<FailureCardRow>().ToList()).ShouldBeEmpty();
        _harness.Ui.Run(() => thread.Composer.Placeholder).ShouldBe("Reply to the agent");
    }

    [Fact]
    public void A_changed_card_replaces_the_old_one()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card(finished: 0)));

        _harness.Ui.Post(() => thread.Apply(Batch(new FailureChanged(Card(finished: 3)))));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<FailureCardRow>().Single().Body).ShouldContain("Everything up to the last tool call is saved.");
    }

    [Fact]
    public void Items_that_arrive_while_the_card_shows_go_above_it()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(Card()));

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new UserMessageItem(4, "Continue from where you stopped.", IsRetry: true)]), new FailureChanged(null))));
        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeOfType<RetriedRow>();

        _harness.Ui.Post(() => thread.Apply(Batch(new FailureChanged(Card()))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([new ToolCallItem(5, "Read", ToolKind.File, "notes.md", ToolCallStatus.Running, null)]))));
        _harness.Ui.Run(() => thread.Rows[^1]).ShouldBeOfType<FailureCardRow>();
        _harness.Ui.Run(() => thread.Rows[^2]).ShouldBeOfType<ToolCallRow>();
    }

    [Fact]
    public async Task Stop_the_thread_then_the_engines_batch_removes_the_card_and_keeps_the_error_row()
    {
        _harness.World.Threads.AddThread(Failed, [new UserMessageItem(1, "Tidy my notes"), new RunErrorItem(2, RunErrorKind.TimedOut, true, null)], Free, failure: Card(RunErrorKind.TimedOut));
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count > 0);
        _harness.Ui.Run(() => CardRow(thread)).ShouldNotBeNull();

        await _harness.Ui.RunAsync(() => CardRow(thread).StopCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => thread.State == ThreadState.Stopped);

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<FailureCardRow>().ToList()).ShouldBeEmpty();
        _harness.Ui.Run(() => thread.Rows.Rows.OfType<RunErrorRow>().Count()).ShouldBe(1);
        _harness.Ui.Post(() => thread.Dispose());
    }

    [Fact]
    public void The_cards_name_for_assistive_technology_is_its_title()
    {
        CardRow(Shown(Card())).AccessibleName.ShouldBe("The run stopped");
    }
}
