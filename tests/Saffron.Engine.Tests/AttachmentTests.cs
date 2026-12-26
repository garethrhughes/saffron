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
/// Feature 0044, AC-14 and AC-16 to AC-18: terminal lines sent with a message, a Retry and One more round. The agent is given them as
/// data before the user's words, again wherever the words are sent again, and the thread keeps them apart from the words.
/// </summary>
public sealed class AttachmentTests : WorkflowQuestionWorld
{
    private const string Words = "Why does it fail?";
    private const string Changes = """{"verdict":"changes_requested"}""";
    private const string Approved = """{"verdict":"approved"}""";
    private const string CommandCanary = "npm test -- CANARY-COMMAND-5521";
    private const string OutputCanary = "CANARY-OUTPUT-8830 failed";

    private const string AskingLoop = """
        name: Review loop
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 1
              steps:
                - agent: developer
                - agent: reviewer
        """;

    private const string CheckedLoop = """
        name: Checked loop
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 1
              steps:
                - agent: developer
                - id: check
                  run: "exit 1"
        """;

    private static readonly MessageAttachment[] Chips = [new(CommandCanary, OutputCanary + "\n2 passed"), new("ls", "one")];
    private static readonly SentAttachment[] Shown = [new(CommandCanary, 2), new("ls", 1)];

    private static string Given(string words) => new UserWords(words, Chips).ToSend();

    // --- a message

    [Theory]
    [InlineData(Words)]
    [InlineData("")]
    public async Task The_agent_is_sent_the_lines_then_the_words_and_the_thread_shows_them_apart(string words)
    {
        ThreadId thread = await AgentRanAsync();
        await using ThreadView live = Fixture.Observe(thread);
        await live.WaitForAsync(seen => seen.Header is not null);
        Enqueue();

        (await Threads.SendAsync(thread, words, Chips, Token)).ShouldBe(SendBlock.None);
        await live.WaitForAsync(seen => seen.Items.OfType<UserMessageItem>().Count() == 2 && seen.Header!.State == ThreadState.Done);

        Sent()[1].ShouldBe(Given(words));
        Fixture.Provider.Requests[1].Session.ShouldBeOfType<ResumeSession>();
        Fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE kind = 'message' ORDER BY seq").ShouldContain(words);
        ShouldShow(live, words);
        await Fixture.RestartAsync();
        await using ThreadView reopened = Fixture.Observe(thread);
        await reopened.WaitForAsync(seen => seen.Header is not null);
        ShouldShow(reopened, words);
        reopened.Header!.Title.ShouldBe(live.Header!.Title);
    }

    [Fact]
    public async Task A_sent_attachment_opens_as_its_lines_and_nothing_else_does()
    {
        ThreadId thread = await AgentRanAsync();
        await SendAsync(thread, Words, FakeTurn.Returning(Built), ThreadState.Done);
        long seq = LastUserSeq();

        (await Threads.ReadAttachmentAsync(thread, seq, 0, Token)).ShouldBe([OutputCanary, "2 passed"]);
        (await Threads.ReadAttachmentAsync(thread, seq, 1, Token)).ShouldBe(["one"]);
        (await Threads.ReadAttachmentAsync(thread, seq, 2, Token)).ShouldBeNull();
        (await Threads.ReadAttachmentAsync(thread, seq, -1, Token)).ShouldBeNull();
        (await Threads.ReadAttachmentAsync(thread, seq + 1, 0, Token)).ShouldBeNull();
        (await Threads.ReadAttachmentAsync(new ThreadId("unknown"), seq, 0, Token)).ShouldBeNull();
    }

    [Fact]
    public async Task More_than_a_message_can_take_is_refused_and_nothing_is_stored()
    {
        ThreadId thread = await AgentRanAsync();
        MessageAttachment[] many = [.. Enumerable.Repeat(new MessageAttachment("ls", "one"), MessageAttachments.Most + 1)];
        MessageAttachment[] large = [new("ls", new string('x', MessageAttachments.MostCharacters))];
        MessageAttachment[] mixed = [new("ls", "one") { Source = AttachmentSource.Shell }];
        int before = Fixture.Column("SELECT seq FROM event").Count;

        foreach (MessageAttachment[] refused in (MessageAttachment[][])[many, large, mixed])
        {
            await Should.ThrowAsync<ArgumentException>(() => Threads.SendAsync(thread, Words, refused, Token));
            await Should.ThrowAsync<ArgumentException>(() => Threads.RetryAsync(thread, Words, refused, Token));
            await Should.ThrowAsync<ArgumentException>(() => Threads.AnswerRoundsAsync(thread, 1, RoundsAnswer.OneMoreRound, Words, refused, Token));
        }

        await Should.ThrowAsync<ArgumentException>(() => Threads.SendAsync(thread, " ", [], Token));
        await Should.ThrowAsync<ArgumentException>(() => Threads.AnswerRoundsAsync(thread, 1, RoundsAnswer.Accept, note: null, Chips, Token));
        Fixture.Column("SELECT seq FROM event").Count.ShouldBe(before);
        Sent().Length.ShouldBe(1);
    }

    /// <summary>Infosec, L-4: what isn't as Saffron draws it would be sent and not seen.</summary>
    [Theory]
    [InlineData("ls\u200b", "one")]
    [InlineData("ls", "one\u202etwo")]
    [InlineData("ls", "one\rtwo")]
    [InlineData("ls", "\u001b[8mone")]
    public async Task Lines_that_are_not_as_Saffron_draws_them_are_refused(string command, string text)
    {
        ThreadId thread = await AgentRanAsync();

        ArgumentException refused = await Should.ThrowAsync<ArgumentException>(() => Threads.SendAsync(thread, Words, [new(command, text)], Token));

        refused.Message.ShouldNotContain("one");
        await Should.ThrowAsync<ArgumentException>(() => Threads.RetryAsync(thread, Words, [new(command, text)], Token));
        await Should.ThrowAsync<ArgumentException>(() => Threads.AnswerRoundsAsync(thread, 1, RoundsAnswer.OneMoreRound, Words, [new(command, text)], Token));
        Sent().Length.ShouldBe(1);
        await SendAsync(thread, Words, [new("ls \\\n\t-a", "\\u{200B}\n\ttwo é")], FakeTurn.Returning(Built), ThreadState.Done);
    }

    /// <summary>Review, m3: a step Saffron runs itself sends nothing to an agent, so lines are refused there and not dropped.</summary>
    [Theory]
    [InlineData(ThreadState.Failed)]
    [InlineData(ThreadState.Stopped)]
    public async Task Retry_at_a_step_Saffron_runs_itself_refuses_lines_and_changes_nothing(ThreadState rests)
    {
        ThreadId thread = await StartAsync("name: Checked\nsteps:\n  - id: check\n    run: \"true\"\n  - agent: developer\n");
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        if (rests == ThreadState.Failed)
        {
            await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.Deny, note: null, Token);
        }
        else
        {
            await Threads.PauseAsync(thread, Token);
        }

        await view.WaitForStateAsync(rests);
        await view.WaitForAsync(seen => seen.Composer is { RetriesOwnStep: true });
        int before = Fixture.Column("SELECT seq FROM event").Count;

        await Should.ThrowAsync<ArgumentException>(() => Threads.RetryAsync(thread, Note, Chips, Token));

        Fixture.Column("SELECT seq FROM event").Count.ShouldBe(before);
        view.Header!.State.ShouldBe(rests);
        (await Threads.RetryAsync(thread, Note, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);
    }

    // --- sent again

    [Theory]
    [InlineData(false, Words)]
    [InlineData(true, Words)]
    [InlineData(false, "")]
    [InlineData(true, "")]
    public async Task Retry_sends_the_lines_again_with_the_words_no_session_had(bool restart, string words)
    {
        ThreadId thread = await AgentRanAsync();
        await SendAsync(thread, words, BeforeSession(), ThreadState.Failed);
        if (restart)
        {
            await Fixture.RestartAsync();
        }

        await RetryAsync(thread, Note, [], BeforeSession(), ThreadState.Failed);
        await RetryAsync(thread, note: null, [], FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[1..].ShouldBe([Given(words), Given(words) + "\n\n" + Note, Given(words) + "\n\n" + Note]);
        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.origin') = 'retry'")
            .ShouldAllBe(message => !message.Contains("CANARY", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_thread_with_no_session_at_all_sends_the_lines_again()
    {
        await Fixture.StartAsync();
        ThreadId thread = await StartAgentAsync(BeforeSession(), ThreadState.Failed);
        await SendAsync(thread, Words, BeforeSession(), ThreadState.Failed);

        await RetryAsync(thread, note: null, [], FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[^1].ShouldBe(Task + "\n\n" + Given(Words));
    }

    [Theory]
    [InlineData(Note)]
    [InlineData(null)]
    public async Task A_Retry_takes_lines_of_its_own_and_keeps_them_while_it_fails(string? note)
    {
        ThreadId thread = await AgentRanAsync();
        await SendAsync(thread, "One", [], AfterSession(), ThreadState.Failed);

        await RetryAsync(thread, note, Chips, BeforeSession(), ThreadState.Failed);
        await RetryAsync(thread, note: null, [], FakeTurn.Returning(Built), ThreadState.Done);

        // With lines and no words, the session is still told to go on.
        Sent()[^2].ShouldBe(note is null ? ThreadEngine.RetryText + "\n\n" + Given(string.Empty) : Given(note));
        Sent()[^1].ShouldBe(Given(note ?? string.Empty));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        UserMessageItem retried = view.Items.OfType<UserMessageItem>().ToArray()[^2];
        (retried.Text, retried.IsRetry).ShouldBe((note ?? string.Empty, true));
        retried.Attachments.ShouldBe(Shown);
    }

    /// <summary>Infosec, M-1: a fence left open in what is sent before the lines would end at theirs, so they stand between marker lines too.</summary>
    [Theory]
    [InlineData("```", "message")]
    [InlineData("``````````", "message")]
    [InlineData("```", "task")]
    [InlineData("``````````", "task")]
    [InlineData("```", "note")]
    [InlineData("``````````", "note")]
    public async Task An_open_fence_before_the_lines_does_not_let_them_out(string fence, string before)
    {
        string open = "Look:\n" + fence + "\nnever closed";
        ThreadId thread;
        if (before == "note")
        {
            thread = await AskAsync();
            Fixture.Provider.Enqueue(BeforeSession());
            await AnswerRoundsAsync(thread, RoundsAnswer.OneMoreRound, open);
            await StateAsync(thread, ThreadState.Failed);
        }
        else if (before == "task")
        {
            WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: One step\nsteps:\n  - agent: developer\n");
            await Fixture.StartAsync();
            Fixture.Provider.Enqueue(BeforeSession());
            thread = (await Threads.StartAsync(new ScratchpadSource(), open, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
            await StateAsync(thread, ThreadState.Failed);
        }
        else
        {
            thread = await AgentRanAsync();
            await SendAsync(thread, open, [], BeforeSession(), ThreadState.Failed);
        }

        await SendAsync(thread, Words, BeforeSession(), ThreadState.Failed);
        await RetryAsync(thread, note: null, [], BeforeSession(), ThreadState.Failed);

        string sent = Sent()[^1];
        sent.ShouldContain(open);
        System.Text.RegularExpressions.Match marked = System.Text.RegularExpressions.Regex.Match(
            sent[sent.IndexOf(open, StringComparison.Ordinal)..], "hold the id (?<id>[0-9a-f]{32}),.*?\n=== attached output \\k<id> begins ===\n(?<lines>.*?)\n=== attached output \\k<id> ends ===\n", System.Text.RegularExpressions.RegexOptions.Singleline);
        marked.Success.ShouldBeTrue();
        marked.Groups["lines"].Value.ShouldContain(CommandCanary);
        marked.Groups["lines"].Value.ShouldContain(OutputCanary);
        sent.Replace(marked.Value, string.Empty, StringComparison.Ordinal).ShouldNotContain("CANARY");
    }

    // --- a workflow

    [Theory]
    [InlineData(Note, false)]
    [InlineData(null, false)]
    [InlineData(Note, true)]
    [InlineData(null, true)]
    public async Task One_more_round_gives_them_to_the_rounds_first_agent_also_after_a_quit(string? note, bool quit)
    {
        ThreadId thread = await AskAsync();
        TurnGate never = new();
        if (quit)
        {
            Fixture.Provider.Enqueue(new FakeTurn().Wait(never));
        }
        else
        {
            Enqueue();
            Fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        }

        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Rounds is not null);
            (await Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, RoundsAnswer.OneMoreRound, note, Chips, Token)).ShouldBe(SendBlock.None);
        }

        if (quit)
        {
            await never.Reached.WaitAsync(Patience.Limit, Token);
            await Fixture.RestartAsync();
            Enqueue();
            Fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
            (await Threads.SendAsync(thread, "Go on", Token)).ShouldBe(SendBlock.None);
        }

        await StateAsync(thread, ThreadState.Done);

        Sent()[2].ShouldEndWith(Task + "\n\n" + Given(note ?? string.Empty));
        Sent()[^2].ShouldEndWith(Task + "\n\n" + Given(note ?? string.Empty) + (quit ? "\n\nGo on" : string.Empty));
        Sent()[^1].ShouldNotContain("CANARY");
        await using ThreadView reopened = Fixture.Observe(thread);
        await reopened.WaitForAsync(seen => seen.Header is not null);
        UserMessageItem said = reopened.Items.OfType<UserMessageItem>().ToArray()[1];
        said.Text.ShouldBe(note ?? string.Empty);
        said.Attachments.ShouldBe(Shown);
    }

    /// <summary>
    /// A failing check uses up the rounds, so the step the workflow is at is Saffron's own, but what goes on is another round, whose first agent gets the lines: at the
    /// question, and by Retry where the loop fails. The composer is told so.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_round_after_a_failing_check_gives_them_to_its_agent(bool fails)
    {
        Enqueue();
        ThreadId thread = await StartAsync(CheckedLoop + (fails ? "\n      on_exhausted: fail" : string.Empty));
        await RunCommandsAsync(thread, view => view.Rounds is not null || view.Failure is not null);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Composer is not null && (seen.Rounds is not null || seen.Failure is not null));
        view.Composer!.RetriesOwnStep.ShouldBeFalse();
        Enqueue();

        (fails
            ? await Threads.RetryAsync(thread, note: null, Chips, Token)
            : await Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, RoundsAnswer.OneMoreRound, note: null, Chips, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is not null);

        Sent()[^1].ShouldEndWith(Task + "\n\n" + Given(string.Empty));
    }

    [Fact]
    public async Task A_message_to_a_loop_that_ran_out_gives_them_to_its_next_round()
    {
        ThreadId thread = await AskAsync(AskingLoop.Replace("max_rounds: 1", "max_rounds: 1\n      on_exhausted: fail", StringComparison.Ordinal), ThreadState.Failed);
        Enqueue();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Approved));

        (await Threads.SendAsync(thread, string.Empty, Chips, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);

        Sent()[2].ShouldEndWith(Task + "\n\n" + Given(string.Empty));
    }

    [Fact]
    public async Task A_step_that_never_had_what_it_is_given_is_given_it_then_the_lines_and_words()
    {
        Fixture.Provider.Enqueue(BeforeSession());
        ThreadId thread = await StartAsync("name: One step\nsteps:\n  - agent: developer\n");
        await StateAsync(thread, ThreadState.Failed);

        await SendAsync(thread, Words, BeforeSession(), ThreadState.Failed);
        await RetryAsync(thread, note: null, Chips, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[1].ShouldBe(Task + "\n\n" + Given(Words));
        Sent()[2].ShouldBe(Task + "\n\n" + Given(Words) + "\n\n" + Given(string.Empty));
        Fixture.Column("SELECT json_extract(payload_json, '$.given') FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.begins') = 1").Count.ShouldBe(1);
    }

    /// <summary>The step's record still says that its session was sent words alone, and not again what the step is given (ADR 0065, point 4).</summary>
    [Fact]
    public async Task Lines_sent_into_a_steps_session_are_words_alone_to_its_record()
    {
        Fixture.Provider.Enqueue(AfterSession());
        ThreadId thread = await StartAsync("name: One step\nsteps:\n  - agent: developer\n");
        await StateAsync(thread, ThreadState.Failed);

        await SendAsync(thread, Words, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[1].ShouldBe(Given(Words));
        Fixture.Column("SELECT coalesce(json_extract(payload_json, '$.resumed'), 'none') FROM event WHERE kind = 'step_started' ORDER BY seq").ShouldBe(["none", "1"]);
    }

    /// <summary>Asked again, with no message waiting: the lines wait for the next agent, as a note does (ADR 0069, amendment 6).</summary>
    [Fact]
    public async Task A_Retry_at_a_question_keeps_its_lines_for_the_next_agent()
    {
        ThreadId thread = await StartAsync(AgentThenSign, returns: true);
        await RunCommandsAsync(thread, seen => seen.Gate is not null);
        await FailAsAnEarlierBuildDidAsync(thread);
        (await Threads.RetryAsync(thread, note: null, Chips, Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.NeedsYou);
        await Fixture.RestartAsync();
        Enqueue();

        await AnswerGateAsync(thread, GateAnswers.Accept);
        await StateAsync(thread, ThreadState.Done);

        Sent()[^1].ShouldBe(Task + "\n\n" + Given(string.Empty));
    }

    /// <summary>Past the workflow's end its notes still wait, and the message that was to take them failed: this Retry's own lines go last.</summary>
    [Fact]
    public async Task A_Retry_while_notes_wait_past_the_end_sends_its_own_lines_after_them()
    {
        ThreadId thread = await StartAsync("""
            name: Commands last
            steps:
              - agent: developer
              - loop:
                  until: check.exit_code == 0
                  max_rounds: 1
                  steps:
                    - id: check
                      run: "exit 1"
            """, returns: true);
        await RunCommandsAsync(thread, seen => seen.Rounds is not null);
        await AnswerRoundsAsync(thread, RoundsAnswer.OneMoreRound, Note);
        await RunCommandsAsync(thread, seen => seen.Rounds is { Rounds: 2 });
        await AnswerRoundsAsync(thread, RoundsAnswer.Accept);
        await StateAsync(thread, ThreadState.Done);
        await SendAsync(thread, Words, [], BeforeSession(), ThreadState.Failed);

        await RetryAsync(thread, note: null, Chips, FakeTurn.Returning(Built), ThreadState.Done);

        Sent()[^1].ShouldBe(Note + "\n\n" + Words + "\n\n" + Given(string.Empty));
    }

    // --- damaged and older messages

    [Fact]
    public async Task A_message_with_a_damaged_attachment_shows_its_words_and_says_which_cannot_be_read()
    {
        ThreadId thread = await AgentRanAsync();
        await SendAsync(thread, Words, FakeTurn.Returning(Built), ThreadState.Done);
        long seq = LastUserSeq();
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute($"UPDATE event SET payload_json = json_remove(payload_json, '$.attachments[0].text') WHERE seq = {seq}");
        await Fixture.StartAsync();

        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);

        UserMessageItem item = view.Items.OfType<UserMessageItem>().Last();
        item.Text.ShouldBe(Words);
        item.Attachments.ShouldBe([new SentAttachment(string.Empty, 0, IsReadable: false), Shown[1]]);
        (await Threads.ReadAttachmentAsync(thread, seq, 0, Token)).ShouldBeNull();
        (await Threads.ReadAttachmentAsync(thread, seq, 1, Token)).ShouldBe(["one"]);
    }

    [Fact]
    public async Task A_message_without_lines_is_stored_as_before()
    {
        ThreadId thread = await AgentRanAsync();
        await SendAsync(thread, Words, [], FakeTurn.Returning(Built), ThreadState.Done);

        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'message' ORDER BY seq").ShouldContain($$"""{"role":"user","text":"{{Words}}"}""");
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Items.OfType<UserMessageItem>().ShouldAllBe(item => item.Attachments.Count == 0);
    }

    // --- what must not hold them

    [Fact]
    public async Task No_log_holds_them_the_event_log_counts_them_and_they_go_with_the_thread()
    {
        ThreadId thread = await AgentRanAsync();
        await SendAsync(thread, Words, BeforeSession(), ThreadState.Failed);
        await RetryAsync(thread, Note, Chips, FakeTurn.Returning(Built), ThreadState.Done);

        IReadOnlyList<EventLogRow> rows = (await Threads.ReadOlderEventsAsync(thread, long.MaxValue, 200, Token)).Rows;
        rows.Where(row => row.Kind == EventKinds.Message).SelectMany(row => row.Fields).Where(field => field.Name == "attachments").Select(field => field.Value).ShouldBe(["2", "2"]);
        rows.SelectMany(row => row.Fields).ShouldAllBe(field => !field.Value.Contains("CANARY", StringComparison.Ordinal));
        EngineFixture.FilesContaining(Fixture.LogDirectory, "CANARY").ShouldBeEmpty();

        await Threads.DeleteAsync(thread, Token);
        await Fixture.CloseAsync();
        EngineFixture.FilesContaining(Fixture.Root, "CANARY").ShouldBeEmpty();
    }

    /// <summary>Feature 0045, AC-18: lines of the user's own shell go with the thread as a command's do.</summary>
    [Fact]
    public async Task Lines_of_the_users_shell_go_with_the_thread_too()
    {
        ThreadId thread = await AgentRanAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        (await Threads.SendAsync(thread, Words, [new MessageAttachment(string.Empty, "SHELLCANARY") { Source = AttachmentSource.Shell }], Token)).ShouldBe(SendBlock.None);
        await StateAsync(thread, ThreadState.Done);
        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'message'").ShouldContain(payload => payload.Contains("SHELLCANARY", StringComparison.Ordinal));

        await Threads.DeleteAsync(thread, Token);
        await Fixture.CloseAsync();

        EngineFixture.FilesContaining(Fixture.Root, "SHELLCANARY").ShouldBeEmpty();
    }

    // --- the world

    private static FakeTurn BeforeSession() => new FakeTurn().Emit(new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "connect_timeout"));

    private static FakeTurn AfterSession() => new FakeTurn().Session().Emit(new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "test"));

    private static void ShouldShow(ThreadView view, string words)
    {
        UserMessageItem item = view.Items.OfType<UserMessageItem>().Last();
        (item.Text, item.IsRetry).ShouldBe((words, false));
        item.Attachments.ShouldBe(Shown);
    }

    private long LastUserSeq() => long.Parse(
        Fixture.Column("SELECT max(seq) FROM event WHERE kind = 'message' AND json_extract(payload_json, '$.role') = 'user'").Single(), System.Globalization.CultureInfo.InvariantCulture);

    private async Task<ThreadId> StartAgentAsync(FakeTurn turn, ThreadState state)
    {
        Fixture.Provider.Enqueue(turn);
        ThreadId thread = (await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "developer", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await StateAsync(thread, state);
        return thread;
    }

    private async Task<ThreadId> AgentRanAsync()
    {
        await Fixture.StartAsync();
        return await StartAgentAsync(FakeTurn.Returning(Built), ThreadState.Done);
    }

    private async Task<ThreadId> AskAsync(string flow = AskingLoop, ThreadState rests = ThreadState.NeedsYou)
    {
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [approved, changes_requested] }\n");
        Enqueue();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        ThreadId thread = await StartAsync(flow);
        await StateAsync(thread, rests);
        return thread;
    }

    private Task SendAsync(ThreadId thread, string words, FakeTurn turn, ThreadState state) => SendAsync(thread, words, Chips, turn, state);

    private Task SendAsync(ThreadId thread, string words, MessageAttachment[] chips, FakeTurn turn, ThreadState state) =>
        RestedAsync(thread, turn, state, () => Threads.SendAsync(thread, words, chips, Token));

    private Task RetryAsync(ThreadId thread, string? note, MessageAttachment[] chips, FakeTurn turn, ThreadState state) =>
        RestedAsync(thread, turn, state, () => Threads.RetryAsync(thread, note, chips, Token));

    /// <summary>Sends, and waits until the turn it began has come to rest in <paramref name="state"/>.</summary>
    private async Task RestedAsync(ThreadId thread, FakeTurn turn, ThreadState state, Func<Task<SendBlock>> send)
    {
        Fixture.Provider.Enqueue(turn);
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        int before = view.Items.OfType<UserMessageItem>().Count();
        (await send()).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Items.OfType<UserMessageItem>().Count() == before + 1 && seen.Header!.State == state);
    }
}
