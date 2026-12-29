using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0018, AC-1, AC-2, AC-3, AC-6's engine part and AC-12: Stages read through the engine from a real SQLite file run
/// with the fake provider; the same after a restart; live while the thread runs; "What it was given" rebuilt from the
/// outputs that existed when the step began, with nothing written.
/// </summary>
public sealed class StagesTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";
    private const string Built = """{"summary":"Givencanary round one."}""";
    private const string BuiltAgain = """{"summary":"Givencanary round two."}""";
    private const string Changes = """{"verdict":"changes_requested"}""";
    private const string Approved = """{"verdict":"approved"}""";

    private const string BuildWithReview = """
        name: Build with review
        steps:
          - loop:
              until: reviewer.verdict == "approved"
              max_rounds: 3
              steps:
                - agent: developer
                - agent: reviewer
                  with: { work: developer.summary, before: reviewer.verdict, diff: thread.diff }
          - report:
              from: all
        """;

    private readonly EngineFixture _fixture;

    public StagesTests()
    {
        _fixture = new EngineFixture();
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  verdict: { type: one_of, values: [approved, changes_requested] }\n");
        WorkflowFiles.Agent(HomeRoot, "architect", "  plan: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadStages Stages => _fixture.Engine.Stages;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_finished_build_with_review_shows_each_round_the_report_and_done_and_the_same_after_a_restart()
    {
        // AC-1.
        ThreadId thread = await RunReviewLoopAsync();

        StagesView view = await FirstAsync(thread);
        List<string> rows = Rows(view);

        rows.ShouldBe(
        [
            "Loop · round 1|developer|1|Done|handed off", "Loop · round 1|reviewer|2|Against|changes requested",
            "Loop · round 2|developer|1|Done|handed off", "Loop · round 2|reviewer|2|Done|approved",
            "Finish|report||Done|written", "Finish|Done||Done|ready to commit",
        ]);
        view.Finished.ShouldBeTrue();
        view.ReportPath.ShouldStartWith(_fixture.Paths.ReportDirectory(thread.Value));

        await _fixture.RestartAsync();
        Rows(await FirstAsync(thread)).ShouldBe(rows);
    }

    [Fact]
    public async Task What_a_step_was_given_is_rebuilt_from_the_outputs_before_it_began_never_later_ones()
    {
        // AC-2: round 1's reviewer was given round 1's summary, and no verdict of its own yet; round 2's, round 2's and round 1's verdict.
        ThreadId thread = await RunReviewLoopAsync();
        StagesView view = await FirstAsync(thread);
        List<StageRow> reviews = [.. view.Sections.SelectMany(section => section.Rows).Where(row => row.Name == "reviewer")];

        StageDetail first = (await Stages.ReadStageDetailAsync(thread, reviews[0].Key, Token))!;
        StageDetail second = (await Stages.ReadStageDetailAsync(thread, reviews[1].Key, Token))!;

        first.Given!.ShouldContain("Givencanary round one.");
        first.Given!.ShouldNotContain("Givencanary round two.");
        first.Given!.ShouldContain("### before\n```\n(none)\n```");
        second.Given!.ShouldContain("Givencanary round two.");
        second.Given!.ShouldContain("### before\n```\nchanges_requested\n```");
        second.Given!.ShouldEndWith("## Your task\n\n" + Task);
    }

    [Fact]
    public async Task A_thread_diff_value_a_step_was_sent_as_none_reads_none_as_the_composer_sent_it()
    {
        // AC-2 and DQ-195: nothing is read from the tree.
        ThreadId thread = await RunReviewLoopAsync();
        StageRow review = (await FirstAsync(thread)).Sections[0].Rows[1];

        StageDetail detail = (await Stages.ReadStageDetailAsync(thread, review.Key, Token))!;

        // The Scratchpad takes no snapshot: the step was sent "(none)", so no line about a diff stands in its place.
        detail.DiffLine.ShouldBeNull();
        detail.Given!.ShouldContain("### diff\n```\n(none)\n```");
    }

    [Fact]
    public async Task Opening_a_row_writes_nothing_to_the_log()
    {
        // AC-2.
        ThreadId thread = await RunReviewLoopAsync();
        StagesView view = await FirstAsync(thread);
        string before = _fixture.Column("SELECT count(*) || ':' || max(seq) FROM event").Single();

        foreach (StageRow row in view.Sections.SelectMany(section => section.Rows))
        {
            (await Stages.ReadStageDetailAsync(thread, row.Key, Token)).ShouldNotBeNull();
        }

        _fixture.Column("SELECT count(*) || ':' || max(seq) FROM event").Single().ShouldBe(before);
    }

    [Fact]
    public async Task An_opened_row_has_its_result_its_messages_and_what_happened_next()
    {
        // AC-3 and AC-6.
        ThreadId thread = await RunReviewLoopAsync();
        StageRow review = (await FirstAsync(thread)).Sections[0].Rows[1];

        StageDetail detail = (await Stages.ReadStageDetailAsync(thread, review.Key, Token))!;

        detail.Result!.Fields.Single().Lines.ShouldBe(["changes_requested"]);
        detail.Conversation.OfType<AgentMessageItem>().ShouldNotBeEmpty();
        (detail.Next!.Condition, detail.Next.Result, detail.Next.Sentence).ShouldBe(("reviewer.verdict == \"approved\"", false, "The loop went round again: developer, round 2."));
    }

    [Fact]
    public async Task The_view_follows_the_thread_live_from_a_gate_waiting_to_its_answer()
    {
        // AC-1 and AC-4: updates come as the events are written; waited for by what they show, never by time.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Signed off
            steps:
              - agent: architect
              - id: plan_ok
                gate:
                  show: [architect.plan]
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning("""{"plan":"Four steps."}"""));
        ThreadId thread = await StartAsync();
        await using (ThreadView waiting = _fixture.Observe(thread))
        {
            await waiting.WaitForAsync(rested => rested.Gate is not null);
        }

        await using IAsyncEnumerator<StagesView> views = Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        StagesView at = await NextAsync(views, view => view.Pills.Any(pill => pill.IsCurrent));
        at.Pills.Select(pill => (pill.Step, pill.Mark, pill.IsCurrent)).ShouldBe([("architect", StageMark.Done, false), ("plan_ok", StageMark.NeedsYou, true)]);

        long request = long.Parse(_fixture.Column("SELECT seq FROM event WHERE kind = 'request'").Single(), System.Globalization.CultureInfo.InvariantCulture);
        (await _fixture.Engine.Threads.AnswerGateAsync(thread, request, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);

        StagesView done = await NextAsync(views, view => view.Finished);
        done.Sections.SelectMany(section => section.Rows).Select(row => (row.Name, row.RightLabel)).ShouldBe(
            [("architect", (string?)"handed off"), ("plan_ok", "accept"), ("Done", "ready to commit")]);
    }

    [Fact]
    public async Task An_open_row_follows_its_step_live_from_running_to_its_result()
    {
        // AC-6 (review of stream A, Major 3): the opened row's detail comes again as its own events are written; waited for by
        // what it shows, never by time.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: One step
            steps:
              - agent: architect
            """);
        await _fixture.StartAsync();
        TurnGate started = new();
        TurnGate release = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(started)
            .Emit(new MessageStarted()).Emit(new TextDelta("Looking.")).Emit(new MessageCompleted("Looking."))
            .Wait(release)
            .Emit(new OutputReturned("""{"plan":"Four steps."}""")).Emit(new TurnCompleted()));
        ThreadId thread = await StartAsync();
        await started.Reached.WaitAsync(Patience.Limit, Token);
        await using IAsyncEnumerator<StagesView> views = Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        string key = (await NextAsync(views, view => view.CurrentKey is not null)).CurrentKey!;

        // Opened before the step wrote anything of its own: the message comes only through the row's own events.
        await using IAsyncEnumerator<StageDetail?> details = Stages.ObserveStageDetailAsync(thread, key, Token).GetAsyncEnumerator(Token);
        StageDetail opened = (await NextDetailAsync(details, detail => detail is not null))!;
        started.Release();
        StageDetail running = (await NextDetailAsync(details, detail => detail is { Conversation.Count: > 0 }))!;
        release.Release();
        StageDetail done = (await NextDetailAsync(details, detail => detail?.Row.Mark == StageMark.Done))!;

        (opened.Row.Mark, opened.Conversation.Count).ShouldBe((StageMark.Working, 0));
        (running.Row.Mark, running.Result).ShouldBe((StageMark.Working, (ReturnedItem?)null));
        running.Conversation.OfType<AgentMessageItem>().ShouldNotBeEmpty();
        done.Result!.Fields.Single().Lines.ShouldBe(["Four steps."]);
    }

    [Fact]
    public async Task An_open_row_of_a_thread_without_a_workflow_is_null_once()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();

        List<StageDetail?> details = [];
        await foreach (StageDetail? detail in Stages.ObserveStageDetailAsync(thread, "anything", Token))
        {
            details.Add(detail);
        }

        details.ShouldBe([null]);
    }

    [Fact]
    public async Task A_failed_step_retried_shows_working_again()
    {
        // Review of stream A, Major 2, at the engine: the retry goes on in the same row, which is working, not failed.
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: One step
            steps:
              - agent: architect
            """);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.ProviderError));
        ThreadId thread = await StartAsync();
        await using (ThreadView failed = _fixture.Observe(thread))
        {
            await failed.WaitForStateAsync(ThreadState.Failed);
        }

        TurnGate release = new();
        _fixture.Provider.Enqueue(Held(release));
        await using IAsyncEnumerator<StagesView> views = Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await NextAsync(views, view => view.Sections.SingleOrDefault()?.Rows.Single().Mark == StageMark.Failed)).ShouldNotBeNull();
        (await _fixture.Engine.Threads.RetryAsync(thread, note: null, Token)).ShouldBe(SendBlock.None);

        StagesView working = await NextAsync(views, view => view.Sections.Single().Rows.Single().Mark == StageMark.Working);
        release.Release();

        working.Sections.Single().Rows.Single().RightLabel.ShouldBe("working");
    }

    [Fact]
    public async Task A_one_agent_thread_has_no_stages()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();

        (await FirstAsync(thread)).ShouldBe(StagesView.None);
        (await Stages.ReadStageDetailAsync(thread, "anything", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task Nothing_a_step_returned_or_was_given_is_logged_when_stages_are_read()
    {
        // AC-12.
        ThreadId thread = await RunReviewLoopAsync();
        foreach (StageRow row in (await FirstAsync(thread)).Sections.SelectMany(section => section.Rows))
        {
            await Stages.ReadStageDetailAsync(thread, row.Key, Token);
        }

        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "Givencanary").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, Task).ShouldBeEmpty();
    }

    /// <summary>Each row as "section|name|number|mark|label".</summary>
    private static List<string> Rows(StagesView view) =>
        [.. view.Sections.SelectMany(section => section.Rows.Select(row => $"{section.Title}|{row.Name}|{row.Number}|{row.Mark}|{row.RightLabel}"))];

    private async Task<ThreadId> RunReviewLoopAsync()
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), BuildWithReview);
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Changes));
        _fixture.Provider.Enqueue(FakeTurn.Returning(BuiltAgain));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Approved));
        ThreadId thread = await StartAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return thread;
    }

    private async Task<ThreadId> StartAsync()
    {
        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    private async Task<StagesView> FirstAsync(ThreadId thread)
    {
        await using IAsyncEnumerator<StagesView> views = Stages.ObserveStagesAsync(thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        return views.Current;
    }

    /// <summary>A turn that starts, waits at <paramref name="gate"/>, then returns a plan.</summary>
    private static FakeTurn Held(TurnGate gate) =>
        new FakeTurn().Session().Wait(gate).Emit(new MessageStarted()).Emit(new TextDelta("Done.")).Emit(new MessageCompleted("Done."))
            .Emit(new OutputReturned("""{"plan":"Four steps."}""")).Emit(new TurnCompleted());

    /// <summary>The first detail that shows <paramref name="met"/>: each follows an event written.</summary>
    private static async Task<StageDetail?> NextDetailAsync(IAsyncEnumerator<StageDetail?> details, Func<StageDetail?, bool> met)
    {
        while (await details.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token))
        {
            if (met(details.Current))
            {
                return details.Current;
            }
        }

        throw new InvalidOperationException("The details ended first.");
    }

    /// <summary>The first view that shows <paramref name="met"/>: each view follows an event written, so this waits on what the thread did.</summary>
    private static async Task<StagesView> NextAsync(IAsyncEnumerator<StagesView> views, Func<StagesView, bool> met)
    {
        while (await views.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token))
        {
            if (met(views.Current))
            {
                return views.Current;
            }
        }

        throw new InvalidOperationException("The view ended before it showed what was waited for.");
    }
}
