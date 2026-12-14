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
/// Feature 0016, section 8 (AC-9, AC-12), as ADR 0063 point 10 amends it: a <c>report</c> step writes every step execution so
/// far into Saffron's own store, <c>&lt;data&gt;/reports/&lt;thread&gt;/</c>, never the working folder; returns <c>{ path }</c>
/// and writes <c>report_written</c> with the path; a write the store refuses fails the step, retryably. Against a real SQLite
/// file and the fake provider.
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
                  from: all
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
        string path = Path.Combine(_fixture.Paths.ReportDirectory(thread.Value), name);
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
        // Infosec re-review of stream A, L-3: agents and the provider are given the report's name, never the data folder's path.
        Output("report").ShouldBe($$"""{"path":"{{name}}"}""");
        _fixture.Column("SELECT payload_json FROM event WHERE kind = 'report_written'").ShouldBe([$$"""{"path":"{{name}}"}"""]);
        _fixture.Column("SELECT step_execution_id = (SELECT step_execution_id FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'report') FROM event WHERE kind = 'report_written'")
            .ShouldBe(["1"]);
    }

    [Fact]
    public async Task Nothing_is_written_into_the_working_folder()
    {
        // ADR 0063, point 10: a report written after the review would change the tree the review covered.
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await RunAsync(ThreadState.Done);

        Directory.EnumerateFileSystemEntries(_fixture.Paths.ScratchDirectory(thread.Value), "*.md", SearchOption.AllDirectories).ShouldBeEmpty();
        Directory.Exists(Path.Combine(_fixture.Paths.ScratchDirectory(thread.Value), AppIdentity.ProjectFolderName)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_report_goes_with_its_thread()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = await RunAsync(ThreadState.Done);
        Directory.Exists(_fixture.Paths.ReportDirectory(thread.Value)).ShouldBeTrue();

        await Threads.DeleteAsync(thread, Token);

        Directory.Exists(_fixture.Paths.ReportDirectory(thread.Value)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_name_already_taken_gets_two()
    {
        await _fixture.StartAsync();
        string? taken = null;
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host((_, _) =>
        {
            string id = Path.GetFileName(_fixture.Provider.Requests[^1].WorkingDirectory);
            taken = Path.Combine(_fixture.Paths.ReportDirectory(id), $"{Today}-{id[^8..]}.md");
            Directory.CreateDirectory(Path.GetDirectoryName(taken)!);
            File.WriteAllText(taken, "mine");
            return System.Threading.Tasks.Task.CompletedTask;
        }).Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        ThreadId thread = await RunAsync(ThreadState.Done);

        File.ReadAllText(taken!).ShouldBe("mine");
        string name = $"{Today}-{thread.Value[^8..]}-2.md";
        Output("report").ShouldBe($$"""{"path":"{{name}}"}""");
        File.Exists(Path.Combine(_fixture.Paths.ReportDirectory(thread.Value), name)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_report_the_folder_policy_refuses_fails_report_refused_retryably()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Host((_, _) =>
        {
            // A file where the thread's report folder goes.
            Directory.CreateDirectory(_fixture.Paths.ReportRoot);
            File.WriteAllText(_fixture.Paths.ReportDirectory(Path.GetFileName(_fixture.Provider.Requests[^1].WorkingDirectory)), "in the way");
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
