using Saffron.Contracts.Common;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0049, AC-6 and AC-7: a thread that has waited two minutes for the user, with no press in Saffron's window, sends one reminder even
/// while the window has the focus; an answer, Pause, Stop, a deletion or the switch before that means none. The clock moves by hand: its
/// timers run inside <see cref="ShiftableTimeProvider.Advance"/>, so when it returns whatever they do is done.
/// </summary>
public sealed class ReminderTests : IAsyncDisposable
{
    private const string Canary = "firstlinecanary7f3a";
    private const string Built = """{"summary":"Made it."}""";
    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan NotYet = TimeSpan.FromSeconds(100);

    private readonly ShiftableTimeProvider _time = new();
    private readonly EngineFixture _fixture;
    private readonly SemaphoreSlim _settled = new(0);
    private InterceptingStore? _store;

    public ReminderTests()
    {
        _fixture = new EngineFixture(_time) { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.NotificationSettled = () => _settled.Release();
        Notifier.Focused = true;
        string home = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(home, "architect", "  summary: { type: text }\n");
        WorkflowFiles.Agent(home, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "flow.yml"), "name: Two steps\nsteps:\n  - agent: architect\n  - agent: developer\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "gated.yml"), "name: Signed off\nsteps:\n  - agent: architect\n  - id: ok\n    gate:\n      show: [architect.summary]\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RecordingNotifier Notifier => _fixture.Notifier;

    private IThreadService Threads => _fixture.Engine.Threads;

    private int Shown => Notifier.Reminders.Count(reminder => reminder.Shown);

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        _settled.Dispose();
    }

    private async Task SettledAsync()
    {
        TimeSpan limit = Patience.Limit;
        if (!await _settled.WaitAsync(limit, Token))
        {
            throw Patience.RanOut("the engine settled a notification", limit);
        }
    }

    /// <summary>A thread whose command waits for an answer; the turn goes on to <paramref name="after"/> once it has one.</summary>
    private async Task<ThreadId> AskingAsync(TurnGate? after = null, params FakeAsk[] asks)
    {
        FakeAsk[] all = asks.Length > 0 ? asks : [FakeAsk.Command("c1", "npm install")];
        FakeTurn turn = new FakeTurn().Session().Ask(all);
        _fixture.Provider.Enqueue((after is null ? turn : turn.Wait(after)).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync(Canary);
        for (int waiting = all.Length; waiting > 0; waiting--)
        {
            await SettledAsync();
        }

        return thread;
    }

    private async Task AnswerAsync(ThreadId thread)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
    }

    private async Task<ThreadId> FlowAsync(string workflow, FakeTurn first)
    {
        _fixture.Provider.Enqueue(first);
        StartThreadResult result = await Threads.StartAsync(
            new ScratchpadSource(), Canary, new Placement(WorkspaceKind.Scratchpad, null), "workflow:" + workflow, Token);
        await SettledAsync();
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private static bool IsDecision(WriteCommand command) => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision);

    private static FakeTurn Reply() =>
        new FakeTurn().Session().Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new OutputReturned(Built));

    [Fact]
    public async Task A_request_nobody_answers_is_reminded_of_once_after_two_minutes_though_the_window_has_the_focus()
    {
        await _fixture.StartAsync();
        ThreadId thread = await AskingAsync();
        _time.Advance(NotYet);
        Notifier.Reminders.ShouldBeEmpty();

        _time.Advance(Wait - NotYet);
        (SentNotification reminder, bool shown) = Notifier.Reminders.ShouldHaveSingleItem();
        (reminder.Thread, reminder.Title, shown).ShouldBe((thread, null, true));
        _time.Advance(Wait);
        _time.Advance(Wait);

        Notifier.Reminders.Count.ShouldBe(1);
        Notifier.Showing.ShouldHaveSingleItem().Thread.ShouldBe(thread);
    }

    [Fact]
    public async Task A_question_and_a_stop_of_saffrons_own_are_reminded_of_too()
    {
        await _fixture.StartAsync();
        ThreadId gate = await FlowAsync("gated", Reply().Emit(new TurnCompleted()));
        ThreadId stopped = await FlowAsync("flow", Reply()
            .Host((_, _) => _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, Saffron.Core.Secrets.SecretPrompt.Never, CancellationToken.None))
            .Emit(new TurnCompleted()));

        _time.Advance(Wait);

        Notifier.Reminders.Select(reminder => (reminder.Notification.Thread, reminder.Shown)).ShouldBe([(gate, true), (stopped, true)], ignoreOrder: true);
    }

    [Fact]
    public async Task One_that_finished_or_failed_is_not_reminded_of()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await _fixture.StartThreadAsync();
        await SettledAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: false, RetryAfter: null, "code")));
        await _fixture.StartThreadAsync();
        await SettledAsync();

        _time.Advance(Wait);

        Notifier.Reminders.ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_press_in_the_window_begins_the_two_minutes_again()
    {
        await _fixture.StartAsync();
        await AskingAsync();
        for (int press = 0; press < 3; press++)
        {
            _time.Advance(NotYet);
            _fixture.Engine.Presence.Acted();
        }

        _time.Advance(NotYet);
        Notifier.Reminders.ShouldBeEmpty();

        _time.Advance(Wait - NotYet);
        Shown.ShouldBe(1);
    }

    [Theory]
    [InlineData("answered")]
    [InlineData("paused")]
    [InlineData("stopped")]
    [InlineData("deleted")]
    [InlineData("off")]
    [InlineData("off and on")]
    [InlineData("closed")]
    public async Task What_ends_the_wait_means_that_none_is_sent(string how)
    {
        await _fixture.StartAsync();
        TurnGate after = new();
        ThreadId thread = how == "stopped" ? await FlowAsync("gated", Reply().Emit(new TurnCompleted())) : await AskingAsync(after);
        _time.Advance(NotYet);

        switch (how)
        {
            case "answered":
                await AnswerAsync(thread);
                break;
            case "paused":
                await Threads.PauseAsync(thread, Token);
                break;
            case "stopped":
                await using (ThreadView view = _fixture.Observe(thread))
                {
                    await view.WaitForAsync(seen => seen.Gate is not null);
                    (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
                }

                break;
            case "deleted":
                await Threads.DeleteAsync(thread, Token);
                break;
            case "closed":
                await _fixture.CloseAsync();
                break;
            default:
                await _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token);
                if (how == "off and on")
                {
                    await _fixture.Engine.RunSettings.SetNotificationsAsync(true, Token);
                }

                break;
        }

        _time.Advance(Wait);

        Notifier.Reminders.ShouldBeEmpty();
    }

    /// <summary>The timer has fired already as it happens: the thread is looked at again under its lock, and none is asked for.</summary>
    [Theory]
    [InlineData("answered")]
    [InlineData("deleted")]
    [InlineData("off")]
    public async Task What_ends_the_wait_as_its_time_is_up_means_that_none_is_sent(string how)
    {
        await _fixture.StartAsync();
        TurnGate after = new();
        ThreadId thread = await AskingAsync(after);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        _fixture.Signals.BeforeReminder = () => Task.Run(() => how switch
        {
            "answered" => (Task)Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, CancellationToken.None),
            "deleted" => Threads.DeleteAsync(thread, CancellationToken.None),
            _ => _fixture.Engine.RunSettings.SetNotificationsAsync(false, CancellationToken.None),
        }).Wait(Patience.Limit).ShouldBeTrue();

        _time.Advance(Wait);

        Notifier.Reminders.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_the_switch_off_when_it_began_to_wait_none_is_sent()
    {
        await _fixture.StartAsync();
        await _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token);
        await AskingAsync();

        _time.Advance(Wait);

        Notifier.Reminders.ShouldBeEmpty();
    }

    /// <summary>The app is closing and the thread still waits: its pause comes after the notifier is closed.</summary>
    [Fact]
    public async Task One_that_falls_due_as_the_app_closes_is_not_sent()
    {
        await _fixture.StartAsync();
        await AskingAsync();
        Notifier.OnClose = () => _time.Advance(Wait);

        await _fixture.CloseAsync();

        Notifier.Reminders.ShouldBeEmpty();
    }

    /// <summary>The answer comes when the reminder is decided on and not yet asked for: the desktop never shows it.</summary>
    [Fact]
    public async Task One_overtaken_by_the_answer_is_never_shown()
    {
        await _fixture.StartAsync();
        TurnGate after = new();
        ThreadId thread = await AskingAsync(after);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        Notifier.BeforeRemind = () => Task.Run(
            () => Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, CancellationToken.None)).Wait(Patience.Limit).ShouldBeTrue();

        _time.Advance(Wait);

        Notifier.Reminders.ShouldHaveSingleItem().Shown.ShouldBeFalse();
        Notifier.Showing.ShouldBeEmpty();
        _time.ArmedCount(wait => wait == Wait).ShouldBe(0, "nothing is left to look at the thread");
    }

    /// <summary>One the desktop shows already is enough. Opened and left without an answer, the thread waits its two minutes again.</summary>
    [Fact]
    public async Task While_one_is_up_none_is_added_and_opened_without_an_answer_it_is_reminded_of_once()
    {
        Notifier.Focused = false;
        await _fixture.StartAsync();
        ThreadId thread = await AskingAsync();
        Notifier.Showing.Count.ShouldBe(1);
        _time.Advance(Wait);
        _time.Advance(Wait);
        (Notifier.Reminders.Count, Shown, Notifier.Showing.Count).ShouldBe((1, 0, 1), "asked for once, not every two minutes");

        await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), Token);
        Notifier.Showing.ShouldBeEmpty();
        _time.Advance(NotYet);
        Shown.ShouldBe(0);
        _time.Advance(Wait);
        _time.Advance(Wait);

        Shown.ShouldBe(1);
    }

    /// <summary>With the focus in the window no notification was up, and the thread's own timer runs on from its request: opened, it waits two whole minutes again.</summary>
    [Fact]
    public async Task Opening_the_thread_begins_the_two_minutes_again()
    {
        await _fixture.StartAsync();
        ThreadId thread = await AskingAsync();
        _time.Advance(NotYet);
        await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), Token);
        _time.Advance(NotYet);
        Notifier.Reminders.ShouldBeEmpty();

        _time.Advance(Wait - NotYet);

        Shown.ShouldBe(1);
    }

    /// <summary>An answer the store refuses has the thread looked at anew at once: what is left counts from its opening.</summary>
    [Fact]
    public async Task An_answer_the_store_refused_leaves_the_two_minutes_from_the_threads_opening()
    {
        await _fixture.StartAsync();
        ThreadId thread = await FlowAsync("gated", Reply().Emit(new TurnCompleted()));
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        _time.Advance(NotYet);
        await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), Token);
        _time.Advance(NotYet);
        _store!.FailWrite = IsDecision;
        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.NotSaved);

        _time.Advance(TimeSpan.Zero);
        Notifier.Reminders.ShouldBeEmpty();

        _time.Advance(Wait - NotYet);
        Shown.ShouldBe(1);
    }

    /// <summary>
    /// The thread is opened as its reminder is asked for: one was up and the user took it down by that, or the reminder itself is overtaken. None was
    /// shown, so the thread waits its two minutes again.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Opened_while_its_reminder_is_asked_for_the_thread_is_reminded_of_two_minutes_later(bool focused, bool after)
    {
        Notifier.Focused = focused;
        await _fixture.StartAsync();
        ThreadId thread = await AskingAsync();
        void Open()
        {
            (Notifier.BeforeRemind, Notifier.AfterRemind) = (null, null);
            Task.Run(() => _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), CancellationToken.None)).Wait(Patience.Limit).ShouldBeTrue();
        }

        Notifier.BeforeRemind = after ? null : Open;
        Notifier.AfterRemind = after ? Open : null;
        _time.Advance(Wait);
        Shown.ShouldBe(0);
        Notifier.Showing.ShouldBeEmpty();

        _time.Advance(NotYet);
        Shown.ShouldBe(0);
        _time.Advance(Wait - NotYet);
        Shown.ShouldBe(1);
    }

    /// <summary>The first request is answered and the next one asked as the first one's time is up: the next has two minutes of its own.</summary>
    [Fact]
    public async Task The_next_request_is_not_reminded_of_by_the_time_of_the_one_before()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Ask(FakeAsk.Command("c1", "ls")).Ask(FakeAsk.Command("c2", "pwd")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        _fixture.Signals.BeforeReminder = () =>
        {
            _fixture.Signals.BeforeReminder = null;
            Task.Run(async () =>
            {
                await AnswerAsync(thread);
                await SettledAsync();
            }).Wait(Patience.Limit).ShouldBeTrue();
        };

        _time.Advance(Wait);
        Notifier.Reminders.ShouldBeEmpty();

        _time.Advance(Wait);
        Shown.ShouldBe(1);
    }

    /// <summary>A thread deleted while its answer is being stored, which the store then refuses: what the answer changed is put back, and the thread is gone all the same.</summary>
    [Fact]
    public async Task A_refused_answer_of_a_thread_deleted_meanwhile_brings_no_reminder()
    {
        await _fixture.StartAsync();
        ThreadId thread = await FlowAsync("gated", Reply().Emit(new TurnCompleted()));
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        TaskCompletionSource storing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource refused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store!.HoldWrite = command =>
        {
            if (!IsDecision(command))
            {
                return null;
            }

            storing.TrySetResult();
            return refused.Task;
        };
        Task<SendBlock> answer = Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token);
        await storing.Task.WaitAsync(Patience.Limit, Token);
        await Threads.DeleteAsync(thread, Token);

        refused.SetException(new StoreWriteException("The test refused this write."));
        (await answer).ShouldBe(SendBlock.NotSaved);
        _time.Advance(Wait);

        Notifier.Reminders.ShouldBeEmpty();
    }

    /// <summary>A message to a thread that Saffron itself stopped, which can't be handed to the store: the thread still needs the user.</summary>
    [Fact]
    public async Task A_message_that_was_not_saved_leaves_the_wait_of_a_thread_saffron_stopped()
    {
        await _fixture.StartAsync();
        ThreadId thread = await FlowAsync("flow", Reply()
            .Host((_, _) => _fixture.Secrets.DeleteAsync(_fixture.Provider.CredentialKind.Key, Saffron.Core.Secrets.SecretPrompt.Never, CancellationToken.None))
            .Emit(new TurnCompleted()));
        await _fixture.Engine.Providers.SaveCredentialAsync(new ProviderId("fake"), "fake-token", new SecretText(EngineFixture.SeededToken), Token);
        _store!.BeforeWrite = command =>
        {
            if (command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Working))
            {
                _store.BeforeWrite = null;
                throw new StoreWriteException("The test refused this write.");
            }
        };
        (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.NotSaved);

        _time.Advance(Wait);

        Notifier.Reminders.ShouldHaveSingleItem().Notification.Thread.ShouldBe(thread);
    }

    /// <summary>The only request, which the store refused: its card never came, and the agent works on.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_request_the_store_refused_is_not_reminded_of_while_the_agent_works_on(bool asItIsTakenBack)
    {
        await _fixture.StartAsync();
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, cancellationToken) =>
            await Should.ThrowAsync<StoreWriteException>(async () => await host.RequestPermissionAsync(FakeAsk.Command("c1", "ls").Request, cancellationToken))).Wait(gate).Emit(new TurnCompleted()));
        _store!.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request);
        bool takenBack = false;
        _fixture.Signals.RequestTakenBack = () =>
        {
            takenBack = true;
            if (asItIsTakenBack)
            {
                _time.Advance(Wait);
            }
        };
        await _fixture.StartThreadAsync();
        await gate.Reached.WaitAsync(Patience.Limit, Token);
        takenBack.ShouldBeTrue();

        _time.Advance(Wait);

        Notifier.Reminders.ShouldBeEmpty();
        gate.Release();
    }

    [Fact]
    public async Task A_reminder_goes_with_the_answer_and_with_the_next_press_while_its_thread_is_shown()
    {
        await _fixture.StartAsync();
        TurnGate after = new();
        ThreadId answered = await AskingAsync(after);
        ThreadId seen = await AskingAsync(after);
        _time.Advance(Wait);
        Notifier.Showing.Count.ShouldBe(2);

        // A press alone takes none down: its thread may not be the one on screen.
        _fixture.Engine.Presence.Acted();
        Notifier.Showing.Count.ShouldBe(2);
        _fixture.Engine.Presence.Saw(seen);
        Notifier.Showing.ShouldHaveSingleItem().Thread.ShouldBe(answered);
        await AnswerAsync(answered);
        Notifier.Showing.ShouldBeEmpty();

        // Once for each request, also after it was seen.
        _time.Advance(Wait);
        Shown.ShouldBe(2);
    }

    [Fact]
    public async Task The_next_request_of_the_thread_has_a_reminder_of_its_own()
    {
        await _fixture.StartAsync();
        TurnGate between = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Ask(FakeAsk.Command("c1", "ls")).Wait(between).Ask(FakeAsk.Command("c2", "pwd")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        _time.Advance(Wait);
        await AnswerAsync(thread);
        await between.Reached.WaitAsync(Patience.Limit, Token);
        between.Release();
        await SettledAsync();

        _time.Advance(Wait);

        Shown.ShouldBe(2);
        Notifier.Reminders.Select(reminder => reminder.Notification.Id).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task A_second_request_the_store_refused_leaves_the_first_ones_wait_as_it_was()
    {
        await _fixture.StartAsync();
        TurnGate gate = new();
        TaskCompletionSource refused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource askSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, cancellationToken) =>
        {
            Task waiting = host.RequestPermissionAsync(FakeAsk.Command("c1", "ls").Request, cancellationToken).AsTask();
            await askSecond.Task.WaitAsync(cancellationToken);
            await Should.ThrowAsync<StoreWriteException>(async () => await host.RequestPermissionAsync(FakeAsk.Command("c2", "pwd").Request, cancellationToken));
            refused.SetResult();
            await waiting;
        }).Wait(gate));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        _store!.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request);
        _time.Advance(NotYet);
        askSecond.SetResult();
        await refused.Task.WaitAsync(Patience.Limit, Token);
        Notifier.Reminders.ShouldBeEmpty();

        // What is left of the first one's two minutes, and not two more.
        _time.Advance(Wait - NotYet);

        Notifier.Reminders.ShouldHaveSingleItem().Notification.Thread.ShouldBe(thread);
        Shown.ShouldBe(1);
    }

    [Fact]
    public async Task An_answer_the_store_refused_leaves_the_question_and_its_wait()
    {
        await _fixture.StartAsync();
        ThreadId thread = await FlowAsync("gated", Reply().Emit(new TurnCompleted()));
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        _store!.FailWrite = IsDecision;
        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.NotSaved);

        _time.Advance(Wait);
        Shown.ShouldBe(1);

        // Refused again once it was reminded of: that was its one.
        _store.FailWrite = IsDecision;
        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.NotSaved);
        _time.Advance(Wait);
        Notifier.Reminders.Count.ShouldBe(1);
    }

    [Fact]
    public async Task No_press_and_no_title_is_in_a_log()
    {
        await _fixture.StartAsync();
        ThreadId thread = await AskingAsync();
        _fixture.Engine.Presence.Acted();
        _fixture.Engine.Presence.Saw(thread);
        _fixture.Engine.Presence.Saw(new ThreadId("0123456789abcdef0123456789abcdef"));
        _time.Advance(Wait);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "0123456789abcdef0123456789abcdef").ShouldBeEmpty();
    }
}
