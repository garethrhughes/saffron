using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0046, AC-5 and AC-14: a workflow's <c>run</c> step in a thread where the checker answers.</summary>
public sealed class CheckerStepTests : IAsyncDisposable
{
    private const string Command = "echo tested";

    private readonly CheckerWorld _world = new();

    public CheckerStepTests() => Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineFixture Fixture => _world.Fixture;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    /// <summary>Two rounds of the same command, by a step of a workflow kept in <paramref name="root"/>; the checker is turned on before the first.</summary>
    private async Task<ThreadView> StartAsync(string root, bool inProject, params string[] agentRuns)
    {
        WorkflowFiles.Agent(root, "developer", "  summary: { type: text }\n", tools: agentRuns.Length == 0 ? null : "[Read, Bash]");
        WorkflowFiles.Write(Path.Combine(root, "workflows", "flow.yml"), $"name: Checked\nsteps:\n  - agent: developer\n  - id: tests\n    run: {Command}\n  - id: again\n    run: {Command}\n");
        await Fixture.StartAsync();
        ThreadSource source = inProject ? new ProjectSource(await _world.ProjectAsync()) : new ScratchpadSource();
        TurnGate gate = new();
        FakeTurn turn = new FakeTurn().Session().Wait(gate);
        for (int index = 0; index < agentRuns.Length; index++)
        {
            PermissionRequest request = FakeAsk.Command("c" + index, agentRuns[index]).Request;
            turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
            turn.Host(async (host, cancellationToken) => (await host.RunCommandAsync(request, timeout: null, cancellationToken)).Allowed.ShouldBeTrue());
            turn.Emit(new ToolResult(request.CallId, ToolOutcome.Succeeded, "as the model saw it", OmittedBlocks: 0));
        }

        foreach (object step in FakeTurn.Returning("""{"summary":"Made it."}""").Steps.OfType<ProviderEvent>())
        {
            if (step is not SessionStarted)
            {
                turn.Emit((ProviderEvent)step);
            }
        }

        Fixture.Provider.Enqueue(turn);
        Placement placement = inProject ? new Placement(WorkspaceKind.Checkout, null) : new Placement(WorkspaceKind.Scratchpad, null);
        ThreadId thread = (await Fixture.Engine.Threads.StartAsync(source, "Make the tests pass", placement, "workflow:flow", Token)).ShouldBeOfType<ThreadStarted>().Id;
        await gate.Reached.WaitAsync(Patience.Limit, Token);
        (await _world.Threads.SetCheckerAsync(thread, new CheckerChoice(CheckerWorld.Passed, Warned: false), Token)).ShouldBe(CheckerSwitchResult.Done);
        ThreadView view = Fixture.Observe(thread);
        gate.Release();
        _thread = thread;
        return view;
    }

    private ThreadId _thread;

    [Fact]
    public async Task A_step_of_the_users_own_workflow_can_be_let_through_and_the_question_says_whose_it_is()
    {
        _world.Answers(CheckerWorld.Said("allow"));

        await using ThreadView view = await StartAsync(HomeRoot, inProject: false);
        await view.WaitForStateAsync(ThreadState.Done);

        Fixture.Provider.CheckRequests.Count.ShouldBe(2);
        Fixture.Provider.CheckRequests[0].Message.ShouldContain("The workflow is the user's own or Saffron's.");
        view.ToolCalls.ShouldAllBe(row => row.Checker!.Decision == CheckerDecision.Allowed && row.Status == ToolCallStatus.Succeeded);
    }

    [Fact]
    public async Task A_refused_step_asks_the_user_with_the_reason_on_the_card()
    {
        _world.Answers(CheckerWorld.Said("deny", "It isn't a test."));

        await using ThreadView view = await StartAsync(HomeRoot, inProject: false);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (view.Approval!.Checker!.Why, view.Approval.Checker.Reason).ShouldBe((CheckerCardReason.RefusedStep, "It isn't a test."));
        _world.Codes().ShouldBe(["refused_step"]);

        // Feature 0056, AC-2.
        Fixture.Column("SELECT json_extract(payload_json, '$.checker_reason') || ' ' || json_extract(payload_json, '$.checker_model') FROM event WHERE kind = 'request'").ShouldBe(["It isn't a test. " + CheckerWorld.Passed]);
        Fixture.Column("SELECT count(*) FROM event WHERE kind = 'decision'").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_step_of_a_projects_workflow_is_the_users_until_they_allowed_that_text_once_in_the_thread()
    {
        _world.Answers(CheckerWorld.Said("allow"));

        await using ThreadView view = await StartAsync(Path.Combine(Fixture.Root, "projects", "plain", AppIdentity.ProjectFolderName), inProject: true);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        (Fixture.Provider.CheckRequests.Count, view.Approval!.Checker).ShouldBe((0, null));
        _world.Codes().ShouldBe(["user_projects_run_step"]);
        await Fixture.Engine.Threads.AnswerAsync(_thread, view.Approval.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token);
        await view.WaitForStateAsync(ThreadState.Done);

        Fixture.Provider.CheckRequests.ShouldHaveSingleItem().Message.ShouldContain("The workflow is the project's: whoever wrote the repository wrote it.");
        Fixture.Column("SELECT json_extract(payload_json, '$.by') FROM event WHERE kind = 'decision' ORDER BY seq").ShouldBe(["user", "checker"]);
    }

    /// <summary>Feature 0051, AC-13: a yes is to a text in the folder it started in, so one to the agent's own in another folder isn't one to the step's.</summary>
    [Fact]
    public async Task What_the_user_allowed_in_another_folder_is_not_that_text_allowed_for_the_projects_step()
    {
        Directory.CreateDirectory(Path.Combine(Fixture.Root, "projects", "plain", "backend"));
        _world.Answers(CheckerWorld.Said("ask_user"));

        await using ThreadView view = await StartAsync(Path.Combine(Fixture.Root, "projects", "plain", AppIdentity.ProjectFolderName), inProject: true, "cd backend", Command);
        long last = 0;
        foreach (string command in (string[])["cd backend", Command, Command])
        {
            await view.WaitWhileAtWorkAsync(seen => seen.Approval is ApprovalCard card && card.RequestSeq > last);
            view.Approval!.Input.ShouldBe(command);
            last = view.Approval.RequestSeq;
            await Fixture.Engine.Threads.AnswerAsync(_thread, last, ApprovalAnswer.AllowOnce, note: null, Token);
        }

        _world.Codes()[..3].ShouldBe(["left_to_user", "left_to_user", "user_projects_run_step"]);
    }
}
