using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>A workflow in the Scratchpad that waits for the user, by a real store, and what an earlier build made of one (issue #76).</summary>
public abstract class WorkflowQuestionWorld : IAsyncDisposable
{
    protected const string Task = "Add a dark theme";
    protected const string Note = "Use the tokens, not raw colours.";
    protected const string Built = """{"summary":"Made it."}""";

    protected const string LoopFirst = """
        name: Loop first
        steps:
          - loop:
              until: check.exit_code == 0
              max_rounds: 1
              steps:
                - id: check
                  run: "exit 1"
          - agent: developer
        """;

    protected const string SignFirst = """
        name: Signed first
        steps:
          - id: check
            run: "true"
          - id: ok
            gate: {}
          - agent: developer
        """;

    protected const string NoneRuns = """
        name: None runs
        steps:
          - id: check
            run: "true"
          - if: check.exit_code == 7
            steps:
              - agent: developer
        """;

    protected const string ReportFirst = """
        name: Report first
        steps:
          - id: check
            run: "true"
          - id: report
            report: {}
          - agent: developer
        """;

    protected const string AgentThenSign = """
        name: Agent first
        steps:
          - agent: developer
          - id: ok
            gate: {}
          - agent: developer
            id: again
        """;


    protected WorkflowQuestionWorld()
    {
        Fixture = new EngineFixture { WrapStore = store => Store = new InterceptingStore(store) };
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
    }

    protected EngineFixture Fixture { get; }

    protected InterceptingStore? Store { get; private set; }

    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    protected IThreadService Threads => Fixture.Engine.Threads;

    protected string HomeRoot => Path.Combine(Fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected async Task DamageAsync(string cursor)
    {
        await Fixture.Engine.StopAsync(Token);
        string before = Cursor();
        Fixture.Execute($"UPDATE thread_workflow SET cursor = {cursor}");
        Cursor().ShouldNotBe(before);
        await Fixture.StartAsync();
    }

    /// <summary>The thread is Failed with no card, and a message is answered by the unreadable copy: no agent is started.</summary>
    protected async Task FailsClosedAsync(ThreadId thread, string words = "Go on")
    {
        int sent = Sent().Length;
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header?.State == ThreadState.Failed);
        view.Gate.ShouldBeNull();
        (await Threads.SendAsync(thread, words, Token)).ShouldBe(SendBlock.None);
        await view.WaitForAsync(seen => seen.Failure?.Kind == RunErrorKind.WorkflowCopyUnreadable && seen.Items.OfType<UserMessageItem>().Last().Text == words);
        Sent().Length.ShouldBe(sent);
    }

    /// <summary>What an earlier build left: it could not read the cursor at a restart, and closed the thread as interrupted.</summary>
    protected async Task FailAsAnEarlierBuildDidAsync(ThreadId thread)
    {
        string cursor = Cursor();
        await DamageAsync("json_set(cursor, '$.last_ran', json('[]'))");
        await StateAsync(thread, ThreadState.Failed);
        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute($"UPDATE thread_workflow SET cursor = '{cursor}'");
        await Fixture.StartAsync();
    }

    /// <summary>What each agent step was sent, after Saffron's preamble.</summary>
    protected string[] Sent() => [.. Fixture.Provider.Requests.Select(request => request.AfterPreamble())];

    protected void Enqueue() => Fixture.Provider.Enqueue(FakeTurn.Returning(Built));

    protected async Task<ThreadId> StartAsync(string flow, bool returns = false)
    {
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), flow);
        await Fixture.StartAsync();
        if (returns)
        {
            Enqueue();
        }

        StartThreadResult result = await Threads.StartAsync(new ScratchpadSource(), Task, new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", Token);
        return result.ShouldBeOfType<ThreadStarted>().Id;
    }

    /// <summary>Allows each command asked about until <paramref name="rested"/>.</summary>
    protected async Task RunCommandsAsync(ThreadId thread, Func<ThreadView, bool> rested)
    {
        await using ThreadView view = Fixture.Observe(thread);
        while (true)
        {
            await view.WaitForAsync(seen => seen.Approval is not null || rested(seen));
            if (view.Approval is not ApprovalCard card)
            {
                return;
            }

            (await Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }

    protected async Task AnswerRoundsAsync(ThreadId thread, RoundsAnswer answer, string? note = null)
    {
        await using ThreadView view = Fixture.Observe(thread);
        // The thread says that it needs the user before its card is shown: the card waits until the question is stored.
        await view.WaitWhileAtWorkAsync(seen => seen.Rounds is not null);
        (await Threads.AnswerRoundsAsync(thread, view.Rounds!.RequestSeq, answer, note, Token)).ShouldBe(SendBlock.None);
    }

    protected async Task AnswerGateAsync(ThreadId thread, string answer)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);
        (await Threads.AnswerGateAsync(thread, view.Gate!.RequestSeq, new GateAnswer(answer), Token)).ShouldBe(SendBlock.None);
    }

    /// <summary>The request the sign-off card names now.</summary>
    protected async Task<long> AskedAsync(ThreadId thread)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Gate is not null);
        return view.Gate!.RequestSeq;
    }

    protected int StepsStarted() => Fixture.Column("SELECT seq FROM event WHERE kind = 'step_started'").Count;

    protected async Task StateAsync(ThreadId thread, ThreadState state)
    {
        await using ThreadView view = Fixture.Observe(thread);
        await view.WaitForStateAsync(state);
    }

    protected string Cursor() => Fixture.Column("SELECT cursor FROM thread_workflow").Single();

    /// <summary>
    /// As <see cref="FailAsAnEarlierBuildDidAsync"/>, and the user then sent each of <paramref name="words"/>, which that build refused
    /// because of the copy: they reached no agent.
    /// </summary>
    protected async Task FailAndRefuseAsAnEarlierBuildDidAsync(ThreadId thread, params string[] words)
    {
        string cursor = Cursor();
        await DamageAsync("json_set(cursor, '$.last_ran', json('[]'))");
        await StateAsync(thread, ThreadState.Failed);
        foreach (string message in words)
        {
            await FailsClosedAsync(thread, message);
        }

        await Fixture.Engine.StopAsync(Token);
        Fixture.Execute($"UPDATE thread_workflow SET cursor = '{cursor}'");
        await Fixture.StartAsync();
    }
}
