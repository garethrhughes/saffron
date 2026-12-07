using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Infosec review of slice 3e, M-1 (a): a project's <c>.saffron/</c> is inside a My-checkout thread's working folder,
/// which its commands can write. Saffron writes a project's agent or skill only while no command runs in that folder, so
/// no command can swap a folder for a link between Saffron's check and its write.
/// </summary>
public sealed class DefinitionSaveLeaseTests : IAsyncDisposable
{
    private const string SkillText = "---\nname: caveman\ndescription: Talk less.\n---\n\nFew words.\n";
    private const string AgentText = "---\nname: developer\ndescription: Builds it.\n---\n\nBuild it.\n";

    private readonly EngineFixture _fixture = new();
    private readonly string _project;
    private readonly string _stop;

    public DefinitionSaveLeaseTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        _project = Path.Combine(_fixture.Root, "projects", "plain");
        Write("skills/caveman/SKILL.md", SkillText);
        Write("skills/caveman/SOURCE.md", "Where it came from.\n");
        Write("agents/developer.md", AgentText);
        _stop = Path.Combine(_fixture.Root, "command-stop");
        NamedPipe.Make(_stop);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private void Write(string relative, string text)
    {
        string file = Path.Combine(_project, AppIdentity.ProjectFolderName, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    [Fact]
    public async Task A_project_skills_file_is_saved_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);
        DefinitionDocument document = (await Threads.ReadSkillFileAsync(place, skill, "SOURCE.md", Token))!;

        (await WaitsForTheCommandAsync(() => Threads.SaveSkillFileAsync(place, skill, "SOURCE.md", "Changed.\n", document.Version, Token), command))
            .ShouldBeOfType<DefinitionSaved>();
    }

    [Fact]
    public async Task A_project_agent_is_saved_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef agent = new(DefinitionKind.Agent, "developer", AgentOrigin.Project);
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(place, agent, Token))!;

        (await WaitsForTheCommandAsync(() => Threads.SaveDefinitionAsync(place, agent, AgentText + "\nMore.\n", document.Version, Token), command))
            .ShouldBeOfType<DefinitionSaved>();
    }

    /// <summary>Review 0001, 3e m3: Add a file holds the project as a save does.</summary>
    [Fact]
    public async Task A_file_is_added_to_a_project_skill_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);

        (await WaitsForTheCommandAsync(() => Threads.AddSkillFileAsync(place, skill, "references/notes.md", Token), command)).ShouldBeOfType<DefinitionSaved>();
    }

    /// <summary>Review 0001, 3e m3: New skill holds the project as a save does.</summary>
    [Fact]
    public async Task A_new_project_skill_is_made_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();

        (await WaitsForTheCommandAsync(() => Threads.NewSkillAsync(place, Token), command)).ShouldBeOfType<DefinitionSaved>();
    }

    /// <summary>Infosec 3e step 2, M-2: a project's skill is read for Export only while no command runs in the project, as Duplicate reads it.</summary>
    [Fact]
    public async Task A_project_skill_is_exported_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);
        string file = Path.Combine(_fixture.HomeDirectory, "caveman.zip");

        Task<SkillExportResult> export = await QueuedAsync(() => Threads.ExportSkillAsync(place, skill, file, Token));

        bool waited = !export.IsCompleted;
        await StopCommandAsync();
        await command.WaitAsync(Patience.Limit, Token);
        (await export.WaitAsync(Patience.Limit, Token)).Exported.ShouldBeTrue();
        waited.ShouldBeTrue();
    }

    /// <summary>
    /// Infosec re-check of 3e step 2, M-1: a command swaps the skill's whole folder for a link while Export waits for the
    /// project; once Export holds it, it looks again and refuses, never zipping what the link reaches.
    /// </summary>
    [Fact]
    public async Task Export_refuses_a_skill_folder_swapped_for_a_link_while_it_waited_for_the_project()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);
        string file = Path.Combine(_fixture.HomeDirectory, "caveman.zip");

        Task<SkillExportResult> export = await QueuedAsync(() => Threads.ExportSkillAsync(place, skill, file, Token));
        export.IsCompleted.ShouldBeFalse("Export did not wait for the project");
        SwapSkillFolderForALink();
        await StopCommandAsync();
        await command.WaitAsync(Patience.Limit, Token);

        SkillExportResult result = await export.WaitAsync(Patience.Limit, Token);
        result.Exported.ShouldBeFalse();
        File.Exists(file).ShouldBeFalse();
    }

    /// <summary>Infosec re-check of 3e step 2, M-1: Duplicate looks again once it holds the project, as Export does.</summary>
    [Fact]
    public async Task Duplicate_refuses_a_skill_folder_swapped_for_a_link_while_it_waited_for_the_project()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);

        Task<DefinitionSaveResult> duplicate = await QueuedAsync(() => Threads.DuplicateSkillAsync(place, skill, Token));
        duplicate.IsCompleted.ShouldBeFalse("Duplicate did not wait for the project");
        SwapSkillFolderForALink();
        await StopCommandAsync();
        await command.WaitAsync(Patience.Limit, Token);

        (await duplicate.WaitAsync(Patience.Limit, Token)).ShouldBeOfType<DefinitionNotSaved>();
        Directory.Exists(Path.Combine(_project, AppIdentity.ProjectFolderName, "skills", "caveman-copy")).ShouldBeFalse();
    }

    /// <summary>The project's caveman folder becomes a link to a folder that holds a secret and a SKILL.md that parses.</summary>
    private void SwapSkillFolderForALink()
    {
        string outside = Path.Combine(_fixture.Root, "secret-home");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "SKILL.md"), SkillText);
        File.WriteAllText(Path.Combine(outside, "id_ed25519"), "PRIVATE KEY\n");
        string folder = Path.Combine(_project, AppIdentity.ProjectFolderName, "skills", "caveman");
        Directory.Move(folder, Path.Combine(_fixture.Root, "caveman-old"));
        Directory.CreateSymbolicLink(folder, outside);
    }

    /// <summary>The save is still waiting while the command runs, and finishes once it ends.</summary>
    private async Task<DefinitionSaveResult> WaitsForTheCommandAsync(Func<Task<DefinitionSaveResult>> act, Task command)
    {
        Task<DefinitionSaveResult> save = await QueuedAsync(act);
        bool waited = !save.IsCompleted;
        await StopCommandAsync();
        await command.WaitAsync(Patience.Limit, Token);
        DefinitionSaveResult result = await save.WaitAsync(Patience.Limit, Token);
        waited.ShouldBeTrue();
        return result;
    }

    /// <summary>
    /// Starts <paramref name="act"/> and returns it once it has either begun to wait for the project's folder (the engine
    /// says so) or finished without waiting: both definite, so no wait gives a broken engine time to finish early (feature 0014).
    /// </summary>
    private async Task<T> QueuedAsync<T>(Func<T> act)
        where T : Task
    {
        TaskCompletionSource queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.FolderQueued = () => queued.TrySetResult();
        T acting = act();
        await Task.WhenAny(acting, queued.Task).WaitAsync(Patience.Limit, Token);
        return acting;
    }

    /// <summary>Lets the command end: it reads a line from the pipe, which it has been waiting on since it started.</summary>
    private Task StopCommandAsync() => NamedPipe.WriteAsync(_stop, "stop\n", Token);

    /// <summary>A My-checkout thread in the project runs a command that keeps going until the test says stop.</summary>
    private async Task<(ProjectSource Place, Task Command)> RunCommandInProjectAsync()
    {
        await _fixture.StartAsync();
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_project, Token)).ProjectId;
        PermissionRequest request = FakeAsk.Command("c1", $"read line < '{_stop}'").Request;
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        _fixture.Provider.Enqueue(turn);

        StartThreadResult started = await Threads.StartAsync(new ProjectSource(projectId), "Run it", new Placement(WorkspaceKind.Checkout, null), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        TaskCompletionSource<Task<int>> program = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.CommandSandbox.NextProgram = program;
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);

        // The sandbox starts the program only once the command holds the folder (feature 0006, section 3.4).
        await program.Task.WaitAsync(Patience.Limit, Token);

        async Task EndAsync()
        {
            await reply.Task;
            await view.WaitForStateAsync(ThreadState.Done);
            await view.DisposeAsync();
        }

        return (new ProjectSource(projectId), EndAsync());
    }
}
