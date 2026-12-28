using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Connections;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0040, AC-2 to AC-5, AC-9, AC-12, AC-14, AC-15, AC-17 and AC-28: the page's side of the engine over a real file and database, with servers that do as they are told.</summary>
[SupportedOSPlatform("linux")]
public sealed class ConnectionSettingsServiceTests : IAsyncLifetime
{
    private const string Canary = "made-up-value-55e2";
    private const string Named = "env: [TOKEN]";
    private const string File = "# mine\nconnections:\n  notes:\n    command: \"server\"\n    args: [\"a\"]\n    env: [TOKEN]\n    agents: [assistant]\n    tools:\n      send: ask\n  other:\n    command: x\n";

    private static readonly ConnectionRef Notes = ConnectionRef.User("notes");

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-page-").FullName;
    private readonly InMemorySecretStore _keychain = new();
    private readonly FakeConnectionServers _servers = new();
    private readonly EngineLifecycle _lifecycle = new();
    private readonly LogLines _log = new();
    private readonly List<ConnectionRef> _forgotten = [];
    private readonly List<string> _agentFolders = [];
    private bool _forgets = true;
    private SqliteThreadStore _database = null!;
    private InterceptingStore _store = null!;
    private ConnectionValues _values = null!;
    private ConnectionsStore _definitions = null!;
    private readonly FakeGitTool _git = new();
    private ProjectService _projects = null!;
    private ProjectConnections _projectFiles = null!;
    private ConnectionSettingsService _page = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string FilePath => Path.Combine(_root, AppIdentity.GlobalFolderName, ConnectionsFile.FileName);

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await System.IO.File.WriteAllTextAsync(FilePath, File);
        _database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Path.Combine(_root, "saffron.db") }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        await _database.OpenAsync(Token);
        _store = new InterceptingStore(_database);
        _values = new ConnectionValues(_keychain, _store, TimeProvider.System);
        AgentFolders agents = new(() => _agentFolders);
        _definitions = new ConnectionsStore(new YamlDotNetReader(), _root, agents);
        (_projects, _projectFiles) = ProjectsFixture.Make(_store, _root, _git);
        _page = new ConnectionsPage(new ConnectionsPageParts
        {
            Definitions = _definitions,
            Files = new ConnectionFiles(_definitions, _projectFiles),
            ProjectFiles = _projectFiles,
            Projects = _projects,
            Git = _git,
            Servers = _servers,
            Values = _values,
            Agents = agents,
            SignIns = SignInFixture.Unused(_keychain, _store),
            Time = TimeProvider.System,
            SignInLogger = NullLogger<SignInAttempts>.Instance,
            Tools = new SeenConnectionTools(_store, TimeProvider.System),
            Forget = (gone, _) =>
            {
                _forgotten.AddRange(new[] { Notes, ConnectionRef.User("other") }.Where(gone));
                return Task.FromResult(_forgets);
            },
            Yaml = new YamlDotNetReader(),
            OpenRegular = null,
            HomeDirectory = _root,
            Lifecycle = _lifecycle,
            Logger = _log,
        }).Settings;
        _lifecycle.MarkReady();
    }

    public async ValueTask DisposeAsync()
    {
        await _database.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private Task<string> TextAsync() => System.IO.File.ReadAllTextAsync(FilePath, Token);

    private async Task<string> VersionAsync() => (await _definitions.ReadAsync(Token)).Version;

    private async Task<ConnectionDefinition> DefinitionAsync(string id = "notes") => (await _definitions.ReadAsync(Token)).Find(ConnectionRef.User(id)).ShouldNotBeNull();

    /// <summary>The state as a page that is opened now is first given it.</summary>
    private async Task<ConnectionsState> StateAsync()
    {
        await foreach (ConnectionsState state in _page.ObserveAsync(Token))
        {
            return state;
        }

        throw new InvalidOperationException("There is always a state.");
    }

    private async Task<ConnectionRow> RowAsync(string id = "notes") => (await StateAsync()).Groups[0].Connections.Single(row => row.Ref.Id == id);

    private async Task<ConnectionChange> SaveAsync(string name = "TOKEN", string value = Canary) => await _page.SaveValueAsync(await VersionAsync(), Notes, name, new SecretText(value), Token);

    private async Task StandAsync(ConnectionServerStage stage, string? problem = null, int calls = 0, ConnectionOffer? listed = null, params string[] folders) =>
        _servers.Stand(new ConnectionServerStatus(await DefinitionAsync(), stage, calls) { Problem = problem, Listed = listed, Folders = folders });

    // AC-2

    [Fact]
    public async Task Looking_starts_nothing_reads_no_value_and_shows_no_prompt()
    {
        await SaveAsync();
        _servers.Done.Clear();
        int prompts = _keychain.Prompts.Count;

        ConnectionRow row = await RowAsync();

        row.Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]);
        row.State.ShouldBe(ConnectionRunState.NotRunning);
        (row.Command, row.Arguments.ShouldHaveSingleItem(), row.ToolsListed).ShouldBe(("server", "a", false));
        row.Agents.ShouldBe([ConnectionAgentRef.Assistant]);
        row.Tools.ShouldBe([new ConnectionToolRow("send", "send", "", ConnectionSwitch.Ask, IsOffered: true)]);
        _servers.Done.ShouldBeEmpty();
        _servers.Asked.ShouldBeEmpty();
        _keychain.Reads.ShouldBe(0);
        _keychain.Prompts.Skip(prompts).ShouldBe([SecretPrompt.Never]);
    }

    /// <summary>Nothing of a value goes back to the UI, nor how long it is.</summary>
    [Fact]
    public async Task No_state_and_no_change_holds_a_value_or_its_length()
    {
        ConnectionChange saved = await SaveAsync(value: Canary);
        string whole = JsonSerializer.Serialize(await StateAsync()) + JsonSerializer.Serialize(saved);
        await SaveAsync(value: Canary + Canary);

        whole.ShouldNotContain(Canary);
        (JsonSerializer.Serialize(await StateAsync()) + JsonSerializer.Serialize(saved)).ShouldBe(whole);
    }

    [Fact]
    public async Task The_state_follows_the_file_the_servers_and_the_values()
    {
        await using IAsyncEnumerator<ConnectionsState> states = _page.ObserveAsync(Token).GetAsyncEnumerator(Token);
        async Task<ConnectionRow> UntilAsync(Func<ConnectionRow, bool> so)
        {
            while (true)
            {
                (await states.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
                if (states.Current.Groups[0].Connections.FirstOrDefault(row => row.Ref == Notes) is ConnectionRow row && so(row))
                {
                    return row;
                }
            }
        }

        await UntilAsync(row => row.State == ConnectionRunState.NeedsValue);
        await SaveAsync();
        await UntilAsync(row => row.State == ConnectionRunState.NotRunning);
        await StandAsync(ConnectionServerStage.Starting);
        await UntilAsync(row => row.State == ConnectionRunState.Starting);
        await StandAsync(ConnectionServerStage.Running, calls: 2);
        (await UntilAsync(row => row.State == ConnectionRunState.Running)).CallsRunning.ShouldBe(2);
        await System.IO.File.WriteAllTextAsync(FilePath, File.Replace("\"server\"", "\"another\"", StringComparison.Ordinal), Token);
        (await UntilAsync(row => row.Command == "another")).Values[0].State.ShouldBe(ConnectionValueState.ForAnotherCommand);
    }

    [Fact]
    public async Task A_file_with_a_mistake_is_shown_with_its_line_and_can_not_be_changed()
    {
        await System.IO.File.WriteAllTextAsync(FilePath, File + "    wrong: 1\n", Token);

        ConnectionGroup group = (await StateAsync()).Groups.ShouldHaveSingleItem();

        group.CanChange.ShouldBeFalse();
        group.Problems.ShouldHaveSingleItem().ShouldSatisfyAllConditions(problem => problem.Id.ShouldBe("other"), problem => problem.Line.ShouldBe(12));
        group.Connections.ShouldHaveSingleItem().Ref.ShouldBe(Notes);
        (await _page.SetToolAsync(group.Version, Notes, "send", ConnectionSwitch.Off, definition: null, Token)).ShouldSatisfyAllConditions(change => change.Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem), change => change.Line.ShouldBe(12));
    }

    [Fact]
    public async Task Where_agents_can_write_the_file_nothing_of_it_is_shown_or_changed()
    {
        await SaveAsync();
        _agentFolders.Add(_root);

        ConnectionsState state = await StateAsync();

        state.Groups[0].ShouldSatisfyAllConditions(group => group.CanChange.ShouldBeFalse(), group => group.Connections.ShouldBeEmpty());
        state.Leftovers.ShouldBeEmpty();
        (await _page.RestartAsync(await VersionAsync(), Notes, cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem);
        _servers.Done.ShouldNotContain("start notes");
    }

    // AC-3

    [Fact]
    public async Task Add_writes_the_connection_and_starts_it_once_with_no_agent()
    {
        (await _page.AddAsync(await VersionAsync(), "new", "npx", ["-y", "a package"], [], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        ConnectionDefinition added = await DefinitionAsync("new");
        (added.Command, added.Arguments, added.Agents.Count, added.EnvironmentNames.Count).ShouldBe(("npx", added.Arguments, 0, 0));
        added.Arguments.ShouldBe(["-y", "a package"]);
        _servers.Done.ShouldBe(["start new"]);
        (await TextAsync()).ShouldStartWith(File);
    }

    [Theory]
    [InlineData("notes", ConnectionChangeOutcome.NotAccepted)]
    [InlineData("Not A Name", ConnectionChangeOutcome.NotAccepted)]
    public async Task Add_refuses_a_name_that_is_taken_or_is_none(string id, ConnectionChangeOutcome outcome)
    {
        (await _page.AddAsync(await VersionAsync(), id, "npx", [], [], Token)).Outcome.ShouldBe(outcome);

        (await TextAsync()).ShouldBe(File);
        _servers.Done.ShouldBeEmpty();
    }

    /// <summary>The page says so once, and no press on Start is answered as if it had done something.</summary>
    [Fact]
    public async Task Where_no_server_can_run_the_page_says_so_and_nothing_is_said_to_have_started()
    {
        (await StateAsync()).CanRun.ShouldBeTrue();
        _servers.CanRun = false;

        (await StateAsync()).CanRun.ShouldBeFalse();
        ConnectionChange started = await _page.RestartAsync(await VersionAsync(), Notes, cutOffCalls: true, Token);
        started.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        started.Reason.ShouldNotBeNull().ShouldContain("on this system");
        (await _page.RestartAsync(await VersionAsync(), ConnectionRef.User("nothing"), cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);

        // It is in the file: that was done, and what was not is said beside it.
        ConnectionChange added = await _page.AddAsync(await VersionAsync(), "new", "npx", [], [], Token);
        (added.Outcome, added.Version).ShouldBe((ConnectionChangeOutcome.Done, await VersionAsync()));
        added.Reason.ShouldNotBeNull().ShouldContain("nothing was started");
        (await StateAsync()).Groups[0].Connections.Select(row => row.Ref.Id).ShouldBe(["notes", "other", "new"]);
        _servers.Done.ShouldBeEmpty();
    }

    /// <summary>The page could not show it as it is, so it could never be changed there again.</summary>
    [Theory]
    [InlineData("serv\u202eer", "a")]
    [InlineData("server", "a\nb")]
    [InlineData("server", "a\u200bb")]
    [InlineData("server", "a\rb")]
    public async Task A_command_the_page_could_not_show_is_not_taken_from_it(string command, string argument)
    {
        ConnectionChange added = await _page.AddAsync(await VersionAsync(), "new", command, [argument], [], Token);
        ConnectionChange changed = await _page.SetCommandAsync(await VersionAsync(), Notes, command, ["-v", argument], [], Token);

        foreach (ConnectionChange each in new[] { added, changed })
        {
            each.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
            each.Reason.ShouldNotBeNull().ShouldContain("line break");
        }

        (await TextAsync()).ShouldBe(File);
        _servers.Done.ShouldBeEmpty();
    }

    /// <summary>The file has the name no more and the database refused a word about another value: the value the user wanted gone goes all the same, and they are told that not all was done.</summary>
    [Fact]
    public async Task A_removed_names_value_is_deleted_though_the_others_could_not_be_carried_over()
    {
        await SaveAsync();
        await SaveAsync("OTHER_KEY");
        _store.FailWrite = command => command.Ops.OfType<SetSetting>().Any(setting => setting.Key.EndsWith("/OTHER_KEY", StringComparison.Ordinal));

        ConnectionChange removed = await _page.RemoveValueNameAsync(await VersionAsync(), Notes, "TOKEN", Token);

        (removed.Outcome, removed.Version).ShouldBe((ConnectionChangeOutcome.NotSaved, await VersionAsync()));
        _keychain.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBeNull();
        ConnectionsState state = await StateAsync();
        state.Leftovers.ShouldBeEmpty();
        state.Groups[0].Connections[0].Values.ShouldBe([new ConnectionValueRow("OTHER_KEY", ConnectionValueState.ForAnotherCommand)]);
    }

    /// <summary>AC-10: each change says what the page showed.</summary>
    [Fact]
    public async Task A_change_of_another_content_does_nothing_at_all()
    {
        await SaveAsync();
        string old = await VersionAsync();
        await System.IO.File.AppendAllTextAsync(FilePath, "# more\n", Token);
        string text = await TextAsync();
        _servers.Done.Clear();

        ConnectionChange[] changes =
        [
            await _page.AddAsync(old, "new", "x", [], [], Token), await _page.RemoveAsync(old, Notes, Token), await _page.SetCommandAsync(old, Notes, "y", [], [], Token), await _page.TakeBackFolderAsync(old, Notes, "/x", Token), await _page.SetToolAsync(old, Notes, "send", ConnectionSwitch.Off, definition: null, Token),
            await _page.SetAgentAsync(old, Notes, ConnectionAgentRef.Assistant, given: false, Token), await _page.AllowFolderAsync(old, Notes, "/x", Token),
            await _page.SaveValueAsync(old, Notes, "TOKEN", new SecretText("other"), Token), await _page.UseKeptValuesAsync(old, Notes, Token), await _page.RemoveValueNameAsync(old, Notes, "TOKEN", Token),
            await _page.RestartAsync(old, Notes, cutOffCalls: true, Token),
        ];

        changes.ShouldAllBe(change => change.Outcome == ConnectionChangeOutcome.FileChanged);
        (await TextAsync()).ShouldBe(text);
        _servers.Done.ShouldBeEmpty();
        _keychain.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBe(Canary);
    }

    // AC-4

    [Fact]
    public async Task Restart_says_when_a_call_would_be_cut_off()
    {
        await StandAsync(ConnectionServerStage.Running, calls: 1);

        (await _page.RestartAsync(await VersionAsync(), Notes, cutOffCalls: false, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.CallsRunning);
        _servers.Done.ShouldBeEmpty();
        (await _page.RestartAsync(await VersionAsync(), Notes, cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        _servers.Done.ShouldBe(["start notes"]);
        (await _page.RestartAsync(await VersionAsync(), ConnectionRef.User("gone"), cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    // AC-5

    [Fact]
    public async Task Remove_takes_the_connection_its_server_its_values_and_what_is_kept_of_its_tools()
    {
        await SaveAsync();
        _servers.Done.Clear();

        (await _page.RemoveAsync(await VersionAsync(), Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await TextAsync()).ShouldBe("# mine\nconnections:\n  other:\n    command: x\n");
        _servers.Done.ShouldBe(["forget notes"]);
        _keychain.Count.ShouldBe(0);
        _forgotten.ShouldBe([Notes]);
        (await StateAsync()).Leftovers.ShouldBeEmpty();
    }

    [Fact]
    public async Task Remove_says_when_what_is_kept_of_the_tools_was_not_all_forgotten()
    {
        await SaveAsync();
        _forgets = false;

        ConnectionChange removed = await _page.RemoveAsync(await VersionAsync(), Notes, Token);

        removed.Outcome.ShouldBe(ConnectionChangeOutcome.NotSaved);
        removed.Version.ShouldBe(await VersionAsync());
        (_forgotten.Count, _keychain.Count).ShouldBe((1, 0));
    }

    /// <summary>What can't be deleted is said, listed after the connection is gone, and deleted when the keychain lets it.</summary>
    [Fact]
    public async Task A_value_that_cannot_be_deleted_is_listed_until_it_is()
    {
        await SaveAsync();
        _keychain.Problem = SecretStoreProblem.Locked;

        ConnectionChange removed = await _page.RemoveAsync(await VersionAsync(), Notes, Token);

        (removed.Outcome, removed.Keychain).ShouldBe((ConnectionChangeOutcome.ValueNotDeleted, SecretStoreProblem.Locked));
        _forgotten.ShouldBe([Notes]);
        (await StateAsync()).Leftovers.ShouldBe([new ConnectionLeftover(Notes, "TOKEN")]);
        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotDeleted);

        _keychain.Problem = SecretStoreProblem.None;
        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await StateAsync()).Leftovers.ShouldBeEmpty();
        _keychain.Count.ShouldBe(0);
        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    [Fact]
    public async Task A_value_that_cannot_be_deleted_is_listed_though_its_connection_is_still_there()
    {
        await SaveAsync();
        _keychain.Problem = SecretStoreProblem.Failed;

        ConnectionChange removed = await _page.RemoveValueNameAsync(await VersionAsync(), Notes, "TOKEN", Token);

        (removed.Outcome, removed.Version).ShouldBe((ConnectionChangeOutcome.ValueNotDeleted, await VersionAsync()));
        ConnectionsState state = await StateAsync();
        state.Leftovers.ShouldBe([new ConnectionLeftover(Notes, "TOKEN")]);
        state.Groups[0].Connections[0].Values.ShouldBeEmpty();
        _keychain.Count.ShouldBe(1);
    }

    /// <summary>The value is gone for good, so nothing that can still be refused comes after it.</summary>
    [Fact]
    public async Task When_the_file_cannot_be_written_removing_a_name_leaves_its_value()
    {
        await SaveAsync();
        await StandAsync(ConnectionServerStage.Running);
        _servers.Done.Clear();

        ConnectionChange removed = await UnwritableAsync(async () => await _page.RemoveValueNameAsync(await VersionAsync(), Notes, "TOKEN", Token));

        (removed.Outcome, removed.Version).ShouldBe((ConnectionChangeOutcome.NotWritten, null));
        _keychain.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBe(Canary);
        (await RowAsync()).Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]);
        _servers.Done.ShouldBeEmpty();
    }

    /// <summary>A name the connection lists with no value would stop it: neither is there unless both can be.</summary>
    [Fact]
    public async Task A_value_of_a_new_name_that_is_not_kept_leaves_the_connection_as_it_was()
    {
        await SaveAsync();
        _keychain.Problem = SecretStoreProblem.Locked;
        (await SaveAsync("OTHER_KEY")).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotKept);
        _keychain.Problem = SecretStoreProblem.None;
        (await TextAsync()).ShouldBe(File);

        (await UnwritableAsync(() => SaveAsync("OTHER_KEY"))).Outcome.ShouldBe(ConnectionChangeOutcome.NotWritten);

        (await TextAsync()).ShouldBe(File);
        _keychain.Count.ShouldBe(1);
        ConnectionsState state = await StateAsync();
        state.Leftovers.ShouldBeEmpty();
        state.Groups[0].Connections[0].ShouldSatisfyAllConditions(row => row.State.ShouldBe(ConnectionRunState.NotRunning), row => row.Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]));
    }

    /// <summary>The user isn't asked for the keychain for a name that couldn't be listed.</summary>
    [Fact]
    public async Task Where_a_name_cannot_be_added_the_keychain_is_not_asked()
    {
        const string held = "connections:\n  notes:\n    ? command\n    : server\n";
        await System.IO.File.WriteAllTextAsync(FilePath, held, Token);

        (await SaveAsync()).Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);

        _keychain.Prompts.ShouldBeEmpty();
    }

    private async Task<ConnectionChange> UnwritableAsync(Func<Task<ConnectionChange>> change)
    {
        string folder = Path.GetDirectoryName(FilePath)!;
        UnixFileMode mode = System.IO.File.GetUnixFileMode(folder);
        System.IO.File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            return await change();
        }
        finally
        {
            System.IO.File.SetUnixFileMode(folder, mode);
        }
    }

    [Fact]
    public async Task A_connection_that_cannot_be_taken_out_of_the_file_loses_nothing()
    {
        await SaveAsync();
        string held = "connections:\n  ? notes\n  : command: server\n    args: [a]\n    env: [TOKEN]\n";
        await System.IO.File.WriteAllTextAsync(FilePath, held, Token);
        _servers.Done.Clear();

        (await _page.RemoveAsync(await VersionAsync(), Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);

        (await TextAsync()).ShouldBe(held);
        _servers.Done.ShouldBeEmpty();
        _keychain.Count.ShouldBe(1);
        _forgotten.ShouldBeEmpty();
    }

    /// <summary>AC-12: the user took the connection out of the file by hand.</summary>
    [Fact]
    public async Task Values_of_a_connection_or_a_name_that_is_gone_from_the_file_are_listed()
    {
        await SaveAsync();
        await System.IO.File.WriteAllTextAsync(FilePath, File.Replace("[TOKEN]", "[]", StringComparison.Ordinal), Token);
        (await StateAsync()).Leftovers.ShouldBe([new ConnectionLeftover(Notes, "TOKEN")]);

        await System.IO.File.WriteAllTextAsync(FilePath, "connections: {}\n", Token);
        (await StateAsync()).Leftovers.ShouldBe([new ConnectionLeftover(Notes, "TOKEN")]);

        await System.IO.File.WriteAllTextAsync(FilePath, "connections: [\n", Token);
        (await StateAsync()).Leftovers.ShouldBeEmpty();
    }

    // The switches and the agents

    [Fact]
    public async Task A_tool_is_set_when_the_file_or_the_server_names_it()
    {
        (await _page.SetToolAsync(await VersionAsync(), Notes, "find", ConnectionSwitch.Allow, definition: null, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        (await _page.SetToolAsync(await VersionAsync(), Notes, "send", ConnectionSwitch.Off, definition: null, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        await StandAsync(ConnectionServerStage.Running, listed: new ConnectionOffer(Notes, [FakeConnectionServers.Tool("notes", "find", "Finds \u202e it.") with { DescriptionIsCut = true }], null, 3, Incomplete: true));

        (await _page.SetToolAsync(await VersionAsync(), Notes, "find", ConnectionSwitch.Ask, definition: null, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await TextAsync()).ShouldNotContain("find");
        (await _page.SetToolAsync(await VersionAsync(), Notes, "find", ConnectionSwitch.Allow, definition: null, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        ConnectionRow row = await RowAsync();
        row.Tools.ShouldBe([new ConnectionToolRow("find", "find", "Finds \ufffd it.", ConnectionSwitch.Allow, IsOffered: true) { Definition = "definition", DescriptionIsCut = true }, new ConnectionToolRow("send", "send", "", ConnectionSwitch.Off, IsOffered: false)]);
        (row.ToolsListed, row.ToolsLeftOut, row.HasMoreTools).ShouldBe((true, 3, true));
    }

    /// <summary>A carriage return that ends no line can hide what was before it, so it is still drawn as a character that can't be seen.</summary>
    [Fact]
    public async Task A_description_with_Windows_line_ends_is_drawn_in_lines()
    {
        await StandAsync(ConnectionServerStage.Running, listed: new ConnectionOffer(Notes, [FakeConnectionServers.Tool("notes", "find", "Finds it.\r\nFast.\rSlow.\r\r\n")], null));

        (await RowAsync()).Tools.Single(tool => tool.Tool == "find").Description.ShouldBe("Finds it.\nFast.\ufffdSlow.\ufffd\n");
    }

    /// <summary>What another command's server listed is another program's.</summary>
    [Fact]
    public async Task A_tool_that_only_another_command_listed_cannot_be_set()
    {
        ConnectionOffer listed = new(Notes, [FakeConnectionServers.Tool("notes", "find")], null);
        _servers.Stand(new ConnectionServerStatus(await DefinitionAsync() with { Command = "before" }, ConnectionServerStage.Gone, 0) { Listed = listed });

        (await _page.SetToolAsync(await VersionAsync(), Notes, "find", ConnectionSwitch.Off, definition: null, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);

        (await TextAsync()).ShouldBe(File);
        (await RowAsync()).ShouldSatisfyAllConditions(row => row.ToolsListed.ShouldBeFalse(), row => row.Tools.Select(tool => tool.Tool).ShouldBe(["send"]));
    }

    /// <summary>The page need not wait for the next state: each change says which content it left.</summary>
    [Fact]
    public async Task A_second_press_goes_on_from_the_version_the_first_one_left()
    {
        ConnectionChange first = await _page.SetToolAsync(await VersionAsync(), Notes, "send", ConnectionSwitch.Off, definition: null, Token);
        ConnectionChange second = await _page.SetAgentAsync(first.Version.ShouldNotBeNull(), Notes, ConnectionAgentRef.Assistant, given: false, Token);
        ConnectionChange third = await _page.AddAsync(second.Version.ShouldNotBeNull(), "new", "x", [], [], Token);
        ConnectionChange fourth = await _page.SaveValueAsync(third.Version.ShouldNotBeNull(), Notes, "OTHER_KEY", new SecretText("x"), Token);
        ConnectionChange fifth = await _page.RemoveAsync(fourth.Version.ShouldNotBeNull(), Notes, Token);

        new[] { first, second, third, fourth, fifth }.ShouldAllBe(change => change.IsDone);
        fifth.Version.ShouldBe(await VersionAsync());
        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).Version.ShouldBeNull();
        (await _page.RestartAsync(await VersionAsync(), ConnectionRef.User("new"), cutOffCalls: true, Token)).Version.ShouldBeNull();
        (await _page.AddAsync(first.Version!, "late", "x", [], [], Token)).ShouldSatisfyAllConditions(late => late.Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged), late => late.Version.ShouldBeNull());
    }

    /// <summary>
    /// The second is decided on what the first one left. A deletion of nothing has nothing to wait for but its turn, so it has ended when it returns
    /// if it took none.
    /// </summary>
    [Fact]
    public async Task One_change_waits_for_the_one_before_it()
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.HoldWrite = _ =>
        {
            reached.TrySetResult();
            return go.Task;
        };
        Task<ConnectionChange> first = SaveAsync();
        await reached.Task.WaitAsync(Patience.Limit, Token);

        Task<ConnectionChange> second = _page.DeleteValueAsync(ConnectionRef.User("nothing"), "NONE", Token);
        bool early = second.IsCompleted;
        go.SetResult();

        (await first).IsDone.ShouldBeTrue();
        (await second).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        early.ShouldBeFalse();
        _log.All.Select(line => line.Split(':', ',')[1].Trim()).ShouldBe(["save value", "delete value"]);
    }

    [Fact]
    public async Task An_agent_from_nowhere_is_no_agent_of_the_users()
    {
        string version = await VersionAsync();

        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () => await _page.SetAgentAsync(version, Notes, new ConnectionAgentRef((ConnectionAgentRoot)17, "writer"), given: true, Token));

        (await TextAsync()).ShouldBe(File);
    }

    // AC-29

    [Fact]
    public async Task Another_command_keeps_the_switches_and_the_agents_and_the_rest_is_asked_for_again()
    {
        await SaveAsync();
        string folders = File.Replace(Named, Named + "\n    project_folders: [/work/a]", StringComparison.Ordinal);
        await System.IO.File.WriteAllTextAsync(FilePath, folders, Token);
        await StandAsync(ConnectionServerStage.Running);
        _servers.Done.Clear();

        ConnectionChange changed = await _page.SetCommandAsync(await VersionAsync(), Notes, "/opt/other", ["a", "-v"], [], Token);

        (changed.Outcome, changed.Version).ShouldBe((ConnectionChangeOutcome.Done, await VersionAsync()));
        (await TextAsync()).ShouldBe(folders.Replace("\"server\"", "\"/opt/other\"", StringComparison.Ordinal).Replace("[\"a\"]", "[\"a\", \"-v\"]", StringComparison.Ordinal).Replace("[/work/a]", "[]", StringComparison.Ordinal));
        _servers.Done.ShouldBe(["values notes"]);
        ConnectionRow row = await RowAsync();
        (row.Command, row.State, row.CanEditCommand, row.AllowedFolders.Count).ShouldBe(("/opt/other", ConnectionRunState.NeedsValue, true, 0));
        row.Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.ForAnotherCommand)]);
        row.Agents.ShouldBe([ConnectionAgentRef.Assistant]);
        row.Tools.ShouldBe([new ConnectionToolRow("send", "send", "", ConnectionSwitch.Ask, IsOffered: true)]);
        (await _page.UseKeptValuesAsync(changed.Version!, Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await RowAsync()).Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]);
    }

    [Fact]
    public async Task The_same_command_again_changes_nothing()
    {
        await SaveAsync();
        _servers.Done.Clear();

        (await _page.SetCommandAsync(await VersionAsync(), Notes, "server", ["a"], [], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await TextAsync()).ShouldBe(File);
        _servers.Done.ShouldBeEmpty();
        (await RowAsync()).Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]);
    }

    /// <summary>What the page draws of such a command is not what is in the file, so what comes back from it would put something else there.</summary>
    [Theory]
    [InlineData("a\\u202eb")]
    [InlineData("a\\nb")]
    public async Task A_command_with_something_hidden_in_it_is_changed_in_the_file_only(string argument)
    {
        string hidden = File.Replace("\"a\"", $"\"{argument}\"", StringComparison.Ordinal);
        await System.IO.File.WriteAllTextAsync(FilePath, hidden, Token);
        ConnectionRow row = await RowAsync();
        row.CanEditCommand.ShouldBeFalse();

        (await _page.SetCommandAsync(await VersionAsync(), Notes, row.Command, [.. row.Arguments, "b"], [], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);

        (await TextAsync()).ShouldBe(hidden);
    }

    [Fact]
    public async Task An_allowed_folder_is_taken_back_and_a_server_that_has_it_is_ended()
    {
        await SaveAsync();
        await System.IO.File.WriteAllTextAsync(FilePath, File.Replace(Named, Named + "\n    project_folders: [/work/a, /work/b]", StringComparison.Ordinal), Token);
        await StandAsync(ConnectionServerStage.Running, calls: 1);
        _servers.Done.Clear();

        (await _page.TakeBackFolderAsync(await VersionAsync(), Notes, "/work", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        _servers.Done.ShouldBeEmpty();
        ConnectionChange taken = await _page.TakeBackFolderAsync(await VersionAsync(), Notes, "/work/a", Token);

        (taken.Outcome, taken.Version).ShouldBe((ConnectionChangeOutcome.Done, await VersionAsync()));
        (await DefinitionAsync()).ProjectFolders.ShouldBe(["/work/b"]);
        _servers.Done.ShouldBe(["end notes"]);
        (await RowAsync()).ShouldSatisfyAllConditions(row => row.AllowedFolders.ShouldBe([new ConnectionFolder("/work/b", "/work/b")]), row => row.Values[0].State.ShouldBe(ConnectionValueState.Kept),
            row => (row.State, row.ProblemCode, row.Problem).ShouldBe((ConnectionRunState.NotRunning, null, null), "it ended as the user asked, and that is no failure"));

        // One started without it goes on.
        await StandAsync(ConnectionServerStage.Running);
        _servers.Stand(_servers.Standing[Notes] with { Definition = await DefinitionAsync() with { ProjectFolders = [] } });
        _servers.Done.Clear();
        await _page.TakeBackFolderAsync(await VersionAsync(), Notes, "/work/b", Token);
        _servers.Done.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_agent_is_given_the_connection_and_it_is_taken_back()
    {
        ConnectionAgentRef mine = new(ConnectionAgentRoot.Home, "writer");
        ConnectionAgentRef shipped = new(ConnectionAgentRoot.Saffron, "reviewer");

        (await _page.SetAgentAsync(await VersionAsync(), Notes, mine, given: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await _page.SetAgentAsync(await VersionAsync(), Notes, shipped, given: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await _page.SetAgentAsync(await VersionAsync(), Notes, ConnectionAgentRef.Assistant, given: false, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await _page.SetAgentAsync(await VersionAsync(), Notes, new ConnectionAgentRef(ConnectionAgentRoot.Home, "not a name"), given: true, Token)).IsDone.ShouldBeFalse();

        (await RowAsync()).Agents.ShouldBe([mine, shipped]);
    }

    // AC-12, AC-14 and AC-15

    [Fact]
    public async Task A_replaced_value_is_told_to_the_servers()
    {
        await SaveAsync();
        _servers.Done.Clear();

        (await SaveAsync(value: "new")).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        _servers.Done.ShouldBe(["values notes"]);
        _keychain.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBe("new");
        (await TextAsync()).ShouldBe(File);
    }

    /// <summary>The keychain has the new value from the moment it took it, whatever becomes of the rest: a server with the old one is told, and so is the user.</summary>
    [Fact]
    public async Task A_replaced_value_is_told_though_the_database_refuses_the_rest()
    {
        await SaveAsync();
        _servers.Done.Clear();
        _store.FailWrite = _ => true;

        ConnectionChange saved = await SaveAsync(value: "new");

        saved.Outcome.ShouldBe(ConnectionChangeOutcome.NotSaved);
        saved.Reason.ShouldNotBeNull().ShouldContain("may have been replaced");
        _servers.Done.ShouldBe(["values notes"]);
        _keychain.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBe("new");
    }

    [Fact]
    public async Task A_replaced_value_is_told_though_the_user_stopped_waiting()
    {
        await SaveAsync();
        _servers.Done.Clear();
        using CancellationTokenSource stopped = new();
        _keychain.AfterSet = () =>
        {
            stopped.Cancel();
            stopped.Token.ThrowIfCancellationRequested();
        };

        await Should.ThrowAsync<OperationCanceledException>(async () => await _page.SaveValueAsync(await VersionAsync(), Notes, "TOKEN", new SecretText("new"), stopped.Token));

        _servers.Done.ShouldBe(["values notes"]);
    }

    [Fact]
    public async Task A_value_of_a_new_name_is_listed_in_the_file_and_the_others_stay_good()
    {
        await SaveAsync();

        (await SaveAsync("OTHER_KEY", "second")).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await DefinitionAsync()).EnvironmentNames.ShouldBe(["TOKEN", "OTHER_KEY"]);
        (await RowAsync()).Values.ShouldAllBe(value => value.State == ConnectionValueState.Kept);
        (await TextAsync()).ShouldNotContain("second");
        (await _page.RemoveValueNameAsync(await VersionAsync(), Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await RowAsync()).Values.ShouldBe([new ConnectionValueRow("OTHER_KEY", ConnectionValueState.Kept)]);
        _keychain.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("NODE_OPTIONS", "x")]
    [InlineData("not a name", "x")]
    [InlineData("GOOD", "")]
    [InlineData("GOOD", "a\0b")]
    public async Task A_name_or_value_that_is_none_changes_nothing(string name, string value)
    {
        (await SaveAsync(name, value)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);

        (await TextAsync()).ShouldBe(File);
        _keychain.Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_locked_keychain_keeps_nothing_and_says_so()
    {
        _keychain.Problem = SecretStoreProblem.Locked;

        ConnectionChange saved = await SaveAsync();

        (saved.Outcome, saved.Keychain).ShouldBe((ConnectionChangeOutcome.ValueNotKept, SecretStoreProblem.Locked));
        saved.Reason.ShouldNotBeNull().ShouldNotContain(Canary);
        _keychain.Problem = SecretStoreProblem.None;
        (await RowAsync()).Values[0].State.ShouldBe(ConnectionValueState.Missing);
    }

    [Fact]
    public async Task Whether_a_value_is_there_is_unknown_while_the_keychain_is_locked_and_the_user_can_have_it_unlocked()
    {
        await SaveAsync();
        _keychain.Problem = SecretStoreProblem.Locked;
        _keychain.UnlocksWhenPrompted = true;

        ConnectionsState locked = await StateAsync();
        locked.Keychain.ShouldBe(SecretStoreProblem.Locked);
        locked.Groups[0].Connections[0].ShouldSatisfyAllConditions(row => row.State.ShouldBe(ConnectionRunState.NeedsValue), row => row.Values[0].State.ShouldBe(ConnectionValueState.Unknown));

        await _page.LookAgainAsync(mayPrompt: false, Token);
        (await StateAsync()).Keychain.ShouldBe(SecretStoreProblem.Locked);
        await _page.LookAgainAsync(mayPrompt: true, Token);

        ConnectionsState unlocked = await StateAsync();
        unlocked.Keychain.ShouldBe(SecretStoreProblem.None);
        unlocked.Groups[0].Connections[0].Values[0].State.ShouldBe(ConnectionValueState.Kept);
        _keychain.Reads.ShouldBe(0);
    }

    /// <summary>It didn't start because the keychain was locked. Once that is not so, neither is the reason, whoever unlocked it.</summary>
    [Theory]
    [InlineData("look again")]
    [InlineData("open the page")]
    [InlineData("while it is open")]
    public async Task Why_it_did_not_start_is_no_longer_said_once_the_keychain_is_unlocked(string how)
    {
        await SaveAsync();
        await StandAsync(ConnectionServerStage.Gone, ConnectionCodes.NeedsValues);
        _keychain.Problem = SecretStoreProblem.Locked;
        await using IAsyncEnumerator<ConnectionsState> states = _page.ObserveAsync(Token).GetAsyncEnumerator(Token);
        async Task<ConnectionRow> NextAsync()
        {
            (await states.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
            return states.Current.Groups[0].Connections[0];
        }

        if (how != "open the page")
        {
            (await NextAsync()).State.ShouldBe(ConnectionRunState.NeedsValue);

            // A turn tried it since the page was opened.
            await StandAsync(ConnectionServerStage.Gone, ConnectionCodes.NeedsValues);
            (await NextAsync()).State.ShouldBe(ConnectionRunState.NeedsValue);
        }

        _keychain.UnlocksWhenPrompted = true;
        if (how == "look again")
        {
            await _page.LookAgainAsync(mayPrompt: true, Token);
        }
        else
        {
            _keychain.Problem = SecretStoreProblem.None;
            _servers.Stand(_servers.Standing[Notes]);
        }

        ConnectionRow row = await NextAsync();
        (row.State, row.Problem, row.Values[0].State).ShouldBe((ConnectionRunState.NotRunning, null, ConnectionValueState.Kept));
    }

    /// <summary>The keychain says that the value is there and still doesn't give it: a start that failed for that is not passed over in silence.</summary>
    [Fact]
    public async Task A_start_that_was_not_given_a_value_that_is_there_says_so()
    {
        await SaveAsync();
        await StateAsync();
        await using IAsyncEnumerator<ConnectionsState> states = _page.ObserveAsync(Token).GetAsyncEnumerator(Token);
        await states.MoveNextAsync();

        await StandAsync(ConnectionServerStage.Gone, ConnectionCodes.NeedsValues);
        (await states.MoveNextAsync().AsTask().WaitAsync(Patience.Limit, Token)).ShouldBeTrue();

        ConnectionRow row = states.Current.Groups[0].Connections[0];
        (row.State, row.ProblemCode).ShouldBe((ConnectionRunState.Failed, ConnectionCodes.NeedsValues));
    }

    [Fact]
    public async Task Kept_values_go_to_another_command_only_on_the_users_word()
    {
        await SaveAsync();
        await System.IO.File.WriteAllTextAsync(FilePath, File.Replace("\"server\"", "\"another\"", StringComparison.Ordinal), Token);
        (await RowAsync()).ShouldSatisfyAllConditions(row => row.State.ShouldBe(ConnectionRunState.NeedsValue), row => row.Values[0].State.ShouldBe(ConnectionValueState.ForAnotherCommand));

        _servers.Done.Clear();
        (await _page.UseKeptValuesAsync(await VersionAsync(), Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await RowAsync()).Values[0].State.ShouldBe(ConnectionValueState.Kept);
        _servers.Done.ShouldBe(["values notes"]);
    }

    [Fact]
    public async Task A_deleted_value_ends_the_server_that_has_it_and_its_name_stays()
    {
        await SaveAsync();
        await StandAsync(ConnectionServerStage.Running);
        _servers.Done.Clear();
        int there = 0;
        _keychain.AfterDelete = () => there = _servers.Done.Count;
        bool withdrawn = false;
        _servers.Changed += () => withdrawn |= _values.All.Single().Owed;

        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        _servers.Done.ShouldBe(["end notes"]);
        there.ShouldBe(1);
        withdrawn.ShouldBeTrue("a server started again meanwhile would have been given it");
        (await RowAsync()).ShouldSatisfyAllConditions(row => row.State.ShouldBe(ConnectionRunState.NeedsValue), row => row.Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Missing)]));
        (await TextAsync()).ShouldBe(File);
    }

    // AC-17

    [Fact]
    public async Task Only_a_folder_a_start_was_refused_for_can_be_allowed_and_only_that_one_is()
    {
        await SaveAsync();
        await StandAsync(ConnectionServerStage.Gone, ConnectionCodes.FolderNotAllowed, folders: ["/work/a", "/work/b"]);
        ConnectionRow row = await RowAsync();
        (row.State, row.ProblemCode).ShouldBe((ConnectionRunState.NeedsAnswer, ConnectionCodes.FolderNotAllowed));
        row.FoldersToAllow.Select(folder => folder.Path).ShouldBe(["/work/a", "/work/b"]);
        _servers.Done.Clear();

        (await _page.AllowFolderAsync(await VersionAsync(), Notes, "/work", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        (await _page.AllowFolderAsync(await VersionAsync(), Notes, "/work/a", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await DefinitionAsync()).ProjectFolders.ShouldBe(["/work/a"]);
        _servers.Done.ShouldBe(["start notes"]);
        (await RowAsync()).ShouldSatisfyAllConditions(now => now.FoldersToAllow.Select(folder => folder.Path).ShouldBe(["/work/b"]), now => now.AllowedFolders.Select(folder => folder.Path).ShouldBe(["/work/a"]));
    }

    /// <summary>The start a new folder brings never ends what runs: only Restart asks about that.</summary>
    [Fact]
    public async Task Allowing_a_folder_cuts_off_no_call()
    {
        await SaveAsync();
        await StandAsync(ConnectionServerStage.Gone, ConnectionCodes.FolderNotAllowed, calls: 1, folders: ["/work/a"]);
        _servers.Done.Clear();

        ConnectionChange allowed = await _page.AllowFolderAsync(await VersionAsync(), Notes, "/work/a", Token);

        (allowed.Outcome, allowed.Version).ShouldBe((ConnectionChangeOutcome.CallsRunning, await VersionAsync()));
        _servers.Done.ShouldBeEmpty();
        (await DefinitionAsync()).ProjectFolders.ShouldBe(["/work/a"]);
    }

    /// <summary>H-S19: whatever a server's end is noted as, a row says one of Saffron's own clauses.</summary>
    [Fact]
    public async Task A_code_nobody_knows_gives_none_of_its_words_to_the_row()
    {
        await SaveAsync();
        await StandAsync(ConnectionServerStage.Gone, "the server's own words");

        ConnectionRow row = await RowAsync();

        (row.State, row.Problem, row.ShortProblem).ShouldBe((ConnectionRunState.Failed, "It didn't work.", "it didn't work"));
    }

    [Theory]
    [InlineData(ConnectionCodes.FolderMayBeCode)]
    [InlineData(ConnectionCodes.AgentsCanChange)]
    [InlineData(ConnectionCodes.ValueMayBeCode)]
    public async Task For_code_nothing_is_offered(string code)
    {
        await SaveAsync();
        await StandAsync(ConnectionServerStage.Gone, code, folders: ["/work/a"]);

        ConnectionRow row = await RowAsync();

        (row.State, row.ProblemCode, row.Problem, row.ShortProblem).ShouldBe((ConnectionRunState.Failed, code, ConnectionCodes.Sentence(code), ConnectionCodes.Reason(code)));
        row.FoldersToAllow.ShouldBeEmpty();
        (await _page.AllowFolderAsync(await VersionAsync(), Notes, "/work/a", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    [Fact]
    public void The_owners_words_are_the_same_in_a_thread_and_on_the_page() => ConnectionCodes.Sentence(ConnectionCodes.FolderNotAllowed).ShouldContain(ConnectionWords.FolderRisk);

    // Feature 0042: a web server

    private const string Address = "https://example.com/mcp";

    private static readonly ConnectionRef Docs = ConnectionRef.User("docs");

    private async Task<ConnectionChange> AddWebAsync(string address = Address, params (string Name, string Value)[] headers) =>
        await _page.AddWebAsync(await VersionAsync(), "docs", address, [.. headers.Select(each => new ConnectionNewValue(each.Name, new SecretText(each.Value)))], Token);

    private async Task<string?> SentAsync(string header)
    {
        ConnectionValuesRead read = await _values.ReadAsync(await DefinitionAsync("docs"), SecretPrompt.Never, Token);
        return read.Problem is null ? read.Values[header].Reveal() : null;
    }

    [Fact]
    public async Task A_web_server_is_added_with_its_key_in_the_keychain_and_then_contacted()
    {
        (await AddWebAsync(headers: [("Authorization", Canary), ("X-Other", " two ")])).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await TextAsync()).ShouldBe(File + "  \"docs\":\n    url: \"https://example.com/mcp\"\n    headers: [\"Authorization\", \"X-Other\"]\n");
        (await SentAsync("authorization")).ShouldBe("Bearer " + Canary);
        (await SentAsync("x-other")).ShouldBe("two");
        _servers.Done.ShouldHaveSingleItem().ShouldContain("docs");
        ConnectionRow row = await RowAsync("docs");
        row.Web.ShouldBe(new ConnectionWebRow(Address, "example.com"));
        (row.Command, row.CanEditCommand, row.Agents.Count).ShouldBe((string.Empty, false, 0));
        row.Values.ShouldBe([new ConnectionValueRow("authorization", ConnectionValueState.Kept) { WrittenAs = "Authorization" }, new ConnectionValueRow("x-other", ConnectionValueState.Kept) { WrittenAs = "X-Other" }]);
    }

    [Theory]
    [InlineData("https://me:made-up-value-55e2@example.com/", "X-Key", "v")]
    [InlineData("https://example.com/?key=made-up-value-55e2", "X-Key", "v")]
    [InlineData("http://localhost:3000/", "X-Key", "v")]
    [InlineData(Address, "Host", "v")]
    [InlineData(Address, "X Key", "v")]
    [InlineData(Address, "X-Key", "made-up-value-55e2\nX: 1")]
    [InlineData(Address, "Authorization", "Bearer ")]
    public async Task What_can_not_be_added_changes_nothing_and_says_why(string address, string header, string value)
    {
        ConnectionChange change = await AddWebAsync(address, (header, value));

        change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        change.Reason.ShouldNotBeNull().ShouldNotContain(Canary);
        (await TextAsync()).ShouldBe(File);
        (_keychain.Count, _servers.Done.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task One_header_can_not_be_given_twice_in_another_case() =>
        (await AddWebAsync(headers: [("X-Key", "1"), ("x-key", "2")])).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);

    [Fact]
    public async Task A_header_is_saved_added_and_removed_whatever_its_case()
    {
        await AddWebAsync(headers: [("X-Key", "one")]);

        (await _page.SaveValueAsync(await VersionAsync(), Docs, "x-KEY", new SecretText("two"), Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await SentAsync("x-key")).ShouldBe("two");
        (await _page.SaveValueAsync(await VersionAsync(), Docs, "Authorization", new SecretText("Authorization: Bearer " + Canary), Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await SentAsync("authorization")).ShouldBe("Bearer " + Canary);
        (await SentAsync("x-key")).ShouldBe("two");
        (await _page.RemoveValueNameAsync(await VersionAsync(), Docs, "X-KEY", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await DefinitionAsync("docs")).WrittenNames.ShouldBe(["Authorization"]);
        (await SentAsync("authorization")).ShouldBe("Bearer " + Canary);
        _keychain.Count.ShouldBe(1);
    }

    /// <summary>AC-15: for another path the page has both addresses to show; for another place there is nothing to use again.</summary>
    [Theory]
    [InlineData("https://example.com/v2", ConnectionValueState.ForAnotherCommand, "Bearer k")]
    [InlineData("https://example.org/mcp", ConnectionValueState.ForAnotherPlace, null)]
    public async Task Another_address_leaves_the_key_where_it_was_for(string address, ConnectionValueState state, string? then)
    {
        await AddWebAsync(headers: [("Authorization", "k")]);
        _servers.Done.Clear();

        (await _page.SetAddressAsync(await VersionAsync(), Docs, address, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await SentAsync("authorization")).ShouldBeNull();
        ConnectionRow row = await RowAsync("docs");
        row.Web!.Address.ShouldBe(address);
        row.Values.Single().ShouldBe(new ConnectionValueRow("authorization", state) { WrittenAs = "Authorization", EnteredFor = Address });
        _servers.Done.ShouldNotContain(each => each.StartsWith("restart", StringComparison.Ordinal));
        (await _page.UseKeptValuesAsync(await VersionAsync(), Docs, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        (await SentAsync("authorization")).ShouldBe(then);
    }

    [Fact]
    public async Task An_address_is_not_changed_to_what_can_not_be_one_and_no_kind_to_the_other()
    {
        await AddWebAsync(headers: [("X-Key", "k")]);
        string before = await TextAsync();

        (await _page.SetAddressAsync(await VersionAsync(), Docs, "http://localhost:3000/", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await _page.SetAddressAsync(await VersionAsync(), Docs, "https://example.com/#x", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await _page.SetAddressAsync(await VersionAsync(), Notes, Address, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);
        (await _page.SetCommandAsync(await VersionAsync(), Docs, "server", [], [], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);
        (await TextAsync()).ShouldBe(before);
    }

    [Fact]
    public async Task An_address_is_checked_without_contacting_it()
    {
        ConnectionAddressCheck taken = await _page.CheckAddressAsync("https://BÜCHER.example", Token);
        taken.ShouldBe(new ConnectionAddressCheck(new ConnectionWebRow("https://xn--bcher-kva.example/", "xn--bcher-kva.example") { ReadableHost = "bücher.example" }, null));
        (await _page.CheckAddressAsync("http://127.0.0.1:3000/", Token)).Web.ShouldBe(new ConnectionWebRow("http://127.0.0.1:3000/", "127.0.0.1") { IsThisComputer = true, IsEncrypted = false });

        ConnectionAddressCheck refused = await _page.CheckAddressAsync($"https://me:{Canary}@example.com/", Token);
        (refused.Web, refused.Refused!.Contains("password", StringComparison.Ordinal), refused.Refused.Contains(Canary, StringComparison.Ordinal)).ShouldBe((null, true, false));
        (_servers.Done.Count, _servers.Asked.Count).ShouldBe((0, 0));
    }

    // The rest

    [Fact]
    public async Task What_the_database_refuses_is_said()
    {
        _store.FailWrite = _ => true;

        (await SaveAsync()).Outcome.ShouldBe(ConnectionChangeOutcome.NotSaved);

        _keychain.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Until_the_engine_has_started_nothing_is_shown_or_done()
    {
        _lifecycle.MarkStopped();

        await Should.ThrowAsync<InvalidOperationException>(StateAsync);
        await Should.ThrowAsync<InvalidOperationException>(() => _page.RestartAsync(string.Empty, Notes, cutOffCalls: true, Token));
        _servers.Done.ShouldBeEmpty();
    }

    /// <summary>AC-28.</summary>
    [Fact]
    public async Task The_log_says_what_was_done_and_how_it_ended_and_nothing_of_the_connection()
    {
        await SaveAsync("SECRET_NAME");
        await _page.SetToolAsync(await VersionAsync(), Notes, "send", ConnectionSwitch.Off, definition: null, Token);
        await _page.SetAgentAsync(await VersionAsync(), Notes, new ConnectionAgentRef(ConnectionAgentRoot.Home, "writer"), given: true, Token);
        await _page.RemoveAsync(await VersionAsync(), Notes, Token);

        _log.All.Count.ShouldBe(4);
        _log.All[0].ShouldBe("9020 Connections page: save value, Done (None)");
        string whole = string.Join('\n', _log.All);
        foreach (string never in new[] { Canary, "SECRET_NAME", "notes", "send", "writer", "server", _root })
        {
            whole.ShouldNotContain(never);
        }
    }
}
