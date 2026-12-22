using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Notifications;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workspace;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, AC-14 (ADR 0077 points 13 and 15): a thread that needs the user, finishes or fails notifies once, after the
/// store holds the state, with its short title and never its first line; answered, run again, opened or deleted, it is
/// withdrawn. Against a real SQLite file, the fake provider and a notifier that reaches no desktop.
/// </summary>
public sealed class NotificationTests : IAsyncDisposable
{
    private const string Canary = "firstlinecanary7f3a";
    private const string Named = "Namedcanary login redirect";
    private const string LongLine = "firstlinecanary7f3a must never be read by anyone who can see the lock screen of this machine";
    private const string Npm = "npm install --save-dev msw";
    private const string Built = """{"summary":"Made it."}""";

    /// <summary>A workflow that ends with a gate.</summary>
    private const string Gated = """
        name: Signed off
        steps:
          - agent: architect
          - id: ok
            gate:
              show: [architect.summary]
        """;

    private readonly EngineFixture _fixture;
    private readonly SemaphoreSlim _settled = new(0);
    private InterceptingStore? _store;

    public NotificationTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.NotificationSettled = () => _settled.Release();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RecordingNotifier Notifier => _fixture.Notifier;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        _settled.Dispose();
    }

    /// <summary>One more coming to rest (or question) is over, whatever it meant for a notification.</summary>
    private async Task SettledAsync()
    {
        TimeSpan limit = Patience.Limit;
        if (!await _settled.WaitAsync(limit, Token))
        {
            throw Patience.RanOut("the engine settled a notification", limit);
        }
    }

    private static FakeTurn Asking(FakeAsk ask) =>
        new FakeTurn().Session()
            .Emit(new ToolCallStarted(ask.Request.CallId, ask.Request.Tool, ask.Request.Effect, ask.Request.Target, ask.Request.InputJson, ask.Request.Verdict))
            .Ask(ask).Emit(new ToolResult(ask.Request.CallId, ToolOutcome.Succeeded, "added", OmittedBlocks: 0)).Emit(new TurnCompleted());

    private async Task<ThreadId> StartFlowAsync(string text = "Plan it")
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), text, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>A thread that has finished, its Finished up.</summary>
    private async Task<ThreadId> FinishedAsync()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Finished);
        return thread;
    }

    /// <summary>What the database says of the thread at the moment each notification is about to go out.</summary>
    private List<string> StatesAtSend()
    {
        List<string> states = [];
        Notifier.BeforeSend = (thread, _) => states.Add(_fixture.Column($"SELECT state FROM thread WHERE id = '{thread.Value}'").Single());
        return states;
    }

    [Fact]
    public async Task A_thread_that_finishes_sends_finished_once_after_the_store_holds_it()
    {
        List<string> states = StatesAtSend();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));

        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();

        SentNotification sent = Notifier.Sent.ShouldHaveSingleItem();
        (sent.Thread, sent.Kind).ShouldBe((thread, NotificationKind.Finished));
        states.ShouldBe(["done"]);
    }

    [Fact]
    public async Task A_thread_that_fails_sends_failed_once_after_the_store_holds_it()
    {
        List<string> states = StatesAtSend();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.TimedOut));

        await _fixture.StartThreadAsync();
        await SettledAsync();

        Notifier.Sent.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Failed);
        states.ShouldBe(["failed"]);
    }

    [Fact]
    public async Task A_command_that_asks_sends_needs_you_after_the_store_holds_it_then_the_end_sends_finished()
    {
        List<string> states = StatesAtSend();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(Asking(FakeAsk.Command("c1", Npm)));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);

        await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        await SettledAsync();

        Notifier.Sent.Select(sent => sent.Kind).ShouldBe([NotificationKind.NeedsYou, NotificationKind.Finished]);
        states.ShouldBe(["needs_you", "done"]);
        Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Finished);
    }

    [Fact]
    public async Task An_end_the_store_refused_sends_nothing()
    {
        await _fixture.StartAsync();
        _store!.FailWrite = command => command.Ops.OfType<UpdateThreadState>().Any(op => op.State == ThreadState.Done);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));

        await _fixture.StartThreadAsync();
        await SettledAsync();

        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_workflow_of_three_steps_sends_one_finished()
    {
        foreach (string agent in new[] { "architect", "developer", "reviewer" })
        {
            WorkflowFiles.Agent(HomeRoot, agent, "  summary: { type: text }\n");
            _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        }

        WorkflowFiles.Workflow(HomeRoot, "flow", "Three", "architect", "developer", "reviewer");
        await _fixture.StartAsync();

        await StartFlowAsync();
        await SettledAsync();

        _fixture.Provider.Requests.Count.ShouldBe(3);
        Notifier.Sent.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Finished);
    }

    [Fact]
    public async Task A_gates_answer_that_ends_the_workflow_sends_finished_and_takes_the_question_away()
    {
        ThreadId thread = await AtLastGateAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.NeedsYou);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);

        Notifier.Sent.Select(sent => sent.Kind).ShouldBe([NotificationKind.NeedsYou, NotificationKind.Finished]);
        Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Finished);
    }

    [Fact]
    public async Task An_answer_the_store_refused_leaves_the_question_up_and_sends_nothing_more()
    {
        ThreadId thread = await AtLastGateAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Gate is not null);
        string question = Notifier.Showing.ShouldHaveSingleItem().Id;
        _store!.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision);

        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.NotSaved);

        Notifier.Showing.ShouldHaveSingleItem().Id.ShouldBe(question);
        Notifier.Sent.Count.ShouldBe(1);

        // It is still the thread's own: the delete takes it away.
        await Threads.DeleteAsync(thread, Token);
        Notifier.Showing.ShouldBeEmpty();
    }

    private async Task<ThreadId> AtLastGateAsync()
    {
        WorkflowFiles.Agent(HomeRoot, "architect", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), Gated);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await StartFlowAsync();
        await SettledAsync();
        return thread;
    }

    [Fact]
    public async Task A_pause_sends_none()
    {
        await _fixture.StartAsync();
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate));
        ThreadId thread = await _fixture.StartThreadAsync();
        await gate.Reached.WaitAsync(Patience.Limit, Token);

        await Threads.PauseAsync(thread, Token);
        await SettledAsync();

        _fixture.Column("SELECT state FROM thread").ShouldBe(["stopped"]);
        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_deletion_while_it_works_sends_none()
    {
        await _fixture.StartAsync();
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate));
        ThreadId thread = await _fixture.StartThreadAsync();
        await gate.Reached.WaitAsync(Patience.Limit, Token);

        await Threads.DeleteAsync(thread, Token);

        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_quit_sends_none_though_a_waiting_request_ends_the_thread_failed()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(Asking(FakeAsk.Command("c1", Npm)));
        await _fixture.StartThreadAsync();
        await SettledAsync();

        await _fixture.CloseAsync();

        _fixture.Column("SELECT state FROM thread").ShouldBe(["failed"]);
        Notifier.Sent.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.NeedsYou);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_named_threads_notification_carries_its_title_after_a_restart_too()
    {
        TaskCompletionSource titled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.TitleSettled = () => titled.TrySetResult();
        _fixture.Provider.Titles = (_, _, _) => Task.FromResult<TitleReply?>(new TitleReply(Named));
        TurnGate gate = new();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync(Canary);
        await titled.Task.WaitAsync(Patience.Limit, Token);
        gate.Release();
        await SettledAsync();

        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Again"));
        await Threads.SendAsync(thread, "Again", Token);
        await SettledAsync();

        Notifier.Sent.Select(sent => sent.Title).ShouldBe([Named, Named]);
    }

    [Fact]
    public async Task A_first_line_title_is_in_no_notification_and_no_log_nor_is_a_short_one_logged()
    {
        // The first thread's title call fails; the second's gives a name. Each asks, finishes and fails, and once more after a restart.
        TaskCompletionSource titled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Titles = (request, _, _) => Task.FromResult<TitleReply?>(
            request.Message.Contains(Canary, StringComparison.Ordinal) ? new TitleReply(null, "api_status_500") : new TitleReply(Named));
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(Asking(FakeAsk.Command("c1", Npm)));
        ThreadId thread = await _fixture.StartThreadAsync(Canary + " in the first line\nand more");
        await SettledAsync();
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        }

        await SettledAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.TimedOut));
        await Threads.SendAsync(thread, "Again", Token);
        await SettledAsync();
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await Threads.SendAsync(thread, "Again", Token);
        await SettledAsync();

        _fixture.Signals.TitleSettled = () => titled.TrySetResult();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await _fixture.StartThreadAsync("Another task");
        await titled.Task.WaitAsync(Patience.Limit, Token);
        await SettledAsync();
        await _fixture.CloseAsync();

        Notifier.Sent.Where(sent => sent.Thread == thread).Select(sent => (sent.Kind, sent.Title)).ShouldBe(
            [(NotificationKind.NeedsYou, null), (NotificationKind.Finished, null), (NotificationKind.Failed, null), (NotificationKind.Finished, null)]);
        _fixture.Column($"SELECT title FROM thread WHERE id = '{thread.Value}'").Single().ShouldContain(Canary);
        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "Namedcanary").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_message_that_runs_the_thread_again_withdraws_what_was_up()
    {
        ThreadId thread = await FinishedAsync();
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate));

        await Threads.SendAsync(thread, "Again", Token);

        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task Opening_the_thread_withdraws_it_and_opening_another_does_not()
    {
        ThreadId first = await FinishedAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        ThreadId second = await _fixture.StartThreadAsync("The second");
        await SettledAsync();

        await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(second), Token);
        Notifier.Showing.ShouldHaveSingleItem().Thread.ShouldBe(first);

        await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(first), Token);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task Deleting_the_thread_withdraws_it()
    {
        ThreadId thread = await FinishedAsync();

        await Threads.DeleteAsync(thread, Token);

        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task Stopping_a_failed_thread_withdraws_it()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.TimedOut));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        Notifier.Showing.Count.ShouldBe(1);

        await Threads.StopAsync(thread, Token);

        Notifier.Showing.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_an_earlier_run_left_on_the_desktop_is_withdrawn_when_its_thread_is_opened_or_deleted(bool opened)
    {
        ThreadId thread = await FinishedAsync();
        await _fixture.RestartAsync();
        int before = Notifier.Withdrawn.Count;

        if (opened)
        {
            await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), Token);
            await _fixture.Engine.Workspace.SelectAsync(new ThreadSelected(thread), Token);
        }
        else
        {
            await Threads.DeleteAsync(thread, Token);
        }

        // The notifier is told once; the id is not one this run sent, so it takes away whatever the thread has up.
        Notifier.Withdrawn.Count.ShouldBe(before + 1);
    }

    [Fact]
    public async Task One_being_sent_as_its_thread_is_deleted_is_not_left_up()
    {
        // Issue #46, for a thread that finishes: the delete finds it reserved but not yet up, so its withdrawal takes nothing away.
        TaskCompletionSource deleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Notifier.BeforeSend = (sent, notification) =>
        {
            TaskCompletionSource withdrawn = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Notifier.OnWithdraw = id =>
            {
                if (id == notification)
                {
                    withdrawn.TrySetResult();
                }
            };
            _ = Threads.DeleteAsync(sent, Token).ContinueWith(_ => deleted.SetResult(), TaskScheduler.Default);
            Patience.Block(withdrawn.Task, "the delete withdrew the notification", Token);
        };
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));

        await _fixture.StartThreadAsync();
        await SettledAsync();
        await deleted.Task.WaitAsync(Patience.Limit, Token);

        Notifier.Sent.Count.ShouldBe(1);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_request_answered_before_its_notification_goes_out_leaves_none_up()
    {
        // The card is shown before the request is stored: its answer can be given, and withdraw, before the notification is sent.
        TaskCompletionSource asking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.BeforeNotification = () =>
        {
            asking.TrySetResult();
            return letGo.Task;
        };
        await _fixture.StartAsync();
        TurnGate gate = new();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Ask(ask).Wait(gate));
        ThreadId thread = await _fixture.StartThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        await asking.Task.WaitAsync(Patience.Limit, Token);

        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        letGo.SetResult();
        await SettledAsync();

        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_request_answered_as_its_notification_goes_out_leaves_none_up()
    {
        await _fixture.StartAsync();
        TurnGate gate = new();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Ask(ask).Wait(gate));
        Notifier.BeforeSend = (sent, _) =>
        {
            Notifier.BeforeSend = null;
            long asked = long.Parse(_fixture.Column("SELECT seq FROM event WHERE kind = 'request'").Single(), System.Globalization.CultureInfo.InvariantCulture);
            Patience.Block(Threads.AnswerAsync(sent, asked, ApprovalAnswer.AllowOnce, note: null, Token), "the request was answered", Token);
        };

        await _fixture.StartThreadAsync();
        await SettledAsync();

        Notifier.Sent.Count.ShouldBe(1);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task While_two_requests_wait_one_notification_is_up_until_both_are_answered()
    {
        await _fixture.StartAsync();
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Ask(FakeAsk.Command("c1", "ls"), FakeAsk.Command("c2", "pwd")).Wait(gate));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        await SettledAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 1 });
        Notifier.Showing.Count.ShouldBe(1);

        await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        await view.WaitForAsync(seen => seen.Approval is { MoreWaiting: 0 });
        Notifier.Showing.Count.ShouldBe(1);

        await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task Turned_off_nothing_is_sent_and_turned_on_again_the_next_one_is()
    {
        await _fixture.StartAsync();
        await _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        Notifier.Sent.ShouldBeEmpty();

        await _fixture.Engine.RunSettings.SetNotificationsAsync(true, Token);
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await Threads.SendAsync(thread, "Again", Token);
        await SettledAsync();

        Notifier.Sent.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_stored_switch_that_cannot_be_read_sends_nothing()
    {
        await _fixture.StartAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetSetting("notifications.enabled", "maybe", _fixture.Time.GetUtcNow())], Flush: true), Token);
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));

        await _fixture.StartThreadAsync();
        await SettledAsync();

        _fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_notification_that_fails_on_its_way_is_not_sent_and_leaves_the_thread_unharmed()
    {
        _fixture.Signals.BeforeNotification = () => throw new InvalidOperationException("The desktop is gone.");
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(Asking(FakeAsk.Command("c1", Npm)));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);

        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await SettledAsync();

        _fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_question_whose_notification_is_late_does_not_take_the_place_of_the_finished_that_came_after_it()
    {
        // Reviewer over stream C, 3: a thread has one place on the desktop, and each notification is sent outside the thread's lock.
        WorkflowFiles.Agent(HomeRoot, "architect", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), Gated);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        TaskCompletionSource sending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Notifier.BeforeSend = (_, _) =>
        {
            Notifier.BeforeSend = null;
            sending.SetResult();
            Patience.Block(letGo.Task, "the late notification was let go", Token);
        };
        try
        {
            ThreadId thread = await StartFlowAsync();
            await using ThreadView view = _fixture.Observe(thread);
            await view.WaitForAsync(seen => seen.Gate is not null);
            await sending.Task.WaitAsync(Patience.Limit, Token);
            (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
            await SettledAsync();
        }
        finally
        {
            letGo.TrySetResult();
        }

        await SettledAsync();

        Notifier.Sent.Select(sent => sent.Kind).ShouldBe([NotificationKind.Finished, NotificationKind.NeedsYou]);
        Notifier.Showing.ShouldHaveSingleItem().Kind.ShouldBe(NotificationKind.Finished);
    }

    [Fact]
    public async Task A_second_request_the_store_refused_leaves_the_first_ones_notification_up()
    {
        // Reviewer over stream C, 4: the first still waits for the user.
        await _fixture.StartAsync();
        TurnGate gate = new();
        FakeAsk first = FakeAsk.Command("c1", "ls");
        FakeAsk second = FakeAsk.Command("c2", "pwd");
        TaskCompletionSource refused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource askSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, cancellationToken) =>
        {
            Task waiting = host.RequestPermissionAsync(first.Request, cancellationToken).AsTask();
            await askSecond.Task.WaitAsync(cancellationToken);
            try
            {
                await host.RequestPermissionAsync(second.Request, cancellationToken);
            }
            catch (StoreWriteException)
            {
                refused.SetResult();
            }

            await waiting;
        }).Wait(gate));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        string up = Notifier.Showing.ShouldHaveSingleItem().Id;
        _store!.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request);

        askSecond.SetResult();
        await refused.Task.WaitAsync(Patience.Limit, Token);

        Notifier.Showing.ShouldHaveSingleItem().Id.ShouldBe(up);

        // It is still the thread's own: the delete takes it away.
        await Threads.DeleteAsync(thread, Token);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_second_request_refused_once_the_first_is_answered_leaves_none_up()
    {
        await _fixture.StartAsync();
        FakeAsk first = FakeAsk.Command("c1", "ls");
        FakeAsk second = FakeAsk.Command("c2", "pwd");
        TaskCompletionSource writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource refuse = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource askSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource refused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (host, cancellationToken) =>
        {
            Task waiting = host.RequestPermissionAsync(first.Request, cancellationToken).AsTask();
            await askSecond.Task.WaitAsync(cancellationToken);
            try
            {
                await host.RequestPermissionAsync(second.Request, cancellationToken);
            }
            catch (StoreWriteException)
            {
                refused.SetResult();
            }

            await waiting;
        }).Wait(new TurnGate()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await SettledAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Request))
            {
                return null;
            }

            writing.SetResult();
            return refuse.Task;
        };

        askSecond.SetResult();
        await writing.Task.WaitAsync(Patience.Limit, Token);
        _store.HoldWrite = null;
        Task<AnswerResult> answered = Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        refuse.SetException(new StoreWriteException("The test refused this write."));
        (await answered.WaitAsync(Patience.Limit, Token)).ShouldBe(AnswerResult.Accepted);
        await refused.Task.WaitAsync(Patience.Limit, Token);

        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_turn_that_completes_though_its_thread_is_being_deleted_sends_none()
    {
        // The CLI's last line was read before the stop reached it, so the turn ends done.
        await _fixture.StartAsync();
        TaskCompletionSource<ThreadId> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Task> deleting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host(async (_, cancellationToken) =>
        {
            TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using CancellationTokenRegistration registration = cancellationToken.Register(() => stopped.TrySetResult());
            ThreadId thread = await started.Task;
            deleting.SetResult(Threads.DeleteAsync(thread, CancellationToken.None));
            await stopped.Task;
        }).EmitEvenIfStopped(new TurnCompleted()));

        started.SetResult(await _fixture.StartThreadAsync());
        await (await deleting.Task.WaitAsync(Patience.Limit, Token)).WaitAsync(Patience.Limit, Token);
        await SettledAsync();

        Notifier.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_request_the_runtime_gave_up_on_takes_its_notification_away_while_the_turn_goes_on()
    {
        await _fixture.StartAsync();
        TurnGate gate = new();
        FakeAsk ask = FakeAsk.Command("c1", Npm);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Ask(ask).Wait(gate));
        await _fixture.StartThreadAsync();
        await SettledAsync();
        Notifier.Showing.ShouldHaveSingleItem();

        ask.GiveUp();
        await gate.Reached.WaitAsync(Patience.Limit, Token);

        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task Turning_the_switch_off_takes_down_every_notification_and_turned_on_again_the_next_one_goes_out()
    {
        ThreadId first = await FinishedAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await _fixture.StartThreadAsync("The second");
        await SettledAsync();
        Notifier.Showing.Count.ShouldBe(2);

        await _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token);
        Notifier.Showing.ShouldBeEmpty();
        await _fixture.Engine.RunSettings.SetNotificationsAsync(true, Token);

        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await Threads.SendAsync(first, "Again", Token);
        await SettledAsync();
        Notifier.Showing.ShouldHaveSingleItem().Thread.ShouldBe(first);
    }

    [Fact]
    public async Task A_switch_the_store_refuses_to_turn_off_leaves_what_is_up()
    {
        await FinishedAsync();
        _store!.FailWrite = command => command.Ops.Any(op => op is SetSetting { Key: "notifications.enabled" });

        await Should.ThrowAsync<StoreWriteException>(() => _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token));

        Notifier.Showing.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_on_its_way_as_the_switch_is_turned_off_is_not_left_up(bool pastTheSwitch)
    {
        await _fixture.StartAsync();
        void TurnOff() => Patience.Block(_fixture.Engine.RunSettings.SetNotificationsAsync(false, Token), "the switch was turned off", Token);
        if (pastTheSwitch)
        {
            Notifier.BeforeSend = (_, _) => TurnOff();
        }
        else
        {
            _fixture.Signals.BeforeNotification = () =>
            {
                TurnOff();
                return Task.CompletedTask;
            };
        }

        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await _fixture.StartThreadAsync();
        await SettledAsync();

        Notifier.Sent.Count.ShouldBe(pastTheSwitch ? 1 : 0);
        Notifier.Showing.ShouldBeEmpty();
    }

    [Fact]
    public async Task One_owed_while_what_is_up_is_being_taken_down_is_not_put_up_after_it()
    {
        // The switch reads off before the notifications are taken down, not after: this one comes just behind them.
        await FinishedAsync();
        TurnGate gate = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new TurnCompleted()));
        await _fixture.StartThreadAsync("The second");
        await gate.Reached.WaitAsync(Patience.Limit, Token);
        ((RunSettingsService)_fixture.Engine.RunSettings).NotificationsTurnedOff += () =>
        {
            gate.Release();
            Patience.Block(SettledAsync(), "the second thread's end was settled", Token);
        };

        await _fixture.Engine.RunSettings.SetNotificationsAsync(false, Token);

        Notifier.Showing.ShouldBeEmpty();
        Notifier.Sent.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Quitting_takes_down_every_notification_and_one_still_on_its_way_is_not_sent()
    {
        // Infosec over stream C, M-1: a later run may not be able to take it away, and it would outlive a deleted thread.
        await FinishedAsync();
        TaskCompletionSource asking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource letGo = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource closing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.BeforeNotification = () =>
        {
            asking.TrySetResult();
            return letGo.Task;
        };
        Notifier.OnClose = () => closing.TrySetResult();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hello"));
        await _fixture.StartThreadAsync("The second");
        await asking.Task.WaitAsync(Patience.Limit, Token);

        Task closed = _fixture.CloseAsync();
        try
        {
            await closing.Task.WaitAsync(Patience.Limit, Token);
        }
        finally
        {
            letGo.SetResult();
        }

        await closed.WaitAsync(Patience.Limit, Token);
        await SettledAsync();

        Notifier.Showing.ShouldBeEmpty();
        Notifier.Sent.Count.ShouldBe(1);
    }

    /// <summary>Infosec over the merged slice, L-1: a first line longer than a title, whole or cut anywhere, is still the task's own words.</summary>
    [Theory]
    [InlineData(LongLine)]
    [InlineData("\"Firstlinecanary7f3a must never be read by anyone who can see the lock screen of this machine\"")]
    [InlineData("firstlinecanary7f3a must never be read by anyone who can see the")]
    [InlineData("firstlinecanary7f3a must never be read...")]
    [InlineData("firstlinecanary7f3a must never\u2026")]
    [InlineData("firstlinecanary7f3a")]
    public async Task A_title_that_repeats_a_long_first_line_whole_or_in_part_is_in_no_notification(string answer)
    {
        TaskCompletionSource titled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.TitleSettled = () => titled.TrySetResult();
        _fixture.Provider.Titles = (_, _, _) => Task.FromResult<TitleReply?>(new TitleReply(answer));
        TurnGate gate = new();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new TurnCompleted()));

        await _fixture.StartThreadAsync("  " + LongLine + ".\nand more");
        await titled.Task.WaitAsync(Patience.Limit, Token);
        gate.Release();
        await SettledAsync();

        Notifier.Sent.Select(sent => sent.Title).ShouldBe([null]);
        _fixture.Column("SELECT title_source FROM thread").ShouldBe(["first_line"]);
    }

    [Theory]
    [InlineData("firstlinecanary7f3a in the first line")]
    [InlineData("  FIRSTLINECANARY7F3A in the First Line ")]
    public async Task A_title_that_only_repeats_the_first_line_is_not_a_name(string answer)
    {
        // Infosec over stream C, L-1: it is the task's own words, whoever wrote them down again.
        TaskCompletionSource titled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.TitleSettled = () => titled.TrySetResult();
        _fixture.Provider.Titles = (_, _, _) => Task.FromResult<TitleReply?>(new TitleReply(answer));
        TurnGate gate = new();
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(gate).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync(Canary + " in the first line\nand more");
        await titled.Task.WaitAsync(Patience.Limit, Token);
        gate.Release();
        await SettledAsync();
        await _fixture.RestartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Reply("Again"));
        await Threads.SendAsync(thread, "Again", Token);
        await SettledAsync();

        Notifier.Sent.Select(sent => sent.Title).ShouldBe([null, null]);
        _fixture.Column("SELECT title_source FROM thread").ShouldBe(["first_line"]);
    }
}
