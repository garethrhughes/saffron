using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0016, section 8 (AC-9, AC-12): a <c>report</c> step writes every step execution so far into the working folder,
/// returns <c>{ path }</c> and writes <c>report_written</c> with the path; a write the folder policy refuses fails the step,
/// retryably. Against a real SQLite file and the fake provider.
/// </summary>
public sealed class ReportStepTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";
    private const string Built = """{"summary":"Reportcanary made it."}""";

    private readonly EngineFixture _fixture;

    public ReportStepTests()
    {
        _fixture = new EngineFixture();
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Reported
            steps:
              - agent: developer
              - if: developer.summary == "nope"
                steps:
                  - agent: reviewer
              - report:
                  save_to: reports
            """);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    private string Today => DateOnly.FromDateTime(_fixture.Time.GetLocalNow().DateTime).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_report_lists_each_execution_and_returns_its_path_and_report_written_carries_it()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await RunAsync(ThreadState.Done);

        string name = $"{Today}-{thread.Value[^8..]}.md";
        string path = Path.Combine(_fixture.Paths.ScratchDirectory(thread.Value), "reports", name);
        File.ReadAllText(path).ShouldBe($"""
            # Reported

            {Today}

            ## 1. developer

            agent developer, completed

            ### summary
            ```
            Reportcanary made it.
            ```

            ## 2. reviewer

            agent reviewer, skipped

            """.ReplaceLineEndings("\n"));
        Output("report").ShouldBe($$"""{"path":"reports/{{name}}"}""");
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'report_written'").ShouldBe([$$"""{"path":"reports/{{name}}"}"""]);
        _fixture.Column("SELECT step_execution_id = (SELECT step_execution_id FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'report') FROM event WHERE kind = 'report_written'")
            .ShouldBe(["1"]);
    }

    [Fact]
    public async Task A_name_already_taken_gets_two()
    {
        await _fixture.StartAsync();
        string? taken = null;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host((_, _) =>
        {
            string folder = _fixture.Provider.Requests[^1].WorkingDirectory;
            taken = Path.Combine(folder, "reports", $"{Today}-{Path.GetFileName(folder)[^8..]}.md");
            Directory.CreateDirectory(Path.GetDirectoryName(taken)!);
            File.WriteAllText(taken, "mine");
            return System.Threading.Tasks.Task.CompletedTask;
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        ThreadId thread = await RunAsync(ThreadState.Done);

        File.ReadAllText(taken!).ShouldBe("mine");
        Output("report").ShouldBe($$"""{"path":"reports/{{Today}}-{{thread.Value[^8..]}}-2.md"}""");
    }

    [Fact]
    public async Task A_report_the_folder_policy_refuses_fails_report_refused_retryably()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host((_, _) =>
        {
            // A file where the report's folder goes.
            File.WriteAllText(Path.Combine(_fixture.Provider.Requests[^1].WorkingDirectory, "reports"), "in the way");
            return System.Threading.Tasks.Task.CompletedTask;
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        ThreadId thread = await RunAsync(ThreadState.Failed);

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Failure is not null);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.ReportRefused, true));
        _fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe(["report_refused"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'report_written'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task Nothing_of_the_reports_content_or_path_is_logged()
    {
        // AC-12.
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await RunAsync(ThreadState.Done);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "Reportcanary").ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, thread.Value[^8..] + ".md").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1121");
    }

    [Fact]
    public void The_event_log_row_of_a_report_written_shows_no_path()
    {
        StoredEvent written = new("t", 9, "s", EventKinds.ReportWritten, DateTimeOffset.UnixEpoch, """{"path":"reports/x.md"}""", null, null);

        EventProjection.ToRow(written).Fields.ShouldBeEmpty();
    }

    private async Task<ThreadId> RunAsync(ThreadState state)
    {
        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(state);
        return thread;
    }

    private string Output(string step) =>
        _fixture.Column($"SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = '{step}' ORDER BY seq DESC LIMIT 1").Single();
}
