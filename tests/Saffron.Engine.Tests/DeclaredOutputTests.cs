using System.Text.Json;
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

/// <summary>Feature 0008 (slice 3b): an agent's reply is checked against the JSON it declares, and asked for once more (AC-1 to AC-5, AC-7, AC-8).</summary>
public sealed class DeclaredOutputTests : IAsyncDisposable
{
    private const string Marker = "RETURNED-MARKER-9d2a";

    private const string Developer = """
        ---
        name: developer
        description: Makes the change
        returns:
          summary: { type: text }
          tests: { type: one_of, values: [passed, failed, not_run] }
          files_changed: { type: paths }
        ---
        Make the change.
        """;

    private const string Valid = $$"""{"files_changed":["src/a.cs"],"summary":"{{Marker}}","tests":"passed"}""";

    private const string Wrong = $$"""{"summary":"{{Marker}}","tests":"maybe"}""";

    private readonly EngineFixture _fixture;

    public DeclaredOutputTests()
    {
        _fixture = new EngineFixture();
        string home = Path.Combine(_fixture.Root, "home");
        _fixture.HomeDirectory = home;
        string agents = Path.Combine(home, AppIdentity.GlobalFolderName, "agents");
        Directory.CreateDirectory(agents);
        File.WriteAllText(Path.Combine(agents, "developer.md"), Developer + "\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task An_agents_turn_carries_its_schema_and_the_assistants_none()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));
        _fixture.Provider.Enqueue(FakeTurn.Reply("Hi."));

        await RunAsync("Change it", "developer", ThreadState.Done);
        await RunAsync("Hello", agent: null, ThreadState.Done);

        using JsonDocument schema = JsonDocument.Parse(_fixture.Provider.Requests[0].OutputSchema!);
        schema.RootElement.GetProperty("required").EnumerateArray().Select(name => name.GetString()).ShouldBe(["summary", "tests", "files_changed"]);
        _fixture.Provider.Requests[1].OutputSchema.ShouldBeNull();
    }

    [Fact]
    public async Task A_reply_that_matches_ends_done_and_is_kept_and_shown_in_declaration_order()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));

        (ThreadId thread, ThreadView view) = await RunAsync("Change it", "developer", ThreadState.Done);
        await using (view)
        {
            ReturnedItem returned = view.Items.OfType<ReturnedItem>().Single();
            returned.Fields.Select(field => (field.Name, field.Kind, string.Join('|', field.Lines))).ShouldBe(
            [
                ("summary", ReturnedValueKind.Text, Marker),
                ("tests", ReturnedValueKind.Status, "passed"),
                ("files_changed", ReturnedValueKind.Paths, "src/a.cs"),
            ]);
        }

        using JsonDocument finished = JsonDocument.Parse(_fixture.Column("SELECT payload_json FROM event WHERE kind = 'step_finished'").Single());
        finished.RootElement.GetProperty("outcome").GetString().ShouldBe("completed");
        finished.RootElement.GetProperty("output").EnumerateObject().Select(property => property.Name).ShouldBe(["summary", "tests", "files_changed"]);
        finished.RootElement.GetProperty("types").GetProperty("tests").GetString().ShouldBe("one_of");

        // Read back from the store, the same block.
        await using ThreadView again = _fixture.Observe(thread);
        await again.WaitForAsync(current => current.Items.OfType<ReturnedItem>().Any());
    }

    [Fact]
    public async Task A_miss_is_asked_for_again_in_the_same_session_as_a_second_step()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));

        (_, ThreadView view) = await RunAsync("Change it", "developer", ThreadState.Done);
        await using (view)
        {
            view.Items.OfType<AskedAgainItem>().Count().ShouldBe(1);
            view.Items.OfType<UserMessageItem>().Count().ShouldBe(1);
            view.Items.OfType<ReturnedItem>().Count().ShouldBe(1);
        }

        TurnRequest second = _fixture.Provider.Requests[1];
        second.Session.ShouldBeOfType<ResumeSession>();
        second.UserMessage.ShouldBe(
            "Your reply did not return the JSON your instructions declare. Problems: tests must be one of: passed, failed, not_run. files_changed is missing. "
            + "Return it again; change nothing else.");
        second.RunId.ShouldNotBe(_fixture.Provider.Requests[0].RunId);
        second.OutputSchema.ShouldBe(_fixture.Provider.Requests[0].OutputSchema);

        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq").ShouldBe(["output_invalid", "completed"]);
        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.attempt'), 1) FROM event WHERE kind = 'step_started' ORDER BY seq").ShouldBe(["1", "2"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.to') FROM event WHERE kind = 'state_changed' ORDER BY seq").ShouldBe(["working", "done"]);
        _fixture.Column("SELECT json_array_length(payload_json, '$.problems') FROM event WHERE kind = 'step_finished' ORDER BY seq LIMIT 1").ShouldBe(["2"]);
    }

    [Fact]
    public async Task A_second_miss_fails_the_thread_and_retry_sends_the_fixed_message_again()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(FakeTurn.Returning(json: null));

        (ThreadId thread, ThreadView view) = await RunAsync("Change it", "developer", ThreadState.Failed);
        await using (view)
        {
            view.Failure.ShouldNotBeNull().Kind.ShouldBe(RunErrorKind.OutputInvalid);
            view.Failure.CanRetry.ShouldBeTrue();

            // DQ-86: the card's Open the agent opens the thread's agent.
            view.Failure.Agent.ShouldBe(new DefinitionRef(DefinitionKind.Agent, "developer", AgentOrigin.EveryProject));
            view.Items.OfType<AskedAgainItem>().ShouldHaveSingleItem().At.ShouldNotBeNull();
        }

        await using (ThreadView later = _fixture.Observe(thread))
        {
            await later.WaitForAsync(seen => seen.Failure is not null);
            later.Failure!.Agent.ShouldBe(new DefinitionRef(DefinitionKind.Agent, "developer", AgentOrigin.EveryProject));
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe(["output_invalid"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq").ShouldBe(["output_invalid", "failed"]);

        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using (ThreadView after = _fixture.Observe(thread))
        {
            await after.WaitForStateAsync(ThreadState.Done);
        }

        _fixture.Provider.Requests[2].AfterPreamble().ShouldBe(
            "Your reply did not return the JSON your instructions declare. Problems: No JSON was returned. Return it again; change nothing else.");
        _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.attempt'), 1) FROM event WHERE kind = 'step_started' ORDER BY seq").ShouldBe(["1", "2", "1"]);
    }

    [Fact]
    public async Task A_reply_turn_is_checked_too()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));
        (ThreadId thread, ThreadView view) = await RunAsync("Change it", "developer", ThreadState.Done);
        await view.DisposeAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));

        (await Threads.SendAsync(thread, "And the other one", Token)).ShouldBe(SendBlock.None);
        await using (ThreadView after = _fixture.Observe(thread))
        {
            await after.WaitForAsync(current => current.Items.OfType<ReturnedItem>().Count() == 2 && current.Header?.State == ThreadState.Done);
        }

        _fixture.Provider.Requests.Count.ShouldBe(3);
        _fixture.Provider.Requests[1].OutputSchema.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_assistant_is_not_checked_and_shows_no_returned_block()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));

        (_, ThreadView view) = await RunAsync("Hello", agent: null, ThreadState.Done);
        await using (view)
        {
            view.Items.OfType<ReturnedItem>().ShouldBeEmpty();
            view.Items.OfType<AskedAgainItem>().ShouldBeEmpty();
        }

        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'step_finished'").ShouldBe(["""{"outcome":"completed"}"""]);
    }

    [Fact]
    public async Task No_returned_value_is_in_a_log_and_the_event_log_counts_only()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));
        await RunAsync("Change it", "developer", ThreadState.Done);
        await _fixture.Engine.StopAsync(Token);

        foreach (string file in Directory.EnumerateFiles(_fixture.LogDirectory))
        {
            string log = await File.ReadAllTextAsync(file, Token);
            log.ShouldNotContain(Marker);
            log.ShouldNotContain("not_run");
        }

        StoredEvent completed = new("t", 9, "s", EventKinds.StepFinished, DateTimeOffset.UnixEpoch, _fixture.Column("SELECT payload_json FROM event WHERE kind = 'step_finished' ORDER BY seq DESC LIMIT 1").Single(), null, null);
        StoredEvent missed = completed with { PayloadJson = _fixture.Column("SELECT payload_json FROM event WHERE kind = 'step_finished' ORDER BY seq LIMIT 1").Single() };
        EventProjection.ToRow(completed).Fields.Select(field => $"{field.Name}={field.Value}").ShouldBe(["outcome=completed", "fields=3", $"output_chars={Valid.Length}"]);
        EventProjection.ToRow(missed).Fields.Select(field => $"{field.Name}={field.Value}").ShouldBe(["outcome=output_invalid", "problems=2"]);
    }

    [Fact]
    public async Task The_end_of_an_answer_asked_for_again_is_logged_under_its_own_step_and_run()
    {
        // Review 0001, 3b m2.
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));
        await RunAsync("Change it", "developer", ThreadState.Done);
        string step = _fixture.Column("SELECT step_execution_id FROM event WHERE kind = 'step_started' ORDER BY seq DESC LIMIT 1").Single();
        string run = _fixture.Column("SELECT json_extract(payload_json, '$.run_id') FROM event WHERE kind = 'step_started' ORDER BY seq DESC LIMIT 1").Single();
        await _fixture.CloseAsync();

        string turnEnded = Directory.GetFiles(_fixture.LogDirectory).SelectMany(File.ReadAllLines).Single(line => line.Contains("Turn ended", StringComparison.Ordinal));

        turnEnded.ShouldContain($"\"stepExecutionId\":\"{step}\"");
        turnEnded.ShouldContain($"\"runId\":\"{run}\"");
    }

    [Fact]
    public async Task The_snapshot_after_an_answer_asked_for_again_belongs_to_the_second_step()
    {
        // Review 0001, 3b m2: as the catch-up after a restart tags it, from the step that finished last.
        SnapshotWorld world = new(_fixture);
        await world.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));

        StartThreadResult result = await Threads.StartAsync(new ProjectSource(world.ProjectId), "Change it", SnapshotWorld.Checkout, "developer", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        const string AfterTurn = "SELECT step_execution_id FROM event WHERE kind = 'snapshot' AND json_extract(payload_json, '$.kind') = 'after_turn'";
        await _fixture.CommittedAsync(() => _fixture.Column(AfterTurn).Count == 1, "the snapshot after the turn");
        _fixture.Column(AfterTurn).Single().ShouldBe(
            _fixture.Column("SELECT step_execution_id FROM event WHERE kind = 'step_finished' ORDER BY seq DESC LIMIT 1").Single());
    }

    [Fact]
    public async Task A_pause_that_lands_as_the_first_answer_ends_asks_nothing_again()
    {
        // Review 0001, 3b n5.
        await _fixture.StartAsync();
        TaskCompletionSource<ThreadId> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Done.")).Emit(new MessageCompleted("Done."))
            .Emit(new OutputReturned(Wrong))
            .Host(async (host, cancellationToken) =>
            {
                _ = Threads.PauseAsync(await started.Task, CancellationToken.None);
                try
                {
                    // Waits for its cancellation only: no time is waited out (feature 0014).
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    // The stop has landed; the CLI's last line was already read.
                }
            })
            .EmitEvenIfStopped(new TurnCompleted()));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));

        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), "Change it", new Placement(WorkspaceKind.Scratchpad, null), "developer", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        started.SetResult(thread);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Stopped);
            view.Items.OfType<AskedAgainItem>().ShouldBeEmpty();
        }

        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_started'").ShouldBe(["1"]);
        _fixture.Provider.Requests.Count.ShouldBe(1);
    }

    /// <summary>Pause is the running thread's stop; a quit pauses every working thread (decision A-11).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pausing_or_quitting_during_the_second_attempt_ends_that_step(bool quit)
    {
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Again")).Wait(never));
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), "Change it", new Placement(WorkspaceKind.Scratchpad, null), "developer", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await never.Reached;

        await (quit ? _fixture.RestartAsync() : Threads.PauseAsync(thread, Token));

        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Stopped);
            view.Items.OfType<AskedAgainItem>().Count().ShouldBe(1);
            view.Items.OfType<ReturnedItem>().ShouldBeEmpty();
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq").ShouldBe(["output_invalid", "interrupted"]);
        _fixture.Column("SELECT step_execution_id FROM event WHERE kind = 'step_finished' ORDER BY seq DESC LIMIT 1").ShouldBe(
            _fixture.Column("SELECT step_execution_id FROM event WHERE kind = 'step_started' ORDER BY seq DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_kill_during_the_second_attempt_leaves_the_thread_failed_and_retryable_in_its_session()
    {
        await _fixture.StartAsync();
        TurnGate never = new();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(never));
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), "Change it", new Placement(WorkspaceKind.Scratchpad, null), "developer", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await never.Reached;

        await _fixture.StartAfterAKillAsync();

        _fixture.Column("SELECT state FROM thread").ShouldBe(["failed"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished' ORDER BY seq").ShouldBe(["output_invalid", "interrupted"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe(["app_exited"]);
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));
        (await Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForStateAsync(ThreadState.Done);
        _fixture.Provider.Requests[^1].Session.ShouldBeOfType<ResumeSession>();
    }

    [Fact]
    public async Task A_miss_with_no_session_fails_at_once_and_the_card_does_not_say_it_was_asked_twice()
    {
        // Review 0001, 3b m4 and n6: without a session there is nothing to ask again in.
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Emit(new MessageStarted()).Emit(new TextDelta("Done.")).Emit(new MessageCompleted("Done."))
            .Emit(new OutputReturned(Wrong)).Emit(new TurnCompleted()));

        (ThreadId thread, ThreadView view) = await RunAsync("Change it", "developer", ThreadState.Failed);
        await using (view)
        {
            view.Failure.ShouldNotBeNull().Kind.ShouldBe(RunErrorKind.OutputInvalid);
            view.Failure.AskedAgain.ShouldBeFalse();
            view.Items.OfType<AskedAgainItem>().ShouldBeEmpty();
        }

        _fixture.Provider.Requests.Count.ShouldBe(1);
        await _fixture.RestartAsync();
        await using ThreadView later = _fixture.Observe(thread);
        await later.WaitForAsync(seen => seen.Failure is not null);
        later.Failure!.AskedAgain.ShouldBeFalse();
    }

    [Fact]
    public async Task A_miss_asked_twice_says_so_on_the_card_after_a_restart_too()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Wrong));

        (ThreadId thread, ThreadView view) = await RunAsync("Change it", "developer", ThreadState.Failed);
        await using (view)
        {
            view.Failure.ShouldNotBeNull().AskedAgain.ShouldBeTrue();
        }

        await _fixture.RestartAsync();
        await using ThreadView later = _fixture.Observe(thread);
        await later.WaitForAsync(seen => seen.Failure is not null);
        later.Failure!.AskedAgain.ShouldBeTrue();
    }

    [Fact]
    public async Task Paging_older_items_returns_the_returned_block_once_at_its_place()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Valid));
        (ThreadId thread, ThreadView view) = await RunAsync("Change it", "developer", ThreadState.Done);
        long returnedSeq;
        await using (view)
        {
            returnedSeq = view.Items.OfType<ReturnedItem>().Single().Seq;
        }

        // A page is counted in messages, errors and tool calls; a step's returned block comes with the page that holds the
        // message before it, read up to beforeSeq - 1 (review 0001, 3b m4).
        ThreadPage newest = await Threads.ReadOlderAsync(thread, returnedSeq + 1, 1, Token);
        ThreadPage older = await Threads.ReadOlderAsync(thread, newest.Items[0].Seq, 1, Token);
        ThreadPage belowTheBlock = await Threads.ReadOlderAsync(thread, returnedSeq, 10, Token);

        newest.Items.Select(item => item.GetType()).ShouldBe([typeof(AgentMessageItem), typeof(ReturnedItem)]);
        ((ReturnedItem)newest.Items[1]).Fields.Select(field => field.Name).ShouldBe(["summary", "tests", "files_changed"]);
        newest.HasOlder.ShouldBeTrue();
        older.Items.Select(item => item.GetType()).ShouldBe([typeof(UserMessageItem)]);
        older.HasOlder.ShouldBeFalse();
        belowTheBlock.Items.Select(item => item.GetType()).ShouldBe([typeof(UserMessageItem), typeof(AgentMessageItem)]);
    }

    private async Task<(ThreadId Thread, ThreadView View)> RunAsync(string text, string? agent, ThreadState state)
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), text, new Placement(WorkspaceKind.Scratchpad, null), agent, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
        return (thread, view);
    }
}
