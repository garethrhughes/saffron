using System.Runtime.Versioning;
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

/// <summary>Issue #86, AC-33, AC-44, AC-45, AC-47, AC-48, AC-51, AC-52 and AC-58: values that come with a command, settings that are moved out of one, and a program that isn't found.</summary>
[SupportedOSPlatform("linux")]
public sealed class ConnectionCommandValuesTests : IAsyncLifetime
{
    private const string Canary = "made-up-value-86cc";
    private const string File = "# mine\nconnections:\n  notes:\n    command: npx\n    args: [\"-y\", \"pkg\", \"TOKEN=\\\"made-up-value-86cc\\\"\", \"MODE=fast\"]\n    env: [OLD]\n    agents: [assistant]\n    tools:\n      send: allow\n  box:\n    command: /usr/bin/docker\n    args: [run, -e, TOKEN=made-up-value-86cc, img]\n";

    private static readonly ConnectionRef Notes = ConnectionRef.User("notes");
    private static readonly ConnectionRef New = ConnectionRef.User("new");

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-given-").FullName;
    private readonly InMemorySecretStore _keychain = new();
    private readonly FakeConnectionServers _servers = new();
    private readonly EngineLifecycle _lifecycle = new();
    private readonly LogLines _log = new();
    private readonly List<ConnectionRef> _forgotten = [];
    private readonly List<string> _agentFolders = [];
    private Action? _beforeCreate;
    private Action? _beforeMove;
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
        _definitions = new ConnectionsStore(new YamlDotNetReader(), _root, agents) { BeforeCreate = () => _beforeCreate?.Invoke(), BeforeMove = () => _beforeMove?.Invoke() };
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
                return Task.FromResult(true);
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

    private string? InKeychain(ConnectionRef connection, string name) => _keychain.Peek(ConnectionValues.KeyOf(connection, name));

    private static ConnectionNewValue Value(string name, string text = Canary) => new(name, new SecretText(text));

    private async Task<ConnectionChange> AddAsync(params ConnectionNewValue[] values) => await _page.AddAsync(await VersionAsync(), "new", "npx", ["-y"], values, Token);

    private async Task<ConnectionChange> MoveAsync(ConnectionRef connection, params ConnectionSettingPlace[] places) => await _page.MoveSettingsAsync(await VersionAsync(), connection, places, Token);

    /// <summary>All of it as it was: the file, the keychain and what is known of it; nothing started, and no value anywhere.</summary>
    private async Task NothingHappenedAsync(ConnectionChange change, ConnectionChangeOutcome outcome)
    {
        (change.Outcome, change.Version, change.LeavesValue).ShouldBe((outcome, null, false));
        change.ToString().ShouldNotContain(Canary);
        (await TextAsync()).ShouldBe(File);
        _keychain.Count.ShouldBe(0);
        _values.All.ShouldBeEmpty();
        _servers.Done.ShouldBeEmpty();
        (await StateAsync()).Leftovers.ShouldBeEmpty();
        _log.All.ShouldNotContain(line => line.Contains(Canary, StringComparison.Ordinal));
    }

    // AC-44 and AC-45

    [Fact]
    public async Task Values_given_with_a_connection_are_there_at_its_first_start_and_only_their_names_are_in_the_file()
    {

        List<int> atStart = [];
        _servers.Starting = _ => atStart.Add(_keychain.Count);

        (await AddAsync(Value("A"), Value("B", "second"))).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await DefinitionAsync("new")).EnvironmentNames.ShouldBe(["A", "B"]);
        (InKeychain(New, "A"), InKeychain(New, "B")).ShouldBe((Canary, "second"));
        (await TextAsync()).ShouldNotContain("second");
        (await RowAsync("new")).Values.ShouldAllBe(value => value.State == ConnectionValueState.Kept);
        _servers.Done.ShouldBe(["start new"]);
        atStart.ShouldBe([2]);
        (await _values.ReadAsync(await DefinitionAsync("new"), SecretPrompt.Never, Token)).Problem.ShouldBeNull();
        new ConnectionNewValue("A", new SecretText(Canary)).ToString().ShouldBe(nameof(ConnectionNewValue));
        new ConnectionMissingProgram(true, "/home/me/.bun/bin/x").ToString().ShouldBe(nameof(ConnectionMissingProgram));
    }

    [Theory]
    [InlineData("A", "x", "A", "y")]
    [InlineData("UV_TOKEN", "x")]
    [InlineData("a b", "x")]
    [InlineData("A", "")]
    [InlineData("A", "x", "B", "a\0b")]
    public async Task What_cannot_be_a_value_is_refused_before_the_keychain_is_asked(params string[] pairs)
    {
        ConnectionChange change = await AddAsync([.. pairs.Chunk(2).Select(pair => Value(pair[0], pair[1]))]);

        _keychain.Prompts.ShouldBeEmpty();
        await NothingHappenedAsync(change, ConnectionChangeOutcome.NotAccepted);
    }

    [Fact]
    public async Task Where_the_file_can_not_take_it_the_keychain_is_not_asked()
    {
        ConnectionChange[] refused =
        [
            await _page.AddAsync("another", "new", "npx", [], [Value("A")], Token),
            await _page.AddAsync(await VersionAsync(), "notes", "npx", [], [Value("A")], Token),
            await _page.AddAsync(await VersionAsync(), "Not a name", "npx", [], [Value("A")], Token),
            await _page.AddAsync(await VersionAsync(), "new", "./x", [], [Value("A")], Token),
            await _page.AddAsync(await VersionAsync(), "new", "npx", [], [.. Enumerable.Range(0, ConnectionsFile.MaxEnvironmentNames + 1).Select(index => Value($"A{index}"))], Token),
        ];

        refused.ShouldAllBe(change => !change.IsDone);
        _keychain.Prompts.ShouldBeEmpty();
        await NothingHappenedAsync(refused[0], ConnectionChangeOutcome.FileChanged);
    }

    /// <summary>The keychain can't say whether it has the second one, so that goes too; the third is never given.</summary>
    [Theory]
    [InlineData(SecretStoreProblem.Failed, true)]
    [InlineData(SecretStoreProblem.Failed, false)]
    [InlineData(SecretStoreProblem.Locked, false)]
    public async Task When_the_keychain_takes_not_all_of_them_none_stays(SecretStoreProblem problem, bool hasIt)
    {
        List<SecretKey> asked = [];
        _keychain.AnswerSet = key =>
        {
            asked.Add(key);
            return asked.Count == 2 ? (problem, hasIt) : null;
        };

        ConnectionChange change = await AddAsync(Value("A"), Value("B"), Value("C"));

        change.Keychain.ShouldBe(problem);
        asked.Count.ShouldBe(2);
        await NothingHappenedAsync(change, ConnectionChangeOutcome.ValueNotKept);
    }

    /// <summary>What is left is listed, and taking back asks the user for nothing.</summary>
    [Fact]
    public async Task What_can_not_be_taken_back_is_listed_without_another_prompt()
    {
        int prompts = 0;
        _keychain.AnswerSet = _ =>
        {
            prompts = _keychain.Prompts.Count;
            _keychain.Problem = SecretStoreProblem.Locked;
            return null;
        };

        ConnectionChange change = await AddAsync(Value("A"), Value("B"));

        (change.Outcome, change.LeavesValue).ShouldBe((ConnectionChangeOutcome.ValueNotKept, true));
        _keychain.Prompts.Skip(prompts).ShouldBe([SecretPrompt.Allowed, SecretPrompt.Never], "the second value, and the first one's deletion");
        (await StateAsync()).Leftovers.ShouldBe([new ConnectionLeftover(New, "A")]);
        (await TextAsync()).ShouldBe(File);
    }

    [Fact]
    public async Task When_the_file_is_not_written_none_stays()
    {
        _beforeMove = () => System.IO.File.AppendAllText(FilePath, "# by hand\n");

        ConnectionChange change = await AddAsync(Value("A"), Value("B"));

        change.Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);
        (_keychain.Count, _values.All.Count, _servers.Done.Count).ShouldBe((0, 0, 0));
    }

    [Fact]
    public async Task A_value_of_that_name_from_before_stays_when_the_keychain_is_locked()
    {
        await AddAsync(Value("A", "before"));
        await System.IO.File.WriteAllTextAsync(FilePath, File, Token);
        _keychain.Problem = SecretStoreProblem.Locked;

        (await AddAsync(Value("A"))).ShouldSatisfyAllConditions(change => change.Outcome.ShouldBe(ConnectionChangeOutcome.ValueNotKept), change => change.LeavesValue.ShouldBeFalse());

        InKeychain(New, "A").ShouldBe("before");
        _values.All.ShouldHaveSingleItem().Owed.ShouldBeFalse();
    }

    [Fact]
    public async Task Who_goes_away_after_the_first_value_stops_nothing()
    {
        using CancellationTokenSource stopped = new();
        _keychain.AfterSet = stopped.Cancel;

        (await _page.AddAsync(await VersionAsync(), "new", "npx", [], [Value("A"), Value("B")], stopped.Token)).IsDone.ShouldBeTrue();

        (await RowAsync("new")).Values.Count.ShouldBe(2);
        _servers.Done.ShouldBe(["start new"]);
    }

    /// <summary>The list of what is kept is written before the keychain is asked, and again after: either can fail.</summary>
    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(2, 1, true)]
    public async Task When_the_database_refuses_the_list_nothing_is_added(int failing, int inKeychain, bool isLeft)
    {
        int writes = 0;
        _store.BeforeWrite = command =>
        {
            if (command.Ops.Any(each => each is SetSetting { Key: string key } && key.StartsWith(ConnectionValues.SettingPrefix, StringComparison.Ordinal)) && ++writes >= failing)
            {
                throw new StoreWriteException("full", new IOException());
            }
        };

        ConnectionChange change = await AddAsync(Value("A"));

        (change.Outcome, change.Version, change.LeavesValue).ShouldBe((ConnectionChangeOutcome.NotSaved, null, isLeft));
        _keychain.Count.ShouldBe(inKeychain);
        (await TextAsync()).ShouldBe(File);
        _store.BeforeWrite = null;
        (await StateAsync()).Leftovers.Count.ShouldBe(inKeychain);
    }

    // AC-51, AC-52 and AC-58

    [Fact]
    public async Task A_new_command_has_its_new_values_and_the_others_wait()
    {
        await _page.SaveValueAsync(await VersionAsync(), Notes, "OLD", new SecretText("old"), Token);
        _servers.Done.Clear();

        ConnectionChange change = await _page.SetCommandAsync(await VersionAsync(), Notes, "/opt/x", ["a"], [Value("KEY")], Token);

        (change.Outcome, change.Version).ShouldBe((ConnectionChangeOutcome.Done, await VersionAsync()));
        (await RowAsync()).Values.ShouldBe([new ConnectionValueRow("OLD", ConnectionValueState.ForAnotherCommand), new ConnectionValueRow("KEY", ConnectionValueState.Kept)]);
        _servers.Done.ShouldBe(["values notes"], "it ends, and isn't started");
    }

    [Fact]
    public async Task A_refused_command_leaves_the_file_the_values_and_the_server_as_they_were()
    {
        await _page.SaveValueAsync(await VersionAsync(), Notes, "OLD", new SecretText("old"), Token);
        _servers.Done.Clear();
        ConnectionRow before = await RowAsync();
        (await _page.SetCommandAsync(await VersionAsync(), Notes, "/opt/x", [], [Value("OLD")], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted, "it has that name");
        _keychain.AnswerSet = _ => (SecretStoreProblem.Failed, true);

        ConnectionChange change = await _page.SetCommandAsync(await VersionAsync(), Notes, "/opt/x", [], [Value("KEY")], Token);

        (change.Outcome, change.LeavesValue).ShouldBe((ConnectionChangeOutcome.ValueNotKept, false));
        (await TextAsync()).ShouldBe(File);
        InKeychain(Notes, "OLD").ShouldBe("old");
        _keychain.Count.ShouldBe(1);
        (await RowAsync()).Values.ShouldBe(before.Values);
        _servers.Done.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_setting_goes_from_the_file_to_the_keychain()
    {
        await _page.SaveValueAsync(await VersionAsync(), Notes, "OLD", new SecretText("old"), Token);
        _servers.Done.Clear();

        ConnectionChange change = await MoveAsync(Notes, new ConnectionSettingPlace(2, "TOKEN"));

        change.Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        ConnectionDefinition now = await DefinitionAsync();
        now.Arguments.ShouldBe(["-y", "pkg", "MODE=fast"]);
        now.EnvironmentNames.ShouldBe(["OLD", "TOKEN"]);
        (await TextAsync()).Split("  box:")[0].ShouldNotContain(Canary);
        InKeychain(Notes, "TOKEN").ShouldBe(Canary, "without its quotes");
        (await RowAsync()).Values.ShouldBe([new ConnectionValueRow("OLD", ConnectionValueState.ForAnotherCommand), new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]);
        _servers.Done.ShouldBe(["values notes"]);
        _log.All.ShouldNotContain(line => line.Contains(Canary, StringComparison.Ordinal) || line.Contains("TOKEN", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Several_are_moved_in_one_change()
    {
        (await MoveAsync(Notes, new ConnectionSettingPlace(2, "TOKEN"), new ConnectionSettingPlace(3, "MODE"))).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await DefinitionAsync()).Arguments.ShouldBe(["-y", "pkg"]);
        (await RowAsync()).Values.Skip(1).ShouldAllBe(value => value.State == ConnectionValueState.Kept);
        InKeychain(Notes, "MODE").ShouldBe("fast");
    }

    [Fact]
    public async Task For_docker_the_name_stays()
    {
        (await MoveAsync(ConnectionRef.User("box"), new ConnectionSettingPlace(2, "TOKEN"))).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await DefinitionAsync("box")).Arguments.ShouldBe(["run", "-e", "TOKEN", "img"]);
    }

    [Theory]
    [InlineData(1, "TOKEN")]
    [InlineData(2, "MODE")]
    [InlineData(9, "TOKEN")]
    public async Task Only_a_setting_that_is_there_is_moved(int argument, string name) =>
        await NothingHappenedAsync(await MoveAsync(Notes, new ConnectionSettingPlace(argument, name)), ConnectionChangeOutcome.Gone);

    /// <summary>One of two isn't there any more, as the page shows an older command: not even the other is moved.</summary>
    [Fact]
    public async Task With_one_of_them_gone_none_is_moved() =>
        await NothingHappenedAsync(await MoveAsync(Notes, new ConnectionSettingPlace(2, "TOKEN"), new ConnectionSettingPlace(3, "GONE")), ConnectionChangeOutcome.Gone);

    [Fact]
    public async Task Nothing_to_move_is_no_change() => await NothingHappenedAsync(await MoveAsync(Notes), ConnectionChangeOutcome.Gone);

    [Fact]
    public async Task When_a_moved_setting_can_not_be_written_the_file_and_the_keychain_are_as_before()
    {
        string version = await VersionAsync();
        _beforeCreate = () => throw new IOException("full");

        await NothingHappenedAsync(await _page.MoveSettingsAsync(version, Notes, [new ConnectionSettingPlace(2, "TOKEN")], Token), ConnectionChangeOutcome.NotWritten);
    }

    /// <summary>From there on the value is only in the keychain, so nothing is taken back whatever fails.</summary>
    [Fact]
    public async Task Once_the_file_is_written_the_value_stays_though_the_database_fails()
    {
        _beforeMove = () => _store.BeforeWrite = _ => throw new StoreWriteException("full", new IOException());

        ConnectionChange change = await MoveAsync(Notes, new ConnectionSettingPlace(2, "TOKEN"));

        (change.LeavesValue, change.Version).ShouldBe((false, await VersionAsync()));
        (await DefinitionAsync()).Arguments.ShouldBe(["-y", "pkg", "MODE=fast"]);
        InKeychain(Notes, "TOKEN").ShouldBe(Canary);
        (await RowAsync()).Values[1].State.ShouldBe(ConnectionValueState.Kept);
    }

    // AC-33

    [Fact]
    public async Task The_longest_beginning_that_is_a_file_is_the_program()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "my apps")).FullName;
        string program = Path.Combine(folder, "the server");
        await System.IO.File.WriteAllTextAsync(program, string.Empty, Token);
        await System.IO.File.WriteAllTextAsync(Path.Combine(folder, "the"), string.Empty, Token);

        (await _page.ProgramLengthAsync(program, Token)).ShouldBe(program.Length);
        (await _page.ProgramLengthAsync(program + " -y /x", Token)).ShouldBe(program.Length);
        (await _page.ProgramLengthAsync(program + "\t-y", Token)).ShouldBe(program.Length);
        (await _page.ProgramLengthAsync(Path.Combine(folder, "the other"), Token)).ShouldBe(Path.Combine(folder, "the").Length);
        (await _page.ProgramLengthAsync(folder + " x", Token)).ShouldBe(0, "a folder is no program");
        (await _page.ProgramLengthAsync("npx " + program, Token)).ShouldBe(0);
        (await _page.ProgramLengthAsync(program.Replace("the server", "th\0e", StringComparison.Ordinal), Token)).ShouldBe(0);
        (await _page.ProgramLengthAsync(string.Empty, Token)).ShouldBe(0);
        _log.All.ShouldNotContain(line => line.Contains("my apps", StringComparison.Ordinal));
    }

    // AC-47 and AC-48

    [Fact]
    public async Task A_program_that_is_not_found_is_said_to_be_a_name_and_one_elsewhere_is_offered()
    {
        await StandNotFoundAsync();
        (await RowAsync()).MissingProgram.ShouldBe(new ConnectionMissingProgram(IsNameOnly: true, UsualPlace: null));

        _servers.UsualPlaces["npx"] = "/home/me/.asdf/shims/npx";
        ConnectionRow row = await RowAsync();

        row.MissingProgram.ShouldBe(new ConnectionMissingProgram(IsNameOnly: true, "/home/me/.asdf/shims/npx"));
        row.Problem.ShouldNotBeNull().ShouldNotContain("npx");

        _servers.UsualPlaces["npx"] = "/home/me\u200b/npx";
        (await RowAsync()).MissingProgram!.UsualPlace.ShouldBeNull("it could not be drawn as it is");
        await StandNotFoundAsync("box");
        (await RowAsync("box")).MissingProgram.ShouldBe(new ConnectionMissingProgram(IsNameOnly: false, UsualPlace: null));
        _servers.Stand(new ConnectionServerStatus(await DefinitionAsync(), ConnectionServerStage.Gone, 0) { Problem = ConnectionCodes.NotStarted });
        (await RowAsync()).MissingProgram.ShouldBeNull();
    }

    private async Task StandNotFoundAsync(string id = "notes")
    {
        ConnectionDefinition connection = await DefinitionAsync(id);
        foreach (string name in connection.EnvironmentNames)
        {
            await _page.SaveValueAsync(await VersionAsync(), connection.Ref, name, new SecretText("x"), Token);
        }

        _servers.Stand(new ConnectionServerStatus(connection, ConnectionServerStage.Gone, 0) { Problem = ConnectionCodes.CommandNotFound });
    }
}
