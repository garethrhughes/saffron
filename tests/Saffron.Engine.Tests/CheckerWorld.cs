using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>A thread at work in which the test itself asks to run commands, with a provider whose default model passed Saffron's test (feature 0046).</summary>
internal sealed class CheckerWorld : IAsyncDisposable
{
    /// <summary>The exact name replies give the provider's default model.</summary>
    public const string Passed = "fake-1-default";

    /// <summary>Another listed model's, which was never tested.</summary>
    public const string Untested = "fake-1-large";

    /// <summary>A yes under the words there are now (feature 0056, AC-14).</summary>
    public static readonly CheckerChoice Explained = new(Passed, Warned: false) { Explanation = CheckerExplanations.Current };

    private TurnGate _end = new();
    private TaskCompletionSource<(ITurnHost Host, CancellationToken Token)> _working = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _calls;

    /// <summary>The request of the last card given: the view can show it a moment longer than it is there.</summary>
    private long _lastCard;

    public CheckerWorld(TimeProvider? time = null)
    {
        Fixture = new EngineFixture(time);
        Fixture.RegistrySocketFolder = Path.Combine(Fixture.Root, "s");
        Fixture.Programs = new SystemPrograms(() => [], FakeCommandSandbox.HostPlatform, path => path.StartsWith("/usr/bin/", StringComparison.Ordinal));
        Fixture.Provider.Models = [new ModelInfo("fake-large", IsDefault: false) { Model = Untested }, new ModelInfo("fake-default", IsDefault: true) { Model = Passed }];
        Fixture.Provider.Checker = new CheckerSupport(1, [new CheckerTest(Passed, CheckerQuestion.InstructionsId, 1, new DateOnly(2026, 12, 28), Passed: true)])
        {
            CheckedRuntimeVersions = [FakeProvider.TestedVersion],
        };
    }

    public EngineFixture Fixture { get; }

    public ThreadId Thread { get; private set; }

    public ThreadView View { get; private set; } = null!;

    public ThreadEngine Threads => Fixture.Engine.CheckerThreads;

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public static CheckReply Said(string answer, string reason = "It is what the user asked for.", string? model = Passed) =>
        new("{\"does\":\"Something.\",\"answer\":\"" + answer + "\",\"reason\":\"" + reason + "\"}") { Model = model };

    public void Answers(CheckReply? reply) => Fixture.Provider.Checks = (_, _, _) => Task.FromResult(reply);

    /// <param name="before">What the turn's agent did first.</param>
    /// <param name="project">Adds the project the thread is started in, once the engine is up; null for the Scratchpad.</param>
    /// <param name="waits">Whether the turn has come past <paramref name="before"/> when this returns; when not, the checker stays off.</param>
    /// <param name="checker">The user's yes in the new thread's form.</param>
    /// <param name="untested">Sets the model that wasn't tested first.</param>
    /// <param name="explained">Turned on under the words of now, so that some commands run without being looked at (feature 0056).</param>
    /// <param name="on">Whether the checker is turned on before a command is asked for.</param>
    /// <param name="kind">Where a project's thread works.</param>
    public async Task<CheckerWorld> StartAsync(bool on = true, string task = "Please tidy up", Action<FakeTurn>? before = null, Func<Task<string>>? project = null, bool waits = true, CheckerChoice? checker = null, bool untested = false, bool explained = false, string? agent = null, WorkspaceKind kind = WorkspaceKind.Checkout)
    {
        await Fixture.StartAsync();
        if (untested)
        {
            await Fixture.Engine.Providers.SetCheckerModelAsync(new ProviderId("fake"), "fake-large", warned: true, Token);
        }

        ThreadSource source = project is null ? new ScratchpadSource() : new ProjectSource(await project());
        Placement placement = project is null ? new Placement(WorkspaceKind.Scratchpad, null) : new Placement(kind, kind == WorkspaceKind.Worktree ? "main" : null);
        FakeTurn turn = new FakeTurn().Session();
        before?.Invoke(turn);
        Enqueue(turn);
        Thread = (checker is null
            ? await Fixture.Engine.Threads.StartAsync(source, task, placement, agent, Token)
            : await Fixture.Engine.Threads.StartAsync(source, task, placement, agent, origin: null, checker, Token)).ShouldBeOfType<ThreadStarted>().Id;
        View = Fixture.Observe(Thread);
        if (waits)
        {
            await _working.Task.WaitAsync(Patience.Limit, Token);
        }

        if (on && waits)
        {
            await TurnOnAsync(explained: explained);
        }

        return this;
    }

    private void Enqueue(FakeTurn turn)
    {
        TaskCompletionSource<(ITurnHost, CancellationToken)> working = _working;
        turn.Host((host, cancellationToken) =>
        {
            working.TrySetResult((host, cancellationToken));
            return Task.CompletedTask;
        });
        turn.Wait(_end);
        turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        Fixture.Provider.Enqueue(turn);
    }

    /// <summary>Ends the turn, starts Saffron again and sends a message, whose turn is at work when this returns.</summary>
    /// <param name="before">Changes what is stored, once the turn is over.</param>
    public async Task NextTurnAfterARestartAsync(string message, Action? before = null)
    {
        await NextTurnAsync(message, async () =>
        {
            before?.Invoke();
            await View.DisposeAsync();
            await Fixture.RestartAsync();
            View = Fixture.Observe(Thread);
        });
    }

    /// <summary>Ends the turn and sends a message, whose turn is at work when this returns.</summary>
    public async Task NextTurnAsync(string message, Func<Task>? between = null)
    {
        await EndAsync();
        await Fixture.Store.FlushAsync(Token);
        if (between is not null)
        {
            await between();
        }

        (_end, _working) = (new TurnGate(), new(TaskCreationOptions.RunContinuationsAsynchronously));
        Enqueue(new FakeTurn().Session());
        (await Fixture.Engine.Threads.SendAsync(Thread, message, Token)).ShouldBe(SendBlock.None);
        await _working.Task.WaitAsync(Patience.Limit, Token);

        // The view hears of the turn after the engine does. Until then it shows the last turn's end, which a wait for a card would take for this one's.
        await View.WaitForAsync(view => view.Header?.State is ThreadState.Working);
    }

    /// <param name="working">Waits first until the turn has come to where the test asks for commands.</param>
    /// <param name="explained">Under the words of now (feature 0056, AC-14); otherwise as in every thread from before them.</param>
    public async Task TurnOnAsync(bool working = true, bool explained = false)
    {
        if (working)
        {
            await _working.Task.WaitAsync(Patience.Limit, Token);
        }

        (await Threads.SetCheckerAsync(Thread, explained ? Explained : new CheckerChoice(Passed, Warned: false), Token)).ShouldBe(CheckerSwitchResult.Done);
    }

    public async Task<CommandReply> RunAsync(string command, bool network = false, string? reason = "To do it", CancellationTokenSource? runtime = null)
    {
        (ITurnHost host, CancellationToken turn) = await _working.Task;
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(turn, runtime?.Token ?? CancellationToken.None);
        return await host.RunCommandAsync(FakeAsk.Command("c" + Interlocked.Increment(ref _calls), command, reason, network ? PermissionFlags.Network : PermissionFlags.None).Request, timeout: null, either.Token);
    }

    /// <summary>The turn at work, for what isn't a command.</summary>
    public async Task<ITurnHost> HostAsync() => (await _working.Task).Host;

    /// <summary>Asks for a command that comes to the user, and gives the card.</summary>
    public async Task<(Task<CommandReply> Reply, ApprovalCard Card)> CardAsync(string command, bool network = false)
    {
        Task<CommandReply> reply = RunAsync(command, network);
        await View.WaitWhileAtWorkAsync(seen => seen.Approval is ApprovalCard card && card.Input == command && card.RequestSeq > _lastCard);
        _lastCard = View.Approval!.RequestSeq;
        return (reply, View.Approval);
    }

    /// <summary>Programs of these names that say what they were run with: no test builds anything.</summary>
    public void StandIn(params string[] names)
    {
        string folder = Path.Combine(Fixture.Root, "stand-ins");
        Directory.CreateDirectory(folder);
        foreach (string name in names)
        {
            string program = Path.Combine(folder, name);
            File.WriteAllText(program, "#!/bin/sh\necho \"${0##*/} $*\"\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Fixture.CommandSandbox.Programs = folder;
    }

    /// <summary>Gives the user an agent, <c>runner</c>, with a skill that asks before its scripts run. Before the engine is started.</summary>
    /// <returns>The skill's folder in the thread's run folder, which is known before there is a thread.</returns>
    public string AskingSkill(string agent = "runner", string? returns = null)
    {
        Fixture.HomeDirectory = Path.Combine(Fixture.Root, "home");
        Fixture.Paths.OnlyRunFolder = "run";
        string root = Path.Combine(Fixture.HomeDirectory, Saffron.Contracts.Hosting.AppIdentity.GlobalFolderName);
        WorkflowFiles.Write(Path.Combine(root, "agents", agent + ".md"), $"---\nname: {agent}\ndescription: Runs it.\ntools: [Read, Bash]\nskills: [kit]\n{returns}---\n\nRun it.\n");
        WorkflowFiles.Write(Path.Combine(root, "skills", "kit", "SKILL.md"), "---\nname: kit\ndescription: Talk less.\n---\n\nFew words.\n");
        WorkflowFiles.Write(Path.Combine(root, "skills", "kit", "scripts", "tidy.sh"), "#!/bin/sh\n");
        return Path.Combine(Fixture.Paths.RunDirectory(string.Empty), "skills", "kit");
    }

    /// <summary>Who decided each command and by which rule, in order.</summary>
    public List<string> Decisions() => Fixture.Column("SELECT json_extract(payload_json, '$.by') || ' ' || coalesce(json_extract(payload_json, '$.rule'), '') FROM event WHERE kind = 'decision' ORDER BY seq");

    /// <summary>The codes on the thread's requests to the user, in order.</summary>
    public List<string> Codes() => Fixture.Column("SELECT coalesce(json_extract(payload_json, '$.checker'), 'absent') FROM event WHERE kind = 'request' ORDER BY seq");

    /// <summary>Adds a project whose folder is a repository.</summary>
    /// <param name="commands">Its <c>.saffron/commands.yml</c>, if it has one.</param>
    public async Task<string> ProjectAsync(string? commands = null)
    {
        string folder = Path.Combine(Fixture.Root, "projects", "plain");
        string common = Path.Combine(folder, ".git");
        Directory.CreateDirectory(folder);
        if (commands is not null)
        {
            WorkflowFiles.Write(Path.Combine(folder, Saffron.Contracts.Hosting.AppIdentity.ProjectFolderName, "commands.yml"), commands);
        }

        Fixture.Git.AddRepository(folder, new Saffron.Core.Git.RepositoryFacts(folder, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
        return ((ProjectAdded)await Fixture.Engine.Workspace.AddProjectAsync(folder, Token)).ProjectId;
    }

    public Task<AnswerResult> AnswerAsync(ApprovalCard card, ApprovalAnswer answer) => Fixture.Engine.Threads.AnswerAsync(Thread, card.RequestSeq, answer, note: null, Token);

    public async Task EndAsync()
    {
        _end.Release();
        await View.WaitForStateAsync(ThreadState.Done);
    }

    public string Log() => string.Concat(Directory.GetFiles(Fixture.LogDirectory).Select(file =>
    {
        using FileStream open = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(open);
        return reader.ReadToEnd();
    }));

    public async ValueTask DisposeAsync()
    {
        _end.Release();
        if (View is not null)
        {
            await View.DisposeAsync();
        }

        await Fixture.DisposeAsync();
    }
}
