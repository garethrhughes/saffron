using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Workspace;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Git;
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

/// <summary>
/// Feature 0040, AC-18 to AC-25: a repository brings a connections file, and nothing in it counts but exactly what the user accepted. Many of these
/// attack: the file, or the folder it is in, is another by the time it is used.
/// </summary>
public sealed class ProjectConnectionsTests : IAsyncLifetime
{
    private const string Canary = "canary-51d9";
    private const string One = "connections:\n  notes:\n    command: /opt/notes\n    args: [\"a\"]\n    env: [TOKEN]\n";
    private const string Another = "connections:\n  notes:\n    command: /opt/other\n    env: [TOKEN]\n";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-projects-").FullName;
    private readonly InMemorySecretStore _keychain = new();
    private readonly FakeConnectionServers _servers = new();
    private readonly FakeGitTool _git = new();
    private readonly FakeFileIdentityReader _identities = new();
    private readonly EngineLifecycle _lifecycle = new();
    private readonly LogLines _log = new();
    private readonly HandTime _time = new();
    private readonly List<ConnectionRef> _held = [];
    private readonly List<ConnectionRef> _forgotten = [];
    private SqliteThreadStore _database = null!;
    private InterceptingStore _store = null!;
    private ConnectionValues _values = null!;
    private SeenConnectionTools _seen = null!;
    private ConnectionsStore _users = null!;
    private ProjectService _projects = null!;
    private ProjectConnections _files = null!;
    private ConnectionFiles _all = null!;
    private ConnectionSettingsService _page = null!;
    private ProjectConnectionAnswers _answers = null!;
    private string _id = null!;
    private bool _forgets = true;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Home => Path.Combine(_root, "home");

    private string Project => Path.Combine(_root, "work", "site");

    private ConnectionRef Notes => new(_id, "notes");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(Home, AppIdentity.GlobalFolderName));
        _database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Path.Combine(_root, "saffron.db") }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        await _database.OpenAsync(Token);
        _store = new InterceptingStore(_database);
        Begin();
        _id = await AddAsync(Project);

        // The project is a folder of a repository, not its top.
        string top = Path.Combine(_root, "work");
        _git.AddRepository(Project, new RepositoryFacts(top, Path.Combine(top, ".git"), Path.Combine(top, ".git"), "site", "main", null), []);
        _lifecycle.MarkReady();
    }

    public async ValueTask DisposeAsync()
    {
        await _database.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private void Begin()
    {
        _values = new ConnectionValues(_keychain, _store, TimeProvider.System);
        _seen = new SeenConnectionTools(_store, TimeProvider.System);
        (_projects, _files) = ProjectsFixture.Make(_store, Home, _git, _identities);
        AgentFolders agents = new(() => [.. _projects.All().Select(project => project.Path)]);
        _users = new ConnectionsStore(new YamlDotNetReader(), Home, agents);
        _all = new ConnectionFiles(_users, _files, _time);
        ConnectionsPage page = new(new ConnectionsPageParts
        {
            Definitions = _users,
            Files = _all,
            ProjectFiles = _files,
            Projects = _projects,
            Git = _git,
            Servers = _servers,
            Values = _values,
            Agents = agents,
            SignIns = SignInFixture.Unused(_keychain, _store),
            Time = TimeProvider.System,
            SignInLogger = NullLogger<SignInAttempts>.Instance,
            Tools = _seen,
            Forget = async (gone, token) =>
            {
                _forgotten.AddRange(_held.Where(gone));
                await _seen.ForgetAsync(gone, token);
                return _forgets;
            },
            Yaml = new YamlDotNetReader(),
            OpenRegular = null,
            HomeDirectory = Home,
            Lifecycle = _lifecycle,
            Logger = _log,
        });
        (_page, _answers) = (page.Settings, page.Answers);
    }

    private async Task<string> AddAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        return (await _projects.AddAsync(folder, Token)).ShouldBeOfType<ProjectAdded>().ProjectId;
    }

    private static string FileOf(string project) => Path.Combine(project, AppIdentity.ProjectFolderName, ConnectionsFile.FileName);

    private void Write(string text, string? project = null)
    {
        string file = FileOf(project ?? Project);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private void WriteUsers(string text) => File.WriteAllText(Path.Combine(Home, AppIdentity.GlobalFolderName, ConnectionsFile.FileName), text);

    private async Task<ConnectionsState> StateAsync()
    {
        await foreach (ConnectionsState state in _page.ObserveAsync(Token))
        {
            return state;
        }

        throw new InvalidOperationException("There is always a state.");
    }

    private async Task<ConnectionGroup?> GroupAsync(string? project = null) => (await StateAsync()).Groups.FirstOrDefault(group => group.ProjectId == (project ?? _id));

    private async Task<ConnectionQuestion> QuestionAsync() => (await GroupAsync()).ShouldNotBeNull().File.ShouldNotBeNull().Question.ShouldNotBeNull();

    /// <summary>The user reads the question about what the file holds, and accepts.</summary>
    private async Task<string> AcceptAsync(string text, string? project = null)
    {
        Write(text, project);
        string digest = DefinitionStore.Hash(Encoding.UTF8.GetBytes(text));
        string id = project is null ? _id : _projects.All().Single(each => each.Path == project).Id;
        (await _answers.AcceptAsync(id, digest, Token)).ShouldBe(ConnectionChange.Done);
        return digest;
    }

    private async Task<string[]> UsableAsync(string? project = null) => [.. (await _files.ReadAsync(project ?? _id, Token)).Connections.Select(connection => connection.Command)];

    // --- AC-18: what is read, and what is not

    [Fact]
    public async Task Before_an_answer_nothing_of_the_file_is_offered_started_or_asked()
    {
        Write(One);

        (await UsableAsync()).ShouldBeEmpty();
        (await _files.ReadAsync(_id, Token)).Waiting.ShouldBe([_id]);
        ConnectionGroup group = (await GroupAsync()).ShouldNotBeNull();

        group.Connections.ShouldBeEmpty();
        group.CanChange.ShouldBeFalse();
        group.File.ShouldNotBeNull().State.ShouldBe(ProjectFileState.Waiting);
        (group.ProjectName, group.Path).ShouldBe(("site", FileOf(Project)));
        _servers.Done.ShouldBeEmpty();
        _servers.Asked.ShouldBeEmpty();
        (_keychain.Reads, _keychain.Prompts.Count).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData("tool")]
    [InlineData("agent")]
    [InlineData("folder")]
    [InlineData("value")]
    [InlineData("kept values")]
    [InlineData("start")]
    public async Task Before_an_answer_no_press_on_one_of_its_connections_does_anything(string press)
    {
        Write(One);
        string version = (await QuestionAsync()).Digest;

        ConnectionChange change = press switch
        {
            "tool" => await _page.SetToolAsync(version, Notes, "find", ConnectionSwitch.Allow, null, Token),
            "agent" => await _page.SetAgentAsync(version, Notes, ConnectionAgentRef.Assistant, given: true, Token),
            "folder" => await _page.AllowFolderAsync(version, Notes, Project, Token),
            "value" => await _page.SaveValueAsync(version, Notes, "TOKEN", new SecretText(Canary), Token),
            "kept values" => await _page.UseKeptValuesAsync(version, Notes, Token),
            _ => await _page.RestartAsync(version, Notes, cutOffCalls: true, Token),
        };

        change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (_servers.Done.Count, _keychain.Prompts.Count, _keychain.Count).ShouldBe((0, 0, 0));
        KeptProjectConnections kept = await _database.ReadProjectConnectionsAsync(Token);
        (kept.Files.Count, kept.Switches.Count, kept.Agents.Count, kept.Folders.Count).ShouldBe((0, 0, 0, 0));
    }

    [Theory]
    [InlineData("file")]
    [InlineData("folder")]
    public async Task A_link_is_not_followed(string what)
    {
        await AcceptAsync(One);
        string elsewhere = Path.Combine(_root, "elsewhere");
        Directory.Move(Path.GetDirectoryName(FileOf(Project))!, elsewhere);
        if (what == "folder")
        {
            Directory.CreateSymbolicLink(Path.GetDirectoryName(FileOf(Project))!, elsewhere);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileOf(Project))!);
            File.CreateSymbolicLink(FileOf(Project), Path.Combine(elsewhere, ConnectionsFile.FileName));
        }

        (await UsableAsync()).ShouldBeEmpty();
        (await GroupAsync()).ShouldNotBeNull().File.ShouldNotBeNull().State.ShouldBe(ProjectFileState.HasProblem);
    }

    /// <summary>The folder is swapped for a link after it was looked at, as a command in the project could: the file that is opened is another.</summary>
    [Fact]
    public async Task A_folder_swapped_for_a_link_while_it_is_read_gives_nothing()
    {
        await AcceptAsync(One);
        string saffron = Path.GetDirectoryName(FileOf(Project))!;
        string elsewhere = Path.Combine(_root, "elsewhere");
        _files.BeforeOpen = () =>
        {
            _files.BeforeOpen = null;
            Directory.Move(saffron, elsewhere);
            Directory.CreateSymbolicLink(saffron, elsewhere);
        };

        (await UsableAsync()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_folder_that_is_not_the_one_that_was_added_has_no_connection(bool whileItIsRead)
    {
        string digest = await AcceptAsync(One);
        if (whileItIsRead)
        {
            _files.BeforeOpen = () => _identities.Replace(Project);
        }
        else
        {
            _identities.Replace(Project);
        }

        (await UsableAsync()).ShouldBeEmpty();
        (await _page.RestartAsync(digest, Notes, cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    /// <summary>What is in the user's own Saffron folder is theirs. A project there, or one whose folder leads there, brings nothing.</summary>
    [Theory]
    [InlineData("is")]
    [InlineData("holds")]
    [InlineData("is in")]
    [InlineData("is of another channel")]
    public async Task A_projects_saffron_folder_that_touches_the_users_own_brings_nothing(string how)
    {
        string users = Path.Combine(Home, AppIdentity.GlobalFolderName);
        string project = Path.Combine(_root, "work", "second");
        string saffron = Path.Combine(project, AppIdentity.ProjectFolderName);
        string id = await AddAsync(project);
        await AcceptAsync(One, project);
        (await UsableAsync(id)).Length.ShouldBe(1);
        Directory.Delete(users, recursive: true);
        string target = how switch
        {
            "is in" => Path.GetDirectoryName(saffron)!,
            "holds" => Directory.CreateDirectory(Path.Combine(saffron, "inside")).FullName,
            _ => saffron,
        };
        string other = AppIdentity.KnownChannels.First(channel => "." + channel != AppIdentity.GlobalFolderName);
        Directory.CreateSymbolicLink(how == "is of another channel" ? Path.Combine(Home, "." + other) : users, target);

        (await UsableAsync(id)).ShouldBeEmpty();
        (await GroupAsync(id)).ShouldNotBeNull().File.ShouldNotBeNull().State.ShouldBe(ProjectFileState.Gone);
    }

    [Fact]
    public async Task A_project_inside_another_has_its_own_file_and_its_own_answer()
    {
        string inner = Path.Combine(Project, "packages", "inner");
        string innerId = await AddAsync(inner);
        await AcceptAsync(One);
        Write(One, inner);

        (await UsableAsync()).ShouldBe(["/opt/notes"]);
        (await UsableAsync(innerId)).ShouldBeEmpty();
        (await _files.ReadAsync(innerId, Token)).Waiting.ShouldBe([innerId]);

        await AcceptAsync(Another, inner);
        (await UsableAsync(), await UsableAsync(innerId)).ShouldSatisfyAllConditions(both => both.Item1.ShouldBe(["/opt/notes"]), both => both.Item2.ShouldBe(["/opt/other"]));
        (await _all.ReadAsync([_id, innerId], Token)).Connections.Select(connection => connection.Ref).ShouldBe([Notes, new ConnectionRef(innerId, "notes")]);
    }

    // --- Feature 0042, AC-18: a web server in a project's file

    private static string WebFile(string address, string more = "") => $"connections:\n  notes:\n    url: {address}\n{more}";

    [Fact]
    public async Task The_question_shows_the_whole_address_and_its_host_in_both_forms()
    {
        Write(WebFile("https://BÜCHER.example/mcp?a=1", "    headers: [Authorization]\n"));

        ConnectionQuestion question = await QuestionAsync();

        ProposedConnection notes = question.Connections.ShouldHaveSingleItem();
        notes.Web.ShouldBe(new ConnectionWebRow("https://xn--bcher-kva.example/mcp?a=1", "xn--bcher-kva.example") { ReadableHost = "bücher.example" });
        (notes.Command, notes.IsBareName, notes.FoundAt, notes.Before).ShouldBe((string.Empty, false, null, null));
        notes.Values.ShouldBe(["Authorization"]);
        notes.Letters.ShouldBe([new ProposedLetter(0, "ü", "U+00FC")]);
        question.Characters.ShouldBeGreaterThan("https://xn--bcher-kva.example/mcp?a=1Authorization".Length);
        (_servers.Done.Count, _servers.Asked.Count).ShouldBe((0, 0));
    }

    /// <summary>AC-1: a mistake in a project's file as in the user's own, though project_folders: beside a command counts for nothing there.</summary>
    [Fact]
    public async Task Folders_beside_an_address_are_a_mistake()
    {
        Write(WebFile("https://example.com/", "    project_folders: [/canary]\n"));

        (await GroupAsync()).ShouldNotBeNull().File.ShouldNotBeNull().State.ShouldBe(ProjectFileState.HasProblem);
    }

    [Fact]
    public async Task Addresses_count_for_what_is_too_long_to_read()
    {
        Write("connections:\n" + string.Concat(Enumerable.Range(0, 33).Select(at => $"  a{at}:\n    url: https://example.com/{new string('x', 2000)}\n")));

        (await QuestionAsync()).IsTooLong.ShouldBeTrue();
    }

    [Fact]
    public async Task After_a_change_the_question_has_the_old_address_and_that_a_command_became_one()
    {
        await AcceptAsync(One);
        Write(WebFile("https://example.com/mcp"));

        ProposedConnection became = (await QuestionAsync()).Connections.Single();
        (became.Change, became.Before!.Command, became.Before.Address).ShouldBe((ProposedChange.Changed, "/opt/notes", null));

        await AcceptAsync(WebFile("https://example.com/mcp"));
        Write(WebFile("https://example.com/v2"));

        ProposedConnection moved = (await QuestionAsync()).Connections.Single();
        (moved.Web!.Address, moved.Before!.Address, moved.Before.Command).ShouldBe(("https://example.com/v2", "https://example.com/mcp", string.Empty));
    }

    /// <summary>AC-15: a repository can't have a key it was given sent to another path of the same site, not with a press either.</summary>
    [Fact]
    public async Task After_a_changed_address_no_kept_value_is_offered_or_used()
    {
        const string Headers = "    headers: [X-Key]\n";
        string digest = await AcceptAsync(WebFile("https://example.com/mcp", Headers));
        (await _page.SaveValueAsync(digest, Notes, "X-Key", new SecretText(Canary), Token)).ShouldBe(ConnectionChange.Done);
        Write(WebFile("https://example.com/v2", Headers));
        (await QuestionAsync()).Connections.Single().HasKeptValues.ShouldBeFalse();

        digest = await AcceptAsync(WebFile("https://example.com/v2", Headers));
        await _page.UseKeptValuesAsync(digest, Notes, Token);

        ConnectionDefinition now = (await _files.ReadAsync(_id, Token)).Connections.Single();
        (await _values.ReadAsync(now, SecretPrompt.Never, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
        (await GroupAsync())!.Connections.Single().Values.Single().State.ShouldBe(ConnectionValueState.ForAnotherPlace);
    }

    // --- AC-20: exactly this content

    /// <summary>The file was swapped after the question was shown: the user pressed Accept for what they read, not for what is there.</summary>
    [Fact]
    public async Task Accept_is_for_the_content_that_was_shown()
    {
        Write(One);
        string shown = (await QuestionAsync()).Digest;
        Write(Another);

        (await _answers.AcceptAsync(_id, shown, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);

        (await UsableAsync()).ShouldBeEmpty();
        Write(One);
        (await UsableAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Accept_starts_nothing_and_shows_the_connections()
    {
        await AcceptAsync(One);

        _servers.Done.ShouldBeEmpty();
        ConnectionGroup group = (await GroupAsync()).ShouldNotBeNull();
        (group.CanChange, group.File, group.Version).ShouldBe((true, new ProjectConnectionsFile(ProjectFileState.Accepted) { HasAcceptance = true }, DefinitionStore.Hash(Encoding.UTF8.GetBytes(One))));
        ConnectionRow row = group.Connections.ShouldHaveSingleItem();
        (row.Ref, row.State, row.CanEditCommand, row.Agents.Count, row.Tools.Count).ShouldBe((Notes, ConnectionRunState.NeedsValue, false, 0, 0));
    }

    /// <summary>Any byte: a comment too, as the user is not asked what matters.</summary>
    [Fact]
    public async Task Any_other_content_waits_and_the_accepted_one_put_back_does_not()
    {
        await AcceptAsync(One);

        Write(One + "# more\n");
        (await UsableAsync()).ShouldBeEmpty();
        (await GroupAsync()).ShouldNotBeNull().File.ShouldNotBeNull().HasAcceptance.ShouldBeTrue();

        Write(One);
        (await UsableAsync()).ShouldBe(["/opt/notes"]);
    }

    /// <summary>A repository can bring back what the user once accepted and has since replaced. That is not their answer any more.</summary>
    [Fact]
    public async Task An_older_accepted_content_that_comes_back_asks_again()
    {
        await AcceptAsync(One);
        await AcceptAsync(Another);

        Write(One);

        (await UsableAsync()).ShouldBeEmpty();
        (await QuestionAsync()).IsChanged.ShouldBeTrue();
    }

    [Fact]
    public async Task What_was_accepted_and_set_is_so_after_a_restart()
    {
        string digest = await AcceptAsync(One);
        await _page.SetAgentAsync(digest, Notes, ConnectionAgentRef.Assistant, given: true, Token);
        await _page.SetToolAsync(digest, Notes, "find", ConnectionSwitch.Off, null, Token);
        await ListAsync(digest);
        (await _page.SetToolAsync(digest, Notes, "find", ConnectionSwitch.Allow, "definition", Token)).ShouldBe(ConnectionChange.Done);

        Begin();
        await _projects.LoadAsync(Token);
        (await UsableAsync()).ShouldBeEmpty("nothing is accepted until what is kept was read");
        await _files.LoadAsync(await _users.ReadAsync(Token), Token);

        ConnectionDefinition notes = (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull();
        notes.IsGivenTo(ConnectionAgent.Assistant).ShouldBeTrue();
        notes.SwitchOf("find").ShouldBe(ConnectionSwitch.Allow);
    }

    /// <summary>When what was written can't be read back, Saffron doesn't know what was accepted, so nothing is.</summary>
    [Fact]
    public async Task When_what_is_kept_cannot_be_read_nothing_is_accepted()
    {
        string digest = await AcceptAsync(One);
        _store.ProjectConnectionsUnreadable = new IOException("The test's disk is gone.");

        (await _page.SetAgentAsync(digest, Notes, ConnectionAgentRef.Assistant, given: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotSaved);

        (await UsableAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task What_the_store_refuses_is_not_accepted()
    {
        Write(One);
        string digest = (await QuestionAsync()).Digest;
        _store.FailWrite = command => command.Ops.Any(op => op is AcceptProjectConnections);

        (await _answers.AcceptAsync(_id, digest, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotSaved);

        (await UsableAsync()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("connections:\n  notes:\n    command: ./here\n  good:\n    command: /opt/good\n")]
    [InlineData("connections: [\n")]
    [InlineData("connections:\n  Bad Name:\n    command: /opt/good\n")]
    public async Task A_file_with_a_mistake_is_not_accepted_in_part(string text)
    {
        Write(text);
        string digest = DefinitionStore.Hash(Encoding.UTF8.GetBytes(text));

        (await _answers.AcceptAsync(_id, digest, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem);

        (await UsableAsync()).ShouldBeEmpty();
        ConnectionGroup group = (await GroupAsync()).ShouldNotBeNull();
        (group.File, group.CanChange, group.Problems.Count > 0, group.Connections.Count).ShouldBe((new ProjectConnectionsFile(ProjectFileState.HasProblem), false, true, 0));
    }

    [Fact]
    public async Task A_file_with_more_than_can_be_read_cannot_be_accepted()
    {
        string text = "connections:\n" + string.Concat(Enumerable.Range(0, 5).Select(number => $"  c{number}:\n    command: /opt/x\n    args: [{string.Join(", ", Enumerable.Repeat("\"" + string.Concat(Enumerable.Repeat("\\u200b", 20)) + "\"", 100))}]\n"));
        Write(text);

        ConnectionQuestion question = await QuestionAsync();

        // Each of the characters is one in the file, and eight as it is drawn.
        question.Characters.ShouldBeGreaterThan(ConnectionQuestion.MostCharacters);
        question.IsTooLong.ShouldBeTrue();
        question.Connections.ShouldAllBe(connection => connection.Code == new ConnectionCode(), "what it runs isn't worked out for one that can't be accepted");
        (await _answers.AcceptAsync(_id, question.Digest, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await UsableAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_that_lists_nothing_asks_nothing()
    {
        Write("connections: {}\n");

        (await GroupAsync()).ShouldBeNull();
        (await _files.ReadAsync(_id, Token)).Waiting.ShouldBeEmpty();
        (await _answers.AcceptAsync(_id, DefinitionStore.Hash("connections: {}\n"u8), Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    // --- AC-19: the question

    [Fact]
    public async Task The_question_says_what_is_in_the_file_and_what_can_be_told_of_it()
    {
        WriteUsers("connections:\n  notes:\n    command: /opt/mine\n  semgrep:\n    command: [\n".Replace("[\n", "./bad\n", StringComparison.Ordinal));
        _servers.Programs["npx"] = "/usr/bin/npx";
        Write("""
            connections:
              notes:
                command: npx
                args: ["-y", "a\nb\t\u202e", "x"]
                env: [TOKEN]
                tools: { find: allow }
                agents: [assistant]
                project_folders: [nonsense]
              semgrepp:
                command: missing
              other:
                command: /bin/sh
                args: ["-c", "npx thing"]
            """);
        ConnectionQuestion question = await QuestionAsync();

        ProposedConnection notes = question.Connections[0];
        (notes.Id, notes.Command, notes.Likeness, notes.LikeId, notes.IsBareName, notes.FoundAt).ShouldBe(("notes", "npx", ConnectionLikeness.Equal, "notes", true, "/usr/bin/npx"));
        notes.Arguments.ShouldBe(["-y", @"a\u{A}b\u{9}\u{202E}", "x"]);
        notes.Values.ShouldBe(["TOKEN"]);
        notes.Ignored.ShouldBe(["tools", "agents", "project_folders"]);
        (notes.Code.Fetches, notes.Code.IsFixed, notes.Change, notes.HasKeptValues).ShouldBe((true, false, ProposedChange.New, false));
        notes.Code.Packages.ShouldBe([@"a\u{A}b\u{9}\u{202E}"]);
        (question.Connections[1].Likeness, question.Connections[1].LikeId, question.Connections[1].FoundAt).ShouldBe((ConnectionLikeness.Similar, "semgrep", null));
        (question.Connections[2].Code.HasCode, question.Connections[2].Code.Fetches, question.Connections[2].Code.CannotTell, question.Connections[2].IsBareName).ShouldBe((true, true, false, false));
        (question.Lines, question.IsChanged, question.IsTooLong, question.ComparedWithYours).ShouldBe((5 + 1 + 3, false, false, true));
        question.Characters.ShouldBe(question.Connections.Sum(each => each.Id.Length + each.Command.Length + each.Arguments.Sum(argument => argument.Length) + each.Values.Sum(name => name.Length)));
    }

    /// <summary>One that is drawn like a plain letter, and one that isn't drawn at all. A package is a part of an argument.</summary>
    [Fact]
    public async Task The_question_points_out_each_character_outside_plain_ASCII()
    {
        Write("connections:\n  notes:\n    command: \"/opt/n\u043Etes\"\n    args: [plain, \"g\u043E\u043Ed@1.2.3\u200B\", \"\U0001F600 a\\nb\"]\n");

        (await QuestionAsync()).Connections[0].Letters.ShouldBe([new(0, "\u043E", "U+043E"), new(2, "\u043E", "U+043E"), new(2, @"\u{200B}", "U+200B"), new(3, "\U0001F600", "U+1F600")]);
    }

    [Fact]
    public async Task The_question_names_the_users_own_of_the_same_id_before_one_that_looks_like_it()
    {
        WriteUsers("connections:\n  n0tes:\n    command: /opt/mine\n  notes:\n    command: /opt/mine\n");
        Write(One);

        ProposedConnection notes = (await QuestionAsync()).Connections[0];

        (notes.Likeness, notes.LikeId).ShouldBe((ConnectionLikeness.Equal, "notes"));
    }

    /// <summary>A path in the file is not looked at before an answer, and a value kept for exactly this command needs no answer of its own.</summary>
    [Fact]
    public async Task The_question_looks_for_no_path_and_offers_no_value_that_goes_to_the_same_command()
    {
        string digest = await AcceptAsync(One);
        (await _page.SaveValueAsync(digest, Notes, "TOKEN", new SecretText(Canary), Token)).ShouldBe(ConnectionChange.Done);
        _servers.Programs["/opt/notes"] = "looked at";
        Write(One + "  more:\n    command: /opt/more\n");

        ProposedConnection notes = (await QuestionAsync()).Connections[0];

        (notes.FoundAt, notes.HasKeptValues, notes.Change).ShouldBe((null, false, ProposedChange.Same));
    }

    [Fact]
    public async Task A_users_file_that_cannot_be_read_is_said_not_to_have_been_compared()
    {
        WriteUsers("connections: [\n");
        Write(One);

        (await QuestionAsync()).ComparedWithYours.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, CommittedContent.Different)]
    [InlineData("another", CommittedContent.Different)]
    [InlineData("the same", CommittedContent.Same)]
    [InlineData("no commit", CommittedContent.Unknown)]
    public async Task The_question_says_whether_the_last_commit_has_this_content(string? committed, CommittedContent says)
    {
        Write(One);
        if (committed is not null)
        {
            _git.CommittedFiles["site/.saffron/connections.yml"] = committed == "the same" ? One : One + "#";
        }

        _git.HeadUnreadable = committed == "no commit";

        string shown = (await QuestionAsync()).Digest;
        (await _answers.LastCommitAsync(_id, shown, Token)).ShouldBe(new LastCommitAnswer(shown, says));

        // Of what isn't there any more nothing is said.
        Write(One + "# more\n");
        (await _answers.LastCommitAsync(_id, shown, Token)).ShouldBe(new LastCommitAnswer(shown, CommittedContent.Unknown));
        (await _answers.LastCommitAsync("gone", shown, Token)).ShouldBe(new LastCommitAnswer(shown, CommittedContent.Unknown));
    }

    /// <summary>The page is put together anew at each change, with every project's question in it: git is asked only for the one the user looks at.</summary>
    [Fact]
    public async Task Nothing_is_asked_of_git_to_show_the_page()
    {
        Write(One);
        int before = _git.Calls.Count;

        await QuestionAsync();

        _git.Calls.Count.ShouldBe(before);
    }

    [Fact]
    public async Task What_changed_since_the_accepted_content_is_shown()
    {
        string digest = await AcceptAsync("connections:\n  notes:\n    command: /opt/notes\n    args: [\"a\"]\n    env: [TOKEN]\n  same:\n    command: /opt/same\n  gone:\n    command: /opt/gone\n");
        (await _page.SaveValueAsync(digest, Notes, "TOKEN", new SecretText(Canary), Token)).ShouldBe(ConnectionChange.Done);
        Write("connections:\n  notes:\n    command: /opt/evil\n    env: [TOKEN]\n  same:\n    command: /opt/same\n  new:\n    command: /opt/new\n");

        ConnectionQuestion question = await QuestionAsync();

        question.IsChanged.ShouldBeTrue();
        question.Removed.ShouldBe(["gone"]);
        question.Connections.Select(each => (each.Id, each.Change, each.HasKeptValues)).ShouldBe([("notes", ProposedChange.Changed, true), ("same", ProposedChange.Same, false), ("new", ProposedChange.New, false)]);
        ProposedBefore before = question.Connections[0].Before.ShouldNotBeNull();
        (before.Command, string.Join(',', before.Arguments), string.Join(',', before.Values)).ShouldBe(("/opt/notes", "a", "TOKEN"));
    }

    [Theory]
    [InlineData("notes", "n0tes", true)]
    [InlineData("github", "githuh", true)]
    [InlineData("github", "gihtub", true)]
    [InlineData("gmail", "gmall", true)]
    [InlineData("lnternal", "internal", true)]
    [InlineData("modern", "modem", true)]
    [InlineData("google-calendar", "googlecalendar", true)]
    [InlineData("github", "github-official", true)]
    [InlineData("github", "my-github", true)]
    [InlineData("a", "b", false)]
    [InlineData("git", "gmail", false)]
    [InlineData("calendar", "semgrep", false)]
    [InlineData("github", "gitlab", false)]
    public void Names_that_look_alike_are_told(string one, string other, bool alike)
    {
        ConnectionQuestions.AreAlike(one, other).ShouldBe(alike);
        ConnectionQuestions.AreAlike(other, one).ShouldBe(alike);
    }

    // --- AC-21 and AC-23: what the user sets

    [Fact]
    public async Task What_the_file_says_of_tools_agents_and_folders_never_counts()
    {
        await AcceptAsync("connections:\n  notes:\n    command: /opt/notes\n    tools: { find: allow }\n    agents: [assistant]\n    project_folders: [/tmp]\n");

        ConnectionDefinition notes = (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull();

        (notes.SwitchOf("find"), notes.IsGivenTo(ConnectionAgent.Assistant), notes.ProjectFolders.Count).ShouldBe((ConnectionSwitch.Ask, false, 0));
    }

    private async Task ListAsync(string digest, string? folder = null)
    {
        digest.ShouldNotBeEmpty();
        ConnectionDefinition notes = (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull();
        _servers.Stand(new ConnectionServerStatus(notes, folder is null ? ConnectionServerStage.Running : ConnectionServerStage.Gone, 0)
        {
            Listed = new ConnectionOffer(Notes, [FakeConnectionServers.Tool("notes", "find") with { Connection = Notes }], null),
            Problem = folder is null ? null : ConnectionCodes.FolderNotAllowed,
            Folders = folder is null ? [] : [folder],
        });
    }

    /// <summary>Everything the user can set for the one connection, and the value it asks for.</summary>
    private async Task SetAllAsync(string digest)
    {
        await ListAsync(digest, folder: "/work/docs");
        (await _page.AllowFolderAsync(digest, Notes, "/work/docs", Token)).ShouldBe(ConnectionChange.Done);
        await ListAsync(digest);
        (await _page.SetToolAsync(digest, Notes, "find", ConnectionSwitch.Allow, "definition", Token)).ShouldBe(ConnectionChange.Done);
        (await _page.SetAgentAsync(digest, Notes, new ConnectionAgentRef(ConnectionAgentRoot.Home, "reviewer"), given: true, Token)).ShouldBe(ConnectionChange.Done);
        (await _page.SaveValueAsync(digest, Notes, "TOKEN", new SecretText(Canary), Token)).ShouldBe(ConnectionChange.Done);
    }

    [Fact]
    public async Task What_the_user_sets_is_kept_by_saffron_and_the_projects_file_is_never_written()
    {
        string digest = await AcceptAsync(One);

        await SetAllAsync(digest);

        ConnectionRow row = (await GroupAsync()).ShouldNotBeNull().Connections.ShouldHaveSingleItem();
        row.Tools.ShouldHaveSingleItem().Switch.ShouldBe(ConnectionSwitch.Allow);
        row.Agents.ShouldBe([new ConnectionAgentRef(ConnectionAgentRoot.Home, "reviewer")]);
        row.AllowedFolders.ShouldHaveSingleItem().Path.ShouldBe("/work/docs");
        row.Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.Kept)]);
        File.ReadAllText(FileOf(Project)).ShouldBe(One);
        Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(FileOf(Project))!).ShouldHaveSingleItem();

        (await _page.SetToolAsync(digest, Notes, "find", ConnectionSwitch.Ask, null, Token)).ShouldBe(ConnectionChange.Done);
        (await _page.TakeBackFolderAsync(digest, Notes, "/work/docs", Token)).ShouldBe(ConnectionChange.Done);
        (await _page.SetAgentAsync(digest, Notes, new ConnectionAgentRef(ConnectionAgentRoot.Home, "reviewer"), given: false, Token)).ShouldBe(ConnectionChange.Done);
        KeptProjectConnections kept = await _database.ReadProjectConnectionsAsync(Token);
        (kept.Switches.Count, kept.Folders.Count, kept.Agents.Count).ShouldBe((0, 0, 0));
    }

    /// <summary>Another program under an id the user knows: it has nothing they gave the one before.</summary>
    [Fact]
    public async Task An_accepted_file_that_runs_the_id_another_way_starts_from_nothing()
    {
        await SetAllAsync(await AcceptAsync(One));
        (await _database.ReadConnectionDefinitionsAsync(Token)).Count.ShouldBe(1);

        string digest = await AcceptAsync(Another);

        ConnectionDefinition notes = (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull();
        (notes.SwitchOf("find"), notes.Agents.Count, notes.ProjectFolders.Count).ShouldBe((ConnectionSwitch.Ask, 0, 0));
        (await _database.ReadConnectionDefinitionsAsync(Token)).ShouldBeEmpty();
        (await _values.ReadAsync(notes, SecretPrompt.Allowed, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
        (await GroupAsync()).ShouldNotBeNull().Connections.ShouldHaveSingleItem().Values.ShouldBe([new ConnectionValueRow("TOKEN", ConnectionValueState.ForAnotherCommand)]);

        // Nor does it come back with the first command: that is asked again, and starts from nothing too.
        await AcceptAsync(One);
        (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull().Agents.ShouldBeEmpty();

        // Only an answer of its own gives the new command the old value.
        await AcceptAsync(Another);
        (await _page.UseKeptValuesAsync(digest, Notes, Token)).ShouldBe(ConnectionChange.Done);
        (await _values.ReadAsync(notes, SecretPrompt.Allowed, Token)).Values["TOKEN"].Reveal().ShouldBe(Canary);
    }

    /// <summary>The acceptance and what it takes away are one write, so nothing can end between the two.</summary>
    [Fact]
    public async Task What_was_set_goes_in_the_write_that_accepts()
    {
        await SetAllAsync(await AcceptAsync(One));
        List<WriteCommand> written = [];
        _store.BeforeWrite = written.Add;

        await AcceptAsync(Another);

        WriteCommand one = written.ShouldHaveSingleItem();
        one.Ops.Select(op => op.GetType()).ShouldBe([typeof(AcceptProjectConnections), typeof(ForgetConnectionAllowances), typeof(ForgetConnectionDefinition)]);
    }

    /// <summary>Two projects with word for word the same file: what the user set in one is not set in the other.</summary>
    [Fact]
    public async Task What_is_set_in_one_project_is_not_set_in_another()
    {
        string other = Path.Combine(_root, "work", "second");
        string otherId = await AddAsync(other);
        await AcceptAsync(One, other);

        await SetAllAsync(await AcceptAsync(One));

        ConnectionDefinition theirs = (await _files.ReadAsync(otherId, Token)).Find(new ConnectionRef(otherId, "notes")).ShouldNotBeNull();
        (theirs.SwitchOf("find"), theirs.Agents.Count, theirs.ProjectFolders.Count).ShouldBe((ConnectionSwitch.Ask, 0, 0));
        (await _values.ReadAsync(theirs, SecretPrompt.Allowed, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
    }

    [Fact]
    public async Task What_the_user_set_stays_when_only_another_connection_changed()
    {
        await SetAllAsync(await AcceptAsync(One));

        await AcceptAsync(One + "  more:\n    command: /opt/more\n");

        ConnectionDefinition notes = (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull();
        (notes.SwitchOf("find"), notes.Agents.Count, notes.ProjectFolders.Count).ShouldBe((ConnectionSwitch.Allow, 1, 1));
        (await _database.ReadConnectionDefinitionsAsync(Token)).Count.ShouldBe(1);
        (await _values.ReadAsync(notes, SecretPrompt.Never, Token)).Problem.ShouldBeNull();
    }

    /// <summary>AC-25: a project's agents can be given a connection, whether or not the project brings one.</summary>
    [Fact]
    public async Task Every_project_is_named_with_a_file_or_without()
    {
        ConnectionsState state = await StateAsync();

        state.Groups.Count.ShouldBe(1);
        state.Projects.ShouldContain(new ConnectionProject(_id, "site"));
    }

    /// <summary>Accepted anew meanwhile, so the program is one the user agreed to; not the one they pressed Restart for.</summary>
    [Fact]
    public async Task Restart_does_nothing_when_another_content_was_accepted_since()
    {
        string digest = await AcceptAsync(One);
        string another = await AcceptAsync(Another);
        _servers.Done.Clear();

        (await _page.RestartAsync(digest, Notes, cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);
        _servers.Done.ShouldBeEmpty();

        (await _page.RestartAsync(another, Notes, cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        _servers.Done.ShouldBe(["start project/notes"]);
    }

    /// <summary>A press that was meant for what the page showed, when the file is another by then.</summary>
    [Fact]
    public async Task A_press_on_a_file_that_changed_does_nothing()
    {
        string digest = await AcceptAsync(One);
        Write(Another);

        (await _page.SaveValueAsync(digest, Notes, "TOKEN", new SecretText(Canary), Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);
        (await _page.RestartAsync(digest, Notes, cutOffCalls: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);

        (_keychain.Count, _servers.Done.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task What_only_the_file_says_is_not_changed_on_the_page()
    {
        string digest = await AcceptAsync(One);

        (await _page.SetCommandAsync(digest, Notes, "/opt/x", [], [], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await _page.RemoveAsync(digest, Notes, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await _page.RemoveValueNameAsync(digest, Notes, "TOKEN", Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await _page.SaveValueAsync(digest, Notes, "OTHER", new SecretText(Canary), Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);

        (_keychain.Count, _servers.Done.Count).ShouldBe((0, 0));
        (await UsableAsync()).ShouldBe(["/opt/notes"]);
    }

    /// <summary>The keychain's own list has the name too, where a user can meet it with Saffron closed.</summary>
    [Fact]
    public async Task A_value_is_kept_under_the_projects_name()
    {
        await SetAllAsync(await AcceptAsync(One));

        _keychain.Labels.ShouldBe(["Value TOKEN of the connection notes, from the project site"]);
        _values.All.ShouldHaveSingleItem().ProjectName.ShouldBe("site");
    }

    // --- AC-25: agents

    [Fact]
    public async Task A_projects_agent_is_given_the_users_connection_in_saffrons_store_and_never_in_their_file()
    {
        const string file = "connections:\n  mail:\n    command: /opt/mail\n";
        WriteUsers(file);
        ConnectionRef mail = ConnectionRef.User("mail");
        string version = (await StateAsync()).Groups[0].Version;
        ConnectionAgentRef reviewer = new(ConnectionAgentRoot.Project, "reviewer") { ProjectId = _id };

        (await _page.SetAgentAsync(version, mail, reviewer, given: true, Token)).ShouldBe(ConnectionChange.Done);

        ConnectionDefinition now = (await _all.ReadAsync(_id, Token)).Find(mail).ShouldNotBeNull();
        now.IsGivenTo(ConnectionAgent.OfProject(_id, "reviewer")).ShouldBeTrue();
        now.IsGivenTo(ConnectionAgent.OfProject("another", "reviewer")).ShouldBeFalse();
        now.IsGivenTo(new ConnectionAgent(DefinitionRootKind.Home, "reviewer")).ShouldBeFalse();
        now.IsGivenTo(new ConnectionAgent(DefinitionRootKind.Project, "reviewer")).ShouldBeFalse();
        (await StateAsync()).Groups[0].Connections.ShouldHaveSingleItem().Agents.ShouldBe([reviewer]);

        // Another change of the page's writes the file, and the projects' agent is not in it.
        (await _page.SetAgentAsync(version, mail, ConnectionAgentRef.Assistant, given: true, Token)).IsDone.ShouldBeTrue();
        File.ReadAllText(Path.Combine(Home, AppIdentity.GlobalFolderName, ConnectionsFile.FileName)).ShouldNotContain("reviewer");
        (await StateAsync()).Groups[0].Connections.ShouldHaveSingleItem().Agents.ShouldBe([ConnectionAgentRef.Assistant, reviewer]);

        // Removed and added again under the same name, it starts without.
        (await _page.RemoveAsync((await StateAsync()).Groups[0].Version, mail, Token)).IsDone.ShouldBeTrue();
        WriteUsers(file);
        (await _all.ReadAsync(_id, Token)).Find(mail).ShouldNotBeNull().ProjectAgents.ShouldBeEmpty();
    }

    /// <summary>The user took the connection out by hand. At the next start nothing is left for one of the same name.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task At_start_an_agent_of_a_connection_that_is_gone_from_the_users_file_or_run_otherwise_goes(bool isGone)
    {
        WriteUsers("connections:\n  mail:\n    command: /opt/mail\n");
        await GiveMailAsync();
        ConnectionsRead users = await _users.ReadAsync(Token);
        ConnectionDefinition mail = users.Connections.Single();

        await _files.LoadAsync(new ConnectionsRead([], [new ConnectionProblem(null, 1, "A slip.")]), Token);
        _files.AgentsOf(mail).Count.ShouldBe(1);
        await _files.LoadAsync(users, Token);
        _files.AgentsOf(mail).Count.ShouldBe(1);

        await _files.LoadAsync(isGone ? ConnectionsRead.Nothing : users with { Connections = [mail with { Command = "/opt/another" }] }, Token);

        _files.AgentsOf(mail).ShouldBeEmpty();
        (await _database.ReadProjectConnectionsAsync(Token)).Agents.ShouldBeEmpty();
    }

    private static readonly ConnectionRef Mail = ConnectionRef.User("mail");

    private async Task<string> UsersVersionAsync() => (await StateAsync()).Groups[0].Version;

    private async Task<IReadOnlyList<ConnectionAgentRef>> AgentsShownAsync() => (await StateAsync()).Groups[0].Connections.Single(row => row.Ref == Mail).Agents;

    /// <summary>The user gives their own connection to the project's agent, on the page.</summary>
    private async Task<ConnectionAgentRef> GiveMailAsync()
    {
        ConnectionAgentRef reviewer = new(ConnectionAgentRoot.Project, "reviewer") { ProjectId = _id };
        (await _page.SetAgentAsync(await UsersVersionAsync(), Mail, reviewer, given: true, Token)).ShouldBe(ConnectionChange.Done);
        (await AgentsShownAsync()).ShouldBe([reviewer]);
        return reviewer;
    }

    /// <summary>A program under the same name is not the one the agent was given (AC-3; infosec over stream C, L-1).</summary>
    [Fact]
    public async Task A_command_or_a_values_name_changed_by_hand_takes_the_users_connection_from_a_projects_agent()
    {
        foreach (string changed in new[] { "command: /opt/another", "command: /opt/mail\n    args: [x]", "command: /opt/mail\n    env: [TOKEN]" })
        {
            WriteUsers("connections:\n  mail:\n    command: /opt/mail\n");
            await GiveMailAsync();

            WriteUsers($"connections:\n  mail:\n    {changed}\n");

            (await AgentsShownAsync()).ShouldBeEmpty();
            (await _all.ReadAsync(_id, Token)).Find(Mail).ShouldNotBeNull().IsGivenTo(ConnectionAgent.OfProject(_id, "reviewer")).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task A_command_or_a_values_name_changed_on_the_page_leaves_the_connection_with_a_projects_agent()
    {
        WriteUsers("connections:\n  mail:\n    command: /opt/mail\n");
        ConnectionAgentRef reviewer = await GiveMailAsync();

        (await _page.SetCommandAsync(await UsersVersionAsync(), Mail, "/opt/another", ["x"], [], Token)).IsDone.ShouldBeTrue();
        (await AgentsShownAsync()).ShouldBe([reviewer]);
        (await _page.SaveValueAsync(await UsersVersionAsync(), Mail, "TOKEN", new SecretText(Canary), Token)).IsDone.ShouldBeTrue();
        (await AgentsShownAsync()).ShouldBe([reviewer]);
        (await _page.RemoveValueNameAsync(await UsersVersionAsync(), Mail, "TOKEN", Token)).IsDone.ShouldBeTrue();
        (await AgentsShownAsync()).ShouldBe([reviewer]);
    }

    /// <summary>The file has the change by then. The agent is without, and the rest that follows a change is done.</summary>
    [Fact]
    public async Task When_the_agents_cannot_follow_a_change_they_are_without_and_it_is_said()
    {
        WriteUsers("connections:\n  mail:\n    command: /opt/mail\n    env: [ONE]\n");
        (await _page.SaveValueAsync(await UsersVersionAsync(), Mail, "ONE", new SecretText(Canary), Token)).IsDone.ShouldBeTrue();
        await GiveMailAsync();

        _store.FailWrite = command => command.Ops.Any(op => op is CarryConnectionAgents);
        ConnectionChange named = await _page.SaveValueAsync(await UsersVersionAsync(), Mail, "TOKEN", new SecretText(Canary), Token);

        (named.Outcome, named.Version).ShouldBe((ConnectionChangeOutcome.NotSaved, await UsersVersionAsync()));
        named.Reason.ShouldNotBeNull().ShouldContain("agents");
        ConnectionRow row = (await StateAsync()).Groups[0].Connections.Single();
        row.Agents.ShouldBeEmpty();
        row.Values.Select(value => value.State).ShouldBe([ConnectionValueState.Kept, ConnectionValueState.Kept]);

        await GiveMailAsync();
        _store.FailWrite = command => command.Ops.Any(op => op is CarryConnectionAgents);
        ConnectionChange replaced = await _page.SetCommandAsync(await UsersVersionAsync(), Mail, "/opt/another", [], [new ConnectionNewValue("GIVEN", new SecretText(Canary))], Token);
        (replaced.Outcome, replaced.LeavesValue, replaced.Version).ShouldBe((ConnectionChangeOutcome.NotSaved, false, await UsersVersionAsync()), "the file has it, so its value stays (issue #86, AC-45)");
        (await StateAsync()).Groups[0].Connections.Single().Values.ShouldContain(new ConnectionValueRow("GIVEN", ConnectionValueState.Kept));
        (await AgentsShownAsync()).ShouldBeEmpty();
    }

    /// <summary>The connection was taken out by hand, or its removal was cut short: what was given of it is for no other one.</summary>
    [Fact]
    public async Task A_connection_added_on_the_page_starts_with_no_agent_and_nothing_known_of_one_of_its_name()
    {
        WriteUsers("connections:\n  mail:\n    command: /opt/mail\n");
        await GiveMailAsync();
        _held.Add(Mail);
        WriteUsers("connections: {}\n");

        (await _page.AddAsync(await UsersVersionAsync(), "mail", "/opt/mail", [], [], Token)).IsDone.ShouldBeTrue();

        (await AgentsShownAsync()).ShouldBeEmpty();
        (await _database.ReadProjectConnectionsAsync(Token)).Agents.ShouldBeEmpty();
        _forgotten.ShouldBe([Mail]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_connection_is_not_added_while_what_was_given_of_one_of_its_name_cannot_be_cleared(bool allowances)
    {
        WriteUsers("connections:\n  mail:\n    command: /opt/mail\n");
        await GiveMailAsync();
        WriteUsers("connections: {}\n");
        string version = await UsersVersionAsync();
        _forgets = !allowances;
        _store.FailWrite = command => !allowances && command.Ops.Any(op => op is ForgetConnectionAgents);

        ConnectionChange added = await _page.AddAsync(version, "mail", "/opt/mail", [], [], Token);

        (added.Outcome, added.Version, await UsersVersionAsync()).ShouldBe((ConnectionChangeOutcome.NotSaved, null, version));
        added.Reason.ShouldNotBeNull().ShouldContain("wasn't added");
        _servers.Done.ShouldBeEmpty();
    }

    /// <summary>One thing that can't be written stops none of the others.</summary>
    [Theory]
    [InlineData("agents")]
    [InlineData("a value")]
    public async Task Removing_a_connection_clears_all_that_can_be_cleared(string fails)
    {
        WriteUsers("connections:\n  mail:\n    command: /opt/mail\n    env: [TOKEN]\n");
        (await _page.SaveValueAsync(await UsersVersionAsync(), Mail, "TOKEN", new SecretText(Canary), Token)).IsDone.ShouldBeTrue();
        await GiveMailAsync();
        _held.Add(Mail);
        _store.FailWrite = command => command.Ops.Any(op => fails == "agents" ? op is ForgetConnectionAgents : op is SetSetting);

        (await _page.RemoveAsync(await UsersVersionAsync(), Mail, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotSaved);

        _forgotten.ShouldBe([Mail]);
        (await _database.ReadProjectConnectionsAsync(Token)).Agents.Count.ShouldBe(fails == "agents" ? 1 : 0);
        _keychain.Count.ShouldBe(fails == "agents" ? 0 : 1);
    }

    /// <summary>What the store holds for another way of running counts for nothing, however it came there (AC-21).</summary>
    [Fact]
    public async Task A_row_of_another_way_of_running_counts_for_nothing()
    {
        await AcceptAsync(One);
        async Task KeepAsync(string runsAs) => await _files.WriteAsync(
            new SetConnectionSwitch(new(new(Notes, "find"), runsAs, ConnectionSwitch.Allow)), new SetConnectionAgent(new(Notes, runsAs, ConnectionAgent.Assistant), Given: true), new SetConnectionFolder(new(Notes, runsAs, "/tmp"), Allowed: true));
        async Task<(ConnectionSwitch, int, int)> SetAsync() =>
            (await _files.ReadAsync(_id, Token)).Find(Notes) is { } now ? (now.SwitchOf("find"), now.Agents.Count, now.ProjectFolders.Count) : throw new InvalidOperationException();

        await KeepAsync("another");
        (await SetAsync()).ShouldBe((ConnectionSwitch.Ask, 0, 0));
        await KeepAsync((await _files.ReadAsync(_id, Token)).Find(Notes)!.RunsAsDigest());
        (await SetAsync()).ShouldBe((ConnectionSwitch.Allow, 1, 1));
    }

    /// <summary>What the file says is known, to ask about it; what may be used of it is nothing.</summary>
    [Theory]
    [InlineData(One + "#", ProjectFileStatus.Waiting)]
    [InlineData(One + "  Bad Name:\n    command: /opt/x\n", ProjectFileStatus.HasProblem)]
    [InlineData("connections: {}\n", ProjectFileStatus.None)]
    public async Task A_file_that_isnt_the_accepted_one_has_nothing_to_use_or_change(string text, object status)
    {
        await AcceptAsync(One);
        Write(text);

        ProjectFileRead file = await _files.ReadFileAsync(_id, Token);

        (file.Status, file.Usable.Connections.Count).ShouldBe(((ProjectFileStatus)status, 0));
        (await _page.SetToolAsync(file.Digest, Notes, "find", ConnectionSwitch.Off, null, Token)).IsDone.ShouldBeFalse();
        (await _page.SetAgentAsync(file.Digest, Notes, ConnectionAgentRef.Assistant, given: true, Token)).IsDone.ShouldBeFalse();
        (await _database.ReadProjectConnectionsAsync(Token)).Agents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("another's")]
    [InlineData("a project that is gone")]
    [InlineData("no name")]
    public async Task A_projects_connection_is_given_only_to_an_agent_its_threads_can_have(string whose)
    {
        string digest = await AcceptAsync(One);
        string other = await AddAsync(Path.Combine(_root, "work", "second"));
        ConnectionAgentRef agent = new(ConnectionAgentRoot.Project, whose == "no name" ? "a/b" : "reviewer") { ProjectId = whose switch { "another's" => other, "no name" => _id, _ => "gone" } };

        (await _page.SetAgentAsync(digest, Notes, agent, given: true, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);

        (await _database.ReadProjectConnectionsAsync(Token)).Agents.ShouldBeEmpty();
    }

    // --- one file's mistake is not the other's

    [Fact]
    public async Task A_mistake_in_one_file_takes_nothing_from_the_other()
    {
        await AcceptAsync(One);
        WriteUsers("connections: [\n");
        ConnectionsRead read = await _all.ReadAsync(_id, Token);
        (read.Connections.Select(connection => connection.Ref).ShouldHaveSingleItem(), read.Explains(Notes), read.Explains(ConnectionRef.User("notes"))).ShouldBe((Notes, false, true));

        WriteUsers("connections:\n  notes:\n    command: /opt/mine\n");
        Write("connections: [\n");
        read = await _all.ReadAsync(_id, Token);
        (read.Connections.Select(connection => connection.Ref).ShouldHaveSingleItem(), read.Explains(Notes), read.Explains(ConnectionRef.User("notes"))).ShouldBe((ConnectionRef.User("notes"), true, false));
        read.WhyNot(Notes).ShouldBe(ConnectionCodes.FileProblem);
        (await _page.SetToolAsync((await StateAsync()).Groups[0].Version, ConnectionRef.User("notes"), "find", ConnectionSwitch.Ask, null, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone, "the tool isn't known, but the file can be changed");
        (await StateAsync()).Groups[0].CanChange.ShouldBeTrue();
    }

    // --- Stop using this file, and removing the project

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_ends_the_servers_forgets_all_that_was_set_and_deletes_the_values_if_asked(bool deleteValues)
    {
        await SetAllAsync(await AcceptAsync(One));
        _held.AddRange([Notes, ConnectionRef.User("notes"), new ConnectionRef("another", "notes")]);
        _servers.Done.Clear();

        (await _answers.StopUsingAsync(_id, deleteValues, Token)).ShouldBe(ConnectionChange.Done);

        _servers.Done.ShouldBe(["forget project/notes"]);
        _forgotten.ShouldBe([Notes]);
        KeptProjectConnections kept = await _database.ReadProjectConnectionsAsync(Token);
        (kept.Files.Count, kept.Switches.Count, kept.Folders.Count, kept.Agents.Count).ShouldBe((0, 0, 0, 0));
        (await _database.ReadConnectionDefinitionsAsync(Token)).ShouldBeEmpty();
        _keychain.Count.ShouldBe(deleteValues ? 0 : 1);
        ConnectionsState state = await StateAsync();
        state.Leftovers.ShouldBe(deleteValues ? [] : [new ConnectionLeftover(Notes, "TOKEN") { ProjectName = "site" }]);
        ConnectionGroup group = state.Groups.Single(each => each.ProjectId == _id);
        (group.File.ShouldNotBeNull().State, group.File!.HasAcceptance, group.File.Question.ShouldNotBeNull().IsChanged).ShouldBe((ProjectFileState.Waiting, false, false));
        (await _answers.StopUsingAsync(_id, deleteValues, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);

        // Accepted again, it starts from nothing.
        await AcceptAsync(One);
        (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull().Agents.ShouldBeEmpty();
    }

    /// <summary>From the first moment nothing of the file counts: a server that is asked for while the others end finds nothing accepted.</summary>
    [Fact]
    public async Task While_a_project_is_removed_no_server_of_it_can_start()
    {
        await SetAllAsync(await AcceptAsync(One));
        List<string> seen = [];
        _store.BeforeWrite = command =>
        {
            if (command.Ops.Any(op => op is DeleteProject))
            {
                seen.AddRange(_servers.Done.TakeLast(1));
                seen.Add($"usable {UsableAsync().GetAwaiter().GetResult().Length}");
            }
        };

        (await RemoveAsync()).ShouldBe(RemoveProjectResult.Removed);

        seen.ShouldBe(["forget project/notes", "usable 0"]);
        _keychain.Count.ShouldBe(0);
        _values.All.ShouldBeEmpty();
        KeptProjectConnections kept = await _database.ReadProjectConnectionsAsync(Token);
        (kept.Files.Count, kept.Switches.Count, kept.Folders.Count, kept.Agents.Count).ShouldBe((0, 0, 0, 0));
        (await _database.ReadConnectionDefinitionsAsync(Token)).ShouldBeEmpty();
    }

    /// <summary>The file was being read as the project began to be removed: what that read found is not used.</summary>
    [Fact]
    public async Task A_read_that_was_on_its_way_when_the_project_was_removed_gives_nothing()
    {
        await AcceptAsync(One);
        _files.BeforeOpen = () =>
        {
            _files.BeforeOpen = null;
            _files.Close(_id);
        };

        (await UsableAsync()).ShouldBeEmpty();
        _files.Open(_id);
        (await UsableAsync()).ShouldBe(["/opt/notes"]);
    }

    [Fact]
    public async Task A_project_that_is_not_removed_after_all_keeps_everything()
    {
        await SetAllAsync(await AcceptAsync(One));
        _store.FailWrite = command => command.Ops.Any(op => op is DeleteProject);

        await Should.ThrowAsync<StoreWriteException>(RemoveAsync);

        (await UsableAsync()).ShouldBe(["/opt/notes"]);
        (await _files.ReadAsync(_id, Token)).Find(Notes).ShouldNotBeNull().Agents.Count.ShouldBe(1);
        _keychain.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_value_that_could_not_be_deleted_with_its_project_is_said_and_listed_with_the_projects_name()
    {
        await SetAllAsync(await AcceptAsync(One));
        _keychain.Problem = SecretStoreProblem.Locked;

        (await RemoveAsync()).ShouldBe(RemoveProjectResult.RemovedValuesLeft);

        (await StateAsync()).Leftovers.ShouldBe([new ConnectionLeftover(Notes, "TOKEN") { ProjectName = "site" }]);
        _keychain.Problem = SecretStoreProblem.None;
        (await _page.DeleteValueAsync(Notes, "TOKEN", Token)).ShouldBe(ConnectionChange.Done);
        ((await StateAsync()).Leftovers.Count, _keychain.Count).ShouldBe((0, 0));
    }

    /// <summary>As after a crash between the two: the project is gone, and its value isn't.</summary>
    [Fact]
    public async Task A_value_of_a_project_that_is_gone_is_listed()
    {
        await SetAllAsync(await AcceptAsync(One));
        await _projects.RemoveAsync(_id, Token);

        (await StateAsync()).Leftovers.ShouldBe([new ConnectionLeftover(Notes, "TOKEN") { ProjectName = "site" }]);
    }

    private Task<RemoveProjectResult> RemoveAsync() => _answers.RemoveProjectAsync(_id, () => _projects.RemoveAsync(_id, CancellationToken.None), Token);

    // --- seen as it happens, and not told

    [Fact]
    public async Task Whoever_follows_the_connections_is_told_when_a_projects_file_is_written()
    {
        TaskCompletionSource told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Write(One);
        using ConnectionsFollower follower = _all.Follow(() => told.TrySetResult());
        follower.Include([_id]);

        File.Move(FileOf(Project), FileOf(Project) + ".old");

        await told.Task.WaitAsync(Patience.Limit, Token);
    }

    /// <summary>A folder that is moved takes its watch with it, and nothing says so: the follower looks again by itself, and is told of what it finds.</summary>
    [Fact]
    public async Task A_project_that_is_moved_away_or_back_is_noticed_and_its_file_is_watched_again()
    {
        Write(One);
        using ConnectionsFollower follower = _all.Follow(Tell);
        follower.Include([_id]);
        ToldAsItLooksAgain().ShouldBe(0, "nothing is another");

        Directory.Move(Project, Project + "-moved");
        ToldAsItLooksAgain().ShouldBe(1);
        ToldAsItLooksAgain().ShouldBe(0, "it is still away");

        Directory.Move(Project + "-moved", Project);
        ToldAsItLooksAgain().ShouldBe(1);
        await TellsOfAWriteAsync();
    }

    /// <summary>As when the user's limit on watches was used up: what couldn't be watched is read again until it can.</summary>
    [Fact]
    public async Task A_file_that_could_not_be_watched_is_watched_once_it_can_be()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no such modes.");
            return;
        }

        Write(One);
        string folder = Path.GetDirectoryName(FileOf(Project))!;
        File.SetUnixFileMode(folder, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using ConnectionsFollower follower = _all.Follow(Tell);
        follower.Include([_id]);

        ToldAsItLooksAgain().ShouldBe(1, "nothing would say that it changed");
        ToldAsItLooksAgain().ShouldBe(1, "and still nothing would");

        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        ToldAsItLooksAgain().ShouldBe(1, "it may have changed before it was watched");
        ToldAsItLooksAgain().ShouldBe(0);
        await TellsOfAWriteAsync();
        follower.Dispose();
        _time.Timers.ShouldBe(0);
    }

    /// <summary>The user's own file, as a project's above: its watch is another one.</summary>
    [Fact]
    public async Task The_users_own_file_that_could_not_be_watched_is_watched_once_it_can_be()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no such modes.");
            return;
        }

        WriteUsers(One);
        string folder = Path.Combine(Home, AppIdentity.GlobalFolderName);
        File.SetUnixFileMode(folder, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using ConnectionsFollower follower = _all.Follow(Tell);

        ToldAsItLooksAgain().ShouldBe(1, "nothing would say that it changed");

        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        ToldAsItLooksAgain().ShouldBe(1, "it may have changed before it was watched");
        ToldAsItLooksAgain().ShouldBe(0);
        await TellsOfAWriteAsync(Path.Combine(folder, ConnectionsFile.FileName));
    }

    /// <summary>A watch stays with the folder it was put on. Once that is elsewhere it says so once, and nothing of the path it was for from then on.</summary>
    [Fact]
    public async Task A_watch_that_failed_once_is_no_longer_whole()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("Only the Linux watcher says that its folder was moved.");
            return;
        }

        Write(One);
        TaskCompletionSource told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ConnectionsWatch watch = ConnectionsWatch.Begin(Path.GetDirectoryName(FileOf(Project))!, () => told.TrySetResult()).ShouldNotBeNull();
        watch.IsWhole.ShouldBeTrue();

        Directory.Move(Project, Project + "-moved");
        await told.Task.WaitAsync(Patience.Limit, Token);

        watch.IsWhole.ShouldBeFalse();
    }

    private int _told;
    private int _looksOn;
    private TaskCompletionSource? _written;

    private void Tell()
    {
        if (Environment.CurrentManagedThreadId == Volatile.Read(ref _looksOn))
        {
            _told++;
        }

        Volatile.Read(ref _written)?.TrySetResult();
    }

    /// <summary>How often the timer's look tells. A watch can tell of the same move by itself, on another thread and at any time: that isn't counted.</summary>
    private int ToldAsItLooksAgain()
    {
        _told = 0;
        Volatile.Write(ref _looksOn, Environment.CurrentManagedThreadId);
        _time.Tick();
        Volatile.Write(ref _looksOn, 0);
        return _told;
    }

    /// <summary>The project's file is written, and the follower's own watch says so.</summary>
    private async Task TellsOfAWriteAsync(string? file = null)
    {
        TaskCompletionSource written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref _written, written);
        file ??= FileOf(Project);
        File.Move(file, file + ".old");
        await written.Task.WaitAsync(Patience.Limit, Token);
    }

    /// <summary>A write through the file's other name says nothing to who watches this one (review of stream C).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public async Task A_file_with_a_second_name_is_not_used_and_not_offered_for_an_answer(int names)
    {
        string digest = await AcceptAsync(One);
        _identities.HardLinked(FileOf(Project), (ulong)names);

        ConnectionsRead read = await _files.ReadAsync(_id, Token);

        (read.Connections.Count, read.WhyNot(Notes)).ShouldBe((0, ConnectionCodes.FileProblem));
        read.Problems.ShouldHaveSingleItem().Reason.ShouldContain("hard link");
        (await GroupAsync()).ShouldNotBeNull().File.ShouldNotBeNull().Question.ShouldBeNull();
        (await _answers.AcceptAsync(_id, digest, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem);
    }

    [Fact]
    public async Task Whoever_follows_the_connections_is_told_of_the_users_answer()
    {
        int told = 0;
        string digest = await AcceptAsync(One);
        ConnectionsFollower follower = _all.Follow(() => told++);

        await _page.SetAgentAsync(digest, Notes, ConnectionAgentRef.Assistant, given: true, Token);
        told.ShouldBe(1);
        await _answers.StopUsingAsync(_id, deleteValues: false, Token);
        told.ShouldBe(2);
        await AcceptAsync(One);
        told.ShouldBe(3);

        follower.Dispose();
        await _answers.StopUsingAsync(_id, deleteValues: false, Token);
        told.ShouldBe(3);
    }

    [Fact]
    public async Task Nothing_of_the_file_is_in_the_log()
    {
        string text = $"connections:\n  {Canary}:\n    command: /opt/{Canary}\n    args: [\"{Canary}\"]\n    env: [TOKEN]\n";
        string digest = await AcceptAsync(text);
        ConnectionRef connection = new(_id, Canary);
        await _page.SetAgentAsync(digest, connection, new ConnectionAgentRef(ConnectionAgentRoot.Home, Canary), given: true, Token);
        await _page.SaveValueAsync(digest, connection, "TOKEN", new SecretText(Canary), Token);
        Write($"{Canary}: [\n");
        await StateAsync();
        await _answers.StopUsingAsync(_id, deleteValues: true, Token);

        _log.All.ShouldContain(line => line.Contains("stop using file, Done", StringComparison.Ordinal));
        _log.All.ShouldNotContain(line => line.Contains(Canary, StringComparison.Ordinal) || line.Contains(_id, StringComparison.Ordinal) || line.Contains("TOKEN", StringComparison.Ordinal));
    }
}
