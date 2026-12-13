using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0018, section 5 and AC-9 (ADR 0061, points 6 and 7): the shipped Feature cycle runs from the task to its report
/// against a real SQLite file, the fake provider and the stand-in sandbox, with its gates answered as a user would.
/// </summary>
public sealed class FeatureCycleRunTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";
    private const string FeatureDoc = "docs/features/0001-dark-theme.md";
    private const string Proposal = "docs/proposals/0001-dark-theme.md";

    private const string Intake = """{"summary":"A dark theme.","acceptance_criteria":["AC-1 It is dark."],"feature_doc":["docs/features/0001-dark-theme.md"],"trivial":false,"privacy_pia":false,"questions":[]}""";
    private const string IntakeWithPia = """{"summary":"A dark theme.","acceptance_criteria":["AC-1 It is dark."],"feature_doc":["docs/features/0001-dark-theme.md"],"trivial":false,"privacy_pia":true,"questions":[]}""";
    private const string Architected = """{"summary":"Tokens per theme.","needs_proposal":true,"proposal":["docs/proposals/0001-dark-theme.md"],"has_ui":true,"privacy_pia":"not_needed"}""";
    private const string Built = """{"summary":"Made it.","files_changed":["a.txt"],"tests":"passed","touches_security":false,"pr_draft":[]}""";
    private const string Passed = """{"verdict":"pass","summary":"Reviewed: fine.","findings":[]}""";
    private const string Approved = """{"verdict":"approved","summary":"Nothing to fix.","findings":[],"exceptions":[]}""";
    private const string Logged = """{"summary":"One decision.","adrs":["docs/decisions/0001-dark-theme.md"]}""";

    private readonly EngineFixture _fixture = new();
    private string _projectId = string.Empty;
    private string _project = string.Empty;

    public FeatureCycleRunTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.SaffronRoot = Path.Combine(AppContext.BaseDirectory, "defaults");
        Directory.CreateDirectory(Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Feature_cycle_runs_from_intake_to_its_report_with_infosec_skipped()
    {
        // AC-9: intake, accept, architect, accept, developer, check (exit 0), reviewer pass, infosec skipped, decision-log, report.
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Logged);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(["intake", "brief_ok", "architect", "proposal_ok", "developer", "check", "reviewer", "decisions", "report"]);
    }

    [Fact]
    public async Task Infosec_is_passed_over_when_neither_the_change_nor_the_intake_asks_for_it()
    {
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Logged);

        await RunToDoneAsync();

        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'skipped'").ShouldBe(["infosec"]);
    }

    [Fact]
    public async Task Feature_cycle_writes_its_report_into_the_projects_reports_folder()
    {
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Logged);

        await RunToDoneAsync();

        string report = _fixture.Column("SELECT json_extract(payload_json, '$.path') FROM event WHERE kind = 'report_written'").Single();
        report.ShouldStartWith(".saffron/reports/");
        File.Exists(Path.Combine(_project, report)).ShouldBeTrue(report);
    }

    [Fact]
    public async Task The_developer_is_given_the_accepted_feature_document_and_proposal()
    {
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Logged);

        await RunToDoneAsync();

        string given = _fixture.Provider.Requests[2].AfterPreamble();
        given.ShouldSatisfyAllConditions(
            () => given.ShouldContain($"### feature_doc\n```json\n[\n  \"{FeatureDoc}\"\n]"),
            () => given.ShouldContain($"### proposal\n```json\n[\n  \"{Proposal}\"\n]"));
    }

    [Fact]
    public async Task The_decision_log_is_given_the_reviewers_summary()
    {
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Logged);

        await RunToDoneAsync();

        _fixture.Provider.Requests[4].AfterPreamble().ShouldContain("### review\n```\nReviewed: fine.");
    }

    [Fact]
    public async Task Infosec_runs_when_the_intake_says_the_privacy_screening_has_a_yes()
    {
        await StartInProjectAsync();
        Enqueue(IntakeWithPia, Architected, Built, Passed, Approved, Logged);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(["intake", "brief_ok", "architect", "proposal_ok", "developer", "check", "reviewer", "infosec", "decisions", "report"]);
    }

    private async Task StartInProjectAsync()
    {
        await _fixture.StartAsync();
        _project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(_project);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_project, Token)).ProjectId;
        WorkflowFiles.Write(Path.Combine(_project, AppIdentity.ProjectFolderName, "commands.yml"), "check: exit 0\n");
    }

    private void Enqueue(params string[] returned)
    {
        foreach (string json in returned)
        {
            _fixture.Provider.Enqueue(FakeTurn.Returning(json));
        }
    }

    /// <summary>Starts Feature cycle, accepts each gate and allows the check once, and waits for the thread to be done.</summary>
    private async Task RunToDoneAsync()
    {
        StartThreadResult started = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:feature-cycle", AgentOrigin.Saffron, Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        foreach (string gate in new[] { "brief_ok", "proposal_ok" })
        {
            await view.WaitForAsync(seen => seen.Gate?.Step == gate);
            (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        }

        await view.WaitForAsync(seen => seen.Approval is not null);
        view.Approval!.Source.ShouldNotBeNull().ProjectCommand.ShouldBe("check");
        (await Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    private IReadOnlyList<string> StepsStarted() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");
}
