using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0018, section 5 and AC-9 (ADR 0061, points 6 and 7): Feature cycle runs from the task to its report against a real
/// SQLite file, the fake provider and the stand-in sandbox, with its gates answered as a user would. Since ADR 0071 it is the
/// tests' own (<see cref="FeatureCycleFixture"/>), in the home folder as the owner keeps theirs, with Saffron's shipped
/// developer and reviewer.
/// </summary>
public sealed class FeatureCycleRunTests : IAsyncDisposable
{
    private const string Task = "Add a dark theme";
    private const string FeatureDoc = "docs/features/0001-dark-theme.md";
    private const string Proposal = "docs/proposals/0001-dark-theme.md";

    private const string Intake = """{"summary":"A dark theme.","acceptance_criteria":["AC-1 It is dark."],"feature_doc":["docs/features/0001-dark-theme.md"],"trivial":false,"privacy_pia":false,"questions":[]}""";
    private const string IntakeWithPia = """{"summary":"A dark theme.","acceptance_criteria":["AC-1 It is dark."],"feature_doc":["docs/features/0001-dark-theme.md"],"trivial":false,"privacy_pia":true,"questions":[]}""";
    private const string TrivialIntake = """{"summary":"A dark theme.","acceptance_criteria":["AC-1 It is dark."],"feature_doc":["docs/features/0001-dark-theme.md"],"trivial":true,"privacy_pia":false,"questions":[]}""";
    private const string BuiltTouchingSecurity = """{"summary":"Made it.","files_changed":["a.txt"],"tests":"passed","touches_security":true,"pr_draft":[]}""";
    private const string ChangesRequired = """{"verdict":"requires_changes","summary":"Fix the token.","findings":[{"severity":"high","where":"a.txt","finding":"A secret."}],"exceptions":[]}""";
    private const string Architected = """{"summary":"Tokens per theme.","needs_proposal":true,"proposal":["docs/proposals/0001-dark-theme.md"],"has_ui":true,"privacy_pia":"not_needed"}""";
    private const string Built = """{"summary":"Made it.","files_changed":["a.txt"],"tests":"passed","touches_security":false,"pr_draft":[]}""";
    private const string Blocked = """{"verdict":"block","summary":"Not yet.","findings":[{"severity":"major","where":"a.txt","finding":"Wrong."}]}""";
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
        FeatureCycleFixture.CopyInto(Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Feature_cycle_runs_from_intake_to_its_report_with_its_security_review()
    {
        // AC-9: intake, accept, architect, accept, developer, check (exit 0), reviewer pass, infosec, decision-log, report.
        // The owner, 2026-12-14: the security review always runs ("Always").
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(["baseline", "intake", "brief_ok", "architect", "proposal_ok", "developer", "check", "reviewer", "infosec", "decisions", "final_review", "report"]);
    }

    [Fact]
    public async Task Infosec_runs_every_round_when_nothing_flags_security()
    {
        // The owner, 2026-12-14 ("Always"): no step's claim passes the security review over, and its requires_changes keeps the loop going.
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, ChangesRequired, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        (StepsStarted().Count(step => step == "infosec"), _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'skipped'").Count)
            .ShouldBe((2, 0));
    }

    [Fact]
    public async Task The_reports_first_line_says_infosecs_changes_were_accepted_at_the_round_limit()
    {
        // Infosec's final review of 4c, M-1: accepting at the round limit is named, never hidden behind "ready to commit".
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, ChangesRequired, Built, Passed, ChangesRequired, Built, Passed, ChangesRequired, Logged, Passed);

        await RunToDoneAsync(acceptAtRoundLimit: true);

        (await ReportFirstLineAsync()).ShouldBe("Security review: requires changes, accepted at the round limit");
    }

    [Fact]
    public async Task Feature_cycle_writes_its_report_into_saffrons_store_and_nothing_into_the_project()
    {
        // ADR 0063, point 10.
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        string report = Path.Combine(_fixture.Paths.ReportDirectory(_fixture.Column("SELECT thread_id FROM event WHERE kind = 'report_written'").Single()), _fixture.Column("SELECT json_extract(payload_json, '$.path') FROM event WHERE kind = 'report_written'").Single());
        string thread = _fixture.Column("SELECT id FROM thread").Single();
        Path.GetDirectoryName(report).ShouldBe(_fixture.Paths.ReportDirectory(thread));
        File.Exists(report).ShouldBeTrue(report);
        Directory.Exists(Path.Combine(_project, AppIdentity.ProjectFolderName, "reports")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_review_accepted_at_its_limit_goes_on_to_infosec_once_and_its_approval_has_no_suffix()
    {
        // Review of 3206997, Major 1: the user's Accept at the review loop's limit is not overruled by the outer loop.
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Blocked, Built, Blocked, Built, Blocked, Built, Blocked, Approved, Logged, Passed);

        await RunToDoneAsync(acceptAtRoundLimit: true);

        (StepsStarted().Count(step => step == "developer"), StepsStarted().Count(step => step == "infosec"), await ReportFirstLineAsync())
            .ShouldBe((4, 1, "Security review: approved"));
    }

    [Fact]
    public async Task The_reports_first_line_names_the_security_reviews_last_verdict()
    {
        // Infosec's final review of 4c, M-1.
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        (await ReportFirstLineAsync()).ShouldBe("Security review: approved");
    }

    [Fact]
    public async Task Infosec_is_given_the_files_the_developer_changed_and_the_proposal()
    {
        // Infosec's final review of 4c, M-2.
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        string given = _fixture.Provider.Requests[4].AfterPreamble();
        given.ShouldSatisfyAllConditions(
            () => given.ShouldContain("### files_changed\n```json\n[\n  \"a.txt\"\n]"),
            () => given.ShouldContain($"### proposal\n```json\n[\n  \"{Proposal}\"\n]"));
    }

    [Fact]
    public async Task The_developer_is_given_the_accepted_feature_document_and_proposal()
    {
        await StartInProjectAsync();
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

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
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        _fixture.Provider.Requests[5].AfterPreamble().ShouldContain("### review\n```\nReviewed: fine.");
    }

    [Fact]
    public async Task Infosec_runs_when_the_intake_says_the_privacy_screening_has_a_yes()
    {
        await StartInProjectAsync();
        Enqueue(IntakeWithPia, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(["baseline", "intake", "brief_ok", "architect", "proposal_ok", "developer", "check", "reviewer", "infosec", "decisions", "final_review", "report"]);
    }

    [Fact]
    public async Task Infosec_runs_again_after_it_asked_for_changes_even_when_the_next_build_says_it_touches_no_security()
    {
        // Review of stream B, Major 1: a later step's own claim cannot end the loop before infosec approves.
        await StartInProjectAsync();
        Enqueue(Intake, Architected, BuiltTouchingSecurity, Passed, ChangesRequired, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(
        [
            "baseline", "intake", "brief_ok", "architect", "proposal_ok",
            "developer", "check", "reviewer", "infosec",
            "developer", "check", "reviewer", "infosec",
            "decisions", "final_review", "report",
        ]);
    }

    [Theory]
    [InlineData("new")]
    [InlineData("updated")]
    public async Task Infosec_runs_when_the_architect_wrote_or_updated_a_privacy_assessment(string assessment)
    {
        // Review of stream B, Minor 2.
        await StartInProjectAsync();
        Enqueue(Intake, Architected.Replace("\"privacy_pia\":\"not_needed\"", $"\"privacy_pia\":\"{assessment}\"", StringComparison.Ordinal), Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(["baseline", "intake", "brief_ok", "architect", "proposal_ok", "developer", "check", "reviewer", "infosec", "decisions", "final_review", "report"]);
    }

    [Fact]
    public async Task A_trivial_change_passes_over_the_architect_and_its_sign_off()
    {
        // Review of stream B, Minor 4.
        await StartInProjectAsync();
        Enqueue(TrivialIntake, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(["baseline", "intake", "brief_ok", "developer", "check", "reviewer", "infosec", "decisions", "final_review", "report"]);
    }

    [Fact]
    public async Task On_a_trivial_change_the_developer_reviewer_and_decision_log_are_given_no_proposal()
    {
        await StartInProjectAsync();
        Enqueue(TrivialIntake, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        _fixture.Provider.Requests.Select(request => request.AfterPreamble().Contains("### proposal\n```\n(none)\n```", StringComparison.Ordinal))
            .ShouldBe([false, true, true, true, true, true]);
    }

    [Fact]
    public async Task Feature_cycle_runs_to_done_with_no_commands_file_its_check_skipped_and_its_reviews_told_no_tests_ran()
    {
        // ADR 0064, points 1 and 2: the reviews alone decide, and the reviewer, infosec and the closing review are told no tests ran.
        await StartInProjectAsync(commands: false);
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        StepsStarted().ShouldBe(["intake", "brief_ok", "architect", "proposal_ok", "developer", "reviewer", "infosec", "decisions", "final_review", "report"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'skipped'").ShouldBe(["check"]);
        _fixture.Provider.Requests[3].AfterPreamble().ShouldContain("### check_note\n```\nWhen check is (none), the project has no check command and no tests ran");
        _fixture.Provider.Requests[4].AfterPreamble().ShouldContain("### check_note\n```\nWhen check is (none), the project has no check command and no tests ran");
        _fixture.Provider.Requests[6].AfterPreamble().ShouldContain("### check_note\n```\nWhen check is (none), the project has no check command and no tests ran");
    }

    [Fact]
    public async Task With_no_check_command_the_reports_first_line_says_no_tests_ran()
    {
        // Infosec of 697f054, L-1: the headline, the report's first line and Done's note, says so.
        await StartInProjectAsync(commands: false);
        Enqueue(Intake, Architected, Built, Passed, Approved, Logged, Passed);

        await RunToDoneAsync();

        (await ReportFirstLineAsync()).ShouldBe("Security review: approved, no tests ran");
    }

    private async Task StartInProjectAsync(bool commands = true)
    {
        await _fixture.StartAsync();
        _project = Path.Combine(_fixture.Root, "projects", "plain");
        Directory.CreateDirectory(_project);
        _projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_project, Token)).ProjectId;
        if (commands)
        {
            WorkflowFiles.Write(Path.Combine(_project, AppIdentity.ProjectFolderName, "commands.yml"), "check: exit 0\n");
        }
        else
        {
            // Feature 0034, AC-8: command-finder has looked and found none; these tests are about running with no check.
            await _fixture.MarkCommandFinderRanAsync(_projectId);
        }
    }

    private void Enqueue(params string[] returned)
    {
        foreach (string json in returned)
        {
            _fixture.Provider.Enqueue(FakeTurn.Returning(json));
        }
    }

    /// <summary>
    /// Starts Feature cycle and runs it to Done: each gate is accepted and each run of the check allowed once, as each
    /// card appears (a definite signal: the card's request is newer than the last one answered).
    /// </summary>
    private async Task RunToDoneAsync(bool acceptAtRoundLimit = false)
    {
        StartThreadResult started = await Threads.StartAsync(new ProjectSource(_projectId), Task, new Placement(WorkspaceKind.Checkout, null), "workflow:feature-cycle", AgentOrigin.EveryProject, Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        long answered = 0;
        while (true)
        {
            await view.WaitForAsync(
                seen => seen.Header?.State == ThreadState.Done
                    || seen.Gate?.RequestSeq > answered
                    || seen.Approval?.RequestSeq > answered
                    || (acceptAtRoundLimit && seen.Rounds?.RequestSeq > answered),
                refuted: EndedOtherwise);
            if (view.Gate is { } gate && gate.RequestSeq > answered)
            {
                answered = gate.RequestSeq;
                (await Threads.AnswerGateAsync(thread, gate.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
            }
            else if (view.Approval is { } approval && approval.RequestSeq > answered)
            {
                answered = approval.RequestSeq;
                approval.Source.ShouldNotBeNull().ProjectCommand.ShouldBe("check");
                (await Threads.AnswerAsync(thread, approval.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            }
            else if (acceptAtRoundLimit && view.Rounds is { } rounds && rounds.RequestSeq > answered)
            {
                answered = rounds.RequestSeq;
                (await Threads.AnswerRoundsAsync(thread, rounds.RequestSeq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
            }
            else
            {
                return;
            }
        }
    }

    /// <summary>
    /// A new Feature cycle thread is never Failed or Stopped until it has run, so resting in either means it cannot reach
    /// Done: the wait fails at once with why. A gate or an approval is NeedsYou, which refutes nothing.
    /// </summary>
    private static string? EndedOtherwise(ThreadView view) =>
        view.Header?.State is ThreadState.Failed or ThreadState.Stopped
            ? $"Waiting for Done: the thread came to rest as {view.Header.State} instead."
            : null;

    private async Task<string> ReportFirstLineAsync()
    {
        string report = Path.Combine(_fixture.Paths.ReportDirectory(_fixture.Column("SELECT thread_id FROM event WHERE kind = 'report_written'").Single()), _fixture.Column("SELECT json_extract(payload_json, '$.path') FROM event WHERE kind = 'report_written'").Single());
        return (await File.ReadAllLinesAsync(report, Token))[0];
    }

    /// <summary>Each step begun, in order; with a check command, Saffron's check before the change first (feature 0023, AC-8).</summary>
    private IReadOnlyList<string> StepsStarted() =>
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq");
}
