using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Connections;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0040, AC-2 to AC-5, AC-9, AC-12, AC-14, AC-15, AC-17 and AC-28: the page's side of the engine over a real file and database, with servers that do as they are told.</summary>
public sealed class ConnectionSettingsServiceTests : IAsyncLifetime
{
    private const string Canary = "made-up-value-55e2";
    private const string File = "# mine\nconnections:\n  notes:\n    command: \"server\"\n    args: [\"a\"]\n    env: [TOKEN]\n    agents: [assistant]\n    tools:\n      send: ask\n  other:\n    command: x\n";

    private static readonly ConnectionRef Notes = ConnectionRef.User("notes");

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-page-").FullName;
    private readonly InMemorySecretStore _keychain = new();
    private readonly FakeConnectionServers _servers = new();
    private readonly EngineLifecycle _lifecycle = new();
    private readonly LogLines _log = new();
    private readonly List<ConnectionRef> _forgotten = [];
    private readonly List<string> _agentFolders = [];
    private SqliteThreadStore _database = null!;
    private InterceptingStore _store = null!;
    private ConnectionValues _values = null!;
    private ConnectionsStore _definitions = null!;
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
        _page = new ConnectionSettingsService(
            _definitions, _servers, _values, agents,
            (connection, _) =>
            {
                _forgotten.Add(connection);
                return Task.FromResult(true);
            },
            _root, _lifecycle, _log);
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
        (await _page.SetToolAsync(group.Version, Notes, "send", ConnectionSwitch.Off, Token)).ShouldSatisfyAllConditions(change => change.Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem), change => change.Line.ShouldBe(12));
    }

    [Fact]
    public async Task Where_agents_can_write_the_file_nothing_of_it_is_shown_or_changed()
    {
        await SaveAsync();
        _agentFolders.Add(_root);

        ConnectionsState state = await StateAsync();

        state.Groups[0].ShouldSatisfyAllConditions(group => group.CanChange.ShouldBeFalse(), group => group.Connections.ShouldBeEmpty());
        state.Leftovers.ShouldBeEmpty();
        (await _page.RestartAsync(Notes, cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem);
        _servers.Done.ShouldNotContain("start notes");
    }

    // AC-3

    [Fact]
    public async Task Add_writes_the_connection_and_starts_it_once_with_no_agent()
    {
        (await _page.AddAsync(await VersionAsync(), "new", "npx", ["-y", "a package"], Token)).ShouldBe(ConnectionChange.Done);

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
        (await _page.AddAsync(await VersionAsync(), id, "npx", [], Token)).Outcome.ShouldBe(outcome);

        (await TextAsync()).ShouldBe(File);
        _servers.Done.ShouldBeEmpty();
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
            await _page.AddAsync(old, "new", "x", [], Token), await _page.RemoveAsync(old, Notes, Token), await _page.SetToolAsync(old, Notes, "send", ConnectionSwitch.Off, Token),
            await _page.SetAgentAsync(old, Notes, ConnectionAgentRef.Assistant, given: false, Token), await _page.AllowFolderAsync(old, Notes, "/x", Token),
            await _page.SaveValueAsync(old, Notes, "TOKEN", new SecretText("other"), Token), await _page.UseKeptValuesAsync(old, Notes, Token), await _page.RemoveValueNameAsync(old, Notes, "TOKEN", Token),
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

        (await _page.RestartAsync(Notes, cutOffCalls: false, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.CallsRunning);
        _servers.Done.ShouldBeEmpty();
        (await _page.RestartAsync(Notes, cutOffCalls: true, Token)).ShouldBe(ConnectionChange.Done);
        _servers.Done.ShouldBe(["start notes"]);
        (await _page.RestartAsync(ConnectionRef.User("gone"), cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    // AC-5

    [Fact]
    public async Task Remove_takes_the_connection_its_server_its_values_and_what_is_kept_of_its_tools()
    {
        await SaveAsync();
        _servers.Done.Clear();

        (await _page.RemoveAsync(await VersionAsync(), Notes, Token)).ShouldBe(ConnectionChange.Done);

        (await TextAsync()).ShouldBe("# mine\nconnections:\n  other:\n    command: x\n");
        _servers.Done.ShouldBe(["forget notes"]);
        _keychain.Count.ShouldBe(0);
        _forgotten.ShouldBe([Notes]);
        (await StateAsync()).Leftovers.ShouldBeEmpty();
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
        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).ShouldBe(ConnectionChange.Done);
        (await StateAsync()).Leftovers.ShouldBeEmpty();
        _keychain.Count.ShouldBe(0);
        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    [Fact]
    public async Task A_value_that_cannot_be_deleted_is_listed_though_its_connection_is_still_there()
    {
        await SaveAsync();
        _keychain.Problem = SecretStoreProblem.Failed;

        (await _page.RemoveValueNameAsync(await VersionAsync(), Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotDeleted);

        (await TextAsync()).ShouldBe(File);
        ConnectionsState state = await StateAsync();
        state.Leftovers.ShouldBe([new ConnectionLeftover(Notes, "TOKEN")]);
        state.Groups[0].Connections[0].Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Missing)]);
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
        (await _page.SetToolAsync(await VersionAsync(), Notes, "find", ConnectionSwitch.Allow, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        (await _page.SetToolAsync(await VersionAsync(), Notes, "send", ConnectionSwitch.Off, Token)).ShouldBe(ConnectionChange.Done);
        await StandAsync(ConnectionServerStage.Running, listed: new ConnectionOffer(Notes, [FakeConnectionServers.Tool("notes", "find", "Finds \u202e it.")], null, 3, Incomplete: true));

        (await _page.SetToolAsync(await VersionAsync(), Notes, "find", ConnectionSwitch.Ask, Token)).ShouldBe(ConnectionChange.Done);
        (await TextAsync()).ShouldNotContain("find");
        (await _page.SetToolAsync(await VersionAsync(), Notes, "find", ConnectionSwitch.Allow, Token)).ShouldBe(ConnectionChange.Done);

        ConnectionRow row = await RowAsync();
        row.Tools.ShouldBe([new ConnectionToolRow("find", "find", "Finds \ufffd it.", ConnectionSwitch.Allow, IsOffered: true), new ConnectionToolRow("send", "send", "", ConnectionSwitch.Off, IsOffered: false)]);
        (row.ToolsListed, row.ToolsLeftOut, row.HasMoreTools).ShouldBe((true, 3, true));
    }

    [Fact]
    public async Task An_agent_is_given_the_connection_and_it_is_taken_back()
    {
        ConnectionAgentRef mine = new(ConnectionAgentRoot.Home, "writer");
        ConnectionAgentRef shipped = new(ConnectionAgentRoot.Saffron, "reviewer");

        (await _page.SetAgentAsync(await VersionAsync(), Notes, mine, given: true, Token)).ShouldBe(ConnectionChange.Done);
        (await _page.SetAgentAsync(await VersionAsync(), Notes, shipped, given: true, Token)).ShouldBe(ConnectionChange.Done);
        (await _page.SetAgentAsync(await VersionAsync(), Notes, ConnectionAgentRef.Assistant, given: false, Token)).ShouldBe(ConnectionChange.Done);
        (await _page.SetAgentAsync(await VersionAsync(), Notes, new ConnectionAgentRef(ConnectionAgentRoot.Home, "not a name"), given: true, Token)).IsDone.ShouldBeFalse();

        (await RowAsync()).Agents.ShouldBe([mine, shipped]);
    }

    // AC-12, AC-14 and AC-15

    [Fact]
    public async Task A_replaced_value_is_told_to_the_servers()
    {
        await SaveAsync();
        _servers.Done.Clear();

        (await SaveAsync(value: "new")).ShouldBe(ConnectionChange.Done);

        _servers.Done.ShouldBe(["values notes"]);
        _keychain.Peek(ConnectionValues.KeyOf(Notes, "TOKEN")).ShouldBe("new");
        (await TextAsync()).ShouldBe(File);
    }

    [Fact]
    public async Task A_value_of_a_new_name_is_listed_in_the_file_and_the_others_stay_good()
    {
        await SaveAsync();

        (await SaveAsync("OTHER_KEY", "second")).ShouldBe(ConnectionChange.Done);

        (await DefinitionAsync()).EnvironmentNames.ShouldBe(["TOKEN", "OTHER_KEY"]);
        (await RowAsync()).Values.ShouldAllBe(value => value.State == ConnectionValueState.Kept);
        (await TextAsync()).ShouldNotContain("second");
        (await _page.RemoveValueNameAsync(await VersionAsync(), Notes, "TOKEN", Token)).ShouldBe(ConnectionChange.Done);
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

    [Fact]
    public async Task Kept_values_go_to_another_command_only_on_the_users_word()
    {
        await SaveAsync();
        await System.IO.File.WriteAllTextAsync(FilePath, File.Replace("\"server\"", "\"another\"", StringComparison.Ordinal), Token);
        (await RowAsync()).ShouldSatisfyAllConditions(row => row.State.ShouldBe(ConnectionRunState.NeedsValue), row => row.Values[0].State.ShouldBe(ConnectionValueState.ForAnotherCommand));

        (await _page.UseKeptValuesAsync(await VersionAsync(), Notes, Token)).ShouldBe(ConnectionChange.Done);

        (await RowAsync()).Values[0].State.ShouldBe(ConnectionValueState.Kept);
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

        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).ShouldBe(ConnectionChange.Done);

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
        (await _page.AllowFolderAsync(await VersionAsync(), Notes, "/work/a", Token)).ShouldBe(ConnectionChange.Done);

        (await DefinitionAsync()).ProjectFolders.ShouldBe(["/work/a"]);
        _servers.Done.ShouldBe(["start notes"]);
        (await RowAsync()).ShouldSatisfyAllConditions(now => now.FoldersToAllow.Select(folder => folder.Path).ShouldBe(["/work/b"]), now => now.AllowedFolders.Select(folder => folder.Path).ShouldBe(["/work/a"]));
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

        (row.State, row.ProblemCode, row.Problem).ShouldBe((ConnectionRunState.Failed, code, ConnectionCodes.Sentence(code)));
        row.FoldersToAllow.ShouldBeEmpty();
        (await _page.AllowFolderAsync(await VersionAsync(), Notes, "/work/a", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    [Fact]
    public void The_owners_words_are_the_same_in_a_thread_and_on_the_page() => ConnectionCodes.Sentence(ConnectionCodes.FolderNotAllowed).ShouldContain(ConnectionWords.FolderRisk);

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
        await Should.ThrowAsync<InvalidOperationException>(() => _page.RestartAsync(Notes, cutOffCalls: true, Token));
        _servers.Done.ShouldBeEmpty();
    }

    /// <summary>AC-28.</summary>
    [Fact]
    public async Task The_log_says_what_was_done_and_how_it_ended_and_nothing_of_the_connection()
    {
        await SaveAsync("SECRET_NAME");
        await _page.SetToolAsync(await VersionAsync(), Notes, "send", ConnectionSwitch.Off, Token);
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

    private sealed class LogLines : ILogger<ConnectionSettingsService>
    {
        public List<string> All { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => All.Add($"{eventId.Id} {formatter(state, exception)}{exception}");
    }
}
