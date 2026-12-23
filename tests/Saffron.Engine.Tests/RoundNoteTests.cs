using System.Globalization;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Issue #36 (ADR 0069, amendment 5): One more round's optional note. It is written with the answer as the user's message, sent
/// once to the round's first agent step after what that step is given, and is neither lost nor sent twice by a failure, a Stop,
/// a quit or a restart in between.
/// </summary>
public sealed class RoundNoteTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";
    private const string Note = "Use the tokens, not raw colours.";
    private const string Built = """{"summary":"Made it."}""";
    private const string Blocked = """{"summary":"Stuck.","blocked":"Which colours?"}""";
    private const string Approved = """{"verdict":"approved"}""";
    private const string Changes = """{"verdict":"changes_requested"}""";

    private const string AskingLoop = """
        name: Review loop
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 1
              steps:
                - agent: developer
                  with: { earlier: reviewer.verdict }
                - agent: reviewer
          - agent: closer
        """;

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;

    public RoundNoteTests()
    {
        _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [approved, changes_requested] }\n");
        WorkflowFiles.Agent(HomeRoot, "closer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task The_note_goes_to_the_rounds_first_agent_step_after_what_it_is_given_and_shows_once_as_the_users_message()
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        Enqueue(Built, Approved, Built);
        await using ThreadView view = _fixture.Observe(thread);

        await AnswerAsync(thread, Note);
        await view.WaitForStateAsync(ThreadState.Done);

        string[] sent = Sent();
        sent[2].ShouldEndWith(Task + "\n\n" + Note);
        sent[2].ShouldContain("changes_requested");
        sent.Count(message => message.Contains(Note, StringComparison.Ordinal)).ShouldBe(1);
        UserMessages().ShouldBe([Task, Note]);
        view.Items.OfType<UserMessageItem>().Select(item => (item.Text, item.IsRetry)).ShouldBe([(Task, false), (Note, false)]);
        await using ThreadView reopened = _fixture.Observe(thread);
        await reopened.WaitForAsync(seen => seen.Header is not null);
        reopened.Items.OfType<UserMessageItem>().Select(item => item.Text).ShouldBe([Task, Note]);
        Cursor().ShouldNotContain("notes");
    }

    [Fact]
    public async Task The_answer_the_note_and_the_steps_start_are_one_write()
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        List<IReadOnlyList<string>> writes = [];
        _store!.HoldWrite = command =>
        {
            IReadOnlyList<string> kinds = [.. command.Ops.OfType<AppendEvent>().Select(op => op.Event.Kind)];
            if (kinds.Contains(EventKinds.Decision))
            {
                writes.Add(kinds);
            }

            return null;
        };
        Enqueue(Built, Approved, Built);

        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Done);

        writes.ShouldHaveSingleItem().ShouldBe([EventKinds.Decision, EventKinds.Message, EventKinds.StateChanged, EventKinds.StepStarted]);
        _fixture.Column("SELECT json_extract(payload_json, '$.note_chars') || ':' || coalesce(json_extract(payload_json, '$.note'), '') FROM event WHERE kind = 'decision'")
            .ShouldBe([Note.Length.ToString(CultureInfo.InvariantCulture) + ":"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n\t ")]
    public async Task An_empty_note_changes_nothing(string? note)
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        Enqueue(Built, Approved, Built);

        await AnswerAsync(thread, note);
        await StateAsync(thread, ThreadState.Done);

        Sent()[2].ShouldEndWith("\n\n" + Task);
        UserMessages().ShouldBe([Task]);
        _fixture.Column("SELECT json_extract(payload_json, '$.note_chars') FROM event WHERE kind = 'decision'").ShouldBe(["0"]);
    }

    [Theory]
    [InlineData(RoundsAnswer.Accept, ThreadState.Done)]
    [InlineData(RoundsAnswer.Stop, ThreadState.Stopped)]
    public async Task Accept_and_Stop_take_no_note(RoundsAnswer answer, ThreadState state)
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        Enqueue(Built);

        (await Threads.AnswerRoundsAsync(thread, Asked(), answer, Note, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, state);

        UserMessages().ShouldBe([Task]);
        Sent().ShouldNotContain(message => message.Contains(Note, StringComparison.Ordinal));
        _fixture.Column("SELECT json_extract(payload_json, '$.note_chars') FROM event WHERE kind = 'decision'").ShouldBe(["0"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_note_the_store_refuses_is_not_kept_and_can_be_sent_again_once(bool handedOver)
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        string cursor = Cursor();
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision))
            {
                return null;
            }

            _store.HoldWrite = null;
            return handedOver ? throw new StoreWriteException("The test refused this write.") : System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write."));
        };

        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.OneMoreRound, Note, Token)).ShouldBe(SendBlock.NotSaved);

        (UserMessages().Count, Cursor(), Sent().Length).ShouldBe((1, cursor, 2));
        Enqueue(Built, Approved, Built);
        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Done);
        UserMessages().ShouldBe([Task, Note]);
        Sent()[2].ShouldEndWith(Task + "\n\n" + Note);
        Sent().Count(message => message.Contains(Note, StringComparison.Ordinal)).ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_kill_before_the_agent_had_the_note_sends_it_again_with_Retry(bool resumes)
    {
        // The step's process never said its session had begun. A step with context: continue has the session of its earlier round,
        // which the note is not in.
        ThreadId thread = await AskAsync(resumes ? AskingLoop.Replace("- agent: developer", "- agent: developer\n          context: continue", StringComparison.Ordinal) : AskingLoop, Built, Changes);
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        await AnswerAsync(thread, Note);
        await never.Reached.WaitAsync(Patience.Limit, Token);
        (_fixture.Provider.Requests[2].Session is ResumeSession).ShouldBe(resumes);

        await _fixture.StartAfterAKillAsync();
        Enqueue(Built, Approved, Built);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^3].ShouldEndWith(Task + "\n\n" + Note);
        UserMessages().Count(text => text == Note).ShouldBe(1);
    }

    [Fact]
    public async Task A_kill_after_the_agent_had_the_note_does_not_send_it_twice()
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(never));
        await AnswerAsync(thread, Note);
        await never.Reached.WaitAsync(Patience.Limit, Token);

        await _fixture.StartAfterAKillAsync();
        Enqueue(Built, Approved, Built);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[^3].Session.ShouldBeOfType<ResumeSession>();
        Sent()[^3].ShouldNotContain(Note);
    }

    [Fact]
    public async Task A_session_that_is_lost_with_the_note_in_it_is_given_the_note_again()
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new SessionLost()).Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "session_missing")));
        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Failed);

        Enqueue(Built, Approved, Built);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        _fixture.Provider.Requests[3].Session.ShouldBeOfType<NewSession>();
        Sent()[3].ShouldEndWith(Task + "\n\n" + Note);
    }

    [Fact]
    public async Task A_quit_before_the_agent_had_the_note_sends_it_with_the_next_message()
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        await AnswerAsync(thread, Note);
        await never.Reached.WaitAsync(Patience.Limit, Token);
        await _fixture.RestartAsync();
        _fixture.Column("SELECT state FROM thread").ShouldBe(["stopped"]);

        Enqueue(Built, Approved, Built);
        (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^3].ShouldEndWith(Task + "\n\n" + Note + "\n\nGo on");
        UserMessages().ShouldBe([Task, Note, "Go on"]);
    }

    [Fact]
    public async Task A_loop_that_begins_with_a_command_keeps_the_note_for_its_first_agent_through_a_kill()
    {
        // Before issue #36 a loop whose first step is a run step could go no more rounds at all: composing a message for it threw.
        ThreadId thread = await AskAsync("""
            name: Checked first
            steps:
              - loop:
                  until: reviewer.verdict == "approved"
                  max_rounds: 1
                  steps:
                    - id: check
                      run: "true"
                    - agent: developer
                    - agent: reviewer
              - agent: closer
            """, Built, Changes);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await AnswerAsync(thread, Note);
            await view.WaitForAsync(seen => seen.Approval is not null);
            view.Items.OfType<StepHeaderItem>().Count().ShouldBe(2);
        }

        Sent().Length.ShouldBe(2);
        await _fixture.StartAfterAKillAsync();
        Enqueue(Built, Approved, Built);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await RunCommandsAsync(thread, seen => seen.Header?.State == ThreadState.Done);

        Sent()[2].ShouldEndWith(Task + "\n\n" + Note);
        Sent().Count(message => message.Contains(Note, StringComparison.Ordinal)).ShouldBe(1);
        UserMessages().Count(text => text == Note).ShouldBe(1);
    }

    [Fact]
    public async Task A_loop_that_begins_with_a_sign_off_keeps_the_note_for_the_agent_after_it()
    {
        WorkflowFiles.Write(Flow, """
            name: Signed first
            steps:
              - agent: closer
              - loop:
                  until: reviewer.verdict == "approved"
                  max_rounds: 1
                  steps:
                    - id: ok
                      gate: {}
                    - agent: developer
                    - agent: reviewer
            """);
        await _fixture.StartAsync();
        Enqueue(Built, Built, Changes);
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await SignAsync(thread, view);
        await view.WaitForAsync(seen => seen.Rounds is not null);

        await AnswerAsync(thread, Note);
        await view.WaitForAsync(seen => seen.Gate is not null);
        view.Items.OfType<UserMessageItem>().Select(item => item.Text).ShouldBe([Task, Note]);
        await _fixture.RestartAsync();
        Enqueue(Built, Approved);
        await using ThreadView again = _fixture.Observe(thread);
        await SignAsync(thread, again);
        await again.WaitForStateAsync(ThreadState.Done);

        Sent()[3].ShouldEndWith(Task + "\n\n" + Note);
        Sent()[4].ShouldNotContain(Note);
    }

    [Fact]
    public async Task A_sign_off_before_a_command_shows_no_step_header_twice()
    {
        // Found with issue #36: a command has no header, and the last agent step's was added again.
        WorkflowFiles.Write(Flow, "name: Signed\nsteps:\n  - agent: developer\n  - id: ok\n    gate: {}\n  - id: check\n    run: \"true\"\n");
        await _fixture.StartAsync();
        Enqueue(Built);
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);

        await SignAsync(thread, view);
        await view.WaitForAsync(seen => seen.Approval is not null);

        view.Items.OfType<StepHeaderItem>().Count().ShouldBe(1);
    }

    [Fact]
    public async Task Two_notes_no_agent_has_had_yet_both_go_to_the_next_agent()
    {
        // A loop of commands alone runs no agent, so its rounds carry the notes on.
        ThreadId thread = await AskAsync("""
            name: Commands alone
            steps:
              - agent: developer
              - loop:
                  until: check.exit_code == 0
                  max_rounds: 1
                  steps:
                    - id: check
                      run: "exit 1"
              - agent: closer
            """, Built);
        await AnswerAsync(thread, "First note");
        await RunCommandsAsync(thread, seen => seen.Rounds is RoundsCard second && second.Rounds == 2);
        await AnswerAsync(thread, "Second note");
        await RunCommandsAsync(thread, seen => seen.Rounds is RoundsCard third && third.Rounds == 3);
        Enqueue(Built);

        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[1].ShouldEndWith(Task + "\n\nFirst note\n\nSecond note");
        UserMessages().ShouldBe([Task, "First note", "Second note"]);
    }

    [Fact]
    public async Task A_blocked_loops_note_goes_to_the_agent_that_said_it_was_blocked()
    {
        ThreadId thread = await AskAsync(AskingLoop, Blocked);
        Enqueue(Built, Approved, Built);

        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Done);

        Sent()[1].ShouldEndWith(Task + "\n\n" + Note);
        Sent().Count(message => message.Contains(Note, StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public async Task A_blocked_step_outside_a_loop_is_run_again_with_the_note()
    {
        ThreadId thread = await AskAsync("name: Held\nsteps:\n  - agent: developer\n  - agent: closer\n", Blocked);
        Enqueue(Built, Built);

        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Done);

        Sent().ShouldBe([Task, Task + "\n\n" + Note, Task]);
    }

    [Fact]
    public async Task A_note_at_an_inner_loop_goes_to_that_loops_next_round_only()
    {
        ThreadId thread = await AskAsync("""
            name: Nested
            steps:
              - loop:
                  until: reviewer.verdict == "approved"
                  max_rounds: 2
                  steps:
                    - agent: closer
                    - loop:
                        until: reviewer.verdict == "approved"
                        max_rounds: 1
                        steps:
                          - agent: developer
                          - agent: reviewer
            """, Built, Built, Changes);
        Enqueue(Built, Approved);

        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Done);

        Sent()[3..].ShouldBe([Task + "\n\n" + Note, Task]);
    }

    [Fact]
    public async Task A_card_already_open_when_Saffron_was_updated_takes_a_note()
    {
        // What an older Saffron stored of the open card: the cursor has no notes, the request no more than it had.
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute("UPDATE thread_workflow SET cursor = '{\"frames\":[{\"i\":0,\"round\":1},{\"i\":2}],\"last_ran\":[{\"i\":0,\"round\":1},{\"i\":1}]}'");
        await _fixture.StartAsync();
        Enqueue(Built, Approved, Built);

        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^3].ShouldEndWith(Task + "\n\n" + Note);
    }

    [Fact]
    public async Task Nothing_of_the_note_is_logged()
    {
        ThreadId thread = await AskAsync(AskingLoop, Built, Changes);
        Enqueue(Built, Approved, Built);
        await AnswerAsync(thread, Note);
        await StateAsync(thread, ThreadState.Done);

        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, Note).ShouldBeEmpty();
    }

    // --- a note no agent step ran after: it goes ahead of the next message (review of f0cb870b, Major)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_note_no_agent_ran_after_goes_ahead_of_the_next_message_once(bool agentSkipped)
    {
        ThreadId thread = await EndedWithNoteAsync(agentSkipped);
        Cursor().ShouldContain("\"notes\"");
        Enqueue(Built, Built);

        await FollowAsync(thread, "FOLLOW");
        await FollowAsync(thread, "AGAIN");

        Sent()[1..].ShouldBe([Note + "\n\nFOLLOW", "AGAIN"]);
        _fixture.Provider.Requests[1].Session.ShouldBeOfType<ResumeSession>();
        UserMessages().ShouldBe([Task, Note, "FOLLOW", "AGAIN"]);
        Cursor().ShouldNotContain("notes");
    }

    [Fact]
    public async Task Two_notes_no_agent_ran_after_go_ahead_of_the_next_message_in_order_after_a_restart()
    {
        ThreadId thread = await AskAsync(CommandsLast, Built);
        await AnswerAsync(thread, "First note");
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        await AnswerAsync(thread, "Second note");
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 3 });
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);
        await _fixture.RestartAsync();
        Enqueue(Built);

        await FollowAsync(thread, "FOLLOW");

        Sent()[^1].ShouldBe("First note\n\nSecond note\n\nFOLLOW");
    }

    [Fact]
    public async Task A_kill_before_the_session_sends_the_waiting_note_and_the_message_again_with_Retry()
    {
        ThreadId thread = await EndedWithNoteAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        (await Threads.SendAsync(thread, "FOLLOW", Token)).ShouldBe(SendBlock.None);
        await never.Reached.WaitAsync(Patience.Limit, Token);

        await _fixture.StartAfterAKillAsync();
        Enqueue(Built);
        (await Threads.RetryAsync(thread, "And this", Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^1].ShouldBe(Note + "\n\nFOLLOW\n\nAnd this");
        UserMessages().ShouldBe([Task, Note, "FOLLOW"]);
    }

    [Fact]
    public async Task A_kill_after_the_session_does_not_send_the_waiting_note_twice()
    {
        ThreadId thread = await EndedWithNoteAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(never));
        (await Threads.SendAsync(thread, "FOLLOW", Token)).ShouldBe(SendBlock.None);
        await never.Reached.WaitAsync(Patience.Limit, Token);

        await _fixture.StartAfterAKillAsync();
        Enqueue(Built);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^1].ShouldNotContain(Note);
    }

    [Fact]
    public async Task A_message_the_store_refuses_leaves_the_note_waiting()
    {
        ThreadId thread = await EndedWithNoteAsync();
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.StepStarted))
            {
                return null;
            }

            _store.HoldWrite = null;
            throw new StoreWriteException("The test refused this write.");
        };

        (await Threads.SendAsync(thread, "FOLLOW", Token)).ShouldBe(SendBlock.NotSaved);
        Sent().Length.ShouldBe(1);
        Enqueue(Built);
        await FollowAsync(thread, "FOLLOW");

        Sent()[1..].ShouldBe([Note + "\n\nFOLLOW"]);
        UserMessages().ShouldBe([Task, Note, "FOLLOW"]);
    }

    /// <summary>The store holds neither the message nor its turn's end, so the newest message it has is the note itself.</summary>
    [Fact]
    public async Task A_note_that_is_the_newest_message_stored_goes_once_with_Retry()
    {
        ThreadId thread = await EndedWithNoteAsync();
        _store!.HoldWrite = command =>
            command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind is EventKinds.StepStarted or EventKinds.StepFinished)
                ? System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write."))
                : null;
        (await Threads.SendAsync(thread, "FOLLOW", Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Failed);
        _store.HoldWrite = null;

        Enqueue(Built);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^1].ShouldBe(Note);
    }

    [Fact]
    public async Task A_session_the_store_refuses_to_record_leaves_the_note_waiting_in_memory_as_in_the_store()
    {
        ThreadId thread = await EndedWithNoteAsync();
        string cursor = Cursor();
        _store!.HoldWrite = command =>
        {
            if (!command.Ops.Any(op => op is SetWorkflowCursor))
            {
                return null;
            }

            _store.HoldWrite = null;
            return System.Threading.Tasks.Task.FromException(new StoreWriteException("The test refused this write."));
        };
        Enqueue(Built);
        (await Threads.SendAsync(thread, "FOLLOW", Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Failed);
        Cursor().ShouldBe(cursor);

        Enqueue(Built);
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^1].ShouldBe(Note + "\n\nFOLLOW");
        Cursor().ShouldNotContain("notes");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_message_at_a_stopped_sign_off_goes_alone_and_the_note_to_the_next_agent_step_or_past_the_end_the_next_message(bool agentAfter)
    {
        // The workflow can still go on from a sign-off, so the note is not the last agent's to have.
        ThreadId thread = await AskAsync(CommandsLast + "  - id: ok\n    gate: {}\n" + (agentAfter ? "  - agent: closer\n" : string.Empty), Built);
        await AnswerAsync(thread, Note);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Gate is not null);
            (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Stop), Token)).ShouldBe(SendBlock.None);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }

        await _fixture.RestartAsync();
        int before = Sent().Length;
        Enqueue(Built, Built);
        (await Threads.SendAsync(thread, "An aside", Token)).ShouldBe(SendBlock.None);
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(seen => seen.Gate is not null);
        Sent()[before..].ShouldBe(["An aside"]);
        Cursor().ShouldContain("\"notes\"");
        Cursor().ShouldNotContain("notes_given");

        await SignAsync(thread, again);
        await again.WaitForStateAsync(ThreadState.Done);
        if (!agentAfter)
        {
            Sent().Length.ShouldBe(before + 1);
            await FollowAsync(thread, "FOLLOW");
        }

        Sent()[(before + 1)..].ShouldBe([agentAfter ? Task + "\n\n" + Note : Note + "\n\nFOLLOW"]);
        Cursor().ShouldNotContain("notes");
    }

    // --- what tells a note from nothing, and from anything else in the thread

    [Fact]
    public async Task Retry_with_no_note_at_a_loop_that_failed_adds_nothing_to_what_is_sent()
    {
        WorkflowFiles.Write(Flow, AskingLoop.Replace("max_rounds: 1", "max_rounds: 1\n      on_exhausted: fail", StringComparison.Ordinal));
        await _fixture.StartAsync();
        Enqueue(Built, Changes);
        ThreadId thread = await StartAsync();
        await StateAsync(thread, ThreadState.Failed);
        TurnGate held = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(held).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        Enqueue(Approved, Built);

        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await held.Reached.WaitAsync(Patience.Limit, Token);
        string cursor = Cursor();
        held.Release();
        await StateAsync(thread, ThreadState.Done);

        Sent()[2].ShouldEndWith("\n\n" + Task);
        cursor.ShouldNotContain("notes");
    }

    [Theory]
    [InlineData("SELECT seq FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.role') <> 'user' ORDER BY seq LIMIT 1")]
    [InlineData("SELECT max(seq) - 1 FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.role') = 'user'")]
    public async Task A_damaged_cursor_never_passes_anything_else_off_as_the_users_note(string named)
    {
        // The first names an agent's message; the second an event that is no message, just before the user's.
        WorkflowFiles.Write(Flow, CommandsLast);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new MessageCompleted("The agent's own words.")).Emit(new OutputReturned(Built)).Emit(new TurnCompleted()));
        ThreadId thread = await StartAsync();
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await AnswerAsync(thread, Note);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);
        string seq = _fixture.Column(named).Single();
        await _fixture.Engine.StopAsync(Token);
        _fixture.Execute($"UPDATE thread_workflow SET cursor = json_set(cursor, '$.notes', json('[{seq}]'))");
        await _fixture.StartAsync();
        Enqueue(Built);

        await FollowAsync(thread, "FOLLOW");

        Sent()[^1].ShouldBe("FOLLOW");
    }

    /// <summary>A workflow whose last loop runs a command alone, so nothing after it runs an agent.</summary>
    private const string CommandsLast = """
        name: Commands last
        steps:
          - agent: developer
          - loop:
              until: check.exit_code == 0
              max_rounds: 1
              steps:
                - id: check
                  run: "exit 1"

        """;

    /// <summary>The same, with an agent in the loop that its condition always passes over.</summary>
    private const string AgentSkipped = CommandsLast + """
                - if: check.exit_code == 7
                  steps:
                    - agent: closer

        """;

    /// <summary>The workflow has ended, and the note given with its last round has reached no agent.</summary>
    private async Task<ThreadId> EndedWithNoteAsync(bool agentSkipped = false)
    {
        ThreadId thread = await AskAsync(agentSkipped ? AgentSkipped : CommandsLast, Built);
        await AnswerAsync(thread, Note);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);
        Sent().Length.ShouldBe(1);
        return thread;
    }

    private async Task FollowAsync(ThreadId thread, string text)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        (await Threads.SendAsync(thread, text, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Done && seen.Items.OfType<UserMessageItem>().Any(item => item.Text == text));
    }

    private string Flow => Path.Combine(HomeRoot, "workflows", "flow.yml");

    /// <summary>What each agent step was sent, after Saffron's preamble.</summary>
    private string[] Sent() => [.. _fixture.Provider.Requests.Select(request => request.AfterPreamble())];

    private void Enqueue(params string[] returned)
    {
        foreach (string json in returned)
        {
            _fixture.Provider.Enqueue(FakeTurn.Returning(json));
        }
    }

    /// <summary>Runs <paramref name="flow"/>, whose agents return <paramref name="returned"/>, until it asks how to go on.</summary>
    private async Task<ThreadId> AskAsync(string flow, params string[] returned)
    {
        WorkflowFiles.Write(Flow, flow);
        await _fixture.StartAsync();
        Enqueue(returned);
        ThreadId thread = await StartAsync();
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        return thread;
    }

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Allows each command asked about until <paramref name="rested"/>.</summary>
    private async Task RunCommandsAsync(ThreadId thread, Func<ThreadView, bool> rested)
    {
        await using ThreadView view = _fixture.Observe(thread);
        while (true)
        {
            await view.WaitForAsync(seen => seen.Approval is not null || rested(seen));
            if (view.Approval is not ApprovalCard card)
            {
                return;
            }

            (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }

    private async Task SignAsync(ThreadId thread, ThreadView view)
    {
        await view.WaitForAsync(seen => seen.Gate is not null);
        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
    }

    private async Task AnswerAsync(ThreadId thread, string? note) =>
        (await Threads.AnswerRoundsAsync(thread, Asked(), RoundsAnswer.OneMoreRound, note, Token)).ShouldBe(SendBlock.None);

    private async Task StateAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }

    private long Asked() => long.Parse(
        _fixture.Column("SELECT seq FROM event WHERE kind = 'request' AND json_extract(payload_json, '$.kind') = 'rounds_exhausted' ORDER BY seq DESC LIMIT 1").Single(), CultureInfo.InvariantCulture);

    private string Cursor() => _fixture.Column("SELECT cursor FROM thread_workflow").Single();

    private List<string> UserMessages() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.role') = 'user' AND json_extract(payload_json, '$.origin') IS NULL ORDER BY seq");
}
