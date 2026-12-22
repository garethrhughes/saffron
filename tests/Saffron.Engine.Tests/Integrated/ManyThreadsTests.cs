using Saffron.Contracts.Common;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Notifications;
using Saffron.Engine.Testing;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0037 from the store to the words on screen: the real engine and the real view models joined as the head joins them (AC-4,
/// AC-5, AC-8, AC-9, AC-10, AC-12, AC-13, AC-15, AC-16).
/// </summary>
public sealed class ManyThreadsTests : IAsyncDisposable
{
    private const string WaitsForASlot = "This thread is queued. It starts when a running thread finishes.";

    private readonly UiWorld _ui = new();

    private QueueWorld World => _ui.World;

    public ValueTask DisposeAsync() => _ui.DisposeAsync();

    [Fact]
    public async Task With_no_threads_saffron_opens_on_the_new_thread_form_and_with_some_on_all_threads()
    {
        await _ui.OpenAsync();
        _ui.Ui.Run(() => (_ui.Workspace.IsNewThread, _ui.Workspace.IsAllThreads)).ShouldBe((true, false));
        ThreadId thread = (await _ui.SendNewAsync("Says hello")).Id;
        await World.StateAsync(thread, ThreadState.Done);
        await _ui.QuitAsync();

        await _ui.OpenAsync();
        await _ui.Ui.Until(() => _ui.AllThreads.HasCap);

        _ui.Ui.Run(() => (_ui.Workspace.IsAllThreads, _ui.List(), _ui.AllThreads.CapText)).ShouldBe((true, "Done:, Says hello", "2"));
        AllThreadsThread row = _ui.Ui.Run(() => _ui.Row(thread))!;
        (row.Sentence, row.Project, row.ActionText).ShouldBe(("Finished", "Scratchpad", "Open"));
    }

    [Fact]
    public async Task A_third_thread_waits_and_starts_when_one_finishes()
    {
        (ThreadId first, _) = await FullAsync();
        await _ui.Ui.RunAsync(() => _ui.Workspace.NewScratchpadThreadAsync());
        await _ui.Ui.Until(() => _ui.Workspace.Current is NewThreadViewModel { RunsLine: "Waits in Queued until a running thread finishes." });

        ThreadViewModel third = await _ui.SendNewAsync("Three");
        await _ui.Ui.Until(() => third.Composer.OffersStartNow && third.Composer.HasBlockSentence);
        _ui.Ui.Run(() => (third.State, third.CanPause, third.Composer.BlockSentence, third.Composer.CanSubmit, third.Composer.OffersProviders))
            .ShouldBe((ThreadState.Queued, false, WaitsForASlot, false, false));

        await _ui.ShowAllThreadsAsync();
        await _ui.Ui.Until(() => _ui.Row(third.Id) is not null);
        _ui.Ui.Run(() => (_ui.Row(third.Id)!.Sentence, _ui.Row(third.Id)!.ActionText)).ShouldBe(("Starts when a running thread finishes", "Start now"));
        TurnGate begun = World.HoldNextTurn();

        await World.EndAsync(first);
        await QueueWorld.WithinAsync(begun.Reached, "the third thread's turn");

        await _ui.Ui.Until(() => _ui.Row(third.Id) is { ActionText: "Open", Sentence: "Working" } && _ui.Row(first) is { Sentence: "Finished" });
        _ui.Ui.Run(_ui.List).ShouldBe("Working:, Three, Two, Done:, One");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Start_now_begins_it_over_the_cap_from_its_row_and_from_its_own_view(bool fromRow)
    {
        await FullAsync();
        ThreadViewModel third = await _ui.SendNewAsync("Three");
        await _ui.Ui.Until(() => third.Composer.OffersStartNow);
        TurnGate begun = World.HoldNextTurn();

        if (fromRow)
        {
            await _ui.ShowAllThreadsAsync();
            await _ui.Ui.RunAsync(() => _ui.Row(third.Id)!.ActCommand.ExecuteAsync(null));
            await _ui.Ui.Until(() => _ui.Row(third.Id) is { Sentence: "Working" });
            _ui.Ui.Run(() => _ui.Workspace.IsAllThreads).ShouldBeTrue();
        }
        else
        {
            await _ui.Ui.RunAsync(() => third.Composer.StartNowCommand!.ExecuteAsync(null));
            await _ui.Ui.Until(() => third.State == ThreadState.Working && !third.Composer.OffersStartNow);
            _ui.Ui.Run(() => third.Composer.BlockSentence).ShouldNotContain("queued");
        }

        await QueueWorld.WithinAsync(begun.Reached, "the third thread's turn");
        World.StepsStarted(third.Id).ShouldBe(1);

        // The cap is as it was: the next one waits.
        await World.QueuedAsync("Four");
    }

    [Fact]
    public async Task A_locked_keychain_says_so_where_the_thread_waits_and_lets_it_go_once_unlocked()
    {
        (ThreadId first, _) = await FullAsync();
        ThreadViewModel third = await _ui.SendNewAsync("Three");
        await _ui.Ui.Until(() => third.Composer.BlockSentence == WaitsForASlot);

        // Only what holds the queue changes: the thread stays Queued, and its open view is told.
        World.Fixture.Secrets.Problem = SecretStoreProblem.Locked;
        await World.EndAsync(first);
        await _ui.Ui.Until(() => third.Composer.BlockSentence == "This thread is queued. Waits: your keychain is locked.");
        _ui.Ui.Run(() => (third.State, third.Composer.OffersStartNow, third.Composer.OffersProviders)).ShouldBe((ThreadState.Queued, true, true));

        await _ui.ShowAllThreadsAsync();
        await _ui.Ui.Until(() => _ui.Row(third.Id) is { Sentence: "Waits: your keychain is locked" });
        TurnGate begun = World.HoldNextTurn();

        World.Fixture.Secrets.Problem = SecretStoreProblem.None;
        await World.Fixture.Engine.LookAgainForQueueAsync();

        await QueueWorld.WithinAsync(begun.Reached, "the third thread's turn");
        await _ui.Ui.Until(() => _ui.Row(third.Id) is { Sentence: "Working" });
    }

    [Fact]
    public async Task Start_now_with_the_keychain_locked_says_why_in_the_row()
    {
        (ThreadId first, _) = await FullAsync();
        ThreadId third = await World.QueuedAsync("Three");
        World.Fixture.Secrets.Problem = SecretStoreProblem.Locked;
        await World.EndAsync(first);
        await _ui.ShowAllThreadsAsync();
        await _ui.Ui.Until(() => _ui.Row(third) is { Sentence: "Waits: your keychain is locked" });

        await _ui.Ui.RunAsync(() => _ui.Row(third)!.ActCommand.ExecuteAsync(null));

        await _ui.Ui.Until(() => _ui.Row(third)!.Sentence == RunSentences.ForBlock(SendBlock.SecretStoreLocked, _ui.Words));
        World.Stored(third).ShouldBe("queued");
    }

    [Fact]
    public async Task A_thread_that_asks_to_run_a_command_says_so_and_review_opens_it()
    {
        await _ui.OpenAsync();
        using FakeAsk ask = FakeAsk.Command("c1", "touch made.txt");
        World.Fixture.Provider.Enqueue(new FakeTurn().Session().Ask(ask).Emit(new Core.Providers.TurnCompleted()));
        ThreadId thread = await World.Fixture.StartThreadAsync("One");
        await _ui.Ui.Until(() => _ui.Workspace.OpenThread is not null);
        await _ui.ShowAllThreadsAsync();
        await _ui.Ui.Until(() => _ui.Row(thread) is { Sentence: "The agent wants to run a command", ActionText: "Review" });

        await _ui.Ui.RunAsync(() => _ui.Row(thread)!.ActCommand.ExecuteAsync(null));

        await _ui.Ui.Until(() => _ui.Workspace.OpenThread is { State: ThreadState.NeedsYou } open && open.Id == thread);
        World.Stored(thread).ShouldBe("needs_you");
    }

    [Fact]
    public async Task The_cap_raised_in_settings_starts_the_queued_thread_and_lowered_stops_none()
    {
        await FullAsync();
        ThreadId third = await World.QueuedAsync("Three");
        TurnGate begun = World.HoldNextTurn();
        _ui.Press(RailDestination.Settings);
        GeneralSettingsViewModel general = _ui.Ui.Run(() => _ui.Shell.Settings!.General!);
        _ui.Ui.Post(() => _ui.Shell.Settings!.Select(SettingsViewModel.GeneralSection));
        await _ui.Ui.Until(() => general.CapText == "2");

        await _ui.Ui.RunAsync(() => general.IncreaseCommand.ExecuteAsync(null));
        await QueueWorld.WithinAsync(begun.Reached, "the third thread's turn");
        (await World.Fixture.Engine.RunSettings.ReadAsync(QueueWorld.Token)).RunningCap.ShouldBe(3);

        await _ui.ShowAllThreadsAsync();
        await _ui.Ui.Until(() => _ui.AllThreads.CapText == "3" && _ui.Row(third) is { Sentence: "Working" });

        // Changed while the screen is open, as another window of the same settings would: the footer follows and nothing stops.
        await _ui.Ui.RunAsync(() => general.DecreaseCommand.ExecuteAsync(null));
        await _ui.Ui.Until(() => _ui.AllThreads.CapText == "2");
        _ui.Ui.Run(_ui.List).ShouldBe("Working:, Three, Two, One");
    }

    [Theory]
    [InlineData("all threads")]
    [InlineData("a queued thread")]
    [InlineData("settings")]
    [InlineData("settings, over all threads")]
    public async Task A_notification_opens_its_thread_from_wherever_the_window_is(string from)
    {
        (ThreadId first, _) = await FullAsync();
        ThreadViewModel queued = await _ui.SendNewAsync("Three");
        await _ui.Ui.Until(() => queued.Composer.OffersStartNow);
        await World.Fixture.Engine.Threads.StartNowAsync(queued.Id, QueueWorld.Token);
        ThreadId fourth = await World.QueuedAsync("Four");
        await _ui.Ui.Until(() => _ui.Workspace.OpenThread is { IsQueued: true } open && open.Id == fourth);
        await World.EndAsync(first);
        await World.Fixture.Notifier.SentAsync(1, QueueWorld.Token);
        SentNotification notification = World.Fixture.Notifier.Sent.Single(sent => sent.Thread == first);
        notification.Kind.ShouldBe(NotificationKind.Finished);
        if (from.EndsWith("all threads", StringComparison.Ordinal))
        {
            await _ui.ShowAllThreadsAsync();
        }

        if (from.StartsWith("settings", StringComparison.Ordinal))
        {
            _ui.Press(RailDestination.Settings);
        }

        await _ui.Ui.RunAsync(() => _ui.Shell.OpenThreadAsync(first));

        await _ui.Ui.Until(() => _ui.Workspace.OpenThread is { State: ThreadState.Done } open && open.Id == first);
        _ui.Ui.Run(() => (_ui.Shell.ShowsWorkspace, _ui.Workspace.IsAllThreads, _ui.AllThreads.IsShown)).ShouldBe((true, false, false));
        World.Fixture.Notifier.Withdrawn.ShouldContain(notification.Id);
    }

    /// <summary>AC-6 and AC-18: queued when Saffron closed, it is paused when Saffron opens, says so in both places, and either Resume begins it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Quit_with_a_thread_queued_it_is_paused_until_resume_is_pressed(bool fromTheHeading)
    {
        await FullAsync();
        ThreadId third = await World.QueuedAsync("Three");
        await _ui.QuitAsync();
        TurnGate begun = World.HoldNextTurn();

        await _ui.OpenAsync();

        await _ui.Ui.Until(() => _ui.Workspace.IsAllThreads && _ui.Row(third) is { Sentence: "Paused when Saffron closed", ActionText: "Start now" });
        _ui.Ui.Run(_ui.List).ShouldStartWith("NeedsYou:");
        AllThreadsHeading heading = _ui.Ui.Run(() => _ui.AllThreads.Rows.Rows.OfType<AllThreadsHeading>().Single(line => line.Group == AllThreadsGroup.Queued));
        _ui.Ui.Run(() => heading.IsPaused).ShouldBeTrue();
        begun.Reached.IsCompleted.ShouldBeFalse();
        if (fromTheHeading)
        {
            await _ui.Ui.RunAsync(() => heading.ResumeCommand.ExecuteAsync(null));
        }
        else
        {
            await _ui.Ui.RunAsync(() => _ui.Shell.OpenThreadAsync(third));
            await _ui.Ui.Until(() => _ui.Workspace.OpenThread is { } open && open.Id == third && open.Composer.OffersResumeQueue);
            ComposerViewModel composer = _ui.Ui.Run(() => _ui.Workspace.OpenThread!.Composer);
            _ui.Ui.Run(() => (composer.BlockSentence, composer.OffersStartNow)).ShouldBe(("This thread is paused. It was queued when Saffron closed.", true));
            await _ui.Ui.RunAsync(() => composer.ResumeQueueCommand!.ExecuteAsync(null));
        }

        await QueueWorld.WithinAsync(begun.Reached, "the third thread's turn");
        await _ui.ShowAllThreadsAsync();
        await _ui.Ui.Until(() => _ui.Row(third) is { Sentence: "Working" });
        _ui.Ui.Run(() => _ui.AllThreads.Rows.Rows.OfType<AllThreadsHeading>().Any(line => line.IsPaused)).ShouldBeFalse();
    }

    /// <summary>The window open, and two threads working: the cap.</summary>
    private async Task<(ThreadId First, ThreadId Second)> FullAsync()
    {
        await _ui.OpenAsync();
        return (await World.WorkingAsync("One"), await World.WorkingAsync("Two"));
    }
}
