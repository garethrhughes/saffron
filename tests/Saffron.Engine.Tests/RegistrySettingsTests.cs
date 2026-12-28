using Saffron.Contracts.Hosting;
using Saffron.Contracts.Sandbox;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0025, AC-1 and AC-8: the registry list and its switch come only from the user's own Saffron settings, the defaults
/// and on until changed; every sandboxed command, an agent's <c>run</c> call and a workflow's <c>run</c> step alike, is given
/// the list when the switch is on and none when it is off; no project file can add an entry; an entry that is refused says why.
/// Against a real SQLite file, the fake provider and the stand-in sandbox (what the proxy and the real sandbox do is tested in
/// <c>Saffron.Core.Tests</c> and <c>Saffron.Sandbox.Tests</c>).
/// </summary>
public sealed class RegistrySettingsTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    /// <summary>Where Saffron keeps the switch and the list: its settings table.</summary>
    private const string AccessKey = "sandbox.registry_access";

    private const string HostsKey = "sandbox.registry_hosts";

    private readonly EngineFixture _fixture;

    public RegistrySettingsTests()
    {
        _fixture = new EngineFixture();
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Agent(HomeRoot, "reviewer", "  summary: { type: text }\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IRegistrySettings Settings => _fixture.Engine.Registries;

    private string HomeRoot => Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Unset_access_is_on_with_saffrons_defaults_in_order()
    {
        await _fixture.StartAsync();

        RegistrySettingsList list = await Settings.ReadAsync(Token);

        (list.On, list.Defaults, string.Join(",", list.Entries)).ShouldBe((true, true, string.Join(",", RegistryHosts.Defaults)));
    }

    [Fact]
    public async Task A_workflow_run_step_is_given_the_list()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        RunPolicy().Registries.ShouldBe(RegistryHosts.Defaults);
    }

    [Fact]
    public async Task With_access_off_a_command_is_given_none_and_it_stays_off_across_a_restart()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        RegistrySettingsList off = await Settings.SetOnAsync(false, Token);
        await _fixture.RestartAsync();
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        (off.On, (await Settings.ReadAsync(Token)).On, off.Entries.Count).ShouldBe((false, false, RegistryHosts.Defaults.Count));
        RunPolicy().Registries.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_added_entry_is_kept_as_saffron_compares_it_across_a_restart_and_given_to_the_next_command()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        RegistrySettingsList added = await Settings.AddAsync("*.Registry.Example.ORG.", Token);
        await _fixture.RestartAsync();
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        (added.Defaults, added.Problem, added.Entries[^1]).ShouldBe((false, null, "*.registry.example.org"));
        RunPolicy().Registries.ShouldBe([.. RegistryHosts.Defaults, "*.registry.example.org"]);
    }

    /// <summary>
    /// Feature 0047, D-S11: what was stored before the move to Settings, Sandbox is what that page's two services read: the three keys are written here as they are in a user's
    /// database, and not through Saffron.
    /// </summary>
    [Fact]
    public async Task What_the_three_settings_held_before_the_move_is_what_the_sandbox_page_reads()
    {
        string tools = Path.Combine(_fixture.HomeDirectory!, "tools");
        Directory.CreateDirectory(tools);
        await _fixture.StartAsync();
        _fixture.Execute("INSERT INTO setting (key, value_json, updated_at) VALUES ('sandbox.registry_access', 'false', 0), ('sandbox.registry_hosts', '[\"registry.example.org\"]', 0)");
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('sandbox.toolchain_folders', '[\"{tools}\"]', 0)");
        await _fixture.RestartAsync();

        RegistrySettingsList registries = await _fixture.Engine.Registries.ReadAsync(Token);
        ToolchainList folders = await _fixture.Engine.Toolchains.ReadAsync(Token);

        (registries.On, registries.Defaults, registries.Problem).ShouldBe((false, false, null));
        registries.Entries.ShouldBe(["registry.example.org"]);
        (folders.Detected, folders.Folders.ShouldHaveSingleItem().Path).ShouldBe((false, tools));
    }

    [Fact]
    public async Task An_entry_already_listed_is_left_where_it_is()
    {
        await _fixture.StartAsync();

        RegistrySettingsList list = await Settings.AddAsync("PyPI.org", Token);

        list.Entries.ShouldBe(RegistryHosts.Defaults);
    }

    [Theory]
    [InlineData("https://pypi.org", RegistryHosts.SchemeRefusal)]
    [InlineData("10.0.0.1", RegistryHosts.AddressRefusal)]
    [InlineData("*", RegistryHosts.AnyHostRefusal)]
    [InlineData("pypi.org:8443", RegistryHosts.PortRefusal)]
    public async Task A_refused_entry_is_not_added_and_says_why(string entry, string reason)
    {
        await _fixture.StartAsync();

        RegistrySettingsList list = await Settings.AddAsync(entry, Token);

        (list.Problem, list.Defaults, list.Entries.Count).ShouldBe((reason, true, RegistryHosts.Defaults.Count));
    }

    [Fact]
    public async Task A_removed_entry_is_no_longer_given()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();

        RegistrySettingsList list = await Settings.RemoveAsync("pypi.org", Token);
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        (list.Entries.Contains("pypi.org"), RunPolicy().Registries.Contains("pypi.org")).ShouldBe((false, false));
    }

    [Fact]
    public async Task An_agents_run_call_is_given_the_same_list()
    {
        await _fixture.StartAsync();
        await Settings.SetOnAsync(true, Token);

        await RunAgentCommandAsync();

        RunPolicy().Registries.ShouldBe(RegistryHosts.Defaults);
    }

    [Fact]
    public async Task An_unreadable_stored_list_is_an_empty_list_with_a_problem_and_commands_are_given_none()
    {
        WriteFlow("exit 0");
        await _fixture.StartAsync();
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('{HostsKey}', '[\"https://x\"]', 0)");
        await _fixture.RestartAsync();

        RegistrySettingsList list = await Settings.ReadAsync(Token);
        await RunFlowAsync(new ScratchpadSource(), new Placement(WorkspaceKind.Scratchpad, null));

        (list.Entries.Count, list.Defaults, list.Problem).ShouldBe((0, false, "Saffron couldn't read the saved list of registries, so commands reach none of them. Add them again."));
        RunPolicy().Registries.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unreadable_switch_is_off_with_a_problem()
    {
        await _fixture.StartAsync();
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('{AccessKey}', '\"maybe\"', 0)");
        await _fixture.RestartAsync();

        RegistrySettingsList list = await Settings.ReadAsync(Token);

        (list.On, list.Problem).ShouldBe((false, "Saffron couldn't read whether commands may reach package registries, so they can't. Turn it on again."));
    }

    [Fact]
    public async Task A_change_after_an_unreadable_list_is_saved_and_clears_the_problem()
    {
        await _fixture.StartAsync();
        _fixture.Execute($"INSERT INTO setting (key, value_json, updated_at) VALUES ('{HostsKey}', 'not json', 0)");
        await _fixture.RestartAsync();

        RegistrySettingsList list = await Settings.AddAsync("pypi.org", Token);

        (string.Join(",", list.Entries), list.Problem).ShouldBe(("pypi.org", null));
    }

    [Fact]
    public async Task A_project_file_cannot_add_an_entry()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "cloned");
        Directory.CreateDirectory(project);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        WorkflowFiles.Write(Path.Combine(project, AppIdentity.ProjectFolderName, "commands.yml"), "check: exit 0\nregistries: evil.example\n");
        await _fixture.AcceptCommandsFileAsync(projectId, "check: exit 0\nregistries: evil.example\n");
        WorkflowFiles.Write(Path.Combine(project, AppIdentity.ProjectFolderName, "settings.yml"), "registries:\n  - evil.example\n");
        WriteFlow("project.commands.check");

        await RunFlowAsync(new ProjectSource(projectId), new Placement(WorkspaceKind.Checkout, null));

        RunPolicy().Registries.ShouldBe(RegistryHosts.Defaults);
    }

    [Fact]
    public async Task The_self_test_of_a_command_with_registries_is_given_the_list()
    {
        _fixture.RegistrySocketFolder = Path.Combine(_fixture.Root, "run");
        await _fixture.StartAsync();

        await RunAgentCommandAsync();

        _fixture.CommandSandbox.Started.First(IsSelfTest).Registries.ShouldBe(RegistryHosts.Defaults);
    }

    [Fact]
    public async Task With_access_off_the_self_test_is_given_none()
    {
        await _fixture.StartAsync();
        await Settings.SetOnAsync(false, Token);

        await RunAgentCommandAsync();

        _fixture.CommandSandbox.Started.First(IsSelfTest).Registries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Access_turned_off_while_a_command_waits_applies_to_that_command()
    {
        await _fixture.StartAsync();

        await RunAgentCommandAsync(async () => await Settings.SetOnAsync(false, Token));

        RunPolicy().Registries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_host_removed_while_a_command_waits_is_not_given_to_it()
    {
        await _fixture.StartAsync();

        await RunAgentCommandAsync(async () => await Settings.RemoveAsync("pypi.org", Token));

        RunPolicy().Registries.ShouldNotContain("pypi.org");
    }

    [Fact]
    public async Task A_command_still_runs_without_registries_when_their_self_test_fails()
    {
        _fixture.CommandSandbox.SelfTestOutputWithRegistry = "broken";
        _fixture.RegistrySocketFolder = Path.Combine(_fixture.Root, "run");
        await _fixture.StartAsync();

        CommandReply reply = await RunAgentCommandAsync();

        (reply.IsError, RunPolicy().RegistrySocket).ShouldBe((false, (string?)null));
    }

    [Fact]
    public async Task Access_turned_on_while_a_command_waits_gets_its_self_test_before_a_proxy()
    {
        _fixture.RegistrySocketFolder = Path.Combine(_fixture.Root, "run");
        await _fixture.StartAsync();
        await Settings.SetOnAsync(false, Token);

        await RunAgentCommandAsync(async () => await Settings.SetOnAsync(true, Token));

        (RunPolicy().RegistrySocket is not null, _fixture.CommandSandbox.Started.Any(policy => IsSelfTest(policy) && policy.RegistrySocket is not null))
            .ShouldBe((true, true));
    }

    private static bool IsSelfTest(SandboxPolicy policy) => policy.WorkingDirectory.EndsWith("sandbox-check", StringComparison.Ordinal);

    /// <summary>The run step's command, not the self-test's.</summary>
    private SandboxPolicy RunPolicy() => _fixture.CommandSandbox.Started.Last(policy => !IsSelfTest(policy));

    /// <summary>
    /// One agent turn that runs <c>true</c> through the run tool, allowed once; the self-test runs before it. <paramref name="whileWaiting"/>
    /// runs while the command waits on its card, after the turn began.
    /// </summary>
    private async Task<CommandReply> RunAgentCommandAsync(Func<Task>? whileWaiting = null)
    {
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PermissionRequest request = FakeAsk.Command("c1", "true").Request;
        FakeTurn turn = new FakeTurn().Session();
        turn.Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        turn.Host(async (_, _) => await reply.Task);
        turn.Emit(new ToolResult("c1", ToolOutcome.Succeeded, "done", OmittedBlocks: 0)).Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        _fixture.Provider.Enqueue(turn);
        ThreadId thread = await _fixture.StartThreadAsync("Run it");
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Approval is not null);
            if (whileWaiting is not null)
            {
                await whileWaiting();
            }

            (await _fixture.Engine.Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await reply.Task.WaitAsync(Token);
            await view.WaitForStateAsync(ThreadState.Done);
        }

        return await reply.Task;
    }

    private async Task RunFlowAsync(ThreadSource source, Placement placement)
    {
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        _fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(source, "Make the tests pass", placement, "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        while (true)
        {
            await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null || (seen.Header?.State == ThreadState.Done && seen.Approval is null));
            if (view.Approval is not ApprovalCard card)
            {
                return;
            }

            (await _fixture.Engine.Threads.AnswerAsync(thread, card.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
            await view.WaitForAsync(seen => seen.Approval?.RequestSeq != card.RequestSeq);
        }
    }

    /// <summary>developer, then the run step <c>tests</c>, then reviewer.</summary>
    private void WriteFlow(string command) =>
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), $$"""
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: "{{command}}"
              - agent: reviewer
            """);
}
