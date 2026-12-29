using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0042, AC-24 to AC-32: Import a config, over a real file and database. Every picked file here is made up.</summary>
public sealed class ConnectionImportTests : IAsyncLifetime
{
    private const string Canary = "made-up-value-91bd";
    private const string Existing = "# mine\nconnections:\n  notes:\n    command: \"server\"\n    agents: [assistant]\n";

    private static readonly ConnectionRef[] Known = [ConnectionRef.User("notes"), ConnectionRef.User("web"), ConnectionRef.User("tools")];

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-import-").FullName;
    private readonly InMemorySecretStore _keychain = new();
    private readonly FakeConnectionServers _servers = new();
    private readonly LogLines _log = new();
    private readonly List<string> _agentFolders = [];
    private readonly List<ConnectionRef> _forgotten = [];
    private Func<string, string, FileOpening>? _open;
    private Action? _beforeMove;
    private Action? _whenRowsAreMade;
    private SqliteThreadStore _database = null!;
    private InterceptingStore _store = null!;
    private ConnectionValues _values = null!;
    private SignIns _signIns = null!;
    private ConnectionsStore _definitions = null!;
    private ConnectionsPage _page = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string FilePath => Path.Combine(_root, AppIdentity.GlobalFolderName, ConnectionsFile.FileName);

    private string Picked => Path.Combine(_root, "elsewhere", "settings.json");

    private ConnectionImportService Import => _page.Import;

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(Picked)!);
        await File.WriteAllTextAsync(FilePath, Existing);
        _database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Path.Combine(_root, "saffron.db") }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        await _database.OpenAsync(Token);
        _store = new InterceptingStore(_database);
        _values = new ConnectionValues(_keychain, _store, TimeProvider.System);
        AgentFolders agents = new(() => _agentFolders);
        _definitions = new ConnectionsStore(new YamlDotNetReader(), _root, agents) { BeforeMove = () => _beforeMove?.Invoke() };
        FakeGitTool git = new();
        (ProjectService projects, ProjectConnections projectFiles) = ProjectsFixture.Make(_store, _root, git);
        EngineLifecycle lifecycle = new();
        _page = new ConnectionsPage(new ConnectionsPageParts
        {
            Definitions = _definitions,
            Files = new ConnectionFiles(_definitions, projectFiles),
            ProjectFiles = projectFiles,
            Projects = projects,
            Git = git,
            Servers = _servers,
            Values = _values,
            Agents = agents,
            SignIns = _signIns = SignInFixture.Unused(_keychain, _store),
            Time = TimeProvider.System,
            SignInLogger = NullLogger<SignInAttempts>.Instance,
            Tools = new SeenConnectionTools(_store, TimeProvider.System),
            Forget = (gone, _) =>
            {
                _forgotten.AddRange(Known.Where(gone));
                return Task.FromResult(true);
            },
            Yaml = new WatchedReader(() => _whenRowsAreMade?.Invoke()),
            OpenRegular = (folder, name) => _open is null ? new FileOpening(File.OpenHandle(Path.Combine(folder, name))) { Links = 1 } : _open(folder, name),
            HomeDirectory = _root,
            Lifecycle = lifecycle,
            Logger = _log,
        });
        lifecycle.MarkReady();
    }

    public async ValueTask DisposeAsync()
    {
        await _database.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private async Task<ConnectionImportRead> ReadAsync(string json)
    {
        await File.WriteAllTextAsync(Picked, json, Token);
        return await Import.ReadAsync(Picked, Token);
    }

    private async Task<ConnectionImport> ListAsync(string json) => (await ReadAsync(json)).Import.ShouldNotBeNull();

    /// <summary>The one row of a file with one server.</summary>
    private async Task<ImportRow> RowAsync(string server) => (await ListAsync(OneServer(server))).Rows.ShouldHaveSingleItem();

    private static string OneServer(string server) => "{\"mcpServers\":{\"web\":" + server + "}}";

    private static string Command(params string[] arguments) => $$"""{"command":"server","args":{{JsonSerializer.Serialize(arguments)}}}""";

    private static string Drawn(ImportText text) => string.Concat(text.Pieces.Select(piece => piece.Hidden is null ? piece.Text : "[*]"));

    private static string[] Drawn(ImportForm form) => [.. form.Command.Select(Drawn)];

    private async Task<string> VersionAsync() => (await _definitions.ReadAsync(Token)).Version;

    private async Task<ConnectionImportResult> AddAsync(ConnectionImport import, params ImportChoice[] choices) => await Import.AddAsync(import.Id, await VersionAsync(), choices, Token);

    private async Task<ConnectionDefinition?> DefinitionAsync(string id) => (await _definitions.ReadAsync(Token)).Find(ConnectionRef.User(id));

    private string? Kept(string id, string name) => _keychain.Peek(ConnectionValues.KeyOf(ConnectionRef.User(id), name));

    // --- the file (AC-24, AC-25)

    [Theory]
    [InlineData("mcpServers")]
    [InlineData("servers")]
    public async Task It_lists_the_servers_at_the_top_and_nothing_of_the_rest(string key)
    {
        ConnectionImport import = await ListAsync($$$"""
            // The settings of a tool that isn't there.
            {
              "password": "{{{Canary}}}",
              "projects": { "/home/me/site": { "mcpServers": { "inner": { "command": "{{{Canary}}}" } } } },
              "{{{key}}}": {
                "tools": { "command": "npx", "args": ["-y", "tools@1.2.3",], },
                /* and one on the web */
                "web": { "type": "http", "url": "https://Example.com:443/mcp" },
              },
              "inputs": [{ "id": "{{{Canary}}}" }],
            }
            """);

        import.FileName.ShouldBe("settings.json");
        import.AgentsCanWrite.ShouldBeFalse();
        import.Room.ShouldBe(63);
        import.Rows.Select(row => (row.Row, row.Name, row.Id, row.CanBeAdded)).ShouldBe([(0, "tools", "tools", true), (1, "web", "web", true)]);
        Drawn(import.Rows[0].AsWritten).ShouldBe(["npx", "-y", "tools@1.2.3"]);
        Drawn(import.Rows[1].AsWritten.Address.ShouldNotBeNull()).ShouldBe("https://example.com/mcp");
        import.Rows[1].AsWritten.Host.ShouldBe(new ImportHost("example.com", null, IsThisComputer: false, IsEncrypted: true));
        JsonSerializer.Serialize(import).ShouldNotContain(Canary);
        _servers.Done.ShouldBeEmpty();
        _keychain.Prompts.ShouldBeEmpty();
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Existing);
    }

    [Theory]
    [InlineData("{\n\"mcpServers\": {\n\"a\": made-up-value-91bd } }", 3)]
    [InlineData("{\n\"mcpServers\": {}\n", 3)]
    [InlineData("{\n\"x\": 1,\n\"x\": 2, \"mcpServers\": {} }", 3)]
    [InlineData("{\"mcpServers\": {\n\"a\": {\"command\": \"x\"},\n\"\\u0061\": {\"command\": \"y\"} } }", 3)]
    [InlineData("{\"mcpServers\": {\"a\": {\"command\": \"x\",\n\"env\": {\"T\": \"made-up-value-91bd\",\n\"T\": \"2\"} } } }", 3)]
    [InlineData("{\n\"x\": {\"made-up-value-91bd\": 1,\n\"made-up-value-91bd\": 2} }", 3)]
    [InlineData("{\n\"mcpServers\": {\"a\": {\"command\": \"\\ud800\"} } }", 2)]
    [InlineData("{} {}", 1)]
    [InlineData("[]", 1)]
    [InlineData("", 1)]
    [InlineData("{\n\"mcpServers\": []}", 2)]
    public async Task A_mistake_is_told_by_its_line_and_never_by_its_text(string json, int line)
    {
        ConnectionImportRead read = await ReadAsync(json);

        (read.Import, read.Line).ShouldBe((null, line));
        read.Reason.ShouldNotBeNullOrEmpty();
        read.Reason.ShouldNotContain(Canary);
        _log.All.ShouldNotContain(Canary);
    }

    [Fact]
    public async Task Too_much_nesting_a_large_file_and_one_that_is_no_text_are_refused()
    {
        (await ReadAsync("{\"x\":" + new string('[', 100) + new string(']', 100) + "}")).Import.ShouldBeNull();
        (await ReadAsync("{\"x\":" + new string('[', 30) + new string(']', 30) + ",\"servers\":{}}")).Import.ShouldNotBeNull();
        (await ReadAsync("{\"x\":\"" + new string('y', 1024 * 1024) + "\"}")).Reason.ShouldNotBeNull().ShouldContain("1024 KiB");
        await File.WriteAllBytesAsync(Picked, [0x7B, 0xFF, 0x7D], Token);
        (await Import.ReadAsync(Picked, Token)).Reason.ShouldNotBeNull().ShouldContain("UTF-8");
        await File.WriteAllBytesAsync(Picked, [0xEF, 0xBB, 0xBF, .. "{\"servers\":{}}"u8], Token);
        (await Import.ReadAsync(Picked, Token)).Import.ShouldNotBeNull().Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_with_no_servers_says_so_and_one_with_too_many_is_refused()
    {
        (await ReadAsync("""{"projects":{"a":{"mcpServers":{"b":{"command":"x"}}}}}""")).Reason.ShouldNotBeNull().ShouldContain("mcpServers");
        (await ReadAsync("{\"servers\":{" + string.Join(",", Enumerable.Range(0, 257).Select(n => $"\"s{n}\":{{\"command\":\"x\"}}")) + "}}")).Import.ShouldBeNull();
    }

    [Fact]
    public async Task What_is_no_regular_file_or_is_not_there_is_not_read()
    {
        (await Import.ReadAsync(Path.Combine(_root, "none.json"), Token)).Reason.ShouldNotBeNullOrEmpty();
        (await Import.ReadAsync(_root, Token)).Import.ShouldBeNull();
        (await Import.ReadAsync("settings.json", Token)).Import.ShouldBeNull();
        _open = (_, _) => FileOpening.Refused(FileOpenRefusal.NotRegular);
        (await ReadAsync(OneServer(Command()))).Reason.ShouldNotBeNull().ShouldContain("regular file");
    }

    [Fact]
    public async Task A_file_opened_elsewhere_than_where_it_was_is_not_read()
    {
        string other = Path.Combine(_root, "other.json");
        await File.WriteAllTextAsync(other, OneServer(Command()), Token);
        _open = (_, _) => new FileOpening(File.OpenHandle(other)) { Links = 1 };

        (await ReadAsync(OneServer(Command()))).Import.ShouldBeNull();
    }

    [Fact]
    public async Task A_name_that_a_broken_connection_has_is_taken()
    {
        await File.WriteAllTextAsync(FilePath, "connections:\n  web:\n    nothing: x\n", Token);

        ConnectionImport import = await ListAsync(OneServer(Command()));

        (import.Rows[0].Id, import.Room).ShouldBe(("web-2", 63));
    }

    [Fact]
    public async Task A_file_that_can_not_be_used_closes_the_list_before_it_too()
    {
        ConnectionImport first = await ListAsync(OneServer(Command("--token", Canary)));

        (await ReadAsync("[]")).Import.ShouldBeNull();

        Import.Show(first.Id, 0, ImportFormKind.AsWritten, 0).ShouldBeNull();
        Import.HoldsList.ShouldBeFalse();
    }

    /// <summary>A settings file is often a link into a folder of the user's own; where it leads is what is read, and a link in an agent's folder counts as theirs.</summary>
    [Fact]
    public async Task It_says_when_agents_could_have_written_the_file()
    {
        string project = Directory.CreateDirectory(Path.Combine(_root, "project")).FullName;
        string inside = Path.Combine(project, "mcp.json");
        await File.WriteAllTextAsync(inside, OneServer(Command()), Token);
        await File.WriteAllTextAsync(Picked, OneServer(Command()), Token);
        File.CreateSymbolicLink(Path.Combine(_root, "into.json"), inside);
        File.CreateSymbolicLink(Path.Combine(project, "out.json"), Picked);
        File.CreateSymbolicLink(Path.Combine(_root, "own.json"), Picked);
        _agentFolders.Add(project);

        async Task<bool> SaysSoAsync(string path) => (await Import.ReadAsync(path, Token)).Import.ShouldNotBeNull().AgentsCanWrite;

        (await SaysSoAsync(inside)).ShouldBeTrue();
        (await SaysSoAsync(Path.Combine(_root, "into.json"))).ShouldBeTrue();
        (await SaysSoAsync(Path.Combine(project, "out.json"))).ShouldBeTrue();
        (await SaysSoAsync(Path.Combine(_root, "own.json"))).ShouldBeFalse();
        (await SaysSoAsync(Picked)).ShouldBeFalse();
    }

    /// <summary>A link on the way is changed while the file is opened: what it was before and what it is after both count.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_link_that_changes_meanwhile_counts_as_it_was_and_as_it_is(bool wasTheirs)
    {
        string project = Directory.CreateDirectory(Path.Combine(_root, "project")).FullName;
        _agentFolders.Add(project);
        await File.WriteAllTextAsync(Picked, OneServer(Command()), Token);
        string through = Path.Combine(project, "through.json");
        File.CreateSymbolicLink(through, Picked);
        string link = Path.Combine(_root, "link.json");
        File.CreateSymbolicLink(link, wasTheirs ? through : Picked);
        _open = (folder, name) =>
        {
            File.Delete(link);
            File.CreateSymbolicLink(link, wasTheirs ? Picked : through);
            return new FileOpening(File.OpenHandle(Path.Combine(folder, name))) { Links = 1 };
        };

        (await Import.ReadAsync(link, Token)).Import.ShouldNotBeNull().AgentsCanWrite.ShouldBeTrue();
    }

    // --- the rows (AC-26, AC-27, AC-31)

    /// <summary>Only the older way over the web is called that; a program of that kind isn't one (review 0003, row 22).</summary>
    [Theory]
    [InlineData("""{"type":"sse","url":"https://example.com/sse"}""", true, "Saffron doesn't connect over SSE. It can't be added.")]
    [InlineData("""{"type":"http","url":"https://example.com/mcp"}""", false, null)]
    [InlineData("""{"transport":"websocket","url":"https://example.com/"}""", false, "It asks for a way to be reached that Saffron doesn't know.")]
    public async Task A_server_reached_over_sse_is_told_apart(string server, bool isSse, string? refused)
    {
        await File.WriteAllTextAsync(Picked, OneServer(server), Token);

        ImportForm form = (await Import.ReadAsync(Picked, Token)).Import.ShouldNotBeNull().Rows.Single().AsWritten;

        (form.IsSse, form.Refused).ShouldBe((isSse, refused));
    }

    [Theory]
    [InlineData("""{"type":"sse","url":"https://example.com/sse"}""")]
    [InlineData("""{"transport":"websocket","url":"https://example.com/"}""")]
    [InlineData("""{"type":"http","command":"x"}""")]
    [InlineData("""{"type":"stdio","url":"https://example.com/"}""")]
    [InlineData("""{"command":"x","url":"https://example.com/"}""")]
    [InlineData("""{"serverUrl":"https://example.com/"}""")]
    [InlineData("""{"command":"./x"}""")]
    [InlineData("""{"command":"${HOME}/x"}""")]
    [InlineData("""{"command":"x","args":["${workspaceFolder}"]}""")]
    [InlineData("""{"command":"x","args":["a\nb"]}""")]
    [InlineData("""{"command":"x","args":["a\u200bb"]}""")]
    [InlineData("""{"command":"x","args":"a"}""")]
    [InlineData("""{"command":"x","args":[["a"]]}""")]
    [InlineData("""{"command":["x"]}""")]
    [InlineData("""{"command":"x","env":{"PATH":"/tmp"}}""")]
    [InlineData("""{"command":"x","env":{"A-B":"1"}}""")]
    [InlineData("""{"command":"x","env":{"A":{"b":"c"}}}""")]
    [InlineData("""{"url":"http://example.com/"}""")]
    [InlineData("""{"url":"https://${HOST}/"}""")]
    [InlineData("""{"url":"http://localhost:3000/","headers":{"X-Key":"made-up-value-91bd"}}""")]
    [InlineData("""{"url":"https://example.com/","headers":{"Host":"made-up-value-91bd"}}""")]
    [InlineData("""{"url":"https://example.com/","headers":{"X-Key":"1","x-key":"made-up-value-91bd"}}""")]
    [InlineData("""{"url":"https://me:made-up-value-91bd@example.com/"}""")]
    [InlineData("""{"url":"https://example.com/?api_key=made-up-value-91bd"}""")]
    [InlineData("""{"url":"https://example.com/#access_token=made-up-value-91bd"}""")]
    [InlineData("""{"url":"https:\\\\me:made-up-value-91bd@example.com/"}""")]
    [InlineData("\"made-up-value-91bd\"")]
    [InlineData("{}")]
    public async Task One_that_can_not_be_used_says_why_shows_no_key_and_can_not_be_added(string server)
    {
        ConnectionImport import = await ListAsync(OneServer(server));

        ImportRow row = import.Rows.ShouldHaveSingleItem();
        (row.CanBeAdded, row.Name).ShouldBe((false, "web"));
        row.AsWritten.Refused.ShouldNotBeNullOrWhiteSpace();
        JsonSerializer.Serialize(import).ShouldNotContain(Canary);
        Import.Show(import.Id, 0, ImportFormKind.AsWritten, 0).ShouldBeNull();
        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "web") { AsItIs = true });
        (added.Change.Outcome, added.Row).ShouldBe((ConnectionChangeOutcome.NotAccepted, 0));
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Existing);
    }

    [Fact]
    public async Task What_does_not_count_here_is_named_and_hidden_characters_can_be_seen()
    {
        ImportRow row = await RowAsync("""{"command":"x","args":["a\u200bb"],"cwd":"/tmp/made-up-value-91bd","alwaysAllow":["send"],"disabled":true,"type":"stdio","headers":{"X":"made-up-value-91bd"}}""");

        row.LeftOut.ShouldBe(["cwd", "alwaysAllow", "disabled", "headers"]);
        Drawn(row.AsWritten)[1].ShouldBe(@"a\u{200B}b");
    }

    /// <summary>AC-27: Saffron reads no environment of its own for a file's sake.</summary>
    [Fact]
    public async Task Every_value_is_named_and_one_that_is_elsewhere_is_missing()
    {
        ImportRow row = await RowAsync("""{"command":"x","env":{"TOKEN":"made-up-value-91bd","HOME_KEY":"${HOME}","LEVEL":"debug","PORT":3000,"ON":true,"EMPTY":"","NONE":null,"PART":"a ${env:B} c","ODD":"a\u0000b"}}""");

        row.AsWritten.Refused.ShouldBeNull();
        row.AsWritten.Values.ShouldBe([
            new("TOKEN", ImportValueSource.File), new("HOME_KEY", ImportValueSource.Missing), new("LEVEL", ImportValueSource.File), new("PORT", ImportValueSource.File), new("ON", ImportValueSource.File),
            new("EMPTY", ImportValueSource.Missing), new("NONE", ImportValueSource.Missing), new("PART", ImportValueSource.Missing), new("ODD", ImportValueSource.Unusable)]);
    }

    /// <summary>A key can be written where a name belongs; the name of a server would go into the file as its id.</summary>
    [Theory]
    [InlineData("""{"web":{"command":"x","env":{"TOKEN=made-up-value-91bd":""}}}""")]
    [InlineData("""{"web":{"url":"https://example.com/","headers":{"Authorization: Bearer made-up-value-91bd":""}}}""")]
    [InlineData("""{"web":{"command":"x","TOKEN=made-up-value-91bd":1}}""")]
    [InlineData("""{"https://h.test/mcp?token=made-up-value-91bd":{"command":"x"}}""")]
    [InlineData("""{"web":{"command":"x","args":["--token=made-up-value-91bd","LEVEL=x"]}}""")]
    [InlineData("""{"web":{"command":"npx","args":["mcp-remote","https://example.com/","--header","X-Key: ${api_key=made-up-value-91bd}"]}}""")]
    public async Task What_looks_like_a_key_in_a_name_is_not_drawn(string servers)
    {
        ConnectionImport import = await ListAsync("{\"mcpServers\":" + servers + "}");

        // Without its own id, which is made at random of the digits a to f and 0 to 9: it can hold these four.
        JsonSerializer.Serialize(import with { Id = string.Empty }).ShouldNotContain("91bd");
        import.Rows[0].Id.ShouldBe(servers.Contains("\"web\"", StringComparison.Ordinal) ? "web" : "server");
    }

    /// <summary>A name that is a key by its form would be written into the file.</summary>
    [Fact]
    public async Task A_name_that_is_a_key_is_not_drawn_and_not_added()
    {
        string key = "hf" + "_abcdefghijklmnopqrstuvwxyz";

        ConnectionImport import = await ListAsync("""{"mcpServers":{"KEY":{"command":"x"},"a":{"command":"x","env":{"KEY":"1"}},"b":{"url":"https://example.com/","headers":{"KEY":"1"}}}}""".Replace("KEY", key, StringComparison.Ordinal));

        JsonSerializer.Serialize(import).ShouldNotContain(key);
        import.Rows.Select(row => (row.Name, row.Id, row.CanBeAdded)).ShouldBe([("…", "server", true), ("a", "a", false), ("b", "b", false)]);
        import.Rows[1].AsWritten.Values.ShouldHaveSingleItem().Name.ShouldBe("…");
    }

    /// <summary>Other tools write null for what isn't set.</summary>
    [Fact]
    public async Task What_is_null_is_not_there()
    {
        ConnectionImport import = await ListAsync("""
            {"mcpServers":{"a":{"command":"x","url":null,"args":null,"env":null,"headers":null,"type":null,"cwd":null},"b":{"url":"https://example.com/","command":null,"transport":null,"type":"http"},"c":{"command":"x","type":"STDIO"}}}
            """);

        import.Rows.ShouldAllBe(row => row.CanBeAdded && row.LeftOut.Count == 0);
    }

    [Fact]
    public async Task Long_lists_of_names_are_cut_and_the_rest_is_counted()
    {
        string many = string.Join(',', Enumerable.Range(0, 5000).Select(n => $"\"n{n}\":1"));

        ConnectionImport import = await ListAsync("""{"mcpServers":{"a":{"command":"x",MANY},"b":{"command":"x","env":{MANY}},"c":{"url":"https://example.com/","headers":{MANY}},"d":{"command":"x"}}}""".Replace("MANY", many, StringComparison.Ordinal));

        import.Rows.Select(row => (row.LeftOut.Count, row.MoreLeftOut, row.AsWritten.Values.Count, row.AsWritten.MoreValues, row.CanBeAdded)).ShouldBe([
            (64, 4936, 0, 0, true), (0, 0, 64, 4936, false), (0, 0, 64, 4936, false), (0, 0, 0, 0, true)]);
    }

    // --- ids (AC-30)

    [Fact]
    public async Task Each_has_an_id_that_can_be_one_and_is_free()
    {
        ConnectionImport import = await ListAsync("""
            {"mcpServers":{"notes":{"command":"x"},"My Server (new)":{"command":"x"},"my-server-new":{"command":"x"},"--":{"command":"x"},"日本":{"command":"x"},
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa":{"command":"x"},"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaab":{"command":"x"},"notes-2":{"command":"x"}}}
            """);

        import.Rows.Select(row => row.Id).ShouldBe(["notes-3", "my-server-new-2", "my-server-new", "server", "server-2", new string('a', 32), new string('a', 30) + "-2", "notes-2"], ignoreOrder: false);
        import.Rows.ShouldAllBe(row => ConnectionToolNames.IsId(row.Id));
    }

    // --- keys (AC-26, AC-28)

    [Theory]
    [InlineData("--api-key|made-up-value-91bd", "--api-key|[*]")]
    [InlineData("--token=made-up-value-91bd", "--token=[*]")]
    [InlineData("--accessToken|made-up-value-91bd|--port|80", "--accessToken|[*]|--port|80")]
    [InlineData("--password|-made-up-value-91bd", "--password|[*]")]
    [InlineData("--header|X-Thing: made-up-value-91bd", "--header|X-Thing: [*]")]
    [InlineData("-H|made-up-value-91bd", "-H|[*]")]
    [InlineData("--header=X-Thing:made-up-value-91bd", "--header=X-Thing:[*]")]
    [InlineData("authorization: Basic made-up-value-91bd", "authorization: [*]")]
    [InlineData("say Bearer made-up-value-91bd", "say Bearer [*]")]
    [InlineData("--header|Authorization: Bearer made-up-value-91bd", "--header|Authorization: [*]")]
    [InlineData("-c|server --port 80 --api-key made-up-value-91bd --more", "-c|server --port 80 --api-key [*] --more")]
    [InlineData("-c|server --secret=\"made up value\" --more", "-c|server --secret=[*] --more")]
    [InlineData("--api-key|LEVEL=made-up-value-91bd", "--api-key|[*]")]
    [InlineData("postgres://me:made-up/value-91bd@host/db", "postgres://[*]@host/db")]
    [InlineData("postgres://me:made-up-value-91bd@host/db", "postgres://[*]@host/db")]
    [InlineData("https://made-up-value-91bd@host/db", "https://[*]@host/db")]
    [InlineData("https://host/?a=1&api_key=made-up-value-91bd&b=2", "https://host/?a=1&api_key=[*]&b=2")]
    [InlineData("x-ghp" + "_abcdefghijklmnopqrstuvwxyz0123456789", "x-[*]")]
    [InlineData("sk-ant" + "-api03-abcdefghijklmnopqrstuv_-wx", "[*]")]
    [InlineData("a=AKIA" + "IOSFODNN7EXAMPLE", "[*]", true)]
    [InlineData("eyJhbGciOiJIUzI1NiJ9" + ".eyJzdWIiOiIxMjM0In0.abcdefghijkl", "[*]")]
    [InlineData("run {\"env\": {\"TOKEN\": \"made-up-value-91bd\"}}", "[*]")]
    [InlineData("sh -c \"export TOKEN=made-up-value-91bd; run\"", "[*]")]
    [InlineData("--config|{\"braveApiKey\":\"made-up-value-91bd\"}", "--config|{\"braveApiKey\":\"[*]\"}")]
    [InlineData("--config|{\"a\":{\"api_key\" : \"made up; value, 91bd\"},\"port\":\"80\"}", "--config|{\"a\":{\"api_key\" : \"[*]\"},\"port\":\"80\"}")]
    [InlineData("{\\\"apiKey\\\":\\\"made-up-value-91bd\\\"}", "{\\\"apiKey\\\":\\\"[*]\\\"}")]
    [InlineData("{\"password\":\"a\\\"made-up-value-91bd\"}", "{\"password\":\"[*]\"}")]
    [InlineData("{\"password\":\"made-up-value-91bd", "{\"password\":\"[*]")]
    [InlineData("{'token': 'made-up-value-91bd'}", "{'token': '[*]'}")]
    [InlineData("--config.apiKey=made-up-value-91bd", "--config.apiKey=[*]")]
    [InlineData("--notion.token=made-up-value-91bd", "--notion.token=[*]")]
    [InlineData("--config.apiKey|made-up-value-91bd", "--config.apiKey|[*]")]
    [InlineData("-c|server --config.apiKey made-up-value-91bd --more", "-c|server --config.apiKey [*] --more")]
    [InlineData("-Dapi.token=made-up-value-91bd", "-Dapi.token=[*]")]
    [InlineData("api-key=made-up-value-91bd", "api-key=[*]")]
    [InlineData("api.key=made-up-value-91bd", "api.key=[*]")]
    [InlineData("sh -c \"export api_key=made-up-value-91bd; run\"", "sh -c \"export api_key=[*] run\"")]
    [InlineData("Data Source=h; Password=made-up-value-91bd", "Data Source=h; Password=[*]")]
    [InlineData("Data Source=h;Password=\"made up value\";Timeout=5", "Data Source=h;Password=[*]")]
    [InlineData("-o|dir:/tmp,access-key=made-up-value-91bd", "-o|dir:/tmp,access-key=[*]")]
    [InlineData("-c|server --port 80 --secret=\"made up value 91bd", "-c|server --port 80 --secret=[*]")]
    [InlineData("https://host/a1b2c3d4e5f6g7h8i9j0/mcp?a=1", "https://host/[*]/mcp?a=1")]
    [InlineData("--password=my secret made-up-value-91bd", "--password=[*]")]
    [InlineData("--api-key='it''smade-up-value-91bd'", "--api-key=[*]")]
    [InlineData("-c|server --api-key='it''smade-up-value-91bd' --more", "-c|server --api-key=[*]")]
    [InlineData("--password=--made-up-value-91bd", "--password=[*]")]
    [InlineData("https://h.test/mcp?api_key=a;made-up-value-91bd", "https://h.test/mcp?api_key=[*]")]
    [InlineData("https://h.test/mcp?api_key=a\"made-up-value-91bd", "https://h.test/mcp?api_key=[*]")]
    [InlineData("https://h.test/mcp?api_key=a'made-up-value-91bd", "https://h.test/mcp?api_key=[*]")]
    [InlineData("https://h.test/mcp?api_key=a made-up-value-91bd", "https://h.test/mcp?api_key=[*]")]
    [InlineData("https://h.test/mcp?api_key=a#made-up-value-91bd&b=2", "https://h.test/mcp?api_key=[*]&b=2")]
    [InlineData("--url=https://h.test/mcp?x=1;api_key=a made-up-value-91bd&b=2", "--url=https://h.test/mcp?x=1;api_key=[*]&b=2")]
    [InlineData("-c|curl https://h.test/?api_key=a;made-up-value-91bd --more", "-c|curl https://h.test/?api_key=[*] --more")]
    [InlineData("--env=API_KEY=a made-up-value-91bd", "--env=API_KEY=[*]")]
    [InlineData("-c|server --env=API_KEY=made-up-value-91bd --more", "-c|server --env=API_KEY=[*] --more")]
    [InlineData("--set|auth.token=made-up-value-91bd", "--set|auth.token=[*]")]
    [InlineData("--auth|bearer|made-up-value-91bd", "--auth|bearer|[*]")]
    [InlineData("Bearer|made-up-value-91bd", "Bearer|[*]")]
    [InlineData("--header|Authorization: Bearer|made-up-value-91bd", "--header|Authorization: Bearer|[*]")]
    [InlineData("Bearer a made-up-value-91bd", "Bearer [*]")]
    [InlineData("--user|me:made-up-value-91bd", "--user|me:[*]")]
    [InlineData("-u|me:made-up-value-91bd", "-u|me:[*]")]
    [InlineData("--user=me:a made-up-value-91bd", "--user=me:[*]")]
    [InlineData("-c|curl -u me:made-up-value-91bd https://h.test/", "-c|curl -u me:[*] https://h.test/")]
    [InlineData("me:made-up-value-91bd@host/db", "me:[*]@host/db")]
    [InlineData("postgres://me:a made-up-value-91bd@host/db", "postgres://[*]@host/db")]
    [InlineData("--api-key-name|made-up-value-91bd.ghp" + "_abcdefghijklmnopqrstuvwxyz0123456789", "--api-key-name|[*]")]
    [InlineData("--api-key-name|ghp" + "_abcdefghijklmnopqrstuvwxyz0123456789", "--api-key-name|[*]")]
    [InlineData("--config|{\"password\": 12345,\"port\":80}", "--config|{\"password\": [*],\"port\":80}")]
    [InlineData("{\"password\":-1.5e3}", "{\"password\":[*]}")]
    [InlineData("{\"apiKey\": [\"made-up-value-91bd\", \"b]\"],\"port\":80}", "{\"apiKey\": [*],\"port\":80}")]
    [InlineData("{\"token\":{\"value\":\"made-up-value-91bd\"},\"port\":80}", "{\"token\":[*],\"port\":80}")]
    [InlineData("{\"apiKey\":[[\"a\"],\"made-up-value-91bd", "{\"apiKey\":[*]")]
    [InlineData("{\\\"apiKey\\\":[\\\"made-up-value-91bd\\\"]}", "{\\\"apiKey\\\":[*]}")]
    [InlineData("{apiKey:\"made-up-value-91bd\",port:80}", "{apiKey:\"[*]\",port:80}")]
    [InlineData("{ port: 80, apiKey : 'made-up-value-91bd' }", "{ port: 80, apiKey : '[*]' }")]
    [InlineData("{apiKey:12345}", "{apiKey:[*]}")]
    [InlineData("-c|server --password my\\ made-up-value-91bd --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=my\\ made-up-value-91bd --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password \"a\\\" made-up-value-91bd\" --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=\"a\\\" made-up-value-91bd\" --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password $'a\\' made-up-value-91bd' --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=$'a\\' made-up-value-91bd' --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password \"a\"b\" made-up-value-91bd\" --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=\"a\"b\" made-up-value-91bd\" --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password \"$(echo \"a made-up-value-91bd\")\" --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=\"$(echo \"a made-up-value-91bd\")\" --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password 'it'\\''s made-up-value-91bd' --more", "-c|server --password [*]")]
    [InlineData("-c|server --password='it'\\''s made-up-value-91bd' --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password a\" made-up-value-91bd\" --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=a\" made-up-value-91bd\" --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password $(echo made-up-value-91bd) --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=$(echo made-up-value-91bd) --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password a`echo made-up-value-91bd` --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=a`echo made-up-value-91bd` --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password \"a\"$(echo made-up-value-91bd) --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=\"a\"$(echo made-up-value-91bd) --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password (a made-up-value-91bd) --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=(a made-up-value-91bd) --more", "-c|server --password=[*]")]
    [InlineData("-c|server --password a$\"b made-up-value-91bd\" --more", "-c|server --password [*]")]
    [InlineData("-c|server --password=a$\"b made-up-value-91bd\" --more", "-c|server --password=[*]")]
    [InlineData("-c|curl -u me:a\\ made-up-value-91bd https://h.test/", "-c|curl -u me:[*]")]
    [InlineData("-c|server --password $HOME/made-up-value-91bd --more", "-c|server --password [*] --more")]
    [InlineData("-c|server --password 'made-up-value-91bd' --more", "-c|server --password [*] --more")]
    [InlineData("-c|run \"postgres://me:a made-up-value-91bd@host/db\" --more", "-c|run \"postgres://[*]@host/db\" --more")]
    [InlineData("-c|run 'https://me:a made-up-value-91bd@host/db' --more", "-c|run 'https://[*]@host/db' --more")]
    [InlineData("-c|run \"https://me:a\\\"made-up-value-91bd@host/db\"", "-c|run \"https://[*]@host/db\"")]
    [InlineData("-c|run 'https://me:a'made-up-value-91bd@host/db", "-c|run 'https://[*]@host/db")]
    [InlineData("-c|run 'https://me:a'made-up-value-91bd@host/db --more", "-c|run 'https://[*]@host/db --more")]
    [InlineData("-c|run \"x postgres://me:a made-up-value-91bd@host/db\"", "-c|run \"x postgres://[*]@host/db\"")]
    [InlineData("-c|run \"postgres://me:a made-up-value-91bd@host/db", "-c|run \"postgres://[*]@host/db")]
    [InlineData("-c|run \"postgres://me:a\\\" made-up-value-91bd@host/db\"", "-c|run \"postgres://[*]@host/db\"")]
    [InlineData("-c|run \"postgres://me:a made-up\\\"-value-91bd@host/db\"", "-c|run \"postgres://[*]@host/db\"")]
    [InlineData("-c|run \"postgres://me:1 made-up-value-91bd@host/db\"", "-c|run \"postgres://[*]@host/db\"")]
    [InlineData("--max-tokens|made-up-value-91bd", "--max-tokens|[*]")]
    [InlineData("--max-tokens=12345678", "--max-tokens=[*]")]
    public async Task What_looks_like_a_key_is_hidden_and_asked_about(string arguments, string shown, bool isSetting = false)
    {
        string[] given = arguments.Split('|');
        ConnectionImport import = await ListAsync(OneServer(Command(given)));

        ImportForm form = import.Rows[0].AsWritten;
        string.Join('|', Drawn(form).Skip(1)).ShouldBe(isSetting ? "a=[*]" : shown);
        ImportKey key = form.Keys.ShouldHaveSingleItem();
        key.CanMove.ShouldBe(isSetting);
        Import.Show(import.Id, 0, ImportFormKind.AsWritten, key.Hidden).ShouldNotBeNullOrEmpty();
        string whole = string.Join('|', form.Command.Skip(1).Select(text => string.Concat(text.Pieces.Select(piece => piece.Hidden is int hidden ? Import.Show(import.Id, 0, ImportFormKind.AsWritten, hidden) : piece.Text))));
        whole.ShouldBe(arguments);

        (await AddAsync(import, new ImportChoice(0, "web"))).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await DefinitionAsync("web")).ShouldBeNull();
        (await AddAsync(import, new ImportChoice(0, "web") { AsItIs = true })).Change.IsDone.ShouldBeTrue();
        (await DefinitionAsync("web")).ShouldNotBeNull().Arguments.ShouldBe(given);
    }

    [Theory]
    [InlineData("--design|dark|--author|me|--max-tokens-per-page")]
    [InlineData("-y|@scope/pack@1.2.3|--root|/home/me/my notes")]
    [InlineData("git+ssh://git@host/a.git")]
    [InlineData("--auth|--port|80")]
    [InlineData("https://host/@scope/pack")]
    [InlineData("https://host:8080/@scope/pack")]
    [InlineData("--token-file")]
    [InlineData("-c|task-master-ai-server-number-one")]
    [InlineData("--filter name=x")]
    [InlineData("{\"port\":\"80\",\"name\":\"x\"}")]
    [InlineData("--set|image.tag=1.2.3")]
    [InlineData("{\"password\":null,\"token\":true,\"auth\": false,\"apiKey\":\"\",\"list\":[1,2]}")]
    [InlineData("{port:80,name:\"x\"}")]
    [InlineData("--max-tokens|100")]
    [InlineData("--max-tokens=100")]
    [InlineData("--maxTokens|1000000")]
    [InlineData("-c|server --max-tokens 100 --more")]
    [InlineData("{\"token_limit\":5,\"max_tokens\": \"4096\"}")]
    [InlineData("--config.port=80")]
    [InlineData("--keyboard-layout=us|monkey-name=x")]
    [InlineData("Data Source=h; Timeout=5")]
    [InlineData("https://host/a-long-name-without-a-number/mcp")]
    [InlineData("https://a1b2c3d4e5f6g7h8i9j0.example.com/mcp")]
    [InlineData("--sort-key-name|x")]
    [InlineData("--key-file|/a/b.pem")]
    [InlineData("--api-key-env=OPENAI_KEY")]
    [InlineData("-c|server --token-limit 5 --more")]
    [InlineData("npm:pack@1.2.3")]
    [InlineData("node:20@sha256:0123456789abcdef")]
    [InlineData("mailto:me@example.com")]
    [InlineData("-u|1000:1000")]
    [InlineData("localhost:3000/@scope/pack")]
    [InlineData("--filter|name=x y")]
    [InlineData("-c|run \"postgres://host/db\" \"me@example.com\"")]
    [InlineData("-c|run postgres://host/db me@example.com")]
    [InlineData("-c|run https://host:8080 --to me@example.com")]
    [InlineData("-c|run https://host:8080/a --to me@example.com")]
    [InlineData("-c|run https://host --to me@example.com")]
    [InlineData("-c|run \"https://host:8080\" --to me@example.com")]
    [InlineData("-c|run https://host:8080; mail me@example.com")]
    [InlineData("-c|run https://host:${PORT} --to me@example.com")]
    public async Task An_ordinary_argument_is_shown_whole(string arguments)
    {
        ImportForm form = (await RowAsync(Command(arguments.Split('|')))).AsWritten;

        if (arguments == "--filter|name=x y")
        {
            // The Add form asks about any setting, and so does this.
            form.Keys.ShouldHaveSingleItem().Name.ShouldBe("name");
            return;
        }

        form.Keys.ShouldBeEmpty();
        string.Join('|', Drawn(form).Skip(1)).ShouldBe(arguments);
    }

    /// <summary>The forms in which services make their keys, with a made-up rest. Beside each name nothing else says that it is one.</summary>
    [Theory]
    [InlineData("fc-", 32)]
    [InlineData("tvly-", 32)]
    [InlineData("tvly-dev-", 32)]
    [InlineData("gsk_", 52)]
    [InlineData("sbp_", 40)]
    [InlineData("sb_secret_", 30)]
    [InlineData("figd_", 40)]
    [InlineData("shpat_", 32)]
    [InlineData("glsa_", 41)]
    [InlineData("dop_v1_", 64)]
    [InlineData("doo_v1_", 64)]
    [InlineData("ATATT", 60)]
    [InlineData("xai-", 80)]
    [InlineData("pplx-", 48)]
    [InlineData("phx_", 43)]
    [InlineData("sntrys_", 60)]
    [InlineData("r8_", 37)]
    [InlineData("secret_", 43)]
    [InlineData("SG.", 22, ".abcdefghijklmnopqrstuvwxyzabcdefghijklmnopq")]
    public async Task A_key_is_known_by_its_form(string begins, int length, string more = "")
    {
        string key = begins + new string('a', length) + more;

        ImportForm form = (await RowAsync(Command("serve", key))).AsWritten;

        Drawn(form)[2].ShouldBe("[*]");
        form.Keys.ShouldHaveSingleItem().Name.ShouldBeNull();
    }

    [Fact]
    public async Task So_is_a_key_file_of_age_and_a_users_name_in_a_container_is_none()
    {
        Drawn((await RowAsync(Command("AGE-SECRET-KEY-1" + new string('Q', 58)))).AsWritten)[1].ShouldBe("[*]");
        (await RowAsync("""{"command":"docker","args":["run","-u","node:node","--user=node:node","image"]}""")).AsWritten.Keys.ShouldBeEmpty();
    }

    /// <summary>What is hidden of one address ends before the next.</summary>
    [Fact]
    public async Task Each_address_of_a_line_has_its_own_key() =>
        Drawn((await RowAsync(Command("-c", "run postgres://me:a made-up@host/db https://me:made-up@example.com/"))).AsWritten)[2]
            .ShouldBe("run postgres://[*]@host/db https://[*]@example.com/");

    [Theory]
    [InlineData("--model|pplx-embed-context-v1")]
    [InlineData("xai-sdk")]
    [InlineData("fc-list")]
    [InlineData("SG.example")]
    [InlineData("--about|secret_garden_of_the_old_house_by_the_sea")]
    public async Task What_only_begins_like_one_is_shown(string arguments) => (await RowAsync(Command(arguments.Split('|')))).AsWritten.Keys.ShouldBeEmpty();

    /// <summary>AC-26: never in a refused address, and where such a key ends in one nobody can say.</summary>
    [Theory]
    [InlineData("https://example.com/mcp?a=1&api_key=abc;def", "https://example.com/mcp?a=1&api_key=[*]")]
    [InlineData("https://example.com/mcp?api_key=a'def", "https://example.com/mcp?api_key=[*]")]
    [InlineData("https://example.com/mcp?api_key=a def", "https://example.com/mcp?api_key=[*]")]
    [InlineData("https://example.com/mcp?x=a;api%5Fkey=def", "https://example.com/mcp?x=a;api%5Fkey=[*]")]
    [InlineData("https://example.com/mcp?api_key=abc#def", "https://example.com/mcp?api_key=[*]")]
    [InlineData("https://example.com/mcp?api_key=\"abc def", "https://example.com/mcp?api_key=[*]")]
    [InlineData("https://example.com/mcp?api_key=abc&b=def", "https://example.com/mcp?api_key=[*]")]
    [InlineData("https://example.com/a1b2c3d4e5f6g7h8i9j0/mcp?token=abc", "https://example.com/[*]/mcp?token=[*]")]
    [InlineData("https://example.com/mcp?api_key =made-up-value-91bd", "https://example.com/mcp?api_key =[*]")]
    [InlineData("https://example.com/mcp?api_key&made-up-value-91bd", "https://example.com/mcp?api_key[*]")]
    [InlineData("https://example.com/mcp?a&api_key;made-up-value-91bd", "https://example.com/mcp?a&api_key[*]")]
    [InlineData("https://user:made-up-value-91bd", "https://user:[*]")]
    [InlineData("https://user:made-up-value-91bd/mcp", "https://user:[*]")]
    [InlineData("https://[::1]:made-up-value-91bd/mcp", "https://[::1]:[*]")]
    [InlineData("https://example.com/mcp#made-up-value-91bd", "https://example.com/mcp#[*]")]
    [InlineData("https://example.com:80/mcp?a=1#made-up-value-91bd", "https://example.com:80/mcp?a=1#[*]")]
    [InlineData("http://made-up-value-91bd/x@example.com/mcp", "http://[*]@example.com/mcp")]
    [InlineData("https://example.com:${PORT}/mcp", "https://example.com:${PORT}/mcp")]
    [InlineData("https://example.com/mcp?api_key made-up-value-91bd", "https://example.com/mcp?api_key [*]")]
    [InlineData("me:made-up-value-91bd", "me:[*]")]
    [InlineData("//me:made-up-value-91bd", "//me:[*]")]
    [InlineData("http://example.com:8080/mcp", "http://example.com:8080/mcp")]
    [InlineData("example.com:8080/mcp", "example.com:8080/mcp")]
    [InlineData("//example.com/mcp", "//example.com/mcp")]
    [InlineData("http://example.com/mcp?page 1", "http://example.com/mcp?page 1")]
    public async Task In_a_refused_address_all_from_such_a_name_on_is_hidden(string address, string shown)
    {
        ImportForm form = (await RowAsync($$"""{"url":{{JsonSerializer.Serialize(address)}}}""")).AsWritten;

        form.Refused.ShouldNotBeNull();
        form.Keys.ShouldBeEmpty();
        Drawn(form.Address.ShouldNotBeNull()).ShouldBe(shown);
    }

    /// <summary>A name of a place another tool fills in is no key; anything beside it may be.</summary>
    [Theory]
    [InlineData("--header|X-Foo: ${SOME_TOKEN}", "--header|X-Foo: ${SOME_TOKEN}")]
    [InlineData("--header|Authorization: Bearer ${SOME_TOKEN}", "--header|Authorization: Bearer ${SOME_TOKEN}")]
    [InlineData("--api-key|${SOME_TOKEN}", "--api-key|${SOME_TOKEN}")]
    [InlineData("--token=${SOME_TOKEN}", "--token=${SOME_TOKEN}")]
    [InlineData("--api-key|${SOME_TOKEN}made-up-value-91bd", "--api-key|[*]")]
    [InlineData("--api-key|${SOME_TOKEN:-made-up-value-91bd}", "--api-key|[*]")]
    [InlineData("-c|server --token ${SOME_TOKEN} --more", "-c|server --token ${SOME_TOKEN} --more")]
    [InlineData("-c|server --token \"${SOME_TOKEN}\" --more", "-c|server --token \"${SOME_TOKEN}\" --more")]
    [InlineData("-c|server --token ${X:-a made-up-value-91bd} --more", "-c|server --token [*]")]
    [InlineData("-c|server --token \"${X:-\"a made-up-value-91bd\"}\" --more", "-c|server --token [*]")]
    public async Task The_name_of_a_place_is_shown(string arguments, string shown)
    {
        ImportForm form = (await RowAsync(Command(arguments.Split('|')))).AsWritten;

        form.Refused.ShouldNotBeNull();
        string.Join('|', Drawn(form).Skip(1)).ShouldBe(shown);
    }

    [Fact]
    public async Task A_setting_moves_to_the_keychain_when_the_user_says_so()
    {
        ConnectionImport import = await ListAsync(OneServer("""{"command":"docker","args":["run","-e","TOKEN=made-up-value-91bd","--label","LEVEL=debug","image"],"env":{"OTHER":"made-up-other"}}"""));
        ImportForm form = import.Rows[0].AsWritten;

        form.Keys.Select(key => (key.Name, key.CanMove, key.OptionBefore)).ShouldBe([("TOKEN", true, null), ("LEVEL", true, "--label")]);
        (await AddAsync(import, new ImportChoice(0, "web") { Move = [form.Keys[0].Hidden] })).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "web") { Move = [form.Keys[0].Hidden], AsItIs = true });

        added.Change.Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        ConnectionDefinition written = (await DefinitionAsync("web")).ShouldNotBeNull();
        written.Arguments.ShouldBe(["run", "-e", "TOKEN", "--label", "LEVEL=debug", "image"]);
        written.EnvironmentNames.ShouldBe(["OTHER", "TOKEN"]);
        (Kept("web", "TOKEN"), Kept("web", "OTHER")).ShouldBe((Canary, "made-up-other"));
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldNotContain(Canary);
    }

    /// <summary>What downloaded code does can change without Saffron asking (R-095), so the row says that it is fetched, as the question about a project's file does.</summary>
    [Theory]
    [InlineData("npx", "-y|@scope/pack@1.2.3", "@scope/pack@1.2.3", true)]
    [InlineData("npx", "-y|pack", "pack", false)]
    [InlineData("uvx", "pack", "pack", false)]
    [InlineData("npx", "-y|--registry|https://h.test/|pack@1.2.3", null, false)]
    public async Task A_command_that_fetches_a_package_says_which(string command, string arguments, string? package, bool isFixed)
    {
        ImportForm form = (await RowAsync($$"""{"command":"{{command}}","args":{{JsonSerializer.Serialize(arguments.Split('|'))}}}""")).AsWritten;

        ConnectionCode code = form.Code.ShouldNotBeNull();
        (code.Fetches, code.Packages.SingleOrDefault(), code.IsFixed).ShouldBe((true, package, isFixed));
    }

    [Fact]
    public async Task What_a_row_runs_is_told_for_a_command_that_can_be_used_and_without_a_key()
    {
        (await RowAsync("""{"command":"/opt/server"}""")).AsWritten.Code.ShouldNotBeNull().Fetches.ShouldBeFalse();
        (await RowAsync("""{"command":"npx","args":["-y","${PACK}"]}""")).AsWritten.Code.ShouldBeNull();
        (await RowAsync("""{"url":"https://example.com/"}""")).AsWritten.Code.ShouldBeNull();
        ImportRow remote = await RowAsync(Remote("-y|mcp-remote|https://example.com/"));
        remote.AsWritten.Code.ShouldNotBeNull().Packages.ShouldBe(["mcp-remote"]);
        remote.AsWebServer.ShouldNotBeNull().Code.ShouldBeNull();

        string key = "hf" + "_abcdefghijklmnopqrstuvwxyz";
        ImportRow row = await RowAsync($$"""{"command":"npx","args":["-y","{{key}}"]}""");
        row.AsWritten.Code.ShouldNotBeNull().Packages.ShouldBe(["…"]);
        JsonSerializer.Serialize(row).ShouldNotContain(key);
    }

    [Fact]
    public async Task Keys_move_in_whatever_order_they_are_named_and_none_twice()
    {
        ConnectionImport import = await ListAsync(OneServer(Command("ONE=made-up-1", "TWO=made-up-2", "last")));

        (await AddAsync(import, new ImportChoice(0, "web") { Move = [1, 1], AsItIs = true })).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await AddAsync(import, new ImportChoice(0, "web") { Move = [1, 0] })).Change.IsDone.ShouldBeTrue();

        (Kept("web", "ONE"), Kept("web", "TWO")).ShouldBe(("made-up-1", "made-up-2"));
        (await DefinitionAsync("web")).ShouldNotBeNull().Arguments.ShouldBe(["last"]);
    }

    [Fact]
    public async Task A_setting_that_is_the_programs_name_can_not_move()
    {
        ConnectionImport import = await ListAsync(OneServer("""{"command":"TOKEN=made-up-value-91bd"}"""));

        import.Rows[0].AsWritten.Keys.ShouldHaveSingleItem().CanMove.ShouldBeFalse();
        (await AddAsync(import, new ImportChoice(0, "web") { Move = [0] })).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
    }

    /// <summary>The quotes are hidden with the key and are no part of what moves, whatever else says that it is a key.</summary>
    [Theory]
    [InlineData("server", "TOKEN=\"made-up-value-91bd\"")]
    [InlineData("server", "API_KEY='made-up-value-91bd'")]
    [InlineData("docker", "run|-e|TOKEN=\"made-up-value-91bd\"|image")]
    [InlineData("docker", "run|--env=API_KEY='made-up-value-91bd'|image")]
    [InlineData("server", "\"TOKEN=made-up-value-91bd\"")]
    public async Task A_quoted_setting_with_a_keys_name_moves_without_its_quotes(string command, string arguments)
    {
        ConnectionImport import = await ListAsync(OneServer($$"""{"command":"{{command}}","args":{{JsonSerializer.Serialize(arguments.Split('|'))}}}"""));
        ImportKey key = import.Rows[0].AsWritten.Keys.ShouldHaveSingleItem();
        key.CanMove.ShouldBeTrue();
        JsonSerializer.Serialize(import).ShouldNotContain(Canary);

        (await AddAsync(import, new ImportChoice(0, "web") { Move = [key.Hidden] })).Change.IsDone.ShouldBeTrue();

        Kept("web", key.Name.ShouldNotBeNull()).ShouldBe(Canary);
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldNotContain(Canary);
    }

    /// <summary>What the mark hides ends after the closing quote; what moves is what stands in the quotes.</summary>
    [Fact]
    public async Task A_quoted_key_file_moves_without_its_quotes()
    {
        const string Pem = "-----BEGIN PRIVATE" + " KEY-----made-up-----END-----";
        ConnectionImport import = await ListAsync(OneServer(Command($"PEM=\"{Pem}\"")));
        ImportKey key = import.Rows[0].AsWritten.Keys.ShouldHaveSingleItem();

        (await AddAsync(import, new ImportChoice(0, "web") { Move = [key.Hidden] })).Change.IsDone.ShouldBeTrue();

        Kept("web", "PEM").ShouldBe(Pem);
        (await DefinitionAsync("web")).ShouldNotBeNull().Arguments.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"command":"x","args":["PATH=made-up-value-91bd"]}""")]
    [InlineData("""{"command":"x","args":["TOKEN=made-up-value-91bd"],"env":{"TOKEN":"1"}}""")]
    [InlineData("""{"command":"x","args":["TOKEN=1","TOKEN=made-up-value-91bd"]}""")]
    [InlineData("""{"command":"x","args":["--api-key","A=made-up-value-91bd"]}""")]
    public async Task One_that_the_keychain_can_not_have_by_that_name_can_not_move(string server)
    {
        ConnectionImport import = await ListAsync(OneServer(server));

        ImportKey[] keys = [.. import.Rows[0].AsWritten.Keys];
        keys.ShouldNotBeEmpty();
        keys.ShouldAllBe(key => !key.CanMove);
        JsonSerializer.Serialize(import).ShouldNotContain(Canary);
        (await AddAsync(import, new ImportChoice(0, "web") { Move = [keys[0].Hidden], AsItIs = true })).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
    }

    /// <summary>An address that can be used can have one in its path.</summary>
    [Fact]
    public async Task A_key_in_the_path_of_an_address_is_hidden_and_asked_about()
    {
        ConnectionImport import = await ListAsync(OneServer("""{"url":"https://example.com/sk-abcdefghijklmnopqrstuvwx/mcp"}"""));

        Drawn(import.Rows[0].AsWritten.Address!).ShouldBe("https://example.com/[*]/mcp");
        (await AddAsync(import, new ImportChoice(0, "web"))).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await AddAsync(import, new ImportChoice(0, "web") { AsItIs = true })).Change.IsDone.ShouldBeTrue();
    }

    // --- mcp-remote (AC-29)

    [Theory]
    [InlineData("mcp-remote|https://example.com/mcp")]
    [InlineData("-y|mcp-remote@0.1.29|https://example.com/mcp")]
    [InlineData("-y|mcp-remote@latest|https://example.com/mcp|--header|X-One: 1|--header|Authorization:Bearer made-up-value-91bd")]
    [InlineData("mcp-remote|http://localhost:3000/mcp")]
    [InlineData("mcp-remote@10.0.3-beta.0|https://example.com/mcp")]
    public async Task Its_one_exact_shape_is_offered_as_a_web_server(string arguments)
    {
        ImportRow row = await RowAsync(Remote(arguments));

        ImportForm web = row.AsWebServer.ShouldNotBeNull();
        web.Refused.ShouldBeNull();
        web.Address.ShouldNotBeNull();
        web.Host.ShouldNotBeNull();
        row.AsWritten.Refused.ShouldBeNull();
        Drawn(row.AsWritten)[0].ShouldBe("npx");
    }

    private static string Remote(string arguments, string env = "{}") => $$"""{"command":"npx","args":{{JsonSerializer.Serialize(arguments.Split('|'))}},"env":{{env}}}""";

    [Theory]
    [InlineData("mcp-remote")]
    [InlineData("--yes|mcp-remote|https://example.com/")]
    [InlineData("-y|-y|mcp-remote|https://example.com/")]
    [InlineData("mcp-remote@^0.1.0|https://example.com/")]
    [InlineData("mcp-remote@0.1|https://example.com/")]
    [InlineData("mcp-remote@v1|https://example.com/")]
    [InlineData("mcp-remote@x|https://example.com/")]
    [InlineData("mcp-remote@|https://example.com/")]
    [InlineData("mcp-remote@npm:other|https://example.com/")]
    [InlineData("mcp-remote@github:a/b|https://example.com/")]
    [InlineData("mcp-remote@https://example.com/a.tgz|https://example.com/")]
    [InlineData("mcp-remote@file:../x|https://example.com/")]
    [InlineData("mcp-remote@latest\n|https://example.com/")]
    [InlineData("mcp-remote@a.tgz|https://example.com/")]
    [InlineData("mcp-remote@latest.tar|https://example.com/")]
    [InlineData("mcp-remote@latest.TAR.GZ|https://example.com/")]
    [InlineData("mcp-remote@1.2.3-a.tgz|https://example.com/")]
    [InlineData("mcp-remote@\uff11.0.0|https://example.com/")]
    [InlineData("mcp-remote@01.2.3|https://example.com/")]
    [InlineData("mcp-remote@1.2.3-01|https://example.com/")]
    [InlineData("mcp-remote@1.2.3-a..b|https://example.com/")]
    [InlineData("Mcp-remote|https://example.com/")]
    [InlineData("other/mcp-remote|https://example.com/")]
    [InlineData("mcp-remote|https://example.com/|3334")]
    [InlineData("mcp-remote|https://example.com/|https://example.org/")]
    [InlineData("mcp-remote|http://example.com/|--allow-http")]
    [InlineData("mcp-remote|https://example.com/|--transport|http-only")]
    [InlineData("mcp-remote|--header|A: b|https://example.com/")]
    [InlineData("mcp-remote|https://example.com/|--header")]
    [InlineData("mcp-remote|https://example.com/|--header|no colon")]
    [InlineData("mcp-remote|https://example.com/|--header=A: b")]
    [InlineData("mcp-remote|https://example.com/|--header|Host: b")]
    [InlineData("mcp-remote|https://example.com/|--header|A: b|--header|a: c")]
    [InlineData("mcp-remote|https://example.com/?token=abc")]
    [InlineData("mcp-remote|https://example.com/${PLACE}")]
    [InlineData("mcp-remote|http://localhost:3000/|--header|A: b")]
    [InlineData("mcp-remote|https://example.com/", """{"NODE_THING":"1"}""")]
    public async Task Anything_else_in_it_and_there_is_no_offer(string arguments, string env = "{}") => (await RowAsync(Remote(arguments, env))).AsWebServer.ShouldBeNull();

    [Theory]
    [InlineData("\"type\":\"sse\"")]
    [InlineData("\"type\":\"SSE\"")]
    [InlineData("\"type\":\"stdio\",\"transport\":\"sse\"")]
    [InlineData("\"transport\":\"sse\",\"type\":\"stdio\"")]
    public async Task One_that_says_it_is_the_older_kind_is_refused_in_both_forms(string kind)
    {
        ImportRow row = await RowAsync("""{"command":"npx","args":["mcp-remote","https://example.com/"],""" + kind + "}");

        row.AsWritten.Refused.ShouldNotBeNull().ShouldContain("SSE");
        row.AsWebServer.ShouldBeNull();
    }

    /// <summary>A place that isn't there leaves nothing to keep, not the word before it.</summary>
    [Fact]
    public async Task A_header_with_a_place_that_is_not_there_is_missing()
    {
        ConnectionImport import = await ListAsync(OneServer(Remote("mcp-remote|https://example.com/|--header|Authorization: Bearer ${GONE}")));

        import.Rows[0].AsWebServer.ShouldNotBeNull().Values.ShouldHaveSingleItem().Source.ShouldBe(ImportValueSource.Missing);
        (await AddAsync(import, new ImportChoice(0, "web", ImportFormKind.AsWebServer))).Added.ShouldHaveSingleItem().NeedsValues.ShouldBe(["Authorization"]);
        _keychain.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Only_npx_itself_is_that_shape() =>
        (await RowAsync("""{"command":"/usr/bin/npx","args":["mcp-remote","https://example.com/"]}""")).AsWebServer.ShouldBeNull();

    /// <summary>The command can't be used for its <c>${…}</c>, so only the web form can be chosen; a header's value is as the file has it, and never with a Bearer of ours.</summary>
    [Fact]
    public async Task Its_headers_are_filled_from_the_same_entry_and_nowhere_else()
    {
        ConnectionImport import = await ListAsync(OneServer(Remote(
            "-y|mcp-remote|https://example.com/mcp|--header|Authorization:${AUTH}|--header|X-Two: a ${TWO} b|--header|X-Home: ${HOME}|--header|X-Odd: ${env:HOME}",
            """{"AUTH":"made-up-value-91bd","TWO":"${AUTH}"}""")));
        ImportRow row = import.Rows[0];

        row.AsWritten.Refused.ShouldNotBeNull();
        row.CanBeAdded.ShouldBeTrue();
        row.AsWebServer.ShouldNotBeNull().Values.Select(value => (value.Name, value.Source)).ShouldBe([
            ("Authorization", ImportValueSource.File), ("X-Two", ImportValueSource.Missing), ("X-Home", ImportValueSource.Missing), ("X-Odd", ImportValueSource.Missing)]);
        JsonSerializer.Serialize(import).ShouldNotContain(Canary);
        (await AddAsync(import, new ImportChoice(0, "web") { AsItIs = true })).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "web", ImportFormKind.AsWebServer));

        added.Change.Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        added.Added.ShouldHaveSingleItem().NeedsValues.ShouldBe(["X-Two", "X-Home", "X-Odd"]);
        Kept("web", "authorization").ShouldBe(Canary);
        ConnectionDefinition written = (await DefinitionAsync("web")).ShouldNotBeNull();
        (written.Command, written.Web!.Address.Text).ShouldBe((string.Empty, "https://example.com/mcp"));
        written.Web.Headers.ShouldBe(["Authorization", "X-Two", "X-Home", "X-Odd"]);
    }

    /// <summary>The user sees which of the file's values goes to the site in which header, also one that isn't there.</summary>
    [Fact]
    public async Task A_header_of_the_web_form_says_what_fills_it()
    {
        ImportForm web = (await RowAsync(Remote("mcp-remote|https://example.com/mcp|--header|X-Foo: ${SOME_TOKEN}|--header|X-Two: ${ONE}-${GONE}-${ONE}|--header|X-Own: 1", """{"SOME_TOKEN":"made-up-value-91bd","ONE":"1"}""")))
            .AsWebServer.ShouldNotBeNull();

        web.Values.Select(value => (value.Name, value.Source, string.Join(',', value.FilledFrom))).ShouldBe([
            ("X-Foo", ImportValueSource.File, "SOME_TOKEN"), ("X-Two", ImportValueSource.Missing, "ONE,GONE"), ("X-Own", ImportValueSource.File, "")]);
    }

    [Fact]
    public async Task A_text_too_long_to_be_looked_through_is_hidden_whole()
    {
        ImportRow row = await RowAsync(Command(new string('a', 9000) + Canary));

        (Drawn(row.AsWritten)[1], row.CanBeAdded).ShouldBe(("[*]", false));
    }

    /// <summary>What is written as the program can have it too, and can't move from there.</summary>
    [Fact]
    public async Task A_key_in_the_programs_name_is_hidden_and_asked_about()
    {
        ConnectionImport import = await ListAsync(OneServer("""{"command":"server --token made-up-value-91bd TOKEN=made-up-value-91bd"}"""));

        JsonSerializer.Serialize(import).ShouldNotContain(Canary);
        import.Rows[0].AsWritten.Keys.ShouldNotBeEmpty();
        import.Rows[0].AsWritten.Keys.ShouldAllBe(key => !key.CanMove);
    }

    [Fact]
    public async Task Both_lists_of_a_file_count_and_two_of_one_name_are_two()
    {
        ConnectionImport import = await ListAsync("""{"servers":{"a":{"command":"x"}},"mcpServers":{"a":{"command":"y"}}}""");

        import.Rows.Select(row => (row.Row, row.Name, row.Id)).ShouldBe([(0, "a", "a"), (1, "a", "a-2")]);
    }

    [Fact]
    public async Task With_a_mistake_in_the_users_own_file_the_list_is_shown_and_nothing_is_added()
    {
        await File.WriteAllTextAsync(FilePath, "connections:\n  notes:\n    nothing: x\n", Token);
        ConnectionImport import = await ListAsync(Two);

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "tools"));

        (added.Change.Outcome, added.Change.Line, added.Change.Version).ShouldBe((ConnectionChangeOutcome.FileHasProblem, 3, null));
        _keychain.Count.ShouldBe(0);
    }

    // --- adding (AC-31, AC-32)

    private const string Two = """{"mcpServers":{"tools":{"command":"x","env":{"TOKEN":"made-up-value-91bd","MORE":"made-up-more"}},"web":{"url":"https://example.com/","headers":{"X-Key":"made-up-key"}}}}""";

    [Fact]
    public async Task All_that_were_chosen_are_added_at_once_given_to_nobody_and_nothing_is_started()
    {
        ConnectionImport import = await ListAsync(Two);
        List<string?> inFile = [];
        int writes = 0;
        _beforeMove = () => writes++;
        _keychain.AfterSet = () => inFile.Add(File.ReadAllText(FilePath));

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(1, "site"), new ImportChoice(0, "tools"));

        added.Change.Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        added.Change.Version.ShouldBe(await VersionAsync());
        added.Added.Select(each => (each.Row, each.Ref.Id, each.NeedsValues.Count)).ShouldBe([(1, "site", 0), (0, "tools", 0)]);
        string text = await File.ReadAllTextAsync(FilePath, Token);
        text.ShouldStartWith(Existing);
        text.ShouldNotContain("made-up");
        inFile.ShouldBe([text, text, text]);
        writes.ShouldBe(1);
        (Kept("tools", "TOKEN"), Kept("tools", "MORE"), Kept("site", "x-key")).ShouldBe((Canary, "made-up-more", "made-up-key"));
        foreach (string id in (string[])["tools", "site"])
        {
            ConnectionDefinition written = (await DefinitionAsync(id)).ShouldNotBeNull();
            (written.Agents.Count, written.Tools.Count).ShouldBe((0, 0));
            (await _values.ReadAsync(written, Core.Secrets.SecretPrompt.Never, Token)).Problem.ShouldBeNull();
        }

        _servers.Asked.ShouldBeEmpty();
        _servers.Done.ShouldNotContain(done => done.StartsWith("restart", StringComparison.Ordinal) || done.StartsWith("start", StringComparison.Ordinal));
        _log.All.ShouldNotContain("made-up");

        // The list is closed: nothing is left to add again or to look at.
        (await AddAsync(import, new ImportChoice(0, "again"))).Change.Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    [Theory]
    [InlineData("taken")]
    [InlineData("no name")]
    [InlineData("twice one row")]
    [InlineData("twice one id")]
    [InlineData("no such row")]
    [InlineData("no such form")]
    [InlineData("none")]
    public async Task A_choice_that_can_not_be_stops_all_of_them(string how)
    {
        ConnectionImport import = await ListAsync(Two);
        ImportChoice bad = how switch
        {
            "taken" => new ImportChoice(1, "notes"),
            "no name" => new ImportChoice(1, "No Name"),
            "twice one row" => new ImportChoice(0, "other"),
            "twice one id" => new ImportChoice(1, "tools"),
            "no such row" => new ImportChoice(7, "web"),
            _ => new ImportChoice(1, "web", ImportFormKind.AsWebServer),
        };

        ConnectionImportResult added = how == "none" ? await AddAsync(import) : await AddAsync(import, new ImportChoice(0, "tools"), bad);

        added.Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        added.Change.Reason.ShouldNotBeNullOrWhiteSpace();
        added.Row.ShouldBe(how == "none" ? null : bad.Row);
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Existing);
        _keychain.Count.ShouldBe(0);
        (await AddAsync(import, new ImportChoice(0, "tools"))).Change.IsDone.ShouldBeTrue("the list is open still");
    }

    [Fact]
    public async Task More_than_the_file_can_have_are_not_added()
    {
        ConnectionImport import = await ListAsync("{\"servers\":{" + string.Join(",", Enumerable.Range(0, 64).Select(n => $"\"s{n}\":{{\"command\":\"x\"}}")) + "}}");

        import.Room.ShouldBe(63);
        (await AddAsync(import, [.. import.Rows.Select(row => new ImportChoice(row.Row, row.Id))])).Change.Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Existing);
        (await AddAsync(import, [.. import.Rows.Take(63).Select(row => new ImportChoice(row.Row, row.Id))])).Added.Count.ShouldBe(63);
    }

    [Fact]
    public async Task A_file_that_changed_since_is_not_written()
    {
        ConnectionImport import = await ListAsync(Two);
        string version = await VersionAsync();
        await File.WriteAllTextAsync(FilePath, Existing + "# more\n", Token);

        (await Import.AddAsync(import.Id, version, [new ImportChoice(0, "tools")], Token)).Change.Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);

        _keychain.Count.ShouldBe(0);
        (await AddAsync(import, new ImportChoice(0, "tools"))).Change.IsDone.ShouldBeTrue();
    }

    /// <summary>Another program wrote the file at the last moment: no value has gone into the keychain by then, and the list can be used again.</summary>
    [Fact]
    public async Task A_file_that_changes_at_the_last_moment_is_not_written_and_no_value_is_kept()
    {
        ConnectionImport import = await ListAsync(Two);
        _beforeMove = () => File.WriteAllText(FilePath, Existing + "# theirs\n");

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "tools"));
        _beforeMove = null;

        (added.Change.Outcome, added.Change.IsWritten, added.Added.Count).ShouldBe((ConnectionChangeOutcome.FileChanged, false, 0));
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Existing + "# theirs\n");
        _keychain.Count.ShouldBe(0);
        (await AddAsync(import, new ImportChoice(0, "tools"))).Change.IsDone.ShouldBeTrue();
    }

    [Fact]
    public async Task When_the_database_takes_nothing_nothing_is_added()
    {
        ConnectionImport import = await ListAsync(Two);
        _store.FailWrite = _ => true;

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "tools"));
        _store.FailWrite = null;

        (added.Change.Outcome, added.Added.Count).ShouldBe((ConnectionChangeOutcome.NotSaved, 0));
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Existing);
    }

    /// <summary>One of that id was taken out by hand: its values, its agents and what was allowed of its tools are not this one's, and its server ends.</summary>
    [Fact]
    public async Task What_is_left_of_an_earlier_one_goes_before_the_file_is_written()
    {
        await LeaveOldAsync();
        ConnectionImport import = await ListAsync(Two);
        string? atDeletion = null;
        _keychain.AfterDelete = () => atDeletion = File.ReadAllText(FilePath);

        (await AddAsync(import, new ImportChoice(0, "tools"))).Change.IsDone.ShouldBeTrue();

        atDeletion.ShouldBe(Existing);
        (Kept("tools", "OLD"), Kept("tools", "TOKEN")).ShouldBe((null, Canary));
        _values.All.Select(value => value.Name).ShouldBe(["TOKEN", "MORE"], ignoreOrder: true);
        _forgotten.ShouldBe([ConnectionRef.User("tools")]);
        _servers.Done.ShouldContain("forget tools");
    }

    /// <summary>Feature 0043, AC-21: what the user signed in to for one of that name is not the new one's.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_earlier_ones_sign_in_goes_before_the_file_is_written(bool deletes)
    {
        ConnectionRef tools = ConnectionRef.User("tools");
        SignInEntry entry = new("https://tools.test/", "https://accounts.example.org/", "https://tools.test/", new SignInClient("mine", null, SignInDocuments.NoSecret), SignInRules.ReadAddress("https://accounts.example.org/token")!, new SecretText("made-up-access"));
        await _signIns.KeepAsync(tools, entry, null, () => true, Token);
        ConnectionImport import = await ListAsync(Two);
        string? atDeletion = null;
        _keychain.AfterDelete = () => atDeletion ??= File.ReadAllText(FilePath);
        _keychain.Problem = deletes ? SecretStoreProblem.None : SecretStoreProblem.Locked;

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "tools"));

        added.Change.Outcome.ShouldBe(deletes ? ConnectionChangeOutcome.Done : ConnectionChangeOutcome.ValueNotDeleted);
        atDeletion.ShouldBe(deletes ? Existing : null);
        (_keychain.Peek(SignIns.KeyOf(tools)) is null).ShouldBe(deletes);
        _signIns.All.Count.ShouldBe(deletes ? 0 : 1);
        ((await DefinitionAsync("tools")) is not null).ShouldBe(deletes);
    }

    private async Task LeaveOldAsync()
    {
        ConnectionDefinition old = new("tools", "old", [], new Dictionary<string, ConnectionSwitch>(), [], ["OLD", "TOKEN"]);
        await _values.SaveAsync(old, "OLD", new SecretText("made-up-old"), null, Token);
        await _values.SaveAsync(old, "TOKEN", new SecretText("made-up-old"), null, Token);
    }

    [Fact]
    public async Task When_what_is_left_can_not_be_deleted_nothing_is_added()
    {
        await LeaveOldAsync();
        ConnectionImport import = await ListAsync(Two);
        _keychain.Problem = SecretStoreProblem.Locked;

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(1, "web"), new ImportChoice(0, "tools"));

        (added.Change.Outcome, added.Change.Keychain, added.Added.Count).ShouldBe((ConnectionChangeOutcome.ValueNotDeleted, SecretStoreProblem.Locked, 0));
        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Existing);
    }

    [Theory]
    [InlineData(SecretStoreProblem.Locked, 1)]
    [InlineData(SecretStoreProblem.Failed, 3)]
    public async Task A_value_the_keychain_does_not_take_is_needed_still_and_the_connection_stays(SecretStoreProblem problem, int asked)
    {
        ConnectionImport import = await ListAsync(Two);
        int sets = 0;
        _keychain.AnswerSet = key =>
        {
            sets++;
            return key.Id.EndsWith("TOKEN", StringComparison.Ordinal) ? (problem, false) : null;
        };

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "tools"), new ImportChoice(1, "web"));

        (added.Change.Outcome, added.Keychain).ShouldBe((ConnectionChangeOutcome.Done, problem));
        sets.ShouldBe(asked, "a user who closed the prompt isn't asked again for each value");
        added.Added.Select(each => string.Join(',', each.NeedsValues)).ShouldBe(asked == 1 ? ["TOKEN,MORE", "X-Key"] : ["TOKEN", ""]);
        (await DefinitionAsync("tools")).ShouldNotBeNull();
        (await DefinitionAsync("web")).ShouldNotBeNull();
    }

    /// <summary>The database stops once the file is written: the connections stay, what is kept is kept, and nothing says that it was the keychain.</summary>
    [Fact]
    public async Task When_the_database_stops_after_the_file_is_written_the_connections_stay_and_the_reason_is_told()
    {
        ConnectionImport import = await ListAsync(Two);
        int sets = 0;
        _keychain.AfterSet = () =>
        {
            sets++;
            _store.FailWrite = _ => true;
        };

        ConnectionImportResult added = await AddAsync(import, new ImportChoice(0, "tools"), new ImportChoice(1, "web"));
        _store.FailWrite = null;

        (added.Change.Outcome, added.Keychain, added.IsDatabaseStopped).ShouldBe((ConnectionChangeOutcome.Done, SecretStoreProblem.None, true));
        sets.ShouldBe(1);
        added.Added.Select(each => string.Join(',', each.NeedsValues)).ShouldBe(["TOKEN,MORE", "X-Key"]);
        (await DefinitionAsync("tools")).ShouldNotBeNull();
        (await DefinitionAsync("web")).ShouldNotBeNull();
    }

    /// <summary>Once the old values are gone, a page that goes away stops nothing: what is left would be neither the old nor the new.</summary>
    [Fact]
    public async Task Giving_up_after_the_old_values_went_does_not_stop_the_adding()
    {
        await LeaveOldAsync();
        ConnectionImport import = await ListAsync(Two);
        using CancellationTokenSource stop = new();
        _keychain.AfterDelete = stop.Cancel;

        ConnectionImportResult added = await Import.AddAsync(import.Id, await VersionAsync(), [new ImportChoice(0, "tools")], stop.Token);

        (added.Change.IsDone, added.IsDatabaseStopped).ShouldBe((true, false));
        Kept("tools", "TOKEN").ShouldBe(Canary);
        stop.IsCancellationRequested.ShouldBeTrue();
    }

    /// <summary>What the page is built and tested against is what the engine gives: a made-up file that has each row of the fakes' list.</summary>
    [Fact]
    public async Task The_fakes_list_is_the_one_the_engine_makes()
    {
        await File.WriteAllTextAsync(FilePath, "connections:\n  store:\n    command: \"server\"\n", Token);
        ConnectionImport import = await ListAsync("""
            {
              "mcpServers": {
                "Tasks": { "command": "npx", "args": ["-y", "@orchard/tasks@1.4.2"], "env": { "TASKS_TOKEN": "made-up", "TASKS_HOME": "${HOME}", "TASKS_NOTE": "a\u0000b" }, "cwd": "/tmp", "alwaysAllow": [], "disabled": true },
                "store": { "command": "docker", "args": ["run", "-i", "--rm", "-e", "STORE_KEY=made-up", "orchard/store"] },
                "search": { "command": "/opt/search/bin/server", "args": ["--api-key", "made-up", "postgres://me:made-up@db.example.com/search"] },
                "docs": { "url": "https://docs.example.com/mcp", "headers": { "X-Api-Key": "made-up" } },
                "calendar": { "command": "npx", "args": ["-y", "mcp-remote", "https://calendar.example.com/mcp", "--header", "Authorization: Bearer made-up"] }
              },
              "servers": {
                "calendar": { "command": "npx", "args": ["-y", "mcp-remote", "https://calendar.example.com/mcp", "--header", "Authorization: Bearer ${CALENDAR_TOKEN}"] },
                "metrics": { "type": "sse", "url": "https://metrics.example.com/sse" },
                "weather": { "url": "https://weather.example.com/mcp?api_key=made-up" },
                "o\u200bdd": { "command": "odd", "args": ["--root\u200b"] }
              }
            }
            """);

        ConnectionImport fake = global::Saffron.Contracts.Fakes.Fixtures.ImportList;
        import.Rows.Select(row => JsonSerializer.Serialize(row)).ShouldBe(fake.Rows.Select(row => JsonSerializer.Serialize(row)));
        (import.FileName, import.Room, import.AgentsCanWrite).ShouldBe((fake.FileName, fake.Room, fake.AgentsCanWrite));

        // The fake shows what the engine would, and nothing where it wouldn't.
        global::Saffron.Contracts.Fakes.FakeConnectionImport page = new() { Next = new ConnectionImportRead(fake) };
        await page.ReadAsync("settings.json", Token);
        foreach (ImportRow row in fake.Rows)
        {
            foreach (ImportFormKind form in Enum.GetValues<ImportFormKind>())
            {
                (page.Show(fake.Id, row.Row, form, 0) is null).ShouldBe(Import.Show(import.Id, row.Row, form, 0) is null, $"{row.Name}, {form}");
            }
        }
    }

    [Fact]
    public async Task A_closed_list_and_one_before_another_have_nothing_left()
    {
        ConnectionImport first = await ListAsync(OneServer(Command("--token", Canary)));
        ConnectionImport second = await ListAsync(OneServer(Command("--token", Canary)));

        Import.Show(first.Id, 0, ImportFormKind.AsWritten, 0).ShouldBeNull();
        Import.Show(second.Id, 0, ImportFormKind.AsWritten, 0).ShouldBe(Canary);
        Import.Show(second.Id, 0, ImportFormKind.AsWebServer, 0).ShouldBeNull();
        Import.Show(second.Id, 1, ImportFormKind.AsWritten, 0).ShouldBeNull();
        Import.Show(second.Id, 0, ImportFormKind.AsWritten, 9).ShouldBeNull();
        Import.Close(first.Id);
        Import.Show(second.Id, 0, ImportFormKind.AsWritten, 0).ShouldBe(Canary);
        Import.Close(second.Id);
        Import.Close(second.Id);

        Import.Show(second.Id, 0, ImportFormKind.AsWritten, 0).ShouldBeNull();
        (await AddAsync(second, new ImportChoice(0, "web") { AsItIs = true })).Change.Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
    }

    /// <summary>Two files are read at once, as when the user picks another before the first is there: the one picked last is the list, whichever is read first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_the_file_picked_last_is_held(bool firstEndsFirst)
    {
        await File.WriteAllTextAsync(Picked, OneServer(Command("--token", Canary)), Token);
        using HeldReads reads = new(2);
        _open = reads.Open;
        Task<ConnectionImportRead> first = Task.Run(() => Import.ReadAsync(Picked, Token), Token);
        await reads.EnteredAsync(0);
        Task<ConnectionImportRead> second = Task.Run(() => Import.ReadAsync(Picked, Token), Token);
        await reads.EnteredAsync(1);

        reads.Release(firstEndsFirst ? 0 : 1);
        await (firstEndsFirst ? first : second).WaitAsync(Patience.Limit, Token);
        reads.Release(firstEndsFirst ? 1 : 0);

        ConnectionImportRead early = await first.WaitAsync(Patience.Limit, Token);
        (early.Import, early.Reason).ShouldBe((null, "Another file was picked after this one."));
        Import.Show((await second.WaitAsync(Patience.Limit, Token)).Import.ShouldNotBeNull().Id, 0, ImportFormKind.AsWritten, 0).ShouldBe(Canary);
    }

    /// <summary>The page went while the file was read: it has no list to close, so none may stay.</summary>
    [Fact]
    public async Task Nothing_is_held_once_the_reading_was_given_up()
    {
        await File.WriteAllTextAsync(Picked, OneServer(Command("--token", Canary)), Token);
        using HeldReads reads = new(1);
        _open = reads.Open;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<ConnectionImportRead> read = Task.Run(() => Import.ReadAsync(Picked, stop.Token), Token);
        await reads.EnteredAsync(0);

        await stop.CancelAsync();
        reads.Release(0);

        await Should.ThrowAsync<OperationCanceledException>(() => read.WaitAsync(Patience.Limit, Token));
        Import.HoldsList.ShouldBeFalse();
    }

    /// <summary>A long list with long arguments takes a while to look through.</summary>
    [Fact]
    public async Task Making_the_list_can_be_given_up_between_two_rows()
    {
        using CancellationTokenSource stop = new();
        ImportedServer server = new("a") { HasCommand = true, Command = "x", Arguments = [], Environment = [], Headers = [] };
        await stop.CancelAsync();

        Should.Throw<OperationCanceledException>(() => ImportRows.Of(new YamlDotNetReader(), [server], [], stop.Token));
    }

    /// <summary>The last moment: the only row is being made, and nobody waits for the list any more.</summary>
    [Fact]
    public async Task Nothing_is_held_when_the_reading_is_given_up_at_the_last_moment()
    {
        using CancellationTokenSource stop = new();
        await File.WriteAllTextAsync(Picked, OneServer(Command("--token", Canary)), Token);
        _whenRowsAreMade = stop.Cancel;

        await Should.ThrowAsync<OperationCanceledException>(() => Import.ReadAsync(Picked, stop.Token));

        Import.HoldsList.ShouldBeFalse();
    }

    private sealed class WatchedReader(Action reads) : IYamlReader
    {
        private readonly YamlDotNetReader _reader = new();

        public YamlNode Read(string yaml)
        {
            reads();
            return _reader.Read(yaml);
        }
    }

    /// <summary>File readings that stop as they open the file, each until it is released.</summary>
    private sealed class HeldReads(int count) : IDisposable
    {
        private readonly TaskCompletionSource[] _entered = [.. Enumerable.Range(0, count).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];
        private readonly ManualResetEventSlim[] _released = [.. Enumerable.Range(0, count).Select(_ => new ManualResetEventSlim())];
        private int _next = -1;

        public FileOpening Open(string folder, string name)
        {
            int number = Interlocked.Increment(ref _next);
            _entered[number].SetResult();
            _released[number].Wait(Patience.Limit).ShouldBeTrue();
            return new FileOpening(File.OpenHandle(Path.Combine(folder, name))) { Links = 1 };
        }

        public Task EnteredAsync(int number) => _entered[number].Task.WaitAsync(Patience.Limit, Token);

        public void Release(int number) => _released[number].Set();

        public void Dispose() => Array.ForEach(_released, each => each.Dispose());
    }
}
