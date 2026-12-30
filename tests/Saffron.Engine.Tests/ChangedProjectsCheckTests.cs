using System.Text.Json;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0051, AC-14, AC-15 and what AC-20 says of what a thread changed: a loop's round checks the projects the thread changed and those that failed, and all of them once before the
/// loop ends. What changed is read from Saffron's snapshots; the store is a real SQLite file and the sandbox a stand-in that runs each line as a plain child process.
/// </summary>
public sealed class ChangedProjectsCheckTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private const string Loop = """
        steps:
          - loop:
              until: tests.new_exit_code == 0
              max_rounds: 3
              steps:
                - agent: developer
                - id: tests
                  run: project.commands.check
                  baseline: baseline
          - agent: developer
            id: last

        """;

    private const string Reviewed = """
        steps:
          - loop:
              until: tests.exit_code == 0
              max_rounds: 1
              steps:
                - agent: developer
                - id: tests
                  run: project.commands.check
                - agent: developer
                  id: review
          - agent: developer
            id: last

        """;

    private readonly CheckerWorld _world = new();
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<ProjectPart> _parts = [];
    private readonly List<ProjectCommandLine> _lines = [];
    private readonly List<string> _leftOut = [];
    private (string From, string To)? _handOffRefused;
    private InterceptingStore? _store;
    private ThreadId _thread;
    private long _lastCard;

    public ChangedProjectsCheckTests()
    {
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");
        Fixture.WrapStore = store => _store = new InterceptingStore(store);
        Fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Directory.CreateDirectory(Project);
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        Flow(Loop);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => Fixture.Engine.Threads;

    private string Project => Path.Combine(Fixture.Root, "projects", "plain");

    /// <summary>Beside the project, so that a check that notes its turn changes none of its files.</summary>
    private string OrderFile => Path.Combine(Fixture.Root, "order");

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // --- AC-14: which run in a round, and AC-15: all of them before the loop ends

    [Fact]
    public async Task A_round_checks_the_project_that_was_changed_and_the_others_run_once_before_the_thread_goes_on()
    {
        Parts("api", "infra", "web");

        await RunAsync(() => Write("web/page.js"));

        Order().ShouldBe(["api", "infra", "web", "web", "api", "infra"]);
        Summaries().ShouldBe(
        [
            "1 of 3 projects ran: web passed. Covered: web/. Not run this round: api/, infra/. Every project's check last ran before the change.",
            "2 of 3 projects ran: api passed, infra passed. Passed before, on the same files: web. Covered: api/, infra/, web/.",
        ]);
        Column("SELECT json_extract(payload_json, '$.output.new_exit_code') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests' ORDER BY seq").ShouldBe(["0", "0"]);

        // One question for the thread, and the loop's one round.
        Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["1"]);
        Rounds().ShouldBe(["1", "1"]);
        Fixture.Provider.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_project_that_failed_runs_again_in_every_round_until_it_passes()
    {
        Parts("api");
        Part("infra", Fails("mended"));
        Parts("web");

        await RunAsync(() => Write("web/page.js"), () => Write("infra/mended"));

        // Its failure before the change isn't read as one that was known, since its output names no test.
        Order().ShouldBe(["api", "infra", "web", "infra", "web", "infra", "web", "api"]);
        Summaries()[0].ShouldContain("Covered: web/. Ran for: infra/. Not run this round: api/.");
        Summaries()[^1].ShouldEndWith("Covered: api/, infra/, web/.");
    }

    [Fact]
    public async Task With_nothing_changed_all_of_them_run_and_none_runs_again()
    {
        Parts("api", "web");

        await RunAsync(() => { });

        Order().ShouldBe(["api", "web", "api", "web"]);
        Summaries().ShouldBe(["2 of 2 projects ran: api passed, web passed. Covered: api/, web/."]);
    }

    [Theory]
    [InlineData("package-lock.json", "1 changed file belongs to no project.")]
    [InlineData("examples/small/a.js", "Not covered: examples/, a folder Saffron skips, which this thread changed.", "Not covered: 1 folder Saffron skips, which this thread changed.")]
    [InlineData("web/.storybook/main.js", "Not covered: web/.storybook/, a folder Saffron skips, which this thread changed.", "Not covered: 1 folder Saffron skips, which this thread changed.")]
    public async Task A_changed_file_of_no_project_makes_all_of_them_run_and_is_said(string file, string said, string? toAgents = null)
    {
        Parts("api", "web");

        await RunAsync(() =>
        {
            Write("web/page.js");
            Write(file);
        });

        Order().ShouldBe(["api", "web", "api", "web"]);
        Summaries().Single().ShouldEndWith("Covered: api/, web/. " + (toAgents ?? said));
        (await RowsAsync())[^1].Covered!.NotLines.ShouldBe([said]);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("too large")]
    [InlineData("cut")]
    [InlineData("late")]
    [InlineData("left out at the start")]
    public async Task When_what_changed_can_not_be_told_all_of_them_run(string why)
    {
        Parts("api", "web");
        if (why == "late")
        {
            // The thread's first snapshot failed, so the first there is isn't the folder as it was.
            Fixture.Git.FailNextCapture(SnapshotCodes.GitFailed);
        }

        if (why == "left out at the start")
        {
            // Such a file can be deleted, or made small, with nothing left to show it.
            Fixture.Git.Skips = new SnapshotSkips(TooLarge: 1, Nested: 0, Other: 0);
        }

        await RunAsync(() =>
        {
            Fixture.Git.Skips = SnapshotSkips.None;
            Write("web/page.js");
            switch (why)
            {
                case "failed":
                    Fixture.Git.FailNextList(SnapshotCodes.GitFailed);
                    break;
                case "too large":
                    Fixture.Git.ListsTooLarge = true;
                    break;
                case "cut":
                    Enumerable.Range(0, 3000).ToList().ForEach(index => Write($"web/many/{index}.js"));
                    break;
                default:
                    break;
            }
        });

        Order().ShouldBe(["api", "web", "api", "web"]);
        Summaries().Single().ShouldBe("2 of 2 projects ran: api passed, web passed. Covered: api/, web/.");
    }

    /// <summary>A file too large for a snapshot, or a repository of its own: a change in it isn't seen, in a round or at the end.</summary>
    [Fact]
    public async Task While_a_snapshot_leaves_something_out_all_of_them_run_in_the_round_and_at_the_end()
    {
        Parts("api", "web");

        await RunAsync(() =>
        {
            Write("web/page.js");
            Fixture.Git.Skips = new SnapshotSkips(TooLarge: 1, Nested: 0, Other: 0);
        });

        Order().ShouldBe(["api", "web", "api", "web", "api", "web"]);
        Rounds().ShouldBe(["1", "1"]);
        Summaries().ShouldBe(
        [
            "2 of 2 projects ran: api passed, web passed. Covered: api/, web/.",
            "2 of 2 projects ran: api passed, web passed. Covered: api/, web/. Saffron couldn't tell whether files changed while the check ran.",
        ]);
    }

    /// <summary>Infosec of ce897a38, M-1: such as a submodule, at the thread's start alone, or all the while.</summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task While_the_folder_holds_what_no_snapshot_looks_into_all_of_them_run(bool atFirst, bool afterTheTurn, bool atTheEnd)
    {
        Parts("api", "web");
        Fixture.Git.HoldsUnseen = () => atFirst;

        await RunAsync(() =>
        {
            Write("web/page.js");
            Fixture.Git.HoldsUnseen = () => afterTheTurn;
        });

        Order().ShouldBe(atTheEnd ? ["api", "web", "api", "web", "api", "web"] : ["api", "web", "api", "web"]);
        Summaries()[0].ShouldBe("2 of 2 projects ran: api passed, web passed. Covered: api/, web/.");
    }

    /// <summary>The snapshot as the check begins has the tree of the one before, which was of the whole folder: this one isn't, and is kept all the same.</summary>
    [Fact]
    public async Task What_no_snapshot_looks_into_is_seen_though_the_files_are_as_the_snapshot_before_has_them()
    {
        Parts("api", "web");
        Flow(Loop.Replace("        - id: tests", "        - agent: developer\n          id: second\n        - id: tests", StringComparison.Ordinal));

        await RunAsync(() => Write("web/page.js"), () => Fixture.Git.HoldsUnseen = () => true);

        Order().ShouldBe(["api", "web", "api", "web", "api", "web"]);
    }

    [Fact]
    public async Task A_folder_that_was_deleted_is_a_change_of_its_project_which_is_then_lost()
    {
        Parts("api", "web");
        Write("web/page.js");
        Fixture.CommandDetector.IsThere = (folder, command) => Directory.Exists(Path.Combine(folder, command.Folder));
        Flow(Loop.Replace("max_rounds: 3", "max_rounds: 1", StringComparison.Ordinal));

        await using ThreadView view = await StartAsync(() => Directory.Delete(Path.Combine(Project, "web"), recursive: true));
        await view.WaitWhileAtWorkAsync(seen => seen.Rounds is not null);

        Order().ShouldBe(["api", "web"]);
        Summaries().Single().ShouldBe("0 of 2 projects ran. web is gone or can't be used, so it wasn't checked. Not run this round: api/. Every project's check last ran before the change.");
        Column("SELECT json_extract(payload_json, '$.output.new_exit_code') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests'").ShouldBe(["1"]);
    }

    [Fact]
    public async Task What_is_not_checked_and_was_changed_is_named_and_makes_no_other_run()
    {
        _parts.Add(new ProjectPart("", PartKinds.Dotnet));
        Parts("api", "web");

        await RunAsync(() =>
        {
            Write("web/page.js");
            Write("App.cs");
        });

        Order().ShouldBe(["api", "web", "web", "api"]);
        Summaries()[^1].ShouldEndWith("Covered: api/, web/. Not covered: the top folder (.NET), which has no check. Not covered: the top folder (.NET), which this thread changed.");
    }

    [Fact]
    public async Task Outside_a_loop_all_of_them_run()
    {
        Parts("api", "web");
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n  - agent: developer\n    id: last\n");

        await RunAsync(() => Write("web/page.js"));

        Order().ShouldBe(["api", "web", "api", "web"]);
    }

    // --- AC-15: the run before the loop ends

    [Fact]
    public async Task A_failure_in_the_run_before_the_end_starts_another_round_with_it()
    {
        Part("api", $"echo api >> '{OrderFile}'; ! grep -q broken ../web/page.js");
        Parts("infra", "web");
        Write("web/page.js");

        await RunAsync(() => Write("web/page.js", "broken"), () => Write("web/page.js", "whole"));

        // The second round has the one that failed; then only what hasn't passed on these files.
        Order().ShouldBe(["api", "infra", "web", "web", "api", "infra", "api", "web", "infra"]);
        Rounds().ShouldBe(["1", "1", "2", "2"]);
        Fixture.Provider.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task In_the_last_round_it_runs_too_and_its_failure_asks_as_when_the_rounds_ran_out()
    {
        Part("api", $"echo api >> '{OrderFile}'; ! grep -q broken ../web/page.js");
        Parts("web");
        Write("web/page.js");
        Flow(Loop.Replace("max_rounds: 3", "max_rounds: 1", StringComparison.Ordinal));

        await using ThreadView view = await StartAsync(() => Write("web/page.js", "broken"));
        await view.WaitWhileAtWorkAsync(seen => seen.Rounds is not null);

        Order().ShouldBe(["api", "web", "web", "api"]);
        Column("SELECT json_extract(payload_json, '$.result') || ':' || coalesce(json_extract(payload_json, '$.ended'), 'none') FROM event WHERE kind = 'condition' AND json_extract(payload_json, '$.kind') = 'until' ORDER BY seq").ShouldBe(["1:none", "0:rounds"]);

        // Accepted as it is: nothing more runs.
        (await Threads.AnswerRoundsAsync(_thread, view.Rounds!.RequestSeq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);
        Order().Length.ShouldBe(4);
    }

    /// <summary>AC-33, test 8: a pair not yet allowed is asked about, a no never ends the loop as passed, and a restart begins that run again and nothing before or after it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_asks_for_what_is_not_allowed_and_a_no_or_a_quit_leaves_it_to_be_run_again(bool quits)
    {
        Parts("api", "infra", "web");
        Flow(Reviewed);
        ThreadView view = await StartAsync(ApprovalAnswer.AllowOnce, () => Write("web/page.js"), () => { }, () => { });
        ApprovalCard round = await CardAsync(view);
        (round.Input, round.StartFolder).ShouldBe((_lines.Single(line => line.Folder == "web").Line, "web"));
        await AnswerAsync(round, ApprovalAnswer.AllowOnce);

        ApprovalCard all = await CardAsync(view);
        all.Lines.Select(line => line.Folder).ShouldBe(["api", "infra"]);
        Order().ShouldBe(["api", "infra", "web", "web"]);
        if (quits)
        {
            await view.DisposeAsync();
            await Fixture.RestartAsync();
            view = Fixture.Observe(_thread);
        }
        else
        {
            await AnswerAsync(all, ApprovalAnswer.Deny);
        }

        await view.WaitForStateAsync(ThreadState.Failed);
        Fixture.Provider.Requests.Count.ShouldBe(2);
        (await Threads.RetryAsync(_thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.DisposeAsync();
        view = Fixture.Observe(_thread);
        ApprovalCard again = await CardAsync(view);
        again.Lines.Select(line => line.Folder).ShouldBe(["api", "infra"]);
        await AnswerAsync(again, ApprovalAnswer.AlwaysAllow);
        await view.WaitForStateAsync(ThreadState.Done);
        await view.DisposeAsync();

        Order().ShouldBe(["api", "infra", "web", "web", "api", "infra"]);
        Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.outcome') = 'completed' ORDER BY seq").ShouldBe(["baseline", "developer", "tests", "review", "tests", "last"]);
        Fixture.Provider.Requests.Count.ShouldBe(3);
    }

    /// <summary>AC-33, test 8: one more run and no other, though it changes its files each time.</summary>
    [Fact]
    public async Task A_check_that_writes_in_the_project_runs_once_more_and_says_that_files_changed()
    {
        Part("api", $"echo api >> '{OrderFile}'; echo x >> made");
        Parts("web");

        await RunAsync(() => Write("web/page.js"));

        // Nor is it said in a round, where the run before the end is still to come.
        Summaries()[0].ShouldNotContain("Files changed");

        // api/'s own files changed with its first run, before the change, so it is among the changed ones.
        Order().ShouldBe(["api", "web", "api", "web", "api"]);
        Summaries()[^1].ShouldBe("1 of 2 projects ran: api passed. Passed before, on the same files: web. Covered: api/, web/. Files changed while the check ran.");
    }

    [Fact]
    public async Task A_step_after_the_check_that_changes_a_file_leaves_none_that_passed_on_these_files()
    {
        Parts("api", "web");
        Flow(Reviewed);

        await RunAsync(() => Write("web/page.js"), () => Write("web/page.js", "tidied"));

        Order().ShouldBe(["api", "web", "web", "api", "web"]);
        Summaries()[^1].ShouldBe("2 of 2 projects ran: api passed, web passed. Covered: api/, web/.");
    }

    [Fact]
    public async Task When_the_files_can_not_be_read_all_of_them_run()
    {
        Parts("api", "web");
        Flow(Reviewed);

        await RunAsync(() => Write("web/page.js"), () => Fixture.Git.FailNextCapture(SnapshotCodes.GitFailed, times: 3));

        Order().ShouldBe(["api", "web", "web", "api", "web"]);
    }

    /// <summary>The round's end couldn't be read and now the files can: all of them had passed on these. A check that runs nothing is no pass, so they run.</summary>
    [Fact]
    public async Task When_all_of_them_turn_out_to_have_passed_on_these_files_they_run_all_the_same()
    {
        Parts("api", "web");
        Flow(Reviewed);

        await RunAsync(() => { }, () => Fixture.Git.FailNextCapture(SnapshotCodes.GitFailed, times: 2));

        Order().ShouldBe(["api", "web", "api", "web", "api", "web"]);
        Summaries()[^1].ShouldBe("2 of 2 projects ran: api passed, web passed. Covered: api/, web/.");
    }

    [Fact]
    public async Task A_condition_that_does_not_read_the_check_still_gets_the_run_and_ends_as_its_author_wrote()
    {
        Part("api", $"echo api >> '{OrderFile}'; ! grep -q broken ../web/page.js");
        Parts("web");
        Write("web/page.js");
        Flow(Loop.Replace("tests.new_exit_code == 0", "developer.summary == \"Made it.\"", StringComparison.Ordinal));

        await RunAsync(() => Write("web/page.js", "broken"));

        Order().ShouldBe(["api", "web", "web", "api"]);
        Summaries()[^1].ShouldStartWith("1 of 2 projects ran: api failed (exited 1). Passed before, on the same files: web. ");
    }

    [Fact]
    public async Task In_a_branch_not_taken_it_does_not_run_and_that_is_said()
    {
        Parts("api", "web");
        Flow("""
            steps:
              - loop:
                  until: developer.summary == "Made it."
                  steps:
                    - agent: developer
                    - if: developer.summary == "Other."
                      steps:
                        - id: tests
                          run: project.commands.check
              - report: { from: all }

            """);

        await RunAsync(() => Write("web/page.js"));

        const string Said = "The loop ended in a round that passed this check over, so not every project was checked.";
        Order().ShouldBe(["api", "web"]);
        (await StagesAsync()).Sections.SelectMany(section => section.Rows).Single(row => row.Step == "tests").Note.ShouldBe(Said);
        Report().ShouldContain(Said);
    }

    [Fact]
    public async Task Stages_and_the_report_have_a_row_that_says_why_it_ran_again()
    {
        Parts("api", "web");
        Flow(Loop + "  - report: { from: all }\n");

        await RunAsync(() => Write("web/page.js"));

        const string Said = "Run again before the loop ended, for the projects that hadn't passed on these files.";
        StageRow[] rows = [.. (await StagesAsync()).Sections.SelectMany(section => section.Rows).Where(row => row.Step == "tests")];
        rows.Select(row => (row.Round, row.Mark, row.Note)).ShouldBe([(1, StageMark.Done, null), (1, StageMark.Done, Said)]);
        Report().Split(Said).Length.ShouldBe(2);
        Report().ShouldContain("Every project's check last ran before the change.");
    }

    [Fact]
    public async Task The_only_project_with_a_check_does_not_run_again_on_the_files_it_passed_on()
    {
        Parts("api");
        _parts.Add(new ProjectPart("web", PartKinds.Node));

        await RunAsync(() => Write("web/page.js"));

        Order().ShouldBe(["api", "api"]);
        Summaries().Single().ShouldBe("1 of 2 projects ran: api passed. Covered: api/. Not covered: web/ (Node), which has no check. Not covered: web/ (Node), which this thread changed.");
    }

    /// <summary>Review of ce897a38, Major: a repository of several projects, of which one has a check, or one is left in. What a step after it broke is found before the loop ends.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_only_check_of_several_projects_runs_again_when_a_step_after_it_changed_a_file(bool leftOut)
    {
        Part("api", $"echo api >> '{OrderFile}'; ! grep -q broken page.js");
        Write("api/page.js");
        if (leftOut)
        {
            Parts("web");
            _leftOut.Add("web");
        }
        else
        {
            _parts.Add(new ProjectPart("web", PartKinds.Node));
        }

        Flow(Reviewed);

        await using ThreadView view = await StartAsync(() => Write("api/page.js", "changed"), () => Write("api/page.js", "broken"));
        await view.WaitWhileAtWorkAsync(seen => seen.Rounds is not null);

        Order().ShouldBe(["api", "api", "api"]);
        Summaries()[^1].ShouldStartWith("1 of 2 projects ran: api failed (exited 1). ");
    }

    /// <summary>AC-15, "a repository of several": the one project there is, though not at the top, is as today (AC-18).</summary>
    [Fact]
    public async Task The_check_of_a_repository_of_one_project_never_runs_again()
    {
        Parts("api");
        Flow(Reviewed);

        await RunAsync(() => Write("api/page.js"), () => Write("api/page.js", "tidied"));

        Order().ShouldBe(["api", "api"]);
    }

    /// <summary>What had passed did so on other files than these, so an answer about the rest is not enough; and the answer isn't used for what it wasn't asked about.</summary>
    [Fact]
    public async Task Files_that_change_while_the_question_waits_make_all_of_them_be_asked_about()
    {
        Parts("api", "infra", "web");
        Flow(Reviewed);
        await using ThreadView view = await StartAsync(ApprovalAnswer.AllowOnce, () => Write("web/page.js"), () => { });
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        ApprovalCard rest = await CardAsync(view);
        Write("web/page.js", "by the user");
        await AnswerAsync(rest, ApprovalAnswer.AllowOnce);

        ApprovalCard all = await CardAsync(view);
        all.Lines.Select(line => line.Folder).ShouldBe(["api", "infra", "web"]);
        Order().ShouldBe(["api", "infra", "web", "web"]);
        await AnswerAsync(all, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["api", "infra", "web", "web", "api", "infra", "web"]);
        Summaries()[^1].ShouldBe("3 of 3 projects ran: api passed, infra passed, web passed. Covered: api/, infra/, web/.");
        ToolCallItem closed = (await RowsAsync())[^2];
        (closed.Status, closed.Run!.State).ShouldBe((ToolCallStatus.Failed, CommandState.NotStarted));
        closed.Tail.ShouldBe("Files changed before this could start, so every project's check runs.");
    }

    [Fact]
    public async Task Paused_as_it_runs_again_only_that_run_begins_again_and_its_row_is_one()
    {
        // The run before the loop's end holds until it is stopped; the one after a Retry doesn't.
        string held = Path.Combine(Fixture.Root, "held");
        Part("api", $"echo api >> '{OrderFile}'; if [ $(grep -c api '{OrderFile}') = 2 ]; then mkfifo '{held}'; cat '{held}'; fi");
        Parts("web");
        ThreadView view = await StartAsync(() => Write("web/page.js"));
        await view.WaitWhileAtWorkAsync(seen => seen.ToolCalls.Count == 3 && seen.ToolCalls[^1].Run is { State: CommandState.Running });

        await Threads.PauseAsync(_thread, Token);
        await view.WaitForStateAsync(ThreadState.Stopped);
        (await Threads.RetryAsync(_thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.DisposeAsync();
        await using (view = Fixture.Observe(_thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        Order().Count(line => line == "web").ShouldBe(2);
        Fixture.Provider.Requests.Count.ShouldBe(2);
        StageRow[] rows = [.. (await StagesAsync()).Sections.SelectMany(section => section.Rows).Where(row => row.Step == "tests")];
        rows.Select(row => (row.Mark, row.Note)).ShouldBe([(StageMark.Done, null), (StageMark.Done, StagesFold.CheckAgainNote)]);
    }

    // --- Review of ce897a38: the files a pass was made on, and what is put back when the store refuses a write

    /// <summary>The inner loop's end read the files as they were. The user changes one before the answer, and the outer loop's own check passed on none like it.</summary>
    [Fact]
    public async Task A_file_the_user_changed_before_accepting_an_inner_loop_makes_the_outer_loops_check_run_again()
    {
        Parts("api", "web");
        Flow("""
            steps:
              - loop:
                  until: tests.exit_code == 0
                  max_rounds: 1
                  steps:
                    - agent: developer
                    - id: tests
                      run: project.commands.check
                    - loop:
                        until: fix.summary == "Never."
                        max_rounds: 1
                        steps:
                          - agent: developer
                            id: fix
              - agent: developer
                id: last

            """);
        await using ThreadView view = await StartAsync(() => { }, () => { });
        await view.WaitWhileAtWorkAsync(seen => seen.Rounds is not null);
        Order().ShouldBe(["api", "web", "api", "web"]);

        Write("web/page.js", "by the user");
        (await Threads.AnswerRoundsAsync(_thread, view.Rounds!.RequestSeq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["api", "web", "api", "web", "api", "web"]);
    }

    /// <summary>The sign-in was gone as the first answer came, so nothing moved; by the second, the files that answer read are no longer the ones there.</summary>
    [Fact]
    public async Task A_file_changed_between_two_answers_to_a_loops_last_gate_makes_its_check_run_again()
    {
        Parts("api", "web");
        Flow("""
            steps:
              - loop:
                  until: tests.exit_code == 0
                  steps:
                    - agent: developer
                    - id: tests
                      run: project.commands.check
                    - id: fine
                      gate:
                        show: [developer.summary]
              - agent: developer
                id: last

            """);
        await using ThreadView view = await StartAsync(() => { });
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);
        GateAnswer accept = new(GateAnswers.Accept);
        await Fixture.Secrets.DeleteAsync(Fixture.Provider.CredentialKind.Key, SecretPrompt.Never, Token);
        (await Threads.AnswerGateAsync(_thread, view.Gate!.RequestSeq, accept, Token)).ShouldBe(SendBlock.CredentialMissing);

        Write("web/page.js", "by the user");
        Fixture.Secrets.Put(Fixture.Provider.CredentialKind.Key, EngineFixture.SeededToken);
        (await Threads.AnswerGateAsync(_thread, view.Gate!.RequestSeq, accept, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["api", "web", "api", "web", "api", "web"]);
    }

    /// <summary>The move to the check before the loop's end, or from it to the step after the loop, isn't stored: the step it came from runs again, as what it was.</summary>
    [Theory]
    [InlineData("review", "tests", new[] { "api" }, 4)]
    [InlineData("tests", "last", new[] { "api", "api" }, 3)]
    public async Task A_move_the_store_refused_leaves_the_step_as_it_was_for_a_Retry(string from, string to, string[] afterTheRound, int requests)
    {
        Parts("api", "web");
        Flow(Reviewed);
        _handOffRefused = (from, to);

        await using ThreadView view = await StartAsync(() => Write("web/page.js"), () => { }, () => { });
        await view.WaitForStateAsync(ThreadState.Failed);
        view.Failure.ShouldNotBeNull().Kind.ShouldBe(RunErrorKind.StorageFailed);
        (await Threads.RetryAsync(_thread, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["api", "web", "web", .. afterTheRound]);
        Fixture.Provider.Requests.Count.ShouldBe(requests);
    }

    [Fact]
    public async Task One_more_round_after_it_failed_checks_what_changed_and_what_failed_there()
    {
        Part("api", $"echo api >> '{OrderFile}'; ! grep -q broken ../web/page.js");
        Parts("infra", "web");
        Write("web/page.js");
        Flow(Loop.Replace("max_rounds: 3", "max_rounds: 1", StringComparison.Ordinal));

        await using ThreadView view = await StartAsync(() => Write("web/page.js", "broken"), () => Write("web/page.js", "whole"));
        await view.WaitWhileAtWorkAsync(seen => seen.Rounds is not null);
        (await Threads.AnswerRoundsAsync(_thread, view.Rounds!.RequestSeq, RoundsAnswer.OneMoreRound, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["api", "infra", "web", "web", "api", "infra", "api", "web", "infra"]);
        Rounds().ShouldBe(["1", "1", "2", "2"]);
        Summaries()[2].ShouldContain("Not run this round: infra/. Every project's check last ran in round 1.");
    }

    /// <summary>A stored cursor that says a step runs again which is no check of a loop: the thread fails closed.</summary>
    [Fact]
    public async Task A_cursor_that_runs_again_what_is_no_check_is_not_read()
    {
        Parts("api", "web");
        Flow(Reviewed);
        ThreadView view = await StartAsync(ApprovalAnswer.AllowOnce, () => Write("web/page.js"), () => { });
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await CardAsync(view);
        await view.DisposeAsync();
        await Fixture.CloseAsync();
        Column("SELECT json_extract(cursor, '$.check_again') FROM thread_workflow").ShouldBe(["1"]);
        Fixture.Execute("UPDATE thread_workflow SET cursor = json_set(cursor, '$.frames[1].i', 0)");
        await Fixture.StartAsync();

        await using ThreadView after = Fixture.Observe(_thread);
        await after.WaitForStateAsync(ThreadState.Failed);
        (await Threads.RetryAsync(_thread, note: null, Token)).ShouldBe(SendBlock.None);
        await after.WaitForAsync(seen => seen.Items.OfType<RunErrorItem>().Count() == 2);
        Column("SELECT json_extract(payload_json, '$.kind') FROM event WHERE kind = 'error' ORDER BY seq").ShouldContain("workflow_copy_unreadable");
        Order().ShouldBe(["api", "web", "web"]);
    }

    private void Parts(params string[] folders) => Array.ForEach(folders, folder => Part(folder, $"echo {folder} >> '{OrderFile}'"));

    private void Part(string folder, string check)
    {
        _parts.Add(new ProjectPart(folder, PartKinds.Node));
        _lines.Add(new ProjectCommandLine("check", check) { Folder = folder });
        Directory.CreateDirectory(Path.Combine(Project, folder));
    }

    /// <summary>A line that fails until <paramref name="file"/> is in the project.</summary>
    private string Fails(string file) => $"echo $(basename $PWD) >> '{OrderFile}'; [ -e {file} ]";

    private void Write(string path, string text = "changed")
    {
        string file = Path.Combine(Project, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private void Flow(string steps) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Checked\n" + steps);

    private string[] Order() => File.Exists(OrderFile) ? File.ReadAllLines(OrderFile) : [];

    private IReadOnlyList<string> Column(string query) => Fixture.Column(query);

    private async Task<StagesView> StagesAsync()
    {
        await using IAsyncEnumerator<StagesView> views = Fixture.Engine.Stages.ObserveStagesAsync(_thread, Token).GetAsyncEnumerator(Token);
        (await views.MoveNextAsync()).ShouldBeTrue();
        return views.Current;
    }

    private string[] Summaries() =>
        [.. Column("SELECT json_extract(payload_json, '$.output.summary') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests' ORDER BY seq")!];

    private string[] Rounds() => [.. Column("SELECT json_extract(payload_json, '$.round') FROM event WHERE kind = 'step_started' AND json_extract(payload_json, '$.step') = 'tests' ORDER BY seq")!];

    private async Task<IReadOnlyList<ToolCallItem>> RowsAsync()
    {
        await using ThreadView view = Fixture.Observe(_thread);
        await view.WaitForStateAsync(ThreadState.Done);
        return view.ToolCalls;
    }

    private string Report()
    {
        string name = Column("SELECT json_extract(payload_json, '$.path') FROM event WHERE kind = 'report_written'").Single()!;
        return File.ReadAllText(Path.Combine(Fixture.Paths.ReportDirectory(_thread.Value), name));
    }

    /// <summary>To its end, with every check allowed for the thread at the first question, and a failure before the change carried on past.</summary>
    private async Task RunAsync(params Action[] turns)
    {
        await using ThreadView view = await StartAsync(turns);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    private Task<ThreadView> StartAsync(params Action[] turns) => StartAsync(ApprovalAnswer.AlwaysAllow, turns);

    private async Task<ThreadView> StartAsync(ApprovalAnswer first, params Action[] turns)
    {
        Fixture.CommandDetector.Set(Project, new ProjectCommandDetection(_lines, "fp-1", "fake") { Parts = _parts });
        Fixture.Git.AddRepository(Project, new RepositoryFacts(Project, Path.Combine(Project, ".git"), Path.Combine(Project, ".git"), string.Empty, "main", null), [new BaseBranch("main", false)]);
        await Fixture.StartAsync();
        string projectId = ((ProjectAdded)await Fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await _detected.Task.WaitAsync(Token);
        if (_handOffRefused is (string from, string to))
        {
            string refused = JsonSerializer.Serialize(new HandoffPayload(from, to), EventJson.Default.HandoffPayload);
            _store!.FailWrite = command => command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Handoff && op.Event.PayloadJson == refused);
        }

        foreach (string folder in _leftOut)
        {
            (await Fixture.Engine.ProjectSettings.SetPartLeftOutAsync(projectId, folder, leftOut: true, Token)).ShouldNotBeNull();
        }

        foreach (Action turn in (Action[])[.. turns, () => { }])
        {
            Fixture.Provider.Enqueue(Turn(turn));
        }

        _thread = (await Threads.StartAsync(new ProjectSource(projectId), "Make it", new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        ThreadView view = Fixture.Observe(_thread);
        await AnswerAsync(await CardAsync(view), first);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null || Fixture.Provider.Requests.Count > 0);
        if (view.Gate is GateCard gate)
        {
            (await Threads.AnswerGateAsync(_thread, gate.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        }

        return view;
    }

    private static FakeTurn Turn(Action during)
    {
        FakeTurn turn = new FakeTurn().Session();
        turn.Host((_, _) =>
        {
            during();
            return Task.CompletedTask;
        });
        foreach (ProviderEvent step in FakeTurn.Returning(Built).Steps.OfType<ProviderEvent>().Where(step => step is not SessionStarted))
        {
            turn.Emit(step);
        }

        return turn;
    }

    private async Task<ApprovalCard> CardAsync(ThreadView view)
    {
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is ApprovalCard card && card.RequestSeq > _lastCard);
        _lastCard = view.Approval!.RequestSeq;
        return view.Approval;
    }

    private async Task AnswerAsync(ApprovalCard card, ApprovalAnswer answer) => (await Threads.AnswerAsync(_thread, card.RequestSeq, answer, note: null, Token)).ShouldBe(AnswerResult.Accepted);
}
