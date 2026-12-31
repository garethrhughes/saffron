using System.Runtime.Versioning;
using System.Text.Json;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0051, AC-30: a repository of six Node projects, one with a workspace, under a .NET solution, with an ignored folder and a submodule, through the engine with Saffron's
/// real git and its own finder. The programs its checks run are stand-ins that note where they were started.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class RepositoryCheckTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";
    private const string Node = """{ "scripts": { "test": "x" } }""";
    private static readonly string[] Nodes = ["backend", "frontend", "infra", "mcp", "scripts", "site"];

    private readonly RealGitWorld _world = new(realDetector: true);
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _starts;

    public RepositoryCheckTests()
    {
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        Fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        _starts = Path.Combine(_world.Root, "starts");
        string programs = Path.Combine(_world.Root, "programs");
        Directory.CreateDirectory(programs);

        // Where it was started, below the thread's folder; and mcp/ has a test that fails until the agent mends it.
        StandInExecutable.Write(Path.Combine(programs, "npm"), $"#!/bin/sh\n[ \"$1\" = test ] || exit 0\necho \"${{PWD##*/}}\" >> '{_starts}'\nif [ \"${{PWD##*/}}\" = mcp ] && [ ! -e mended ]; then echo 'not ok 1 - broken'; echo '# fail 1'; exit 1; fi\necho 'ok 1 - fine'\n");
        StandInExecutable.Write(Path.Combine(programs, "dotnet"), $"#!/bin/sh\nif [ \"$1\" = test ]; then echo dotnet >> '{_starts}'; fi\n");
        Fixture.CommandSandbox.Programs = programs;
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
    }

    private EngineFixture Fixture => _world.Fixture;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task A_round_checks_the_two_projects_that_changed_and_the_last_one_all_of_them_with_one_card_and_a_result_that_names_them()
    {
        MakeRepository();
        Flow("steps:\n  - loop:\n      until: tests.exit_code == 0\n      max_rounds: 3\n      steps:\n        - agent: developer\n        - id: tests\n          run: project.commands.check\n          baseline: baseline\n");
        Fixture.Provider.Enqueue(Turn(folder => File.WriteAllText(Path.Combine(folder, "frontend", "page.js"), "1\n")));
        Fixture.Provider.Enqueue(Turn(folder => File.WriteAllText(Path.Combine(folder, "mcp", "mended"), "1\n")));
        ThreadId thread = await StartAsync("main");
        await using ThreadView view = Fixture.Observe(thread);

        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        ApprovalCard card = view.Approval!;
        card.Lines.Select(line => line.Folder).ShouldBe(["", .. Nodes]);
        card.Lines.Select(line => line.Kind).ShouldBe([".NET", .. Nodes.Select(_ => "Node")]);
        card.Lines.Skip(1).ShouldAllBe(line => line.Line == "npm install --no-package-lock && npm test");
        (await _world.Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null, Fixture.CommandSandbox.NextStart);
        view.Gate!.CheckFailsIn.ShouldBe("1 of 7 projects: mcp/.");
        (await _world.Threads.AnswerGateAsync(thread, view.Gate.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done, Fixture.CommandSandbox.NextStart);

        // Before the change all; in each round the one that was changed and the one that failed, or both once both were; and the rest before the thread goes on.
        File.ReadAllLines(_starts).ShouldBe(["dotnet", .. Nodes, "frontend", "mcp", "frontend", "mcp", "dotnet", "backend", "infra", "scripts", "site"]);

        // AC-33, test 1: every one of them had the thread's own folder as its policy's, wherever it began.
        Fixture.CommandSandbox.Started.Select(policy => policy.WorkingDirectory).Where(folder => !folder.EndsWith("sandbox-check", StringComparison.Ordinal)).Distinct().ShouldBe([_world.WorkingDirectory(thread)]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'request' AND json_array_length(payload_json, '$.lines') = 7").ShouldBe(["1"]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'request' AND json_extract(payload_json, '$.lines') IS NOT NULL").ShouldBe(["1"]);
        string[] summaries = [.. Fixture.Column("SELECT json_extract(payload_json, '$.output.summary') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests' ORDER BY seq")];
        const string NotNow = "Not run this round: the top folder, backend/, infra/, scripts/, site/. Every project's check last ran before the change.";
        summaries.ShouldBe(
        [
            "2 of 7 projects ran: frontend passed, mcp failed (exited 1). Covered: frontend/. Ran for: mcp/. " + NotNow,
            "2 of 7 projects ran: frontend passed, mcp passed. Covered: frontend/, mcp/. " + NotNow,
            "5 of 7 projects ran: the top folder passed, backend passed, infra passed, scripts passed, site passed. Passed before, on the same files: frontend, mcp. "
                + "Covered: the top folder, backend/, frontend/, infra/, mcp/, scripts/, site/. Not known to be covered: site/packages/ui/, a member of site's workspace.",
        ]);

        // A member of site/'s workspace isn't known to run; what git ignores and a submodule are no projects of this repository.
        ToolCallItem row = view.ToolCalls[^1];
        row.Covered!.Lines.ShouldBe(["Passed before, on the same files: frontend, mcp.", "Covered: the top folder, backend/, frontend/, infra/, mcp/, scripts/, site/."]);
        row.Covered.NotLines.ShouldBe(["Not known to be covered: site/packages/ui/, a member of site's workspace."]);
    }

    /// <summary>Infosec M-1 and M-3, with the real look: every check passes, a folder git ignores is named to the user alone, and what is too far down is counted.</summary>
    [Fact]
    public async Task The_name_of_a_folder_that_git_ignores_reaches_no_agent_and_what_can_not_be_seen_is_said()
    {
        MakeRepository();
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n  - agent: developer\n    id: last\n    with:\n      check: tests.summary\n      output: tests.output\n  - report:\n      from: all\n");
        Fixture.Provider.Enqueue(Turn(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "mcp", "mended"), "1\n");
            foreach (string made in (string[])["ignored/client-canary", "site/packages/member-canary", "a/b/c/d/e"])
            {
                Directory.CreateDirectory(Path.Combine(folder, made));
                File.WriteAllText(Path.Combine(folder, made, "package.json"), Node);
            }
        }));
        Fixture.Provider.Enqueue(Turn(_ => { }));
        ThreadId thread = await StartAsync("main");
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        (await _world.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null, Fixture.CommandSandbox.NextStart);
        (await _world.Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitForStateAsync(ThreadState.Done, Fixture.CommandSandbox.NextStart);

        view.ToolCalls[^1].Covered!.NotLines.ShouldBe(
        [
            "Not covered: ignored/client-canary/ (Node), not among this thread's projects.",
            "Not known to be covered: site/packages/member-canary/, site/packages/ui/, members of site's workspace.",
            "Not covered: 1 folder with project files, too far down.",
        ]);
        string returned = Fixture.Column("SELECT payload_json FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests'").Single();
        returned.ShouldNotContain("canary");
        using JsonDocument kept = JsonDocument.Parse(returned);
        kept.RootElement.GetProperty("output").GetProperty("exit_code").GetInt32().ShouldBe(0);
        kept.RootElement.GetProperty("output").GetProperty("summary").GetString()!.ShouldEndWith(
            "Not covered: 1 folder with project files that isn't among this thread's projects. Not known to be covered: site/packages/ui/, a member of site's workspace. "
            + "Not known to be covered: 1 folder with project files that isn't among this thread's projects. Not covered: 1 folder with project files, too far down.");
        Fixture.Provider.Requests.Count.ShouldBe(2);
        Fixture.Provider.Requests[1].UserMessage.ShouldContain("isn't among this thread's projects");
        Fixture.Provider.Requests.ShouldAllBe(request => !request.UserMessage.Contains("canary", StringComparison.Ordinal));
        string report = Fixture.Column("SELECT json_extract(payload_json, '$.path') FROM event WHERE kind = 'report_written'").Single();
        string written = await File.ReadAllTextAsync(Path.Combine(Fixture.Paths.ReportDirectory(thread.Value), report), Token);
        written.ShouldContain("isn't among this thread's projects");
        written.ShouldNotContain("canary");
    }

    /// <summary>AC-32 and AC-33, test 8: Build with review as it is shipped. The run before the loop's end comes after the review, so what it writes isn't reviewed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Build_with_review_runs_all_of_them_before_its_end_and_its_review_counts_only_while_none_of_them_changed_a_file(bool writes)
    {
        MakeRepository();
        Fixture.SaffronRoot = Path.Combine(AppContext.BaseDirectory, "defaults");
        if (writes)
        {
            // backend/'s test adds to a file of the repository each time.
            Write("backend/package.json", """{ "scripts": { "test": "x" } }""");
            Write("backend/runs.txt", "0\n");
            _world.Commit("a test that writes");
            string npm = Path.Combine(_world.Root, "programs", "npm");
            StandInExecutable.Write(npm, (await File.ReadAllTextAsync(npm, Token)).Replace("echo 'ok 1 - fine'", "if [ -e runs.txt ]; then echo again >> runs.txt; fi\necho 'ok 1 - fine'", StringComparison.Ordinal));
        }

        Fixture.Provider.Enqueue(Turn(folder => File.WriteAllText(Path.Combine(folder, "mcp", "mended"), "1\n")));
        Fixture.Provider.Enqueue(FakeTurn.Returning("""{"verdict":"pass","summary":"Reviewed: fine.","findings":[]}"""));
        await _world.StartAsync();
        await _detected.Task.WaitAsync(Token);
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Make it", new Placement(WorkspaceKind.Worktree, "main"), "workflow:build-with-review", AgentOrigin.Saffron, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        (await _world.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null, Fixture.CommandSandbox.NextStart);
        (await _world.Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(GateAnswers.Accept), Token)).ShouldBe(SendBlock.None);
        await view.WaitWhileAtWorkAsync(seen => seen.Header?.PublishStep is not null, Fixture.CommandSandbox.NextStart);

        string[] round = writes ? ["backend", "mcp"] : ["mcp"];
        string[] all = ["dotnet", .. Nodes];
        File.ReadAllLines(_starts).ShouldBe([.. all, .. round, .. all.Except(["mcp"])]);
        Fixture.Provider.Requests.Count.ShouldBe(2);
        (await Fixture.Engine.Commits.ReadStateAsync(thread, Token)).Review.Met.ShouldBe(!writes);
    }

    /// <summary>
    /// Infosec of ce897a38, M-1: a change in a submodule, or in a file git was told not to look at, leaves the tree as it was. mcp/ passed in the round, and is run again all the same.
    /// </summary>
    [Theory]
    [InlineData("submodule", true)]
    [InlineData("skip-worktree", true)]
    [InlineData("assume-unchanged", true)]
    [InlineData("empty submodule", false)]
    public async Task A_project_edited_where_no_snapshot_looks_runs_again_before_the_loop_ends(string where, bool again)
    {
        MakeRepository();
        Write("mcp/local.js", "0\n");
        Write("mcp/mended", "0\n");
        _world.Commit("local");
        _world.PlainGit(_world.Repository, "submodule", "--quiet", "deinit", "-f", "shared");
        string edited = "mcp/local.js";
        if (where == "submodule")
        {
            _world.PlainGit(_world.Repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", Path.Combine(_world.Root, "inner"), "mcp/lib");
            _world.Commit("lib");
            edited = "mcp/lib/package.json";
        }
        else if (again)
        {
            _world.PlainGit(_world.Repository, "update-index", "--" + where, edited);
        }

        Flow("steps:\n  - loop:\n      until: tests.exit_code == 0\n      max_rounds: 2\n      steps:\n        - agent: developer\n        - id: tests\n          run: project.commands.check\n        - agent: developer\n          id: tidy\n");
        Fixture.Provider.Enqueue(Turn(folder => File.WriteAllText(Path.Combine(folder, "mcp", "page.js"), "1\n")));
        Fixture.Provider.Enqueue(Turn(folder =>
        {
            if (again)
            {
                File.WriteAllText(Path.Combine(folder, edited), "{}\n");
            }
        }));
        ThreadId thread = await StartAsync(new Placement(WorkspaceKind.Checkout, null));
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        (await _world.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done, Fixture.CommandSandbox.NextStart);

        string[] all = ["dotnet", .. Nodes];
        File.ReadAllLines(_starts).ShouldBe(again ? [.. all, .. all, .. all] : [.. all, "mcp", .. all.Except(["mcp"])]);
    }

    /// <summary>AC-33, test 2: the thread's branch begins at a commit from before a project was there.</summary>
    [Fact]
    public async Task A_worktree_whose_commit_lacks_a_project_never_runs_it_and_says_so()
    {
        MakeRepository(before: "mcp");
        Flow("steps:\n  - agent: developer\n  - id: tests\n    run: project.commands.check\n");
        Fixture.Provider.Enqueue(Turn(_ => { }));
        ThreadId thread = await StartAsync("before");
        await using ThreadView view = Fixture.Observe(thread);

        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);
        view.Approval!.Lines.Select(line => line.Folder).ShouldBe(["", .. Nodes.Where(folder => folder != "mcp")]);
        (await _world.Threads.AnswerAsync(thread, view.Approval.RequestSeq, ApprovalAnswer.AlwaysAllow, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        await view.WaitForStateAsync(ThreadState.Done, Fixture.CommandSandbox.NextStart);

        File.ReadAllLines(_starts).ShouldNotContain("mcp");
        Fixture.Column("SELECT json_extract(payload_json, '$.output.exit_code') FROM event WHERE kind = 'step_finished' AND json_extract(payload_json, '$.step') = 'tests'").ShouldBe(["0"]);
        view.ToolCalls[^1].Covered!.NotLines.ShouldContain("Not covered: mcp/ (Node), which wasn't there when this thread started.");
    }

    /// <param name="before">A project that only the last commit has; the branch "before" is without it.</param>
    private void MakeRepository(string? before = null)
    {
        _world.MakeRepository();
        Write("App.slnx", "<Solution><Project Path=\"src/App.Tests/App.Tests.csproj\" /></Solution>");
        Write("src/App.Tests/App.Tests.csproj", "<Project />");
        foreach (string folder in Nodes.Where(folder => folder is not "site" && folder != before))
        {
            Write(folder + "/package.json", Node);
        }

        Write("site/package.json", """{ "scripts": { "test": "x" }, "workspaces": ["packages/*"] }""");
        Write("site/packages/ui/package.json", Node);
        Write("ignored/app/package.json", Node);
        string inner = Path.Combine(_world.Root, "inner");
        Directory.CreateDirectory(inner);
        _world.PlainGit(inner, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(inner, "package.json"), Node);
        _world.PlainGit(inner, "add", "-A");
        _world.PlainGit(inner, "-c", RealGitWorld.Identity, "-c", RealGitWorld.Email, "commit", "-q", "-m", "inner");
        _world.PlainGit(_world.Repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", inner, "shared");
        _world.Commit("projects");
        if (before is not null)
        {
            _world.PlainGit(_world.Repository, "branch", "before");
            Write(before + "/package.json", Node);
            _world.Commit("another");
        }
    }

    private void Write(string path, string text)
    {
        string file = Path.Combine(_world.Repository, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private void Flow(string steps) => WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), "name: Checked\n" + steps);

    private Task<ThreadId> StartAsync(string branch) => StartAsync(new Placement(WorkspaceKind.Worktree, branch));

    private async Task<ThreadId> StartAsync(Placement placement)
    {
        await _world.StartAsync();
        await _detected.Task.WaitAsync(Token);
        return (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Make it", placement, "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
    }

    private FakeTurn Turn(Action<string> change)
    {
        FakeTurn turn = new FakeTurn().Session();
        turn.Host((_, _) =>
        {
            change(Fixture.Provider.Requests[^1].WorkingDirectory);
            return Task.CompletedTask;
        });
        foreach (ProviderEvent step in FakeTurn.Returning(Built).Steps.OfType<ProviderEvent>().Where(step => step is not SessionStarted))
        {
            turn.Emit(step);
        }

        return turn;
    }
}
