using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Projects;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0051, AC-12, AC-13 and AC-16 to AC-22: a workflow's check runs each project's own in its folder, with one card, and says what it covered. Against a real SQLite
/// file, a fake detector and the stand-in sandbox, which runs each command as a plain child process.
/// </summary>
public sealed class ProjectCheckTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";
    private const string DotnetLine = "echo top >> order; echo dotnet-out";

    private readonly CheckerWorld _world = new();
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<ProjectPart> _parts = [];
    private readonly List<ProjectCommandLine> _lines = [];
    private ThreadId _thread;

    /// <summary>The approving agent is on under the words of now, so that listed lines run without asking (feature 0056).</summary>
    private bool _explained;

    public ProjectCheckTests()
    {
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");
        Fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Directory.CreateDirectory(Project);
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n", tools: "[Read, Bash]");
        Flow("steps:\n  - id: tests\n    run: project.commands.check\n  - agent: developer\n    with:\n      check: tests.summary\n      output: tests.output\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private IThreadService Threads => Fixture.Engine.Threads;

    private string Project => Path.Combine(Fixture.Root, "projects", "plain");

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    // --- AC-12, AC-13 and AC-16: one card, each in its folder, and a result of each

    [Fact]
    public async Task One_card_shows_every_folder_and_line_and_each_runs_in_its_own_folder_the_ones_after_a_failure_too()
    {
        Part("", PartKinds.Dotnet, DotnetLine);
        Part("api", PartKinds.Go, "echo api >> ../order; echo api-out; exit 3");
        Part("web", PartKinds.Node, "echo web >> ../order; echo web-out");
        await using ThreadView view = await StartAsync();

        ApprovalCard card = await CardAsync(view);
        card.Input.ShouldBe("check in 3 projects");
        card.Lines.Select(line => (line.Folder, line.Kind, line.Line)).ShouldBe(
            [("", ".NET", DotnetLine), ("api", "Go", "echo api >> ../order; echo api-out; exit 3"), ("web", "Node", "echo web >> ../order; echo web-out")]);
        (card.LinesAllowedBefore.Count, card.Offer, card.MoreWaiting).ShouldBe((0, ApprovalOfferKind.ForThread, 0));
        Fixture.CommandSandbox.Arguments.ShouldBeEmpty();
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["top", "api", "web"]);
        (Output("exit_code"), Output("summary")).ShouldBe(("3", "3 of 3 projects ran: the top folder passed, api failed (exited 3), web passed. Covered: the top folder, web/. Ran for: api/."));
        Output("output").ShouldBe("== the top folder (.NET) ==\ndotnet-out\n== web/ (Node) ==\nweb-out\n== api/ (Go) ==\napi-out\n");
        ToolCallItem row = view.ToolCalls.ShouldHaveSingleItem();
        (row.Status, row.Run!.State, row.Run.ExitCode, row.Run.IsWhole, row.CanRunAgain).ShouldBe((ToolCallStatus.Failed, CommandState.Exited, 3, false, false));
        row.Covered!.Lines.ShouldBe(["Covered: the top folder, web/.", "Ran for: api/."]);
        row.Covered.NotLines.ShouldBeEmpty();
        Fixture.Column("SELECT count(*) FROM event WHERE kind IN ('tool_call', 'request', 'decision', 'tool_result')").ShouldBe(["4"]);
        Kept().ShouldBe("== the top folder (.NET) ==\ndotnet-out\n== api/ (Go) ==\napi-out\n== web/ (Node) ==\nweb-out\n");
        Fixture.Provider.Requests[0].UserMessage.ShouldContain("3 of 3 projects ran");
    }

    /// <summary>Feature 0055, AC-13: what an agent left in <c>/tmp</c> changes no check's answer.</summary>
    [Fact]
    public async Task No_part_is_given_the_tmp_the_agents_share()
    {
        Fixture.CommandSandbox.KeepsTemporary = true;
        Part("api", PartKinds.Go, "exit 0");
        Part("web", PartKinds.Node, "exit 0");

        await RunAllowedAsync();

        Fixture.CommandSandbox.Arguments.Count.ShouldBe(2);
        Fixture.CommandSandbox.Started.ShouldAllBe(policy => policy.Temporary == null);
    }

    [Fact]
    public async Task What_the_row_says_of_a_check_is_the_same_when_the_thread_is_read_again()
    {
        Part("", PartKinds.Dotnet, "exit 0");
        Part("web", PartKinds.Node, check: null);
        await using (ThreadView view = await StartAsync())
        {
            // One of two has a check, so there is one line to ask about, as ever.
            ApprovalCard card = await CardAsync(view);
            (card.Input, card.Lines.Count).ShouldBe(("exit 0", 0));
            await AnswerAsync(card, ApprovalAnswer.AllowOnce);
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.Single().Covered!.NotLines.ShouldBe(["Not covered: web/ (Node), which has no check."]);
        }

        await Fixture.RestartAsync();
        await using ThreadView again = Fixture.Observe(_thread);
        await again.WaitForStateAsync(ThreadState.Done);

        CheckCovered said = again.ToolCalls.Single().Covered!;
        said.Lines.ShouldBe(["Covered: the top folder."]);
        said.NotLines.ShouldBe(["Not covered: web/ (Node), which has no check."]);
    }

    [Fact]
    public async Task Each_part_s_record_keeps_its_own_end_and_the_tree_it_ran_on()
    {
        Part("api", PartKinds.Go, "exit 0");
        Part("web", PartKinds.Node, "echo written > written; exit 1");

        await RunAllowedAsync();

        using JsonDocument output = JsonDocument.Parse(Output("projects"));
        output.RootElement.EnumerateArray().Select(part => (part.GetProperty("folder").GetString(), part.GetProperty("end").GetString(), part.GetProperty("exit_code").GetInt32(), part.TryGetProperty("tree", out JsonElement tree) && tree.GetString() is { Length: 40 }))
            .ShouldBe([("api", "exited", 0, true), ("web", "exited", 1, false)]);
    }

    [Fact]
    public async Task What_one_part_leaves_open_in_its_output_never_takes_the_next_ones_heading_with_it()
    {
        // An operating system command that has no end takes all that follows, as a terminal reads it.
        Part("api", PartKinds.Go, "printf 'said\\n\\033]0;'");
        Part("web", PartKinds.Node, "echo web-out; exit 1");

        await RunAllowedAsync();

        OutputText.Clean(Output("output"), complete: true).ShouldBe("== api/ (Go) ==\nsaid\n\\u{1B}…\n== web/ (Node) ==\nweb-out\n");
    }

    [Fact]
    public async Task Allowed_for_this_thread_it_keeps_a_rule_for_each_folder_and_line_and_later_runs_ask_nothing()
    {
        Part("", PartKinds.Dotnet, "echo top >> order");
        Part("api", PartKinds.Node, "echo $(basename $PWD) >> ../order");
        Part("web", PartKinds.Node, "echo $(basename $PWD) >> ../order");
        Flow("steps:\n  - id: tests\n    run: project.commands.check\n  - agent: developer\n  - id: again\n    run: project.commands.check\n");
        await using ThreadView view = await StartAsync();

        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AlwaysAllow);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["top", "api", "web", "top", "api", "web"]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["1"]);
        view.ToolCalls.Select(row => row.Decision).ShouldBe([ToolCallDecision.AllowedForThread, ToolCallDecision.AllowedForThread]);
        IReadOnlyList<PermissionRuleRecord> rules = await Fixture.Store.ReadRulesAsync(_thread.Value, Token);
        rules.Select(kept => (kept.Rule.Folder, kept.Rule.ExactText)).ShouldBe([("", "echo top >> order"), ("api", "echo $(basename $PWD) >> ../order"), ("web", "echo $(basename $PWD) >> ../order")], ignoreOrder: true);
        rules.ShouldAllBe(kept => kept.Rule.Tool == CommandRules.ProjectCommandTool("check"));
        Fixture.Column("SELECT json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision'").ShouldAllBe(named => rules.All(kept => named!.Contains(kept.Rule.Id)));
    }

    [Fact]
    public async Task What_was_allowed_before_is_shown_apart_and_one_folder_s_yes_is_not_anothers()
    {
        // AC-33, test 6: two folders with the same line.
        Part("api", PartKinds.Node, "npm-test-stand-in || true");
        Part("web", PartKinds.Node, "npm-test-stand-in || true");
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n  - agent: developer\n    id: last\n");
        await using ThreadView view = await StartAsync(agentRuns: ["cd api", "npm-test-stand-in || true"], startsWithAgent: true, baseline: ApprovalAnswer.AllowOnce);

        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AlwaysAllow);
        ApprovalCard card = await CardAsync(view);

        card.Lines.Select(line => line.Folder).ShouldBe(["web"]);
        card.LinesAllowedBefore.Select(line => (line.Folder, line.Line)).ShouldBe([("api", "npm-test-stand-in || true")]);
        await AnswerAsync(card, ApprovalAnswer.AlwaysAllow);
        await view.WaitForStateAsync(ThreadState.Done);
        (await Fixture.Store.ReadRulesAsync(_thread.Value, Token)).Select(kept => kept.Rule.Folder).ShouldBe(["api", "web"]);
    }

    [Fact]
    public async Task One_line_that_is_refused_refuses_the_step_and_nothing_runs()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "git push");
        await using ThreadView view = await StartAsync();

        await view.WaitForStateAsync(ThreadState.Failed);

        (view.Failure!.Kind, view.Approval).ShouldBe((RunErrorKind.RunDenied, null));
        Fixture.CommandSandbox.Arguments.ShouldBeEmpty();
        view.ToolCalls.Single().Status.ShouldBe(ToolCallStatus.Refused);
    }

    /// <summary>Feature 0055, AC-8: a check's line is judged by the git the sandbox finds, as an agent's command is.</summary>
    [Theory]
    [InlineData("2.32.0", true)]
    [InlineData("2.31.8", false)]
    public async Task A_check_with_git_beside_another_program_is_asked_about_only_where_gits_settings_can_be_pinned(string version, bool asked)
    {
        Fixture.Git.Found = new GitAvailability(GitStatus.Found, version, null, "/usr/bin/git", ChosenAnyway: false);
        Fixture.Programs = new SystemPrograms(() => [], FakeCommandSandbox.HostPlatform, path => path.StartsWith("/usr/bin/", StringComparison.Ordinal));
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "npm test; git status");
        await using ThreadView view = await StartAsync();

        await view.WaitForAsync(seen => seen.Approval is not null || seen.Header?.State == ThreadState.Failed);

        (view.Approval is not null).ShouldBe(asked);
        Fixture.Column("SELECT json_extract(payload_json, '$.rule') FROM event WHERE kind = 'decision'").Contains(PermissionRules.GitUnsure).ShouldBe(!asked);
        Fixture.CommandSandbox.Arguments.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_no_fails_the_step_and_nothing_runs()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();

        await AnswerAsync(await CardAsync(view), ApprovalAnswer.Deny);
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Failure!.Kind.ShouldBe(RunErrorKind.RunDenied);
        Fixture.CommandSandbox.Arguments.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("$.lines[1].line", "rm -rf /")]
    [InlineData("$.lines[1].folder", "other")]
    [InlineData("$.lines[0].allowed", "true")]
    public async Task An_answer_whose_stored_lines_were_changed_allows_nothing(string field, string value)
    {
        // AC-33, test 7.
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        await Fixture.Store.FlushAsync(Token);
        Fixture.Execute($"UPDATE event SET payload_json = json_set(payload_json, '{field}', {(value == "true" ? "json('true')" : "'" + value + "'")}) WHERE kind = 'request'");

        await AnswerAsync(card, ApprovalAnswer.AlwaysAllow);
        await view.WaitForStateAsync(ThreadState.Failed);

        view.Failure!.Kind.ShouldBe(RunErrorKind.RunDenied);
        Fixture.CommandSandbox.Arguments.ShouldBeEmpty();
        (await Fixture.Store.ReadRulesAsync(_thread.Value, Token)).ShouldBeEmpty();
        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') || ':' || json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision'").ShouldBe(["deny:fixed"]);
    }

    [Fact]
    public async Task A_folder_that_is_not_plain_is_drawn_with_codes_and_nothing_can_be_kept_for_the_thread()
    {
        // AC-33, test 7: a line break, a tab, U+202E and U+200B, and two names that differ only by a hidden character.
        string[] folders = ["a\nb", "a\tb", "a\u202Eb", "ab", "a\u200Bb"];
        Array.ForEach(folders, folder => Part(folder, PartKinds.Node, "exit 0"));
        await using ThreadView view = await StartAsync();

        ApprovalCard card = await CardAsync(view);

        card.Lines.Select(line => line.Folder).ShouldBe(["a\\u{A}b", "a\\u{9}b", "a\\u{202E}b", "ab", "a\\u{200B}b"]);
        card.Lines.Select(line => line.MayHoldCodes).ShouldBe([true, true, true, false, true]);
        card.Offer.ShouldBe(ApprovalOfferKind.None);
        await AnswerAsync(card, ApprovalAnswer.AlwaysAllow);
        await view.WaitForStateAsync(ThreadState.Done);
        (await Fixture.Store.ReadRulesAsync(_thread.Value, Token)).ShouldBeEmpty();
        view.ToolCalls.Single().Covered!.Lines.Single().ShouldBe("Covered: \"a\uFFFDb/\", \"a\uFFFDb/\", \"a\uFFFDb/\", ab/, \"a\uFFFDb/\".");
    }

    [Fact]
    public async Task Where_the_only_check_is_another_folders_it_is_asked_about_as_ever_and_runs_there()
    {
        Part("", PartKinds.Dotnet, check: null);
        Part("web", PartKinds.Node, "echo $(basename $PWD) >> ../order");
        await using ThreadView view = await StartAsync();

        ApprovalCard card = await CardAsync(view);
        (card.Input, card.StartFolder, card.Lines.Count, card.Offer).ShouldBe(("echo $(basename $PWD) >> ../order", "web", 0, ApprovalOfferKind.ForThread));
        await AnswerAsync(card, ApprovalAnswer.AlwaysAllow);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["web"]);
        Output("summary").ShouldBe("1 of 2 projects ran: web passed. Covered: web/. Not covered: the top folder (.NET), which has no check.");
        (await Fixture.Store.ReadRulesAsync(_thread.Value, Token)).Single().Rule.Folder.ShouldBe("web");
    }

    /// <summary>Code review of piece 2, Minor 3: no rule would be kept for the second, so none is offered, whichever comes first.</summary>
    [Fact]
    public async Task A_later_project_that_no_rule_can_be_kept_for_leaves_only_Allow_once()
    {
        Part("api", PartKinds.Node, "exit 0");
        Part("we\u200Bb", PartKinds.Node, "exit 0");
        await using ThreadView view = await StartAsync();

        ApprovalCard card = await CardAsync(view);

        (card.Lines.Count, card.Lines[0].MayHoldCodes, card.Offer).ShouldBe((2, false, ApprovalOfferKind.None));
    }

    // --- The approving agent (ADR 0086)

    [Fact]
    public async Task With_the_approving_agent_on_a_check_of_several_projects_is_still_the_users()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n");
        await using ThreadView view = await StartAsync(startsWithAgent: true, baseline: ApprovalAnswer.AllowOnce, checker: true);

        ApprovalCard card = await CardAsync(view);

        (Fixture.Provider.CheckRequests.Count, card.Lines.Count, card.Checker).ShouldBe((0, 2, null));
        _world.Codes().ShouldBe(["several_projects", "several_projects"]);
        (await Threads.ReadAnswersAsync(_thread, Token)).Select(answer => (answer.CameToYou, answer.Why, answer.By)).ShouldBe([(true, null, AnswerGiver.You)]);
    }

    /// <summary>Infosec N-1: an agent that deletes all but one of the projects doesn't change who is asked.</summary>
    [Fact]
    public async Task The_one_project_an_agent_left_of_several_is_still_the_users_to_allow()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        LooksForLinks();
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n");
        await using ThreadView view = await StartAsync(
            startsWithAgent: true, baseline: ApprovalAnswer.AllowOnce, checker: true, during: () => Directory.Delete(Path.Combine(Project, "web"), recursive: true));

        ApprovalCard card = await CardAsync(view);

        (Fixture.Provider.CheckRequests.Count, card.Input, card.StartFolder, card.Checker).ShouldBe((0, "exit 0", "api", null));
    }

    /// <summary>Code review of 83f4f37f: nor does a folder that was deleted before this thread started, in My checkout.</summary>
    [Fact]
    public async Task The_one_project_left_of_several_as_the_thread_starts_is_still_the_users_to_allow()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        Directory.Delete(Path.Combine(Project, "web"));
        await using ThreadView view = await StartAsync(checker: true);

        ApprovalCard card = await CardAsync(view);

        (Fixture.Provider.CheckRequests.Count, card.Input, card.StartFolder, card.Checker).ShouldBe((0, "exit 0", "api", null));
    }

    [Fact]
    public async Task A_no_to_several_is_known_by_each_folder_and_line_so_the_approving_agent_isn_t_asked_for_one_of_them()
    {
        _world.Answers(CheckerWorld.Said("allow"));
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        Flow("steps:\n  - id: tests\n    run: project.commands.check\n  - agent: developer\n");
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.Deny);
        await view.WaitForStateAsync(ThreadState.Failed);
        await Fixture.Store.FlushAsync(Token);

        CheckerHistory history = CheckerHistory.Of(await Fixture.Store.ReadEventsAsync(_thread.Value, long.MaxValue, 100, CheckerHistory.Kinds, Token));

        string working = FolderPaths.Resolved(Project)!;
        history.UsersTurn(CheckerHistory.KeyOf("exit 0", Path.Combine(working, "web")), asksForNetwork: false).ShouldBe(CheckerOutcomes.DeniedByUser);
        history.UsersTurn(CheckerHistory.KeyOf("exit 0", working), asksForNetwork: false).ShouldBeNull();
    }

    // --- Feature 0056, AC-8: what runs without anyone being asked

    private List<string> Decisions() => _world.Decisions();

    private const string Unasked = "unasked unasked:project_command";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_step_that_is_a_listed_command_runs_unasked_in_the_users_own_workflow(bool byItsText)
    {
        _explained = true;
        Part("", PartKinds.Dotnet, "exit 0");
        Flow($"steps:\n  - id: tests\n    run: {(byItsText ? "exit 0" : "project.commands.check")}\n  - agent: developer\n");

        await using ThreadView view = await StartAsync(checker: true);
        await view.WaitForStateAsync(ThreadState.Done);

        (Decisions().ShouldHaveSingleItem(), Fixture.Provider.CheckRequests.Count).ShouldBe((Unasked, 0));
        _world.Codes().ShouldBeEmpty();
        view.ToolCalls.ShouldHaveSingleItem().Decision.ShouldBe(ToolCallDecision.RanUnasked);
    }

    /// <summary>AC-6 is for an agent's commands only.</summary>
    [Fact]
    public async Task A_step_with_any_other_text_is_looked_at_a_reading_one_too()
    {
        _explained = true;
        _world.Answers(CheckerWorld.Said("allow"));
        Part("", PartKinds.Dotnet, "exit 0");
        Flow("steps:\n  - id: tests\n    run: ls\n  - agent: developer\n");

        await using ThreadView view = await StartAsync(checker: true);
        await view.WaitForStateAsync(ThreadState.Done);

        (Decisions().ShouldHaveSingleItem().Split(' ')[0], Fixture.Provider.CheckRequests.Count).ShouldBe(("checker", 1));
    }

    [Fact]
    public async Task In_a_projects_workflow_it_does_once_the_user_allowed_it_on_that_workflows_card()
    {
        _explained = true;
        Part("", PartKinds.Dotnet, "exit 0");
        ProjectFlow("steps:\n  - id: tests\n    run: project.commands.check\n  - agent: developer\n  - id: again\n    run: project.commands.check\n");

        await using ThreadView view = await StartAsync(checker: true);
        ApprovalCard card = await CardAsync(view);
        (Fixture.Provider.CheckRequests.Count, _world.Codes().ShouldHaveSingleItem()).ShouldBe((0, "user_projects_run_step"));
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Decisions().ShouldBe(["user ", Unasked]);
        Fixture.Provider.CheckRequests.ShouldBeEmpty();
    }

    /// <summary>An agent's own call of the line, which the user allowed on its card, isn't a yes to the project's workflow.</summary>
    [Fact]
    public async Task What_the_user_allowed_an_agent_isnt_allowed_to_the_projects_workflow()
    {
        Part("", PartKinds.Dotnet, "exit 0");
        _world.Answers(CheckerWorld.Said("allow"));

        // By its text, as by its name it would have been asked about at the start, for the baseline.
        ProjectFlow("steps:\n  - agent: developer\n  - id: tests\n    run: exit 0\n");
        await using ThreadView view = await StartAsync(agentRuns: ["exit 0"]);
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await CardAsync(view);

        (await Threads.SetCheckerAsync(_thread, CheckerWorld.Explained, Token)).ShouldBe(CheckerSwitchResult.Done);

        Decisions().ShouldBe(["user "]);
        view.Approval.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_check_of_several_projects_runs_unasked_when_every_line_would()
    {
        _explained = true;
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");

        await using ThreadView view = await StartAsync(checker: true);
        await view.WaitForStateAsync(ThreadState.Done);

        (Decisions().ShouldHaveSingleItem(), Fixture.Provider.CheckRequests.Count).ShouldBe((Unasked, 0));
        Order().ShouldBe(["api", "web"]);
    }

    /// <summary>One line the user has to see brings the card with all of them, as ever.</summary>
    [Fact]
    public async Task One_line_that_wouldnt_brings_the_card_for_all()
    {
        _explained = true;
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "npm publish");

        await using ThreadView view = await StartAsync(checker: true);
        ApprovalCard card = await CardAsync(view);

        (card.Lines.Count, card.LinesAllowedBefore.Count, _world.Codes().ShouldHaveSingleItem()).ShouldBe((2, 0, "several_projects"));
        Order().ShouldBeEmpty();
    }

    /// <summary>Infosec L-1 of d05a2809: a folder whose name is shown with a code is the user's to see, for a step's line and for each line of a check.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_line_in_a_folder_that_isnt_shown_as_it_is_brings_the_card(bool several)
    {
        _explained = true;
        Part("backend ", PartKinds.Node, "exit 0");
        if (several)
        {
            Part("web", PartKinds.Node, "exit 0");
        }

        await using ThreadView view = await StartAsync(checker: true);
        await CardAsync(view);

        (Decisions().Count, Fixture.Provider.CheckRequests.Count).ShouldBe((0, 0));
        _world.Codes().ShouldBe([several ? "several_projects" : "user_start_folder_is_altered"]);
    }

    /// <summary>Code review of d05a2809, M3. The step has the agent's skills whose step it is before or after.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_line_that_names_a_skill_that_asks_brings_the_card(bool several)
    {
        _explained = true;
        Part("api", PartKinds.Node, "ls " + _world.AskingSkill("developer", "returns:\n  summary: { type: text }\n"));
        if (several)
        {
            Part("web", PartKinds.Node, "exit 0");
        }

        await using ThreadView view = await StartAsync(checker: true);
        ApprovalCard card = await CardAsync(view);

        card.RuleSentence.ShouldBe(PermissionRules.SkillScriptsSentence);
        (Decisions().Count, Fixture.Provider.CheckRequests.Count).ShouldBe((0, 0));
    }

    /// <summary>
    /// Code review of d05a2809, M3: what the thread knows of a line now is looked at, for a step's own and for each line of a check. Only the top folder's line can be one that needs
    /// a yes (the store refuses any other), and the repository's file's is the project's one check, so that one is alone.
    /// </summary>
    [Theory]
    [InlineData("source = 'agent', accepted = 0", 2)]
    [InlineData("source = 'repository', accepted = 1", 0)]
    public async Task A_line_that_isnt_accepted_or_isnt_in_the_last_commit_brings_the_card(string set, int lines)
    {
        _explained = true;
        Part("", PartKinds.Dotnet, "exit 0");
        Part("web", PartKinds.Node, "true");
        await using (ThreadView before = await StartAsync())
        {
            await CardAsync(before);
        }

        await Fixture.Store.FlushAsync(Token);
        Fixture.Execute($"UPDATE thread_project_command SET {set} WHERE folder = ''");
        await Fixture.RestartAsync();
        await using ThreadView view = Fixture.Observe(_thread);
        await view.WaitForStateAsync(ThreadState.Failed);
        (await Threads.SetCheckerAsync(_thread, CheckerWorld.Explained, Token)).ShouldBe(CheckerSwitchResult.Done);
        (await Threads.RetryAsync(_thread, null, Token)).ShouldBe(SendBlock.None);

        ApprovalCard card = await CardAsync(view);

        (card.Lines.Count, Decisions().Count(decision => decision.StartsWith(PermissionBy.Unasked, StringComparison.Ordinal))).ShouldBe((lines, 0));
    }

    /// <summary>The second folder leads somewhere no line was listed for, so its line isn't that folder's.</summary>
    [Fact]
    public async Task A_later_line_that_would_start_in_a_folder_it_wasnt_listed_for_brings_the_card_for_all()
    {
        _explained = true;
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "true");
        Directory.Delete(Path.Combine(Project, "web"));
        Directory.CreateDirectory(Path.Combine(Project, "other"));
        Directory.CreateSymbolicLink(Path.Combine(Project, "web"), "other");

        await using ThreadView view = await StartAsync(checker: true);
        ApprovalCard card = await CardAsync(view);

        (card.Lines.Count, Decisions().Count).ShouldBe((2, 0));
    }

    /// <summary>What the model refused of a step is the user's, also as they turn the switch on once more.</summary>
    [Fact]
    public async Task A_step_the_model_refused_stays_theirs_as_the_switch_is_turned_on()
    {
        _world.Answers(CheckerWorld.Said("deny", "No."));
        Part("", PartKinds.Dotnet, "exit 0");
        await using ThreadView view = await StartAsync(checker: true);
        ApprovalCard card = await CardAsync(view);
        _world.Codes().ShouldBe(["refused_step"]);

        (await Threads.SetCheckerAsync(_thread, CheckerWorld.Explained, Token)).ShouldBe(CheckerSwitchResult.Done);

        // What it settles is stored before it says that it is on.
        Decisions().ShouldBeEmpty();
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);
        Decisions().ShouldBe(["user "]);
    }

    /// <summary>Infosec L-5 of d05a2809: a no the store couldn't keep still holds after a Retry.</summary>
    [Fact]
    public async Task A_no_to_a_check_that_couldnt_be_saved_still_holds_after_a_retry()
    {
        InterceptingStore? store = null;
        Fixture.WrapStore = inner => store = new InterceptingStore(inner);
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        (await Threads.SetCheckerAsync(_thread, choice: null, Token)).ShouldBe(CheckerSwitchResult.Done);
        store!.FailWrite = write => write.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.Decision);
        await Should.ThrowAsync<StoreWriteException>(() => AnswerAsync(card, ApprovalAnswer.Deny));
        await view.WaitForStateAsync(ThreadState.Failed);
        (await Threads.SetCheckerAsync(_thread, CheckerWorld.Explained, Token)).ShouldBe(CheckerSwitchResult.Done);

        (await Threads.RetryAsync(_thread, null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => (seen.Approval is ApprovalCard again && again.RequestSeq > card.RequestSeq) || seen.Header?.State == ThreadState.Done);

        view.Approval.ShouldNotBeNull();
        Decisions().ShouldBeEmpty();
    }

    /// <summary>A no to all of them is one to each.</summary>
    [Fact]
    public async Task A_check_the_user_denied_before_stays_theirs_as_the_switch_is_turned_on()
    {
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.Deny);
        await view.WaitForStateAsync(ThreadState.Failed);
        long denied = _lastCard;
        (await Threads.RetryAsync(_thread, null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Approval is ApprovalCard again && again.RequestSeq > denied);
        ApprovalCard card = await CardAsync(view);

        (await Threads.SetCheckerAsync(_thread, CheckerWorld.Explained, Token)).ShouldBe(CheckerSwitchResult.Done);

        Decisions().ShouldBe(["user "]);
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    [Fact]
    public async Task A_check_of_several_that_waits_is_settled_as_the_switch_is_turned_on()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();
        await CardAsync(view);

        (await Threads.SetCheckerAsync(_thread, CheckerWorld.Explained, Token)).ShouldBe(CheckerSwitchResult.Done);

        await view.WaitForStateAsync(ThreadState.Done);
        Order().ShouldBe(["api", "web"]);
        Decisions().ShouldBe([Unasked]);
    }

    // --- AC-16 and AC-33, tests 2 and 3: lost

    [Theory]
    [InlineData("rm -rf ../web")]
    [InlineData("rm -rf ../web; ln -s api ../web")]
    [InlineData("rm -rf ../web; ln -s /tmp ../web")]
    public async Task A_part_whose_folder_goes_as_the_check_runs_is_lost_and_its_line_runs_nowhere(string first)
    {
        Part("api", PartKinds.Node, first + "; echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order; echo ran > ran");
        // As if it were looked at a moment before: the runner's own look, with the folder's turn held, is what counts.
        Fixture.CommandDetector.IsThere = (_, _) => true;

        await RunAllowedAsync();

        Order().ShouldBe(["api"]);
        Fixture.CommandSandbox.Arguments.Count.ShouldBe(1);
        (Output("exit_code"), Output("summary")).ShouldBe(("1", "1 of 2 projects ran: api passed. Covered: api/. web is gone or can't be used, so it wasn't checked."));
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_between_the_card_and_the_run_is_lost()
    {
        Part("api", PartKinds.Node, "echo $(pwd -P) >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        Directory.Delete(Path.Combine(Project, "api"));
        Directory.CreateSymbolicLink(Path.Combine(Project, "api"), Path.Combine(Project, "web"));

        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["web"]);
        view.ToolCalls.Single().Covered!.NotLines.ShouldBe(["api is gone or can't be used, so it wasn't checked."]);
    }

    /// <summary>Infosec L-4: a link that leads out of the thread's folder, there before anybody is asked, loses that project only.</summary>
    [Fact]
    public async Task A_folder_swapped_for_a_link_before_the_question_is_lost_and_the_others_are_asked_about()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("lib", PartKinds.Node, "echo lib >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        LooksForLinks();
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n");
        string outside = Directory.CreateDirectory(Path.Combine(Fixture.Root, "outside")).FullName;
        await using ThreadView view = await StartAsync(startsWithAgent: true, baseline: ApprovalAnswer.AllowOnce, during: () =>
        {
            Directory.Delete(Path.Combine(Project, "lib"));
            Directory.CreateSymbolicLink(Path.Combine(Project, "lib"), outside);
            File.Delete(Path.Combine(Project, "order"));
        });

        ApprovalCard card = await CardAsync(view);
        card.Lines.Select(line => line.Folder).ShouldBe(["api", "web"]);
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["api", "web"]);
        (Output("exit_code"), Output("summary")).ShouldBe(("1", "2 of 3 projects ran: api passed, web passed. Covered: api/, web/. lib is gone or can't be used, so it wasn't checked."));
    }

    [Fact]
    public async Task With_every_part_lost_before_the_question_nothing_is_asked_and_it_is_no_pass()
    {
        Part("web", PartKinds.Node, "echo web >> ../order");
        LooksForLinks();
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n");
        await using ThreadView view = await StartAsync(startsWithAgent: true, baseline: ApprovalAnswer.AllowOnce, during: () => Directory.Delete(Path.Combine(Project, "web")));
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["web"]);
        (Output("exit_code"), Output("summary")).ShouldBe(("1", "0 of 1 project ran. web is gone or can't be used, so it wasn't checked. 1 changed file belongs to no project."));
    }

    [Fact]
    public async Task A_part_stripped_of_the_files_that_gave_its_line_is_lost()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        Fixture.CommandDetector.IsThere = (_, command) => command.Folder != "web";
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        (Order(), Output("exit_code")).ShouldSatisfyAllConditions(
            seen => seen.Item1.ShouldBe(["api"]),
            seen => seen.Item2.ShouldBe("1"));
    }

    [Fact]
    public async Task With_every_part_gone_nothing_ran_and_that_is_no_pass()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        Fixture.CommandDetector.IsThere = (_, _) => false;
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        (Output("exit_code"), Output("summary")).ShouldBe(("1", "0 of 2 projects ran. api is gone or can't be used, so it wasn't checked. web is gone or can't be used, so it wasn't checked."));
        ToolCallItem row = view.ToolCalls.Single();
        (row.Status, row.Run!.State, row.CanRunAgain).ShouldBe((ToolCallStatus.Failed, CommandState.NotStarted, false));
        row.Covered!.NotLines.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_folder_the_thread_never_had_is_not_covered_and_never_lost()
    {
        // AC-9 and AC-16: as a worktree whose commit doesn't have it.
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        Directory.Delete(Path.Combine(Project, "web"));

        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        (card.StartFolder, card.Lines.Count).ShouldBe(("api", 0));
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        (Output("exit_code"), Output("summary")).ShouldBe(("0", "1 of 2 projects ran: api passed. Covered: api/. Not covered: web/ (Node), which wasn't there when this thread started."));
        (await Fixture.Store.ReadThreadProjectPartsAsync(_thread.Value, Token)).Look!.Absent.ShouldBe(["web"]);
    }

    [Fact]
    public async Task With_none_of_them_in_the_thread_s_folder_nothing_is_asked_and_it_is_no_pass()
    {
        Part("web", PartKinds.Node, "exit 0");
        Directory.Delete(Path.Combine(Project, "web"));

        await using ThreadView view = await StartAsync();
        await view.WaitForStateAsync(ThreadState.Done);

        (Output("exit_code"), Output("summary")).ShouldBe(("1", "0 of 1 project ran. Not covered: web/ (Node), which wasn't there when this thread started."));
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'request'").ShouldBe(["0"]);
    }

    // --- The ends that stop the step

    [Fact]
    public async Task One_whose_end_is_unknown_fails_the_step_and_nothing_after_it_runs()
    {
        Part("api", PartKinds.Node, "echo api >> ../order; echo said");
        Part("web", PartKinds.Node, "echo web >> ../order");
        Fixture.CommandSandbox.ReportsExit = 0;
        Fixture.CommandSandbox.Control = _ => Stream.Null;
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);

        await view.WaitForStateAsync(ThreadState.Failed);

        (view.Failure!.Kind, view.ToolCalls.Single().Run!.State).ShouldBe((RunErrorKind.RunStatusUnknown, CommandState.Unknown));
        view.ToolCalls.Single().Tail.ShouldBe(CommandRunner.StatusUnknownNote);
        Fixture.CommandSandbox.Arguments.Count.ShouldBe(1);
        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') || ':' || coalesce(json_extract(payload_json, '$.output'), 'none') FROM event WHERE kind = 'step_finished'").ShouldBe(["failed:none"]);
    }

    /// <summary>Code review of piece 2, Minor 2: the ones before it ran, and the row keeps what they printed.</summary>
    [Fact]
    public async Task Where_a_later_projects_sandbox_does_not_start_the_row_says_which_and_that_the_others_ran()
    {
        Part("api", PartKinds.Node, "echo api >> ../order; echo api-out");
        Part("web app", PartKinds.Node, "echo web >> ../order");
        Part("zoo", PartKinds.Node, "echo zoo >> ../order");
        Fixture.CommandSandbox.OnStart = _ =>
        {
            if (Fixture.CommandSandbox.Arguments.Count == 1)
            {
                Fixture.CommandSandbox.OnStart = null;
                Fixture.CommandSandbox.FailNextStart = SandboxReasons.StartFailed;
            }
        };
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Failed);

        Order().ShouldBe(["api"]);
        (view.Failure!.Kind, view.Failure.CanRetry).ShouldBe((RunErrorKind.RunFailed, true));
        Fixture.Column("SELECT json_extract(payload_json, '$.code') FROM event WHERE kind = 'error'").ShouldBe([SandboxReasons.StartFailed]);
        ToolCallItem row = view.ToolCalls.Single();
        row.Why.ShouldBe(new WhyLines("The check of \"web app\" couldn't start. Others ran before it.", "Saffron's sandbox couldn't start."));
        row.Tail.ShouldBe("The check of \"web app\" couldn't start. Others ran before it. Saffron's sandbox couldn't start. The file tools still work.");
        (row.Status, row.Run!.State).ShouldBe((ToolCallStatus.Failed, CommandState.Unknown));
        Kept().ShouldBe("== api/ (Node) ==\napi-out\n");
        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') || ':' || coalesce(json_extract(payload_json, '$.output'), 'none') FROM event WHERE kind = 'step_finished'").ShouldBe(["failed:none"]);
    }

    /// <summary>With none before it that ran, nothing did.</summary>
    [Fact]
    public async Task Where_the_first_projects_sandbox_does_not_start_the_row_says_what_any_commands_says()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        Fixture.CommandSandbox.FailNextStart = SandboxReasons.StartFailed;
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Failed);

        Order().ShouldBeEmpty();
        view.ToolCalls.Single().Tail.ShouldBe(SandboxMessages.For(SandboxReasons.StartFailed));
        view.ToolCalls.Single().Run!.State.ShouldBe(CommandState.NotStarted);
    }

    [Fact]
    public async Task One_that_runs_past_its_time_leaves_no_code_and_the_next_still_runs()
    {
        // The limit is the behaviour under test: only it ends the first.
        Fixture.RunStepTimeout = TimeSpan.FromSeconds(1);
        Part("api", PartKinds.Node, "sleep 300");
        Part("web", PartKinds.Node, "echo web >> ../order");

        await RunAllowedAsync();

        Order().ShouldBe(["web"]);
        (Output("exit_code"), Output("summary")).ShouldBe(("null", "2 of 2 projects ran: api timed out after 1 s, web passed. Covered: web/. Ran for: api/."));
    }

    [Fact]
    public async Task Pause_ends_the_one_that_runs_and_no_other_starts_and_run_again_begins_with_the_first()
    {
        // AC-12 and AC-19.
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Part("api", PartKinds.Node, "echo api >> ../order; echo api-out");
        Part("lib", PartKinds.Node, "[ -e ../go ] || sleep 300; echo lib >> ../order");
        Part("web", PartKinds.Node, "echo web >> ../order");
        Fixture.CommandSandbox.OnStart = _ =>
        {
            if (Fixture.CommandSandbox.Arguments.Count == 2)
            {
                second.TrySetResult();
            }
        };
        await using (ThreadView view = await StartAsync())
        {
            await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
            await second.Task.WaitAsync(Patience.Limit, Token);
            await Threads.PauseAsync(_thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
            Order().ShouldBe(["api"]);
            Fixture.CommandSandbox.Arguments.Count.ShouldBe(2);
            Kept().ShouldStartWith("== api/ (Node) ==\napi-out\n");
        }

        await Fixture.RestartAsync();
        await File.WriteAllTextAsync(Path.Combine(Project, "go"), string.Empty, Token);
        await using ThreadView after = Fixture.Observe(_thread);
        await after.WaitForStateAsync(ThreadState.Stopped);
        (await Threads.RetryAsync(_thread, note: null, Token)).ShouldBe(SendBlock.None);
        await AnswerAsync(await CardAsync(after), ApprovalAnswer.AllowOnce);
        await after.WaitForStateAsync(ThreadState.Done);
        Order().ShouldBe(["api", "api", "lib", "web"]);
    }

    // --- AC-20: what it covered

    [Fact]
    public async Task What_was_left_out_and_what_is_new_in_the_folder_are_named_and_not_run()
    {
        Part("api", PartKinds.Node, "echo api >> ../order");
        Part("docs", PartKinds.Node, "echo docs >> ../order");
        Fixture.CommandDetector.LookGives = _ => new ProjectLook(PartsLookState.Whole)
        {
            Parts = [new ProjectPart("api", PartKinds.Node), new ProjectPart("docs", PartKinds.Node), new ProjectPart("tools", PartKinds.Node)],
        };
        await using ThreadView view = await StartAsync(leftOut: "docs");
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["api"]);
        view.ToolCalls.Single().Covered!.NotLines.ShouldBe(["Not covered: docs/ (Node), left out in Settings.", "Not covered: tools/ (Node), not among this thread's projects."]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_look_that_fails_or_does_not_end_never_holds_the_check_or_its_result(bool never)
    {
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        Fixture.CommandDetector.LookGives = _ => throw new IOException("unread");
        Fixture.CommandDetector.LookHeld = never ? new TaskCompletionSource().Task : null;
        Fixture.CheckLookTimeout = never ? TimeSpan.FromMilliseconds(1) : TimeSpan.FromMinutes(1);

        await RunAllowedAsync();

        Output("exit_code").ShouldBe("0");
        Output("summary").ShouldEndWith(never ? "Looking for other projects took too long, so there may be some that weren't checked." : "Saffron couldn't look for other projects, so there may be some that weren't checked.");
    }

    /// <summary>Infosec M-1 and M-2: every check passed, and the row and the summary still say what couldn't be seen, with names that can't pass for a sentence's own words.</summary>
    [Fact]
    public async Task With_every_part_passing_what_the_look_only_counted_is_said()
    {
        Part("backend/, frontend", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        Fixture.CommandDetector.LookGives = _ => new ProjectLook(PartsLookState.Whole) { TooDeep = 2, Unread = 1, NotText = 1 };
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        string[] said = ["Not covered: 2 folders with project files, too far down.", "Not covered: 1 folder that Saffron couldn't read.", "Not covered: 1 folder whose name isn't text."];
        view.ToolCalls.Single().Covered!.NotLines.ShouldBe(said);
        (Output("exit_code"), Output("summary")).ShouldBe(
            ("0", "2 of 2 projects ran: \"backend/, frontend\" passed, web passed. Covered: \"backend/, frontend/\", web/. " + string.Join(' ', said)));
    }

    /// <summary>Infosec L-2: looked at again once the last has ended.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_project_made_while_the_check_ran_is_named_and_a_second_look_that_fails_loses_nothing(bool fails)
    {
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "touch ../made");
        Fixture.CommandDetector.LookGives = folder => File.Exists(Path.Combine(folder, "made"))
            ? fails ? throw new IOException("unread") : new ProjectLook(PartsLookState.Whole) { Parts = [new ProjectPart("made-now", PartKinds.Node)] }
            : new ProjectLook(PartsLookState.Whole) { Parts = [new ProjectPart("before", PartKinds.Node)] };
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Output("exit_code").ShouldBe("0");
        view.ToolCalls.Single().Covered!.NotLines.ShouldBe(fails
            ? ["Not covered: before/ (Node), not among this thread's projects.", "Saffron couldn't look for other projects, so there may be some that weren't checked."]
            : ["Not covered: made-now/ (Node), not among this thread's projects."]);
    }

    [Fact]
    public async Task The_projects_own_check_stands_for_all_and_says_that_nobody_knows_which()
    {
        // AC-11.
        Part("", PartKinds.Dotnet, "exit 9");
        Part("web", PartKinds.Node, "exit 9");
        await using ThreadView view = await StartAsync(own: "echo own >> order");
        ApprovalCard card = await CardAsync(view);
        (card.Input, card.Lines.Count).ShouldBe(("echo own >> order", 0));
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        Order().ShouldBe(["own"]);
        view.ToolCalls.Single().Covered!.NotLines.Single().ShouldStartWith("This is the project's own check. Saffron found 2 projects here");
        Output("summary").ShouldEndWith(view.ToolCalls.Single().Covered!.NotLines.Single());
    }

    /// <summary>AC-21: the report has the same facts, as a file outside the app.</summary>
    [Fact]
    public async Task The_report_says_what_was_covered_and_what_was_not()
    {
        Part("api", PartKinds.Go, "exit 0");
        Part("web", PartKinds.Node, check: null);
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n  - report:\n      from: all\n");
        await using ThreadView view = await StartAsync(startsWithAgent: true, baseline: ApprovalAnswer.AlwaysAllow);
        await view.WaitForStateAsync(ThreadState.Done);

        string name = Fixture.Column("SELECT json_extract(payload_json, '$.path') FROM event WHERE kind = 'report_written'").Single();
        string written = await File.ReadAllTextAsync(Path.Combine(Fixture.Paths.ReportDirectory(_thread.Value), name), Token);
        written.ShouldContain("Covered: api/. Not covered: web/ (Node), which has no check.");
    }

    [Fact]
    public async Task A_project_of_one_part_says_nothing_of_what_was_covered()
    {
        // AC-18.
        Part("", PartKinds.Node, "echo out");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        (card.Input, card.StartFolder, card.Lines.Count).ShouldBe(("echo out", null, 0));
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);

        view.ToolCalls.Single().Covered.ShouldBeNull();
        (Output("summary"), Output("output"), Output("projects")).ShouldSatisfyAllConditions(
            seen => seen.Item1.ShouldStartWith("Exited 0"),
            seen => seen.Item2.ShouldBe("out\n"),
            seen => seen.Item3.ShouldBe("none"));
        Fixture.Column("SELECT payload_json FROM event WHERE kind = 'tool_result'").Single().ShouldNotContain("overed");
    }

    // --- AC-17 and AC-22: before the change

    [Fact]
    public async Task The_question_before_the_change_says_in_which_projects_and_shows_the_lines_of_those()
    {
        Part("api", PartKinds.Node, "echo api-broken; exit 1");
        Part("infra", PartKinds.Node, "echo infra-broken; exit 2");
        Part("web", PartKinds.Node, "echo fine");
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n");
        await using ThreadView view = await StartAsync(startsWithAgent: true);
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AlwaysAllow);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);

        (view.Gate!.CheckFailsIn, view.Gate.CheckLine).ShouldBe(("2 of 3 projects: api/, infra/.", null));
        string shown = string.Join('\n', view.Gate.Shown.Single().Lines);
        shown.ShouldContain("api-broken");
        shown.ShouldContain("== infra/ (Node) ==");
        (await Threads.AnswerGateAsync(_thread, view.Gate.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);
        Fixture.Provider.Requests[0].UserMessage.ShouldContain("infra-broken");
    }

    [Fact]
    public async Task In_a_loop_each_part_is_judged_against_its_own_result_before_the_change()
    {
        Part("api", PartKinds.Node, "echo api >> ../order; echo '# fail 1'; echo 'not ok 1 - old'; exit 1");
        Part("web", PartKinds.Node, "echo web >> ../order; if [ -e ../two ]; then exit 0; elif [ -e ../one ]; then touch ../two; exit 1; else touch ../one; fi");
        Flow("steps:\n  - loop:\n      until: tests.new_exit_code == 0\n      max_rounds: 3\n      on_exhausted: ask\n      steps:\n        - agent: developer\n        - id: tests\n          run: project.commands.check\n          baseline: baseline\n");
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        await using ThreadView view = await StartAsync(startsWithAgent: true);
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AlwaysAllow);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);
        await Threads.AnswerGateAsync(_thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token);
        await view.WaitForStateAsync(ThreadState.Done);

        // The checks write files of no project, so all of them run in each round, and once more before the loop ends.
        Order().ShouldBe(["api", "web", "api", "web", "api", "web", "api", "web"]);
        Fixture.Column("SELECT json_extract(payload_json, '$.output.new_exit_code') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests' ORDER BY seq").ShouldBe(["1", "0", "0"]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'request' AND json_extract(payload_json, '$.kind') IS NULL").ShouldBe(["1"]);
    }

    [Fact]
    public async Task A_part_lost_in_a_loop_keeps_it_from_ending_until_the_user_accepts_it()
    {
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        Flow("steps:\n  - loop:\n      until: tests.new_exit_code == 0\n      max_rounds: 1\n      on_exhausted: ask\n      steps:\n        - agent: developer\n        - id: tests\n          run: project.commands.check\n          baseline: baseline\n");
        await using ThreadView view = await StartAsync(startsWithAgent: true, during: () => Directory.Delete(Path.Combine(Project, "web")));
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AlwaysAllow);
        await view.WaitWhileAtWorkAsync(seen => seen.Rounds is not null);

        (Output("exit_code"), Output("new_exit_code")).ShouldBe(("1", "1"));
        Output("summary").ShouldContain("web is gone or can't be used, so it wasn't checked.");
        (await Threads.AnswerRoundsAsync(_thread, view.Rounds!.RequestSeq, RoundsAnswer.Accept, note: null, Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done);
    }

    // --- AC-25 and AC-33, test 10

    [Fact]
    public async Task No_folder_or_line_of_a_check_reaches_the_log_or_a_notification()
    {
        Part("foldercanary", PartKinds.Node, "echo linecanary");
        Part("webcanary", PartKinds.Node, "echo linecanary; rm -rf ../lostcanary");
        Part("zcanary", PartKinds.Node, "echo linecanary; exit 127");
        await RunAllowedAsync();
        await Fixture.CloseAsync();

        EngineFixture.FilesContaining(Fixture.LogDirectory, "canary").ShouldBeEmpty();
        Fixture.Notifier.Sent.ShouldAllBe(sent => !sent.ToString().Contains("canary", StringComparison.Ordinal));
    }

    // --- Infosec L-1 and L-3: the row's own record

    [Fact]
    public async Task What_a_project_prints_never_passes_for_another_projects_heading()
    {
        Part("api", PartKinds.Go, "echo '== web/ (Node) =='; echo all good; printf '=='");
        Part("web", PartKinds.Node, "echo real");

        await RunAllowedAsync();

        const string shown = "== api/ (Go) ==\n == web/ (Node) ==\nall good\n==\n== web/ (Node) ==\nreal\n";
        (Kept(), Output("output")).ShouldBe((shown, shown));
    }

    /// <summary>Infosec N-2: one after it that was lost before the question counts too, so the check is no pass.</summary>
    [Theory]
    [InlineData("exit 127", false, 127)]
    [InlineData("exit 127", true, 1)]
    public async Task A_stop_while_the_versions_are_looked_for_keeps_how_the_check_ended(string end, bool lostLast, int code)
    {
        Part("api", PartKinds.Node, "echo api-out");
        Part("web", PartKinds.Node, "echo 'npm: command not found'; ./npm test; " + end);
        if (lostLast)
        {
            Part("zoo", PartKinds.Node, "exit 0");

            // There as the thread starts, and gone before the question.
            int asked = 0;
            Fixture.CommandDetector.IsThere = (_, command) => command.Folder != "zoo" || Interlocked.Increment(ref asked) == 1;
        }

        TaskCompletionSource looking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Files.Looking = path =>
        {
            if (path.EndsWith(".tool-versions", StringComparison.Ordinal))
            {
                looking.TrySetResult();
                held.Task.Wait(Token);
            }
        };
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await looking.Task.WaitAsync(Patience.Limit, Token);
        try
        {
            await Threads.PauseAsync(_thread, Token);
            await view.WaitForStateAsync(ThreadState.Stopped);
        }
        finally
        {
            held.SetResult();
        }

        (view.ToolCalls.Single().Run!.State, view.ToolCalls.Single().Run!.ExitCode).ShouldBe((CommandState.Exited, code));
        Kept().ShouldContain("api-out");
    }

    [Fact]
    public async Task A_stop_while_the_result_is_written_ends_the_step_as_stopped_and_nothing_after_it_starts()
    {
        Part("api", PartKinds.Node, "exit 0");
        Part("web", PartKinds.Node, "exit 0");
        InterceptingStore? store = null;
        Fixture.WrapStore = inner => store = new InterceptingStore(inner);
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        TaskCompletionSource writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store!.HoldWrite = command =>
        {
            if (!command.Ops.OfType<AppendEvent>().Any(op => op.Event.Kind == EventKinds.ToolResult))
            {
                return null;
            }

            store.HoldWrite = null;
            writing.TrySetResult();
            return held.Task;
        };
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await writing.Task.WaitAsync(Patience.Limit, Token);

        // The turn is cancelled before the write goes on.
        Task stopping = Threads.PauseAsync(_thread, Token);
        held.SetResult();
        await stopping;
        await view.WaitForStateAsync(ThreadState.Stopped);

        (view.ToolCalls.Single().Run!.State, view.ToolCalls.Single().Run!.ExitCode).ShouldBe((CommandState.Exited, 0));
        Fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'step_finished'").ShouldNotContain("completed");
        Fixture.Provider.Requests.ShouldBeEmpty();
    }

    // --- Between two projects (code review of piece 2, suggestion 7)

    [Theory]
    [InlineData("quit")]
    [InlineData("delete")]
    public async Task An_end_between_two_projects_starts_no_other_and_is_no_pass(string how)
    {
        Part("api", PartKinds.Node, "echo api >> ../order; echo api-out");
        Part("web", PartKinds.Node, "echo web >> ../order");
        await using ThreadView view = await StartAsync();
        ApprovalCard card = await CardAsync(view);
        TaskCompletionSource between = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.CommandDetector.IsThereHeld = command =>
        {
            if (command.Folder != "web")
            {
                return null;
            }

            between.TrySetResult();
            return held.Task;
        };
        await AnswerAsync(card, ApprovalAnswer.AllowOnce);
        await between.Task.WaitAsync(Patience.Limit, Token);
        Order().ShouldBe(["api"]);
        if (how == "delete")
        {
            await Threads.DeleteAsync(_thread, Token);
            await Fixture.Store.FlushAsync(Token);
            Fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
            Fixture.Column("SELECT count(*) FROM event").ShouldBe(["0"]);
        }
        else
        {
            await Fixture.RestartAsync();
            await using ThreadView after = Fixture.Observe(_thread);
            await after.WaitForStateAsync(ThreadState.Stopped);
            ToolCallItem row = after.ToolCalls.Single();
            (row.Status, row.Run!.ExitCode, row.Covered).ShouldBe((ToolCallStatus.Interrupted, null, null));
            Fixture.Column("SELECT count(*) FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.outcome') = 'completed'").ShouldBe(["0"]);
        }

        Order().ShouldBe(["api"]);
        Fixture.CommandSandbox.Arguments.Count.ShouldBe(1);
        Fixture.Provider.Requests.ShouldBeEmpty();
    }

    // --- The world

    /// <summary>As the real look has it: a link is no folder of the project's.</summary>
    private void LooksForLinks() =>
        Fixture.CommandDetector.IsThere = (folder, command) => new DirectoryInfo(Path.Combine(folder, command.Folder)) is { Exists: true, LinkTarget: null };

    private void Part(string folder, string kind, string? check)
    {
        _parts.Add(new ProjectPart(folder, kind));
        Directory.CreateDirectory(Path.Combine(Project, folder));
        if (check is not null)
        {
            _lines.Add(new ProjectCommandLine("check", check) { Folder = folder });
        }
    }

    private void Flow(string steps) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Checked\n" + steps);

    /// <summary>The workflow and its agent are the project's own.</summary>
    private void ProjectFlow(string steps)
    {
        string root = Path.Combine(Project, AppIdentity.ProjectFolderName);
        File.Delete(Path.Combine(HomeRoot, "workflows", "flow.yml"));
        WorkflowFiles.Agent(root, "developer", "  summary: { type: text }\n", tools: "[Read, Bash]");
        WorkflowFiles.Write(Path.Combine(root, "workflows", "flow.yml"), "name: Checked\n" + steps);
    }

    private string[] Order() => File.Exists(Path.Combine(Project, "order")) ? File.ReadAllLines(Path.Combine(Project, "order")) : [];

    private string Output(string field) =>
        Fixture.Column($"SELECT coalesce(json_extract(payload_json, '$.output.{field}'), CASE json_type(payload_json, '$.output.{field}') WHEN 'null' THEN 'null' ELSE 'none' END) FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests' ORDER BY seq DESC LIMIT 1").Single();

    private string Kept() => Fixture.Column("SELECT json_extract(payload_json, '$.output') FROM event WHERE kind = 'tool_result' ORDER BY seq DESC LIMIT 1").Single();

    private async Task<ThreadView> StartAsync(
        string[]? agentRuns = null, bool startsWithAgent = false, ApprovalAnswer? baseline = null, bool checker = false, string? leftOut = null, string? own = null, Action? during = null)
    {
        Fixture.CommandDetector.Set(Project, new ProjectCommandDetection(_lines, "fp-1", "fake") { Parts = _parts });
        Fixture.Git.AddRepository(Project, new Core.Git.RepositoryFacts(Project, Path.Combine(Project, ".git"), Path.Combine(Project, ".git"), string.Empty, "main", null), [new BaseBranch("main", false)]);
        await Fixture.StartAsync();
        string projectId = ((ProjectAdded)await Fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await _detected.Task.WaitAsync(Token);
        if (leftOut is not null)
        {
            await Fixture.Store.WriteAsync(new WriteCommand([new SetProjectPartLeftOut(projectId, leftOut, LeftOut: true)], Flush: true), Token);
        }

        if (own is not null)
        {
            (await Fixture.Engine.ProjectSettings.SetCommandAsync(projectId, "", "check", own, Token)).ShouldNotBeNull();
        }

        Fixture.Provider.Enqueue(Turn(agentRuns ?? [], during));
        Fixture.Provider.Enqueue(Turn([], during: null));
        ProjectSource source = new(projectId);
        Placement placement = new(WorkspaceKind.Checkout, null);
        _thread = (checker
            ? await Threads.StartAsync(source, "Make it", placement, "workflow:flow", origin: null, _explained ? CheckerWorld.Explained : new CheckerChoice(CheckerWorld.Passed, Warned: false), Token)
            : await Threads.StartAsync(source, "Make it", placement, "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        ThreadView view = Fixture.Observe(_thread);
        if (startsWithAgent && baseline is ApprovalAnswer answer)
        {
            await AnswerAsync(await CardAsync(view), answer);
        }

        return view;
    }

    private static FakeTurn Turn(string[] runs, Action? during)
    {
        FakeTurn turn = new FakeTurn().Session();
        turn.Host((_, _) =>
        {
            during?.Invoke();
            return Task.CompletedTask;
        });
        for (int index = 0; index < runs.Length; index++)
        {
            PermissionRequest request = FakeAsk.Command("c" + index, runs[index]).Request;
            turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
            turn.Host(async (host, cancellationToken) => (await host.RunCommandAsync(request, timeout: null, cancellationToken)).Allowed.ShouldBeTrue());
            turn.Emit(new ToolResult(request.CallId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        }

        foreach (ProviderEvent step in FakeTurn.Returning(Built).Steps.OfType<ProviderEvent>().Where(step => step is not SessionStarted))
        {
            turn.Emit(step);
        }

        return turn;
    }

    private long _lastCard;

    /// <summary>The next card that waits, not the one last answered.</summary>
    private async Task<ApprovalCard> CardAsync(ThreadView view)
    {
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is ApprovalCard card && card.RequestSeq > _lastCard);
        _lastCard = view.Approval!.RequestSeq;
        return view.Approval;
    }

    private async Task AnswerAsync(ApprovalCard card, ApprovalAnswer answer) => (await Threads.AnswerAsync(_thread, card.RequestSeq, answer, note: null, Token)).ShouldBe(AnswerResult.Accepted);

    private async Task RunAllowedAsync()
    {
        await using ThreadView view = await StartAsync();
        await AnswerAsync(await CardAsync(view), ApprovalAnswer.AllowOnce);
        await view.WaitForStateAsync(ThreadState.Done);
    }
}
