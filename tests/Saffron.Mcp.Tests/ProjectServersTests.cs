using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// Feature 0040, AC-18 to AC-23, against a real server: a project's connection runs only while the project's file is what the user accepted, and is
/// another than the user's own of the same id and than another project's.
/// </summary>
public sealed class ProjectServersTests : IAsyncDisposable
{
    private const string Canary = "canary-2f80";

    private static readonly ConnectionRef Theirs = new("p1", ServersFixture.Id);

    private readonly ServersFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private ConnectionDefinition Definition(params string[] words) => new(
        ServersFixture.Id, "/usr/bin/python3", ["-I", Path.Combine(AppContext.BaseDirectory, "Servers", "server.py"), _fixture.Signals, .. words], new Dictionary<string, ConnectionSwitch>(), [], []);

    private async Task<ConnectionOffer> OfferAsync(ConnectionRef? connection = null) =>
        (await _fixture.Servers.OfferAsync([connection ?? Theirs], Token).WaitAsync(Patience.Limit, Token)).ShouldHaveSingleItem();

    private Task<ConnectionCallResult> CallAsync(ConnectionOffer offer, string tool, Func<CancellationToken, Task<string?>>? refusal = null) => _fixture.Servers.CallAsync(
        offer.Connection, tool, offer.Tools.Single(each => each.Tool == tool).Version, JsonElement.Parse("{}"), refusal ?? (_ => Task.FromResult<string?>(null)), _ => { }, Token).WaitAsync(Patience.Limit, Token);

    private async Task<int> PidAsync(ConnectionOffer offer) =>
        JsonElement.Parse((await CallAsync(offer, "facts")).ShouldBeOfType<ConnectionAnswer>().Text).GetProperty("pid").GetInt32();

    [Fact]
    public async Task A_connection_nobody_accepted_starts_nothing_and_reads_no_value()
    {
        _fixture.Projects.Wait("p1");

        (await OfferAsync()).Problem.ShouldBe(ConnectionCodes.NotAccepted);
        (await _fixture.Servers.RestartAsync(Theirs, cutOffCalls: true, Token)).ShouldBeTrue();
        (await OfferAsync(new ConnectionRef("p2", ServersFixture.Id))).Problem.ShouldBe(ConnectionCodes.Unknown);

        _fixture.Marks.Noted.ShouldBeEmpty();
        _fixture.Values.Prompts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Three_of_one_id_are_three_servers()
    {
        await _fixture.WriteAsync(_fixture.Connection(ServersFixture.Id));
        _fixture.Projects.Accept("p1", Definition());
        _fixture.Projects.Accept("p2", Definition());

        ConnectionOffer users = await OfferAsync(ConnectionRef.User(ServersFixture.Id));
        ConnectionOffer first = await OfferAsync();
        ConnectionOffer second = await OfferAsync(new ConnectionRef("p2", ServersFixture.Id));

        new[] { await PidAsync(users), await PidAsync(first), await PidAsync(second) }.ShouldBeUnique();
        new[] { users, first, second }.Select(offer => offer.Tools.Single(tool => tool.Tool == "facts").Definition).ShouldBeUnique();

        // What one was offered as is no word for another's.
        (await _fixture.Servers.CallAsync(Theirs, "facts", users.Tools.Single(tool => tool.Tool == "facts").Version, JsonElement.Parse("{}"), _ => Task.FromResult<string?>(null), _ => { }, Token)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));

        // One project's change ends its own and no other.
        _fixture.Projects.Wait("p1");
        await StandsAsync(Theirs, ConnectionServerStage.Gone);
        (await CallAsync(second, "facts")).ShouldBeOfType<ConnectionAnswer>();
        (await CallAsync(users, "facts")).ShouldBeOfType<ConnectionAnswer>();
    }

    /// <summary>AC-20: at once, with no time to settle as the user's own file has: nobody accepted what is there. The call that ran is cut off.</summary>
    [Fact]
    public async Task A_file_that_is_another_ends_the_server_at_once_and_cuts_off_what_runs()
    {
        string reached = _fixture.Pipe("reached");
        _fixture.Projects.Accept("p1", Definition());
        ConnectionOffer offer = await OfferAsync();
        ProcessExitHandle server = ProcessExit.Watch(await PidAsync(offer)).ShouldNotBeNull();
        Task<ConnectionCallResult> running = CallAsync(offer, "never");
        await NamedPipe.ReadAsync(reached, Token);

        _fixture.Projects.Wait("p1");

        (await running).ShouldBe(new ConnectionCallFailed(ConnectionCodes.NotAccepted));
        await server.EndedAsync(Patience.Limit);
        (await StandsAsync(Theirs, ConnectionServerStage.Gone)).Problem.ShouldBe(ConnectionCodes.NotAccepted);
        (await OfferAsync()).Problem.ShouldBe(ConnectionCodes.NotAccepted);
        _fixture.Marks.Noted.Count.ShouldBe(1);
    }

    /// <summary>The user accepted another way to run it: what runs in the old one was sent, so it isn't told that nothing was.</summary>
    [Fact]
    public async Task An_accepted_change_of_the_command_ends_the_old_server_and_the_next_use_starts_the_new()
    {
        string reached = _fixture.Pipe("reached");
        _fixture.Projects.Accept("p1", Definition());
        ConnectionOffer offer = await OfferAsync();
        int before = await PidAsync(offer);
        Task<ConnectionCallResult> running = CallAsync(offer, "never");
        await NamedPipe.ReadAsync(reached, Token);

        _fixture.Projects.Accept("p1", Definition("another"));

        (await running).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Ended));
        ConnectionOffer now = await OfferAsync();
        (await PidAsync(now)).ShouldNotBe(before);
        (await CallAsync(offer, "facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));
    }

    /// <summary>The watch may miss it, or be late: a call reads the file itself.</summary>
    [Fact]
    public async Task A_call_finds_a_changed_file_that_nobody_told_of()
    {
        _fixture.Projects.Accept("p1", Definition());
        ConnectionOffer offer = await OfferAsync();
        _fixture.Projects.Wait("p1", tell: false);
        bool asked = false;

        ConnectionCallResult result = await CallAsync(offer, "facts", _ =>
        {
            asked = true;
            return Task.FromResult<string?>(null);
        });

        (result, asked).ShouldBe((new ConnectionCallFailed(ConnectionCodes.NotAccepted), false));
        (await StandsAsync(Theirs, ConnectionServerStage.Gone)).Problem.ShouldBe(ConnectionCodes.NotAccepted);
    }

    /// <summary>With no server there, the call says why none is used: the user can do something about that.</summary>
    [Fact]
    public async Task A_call_to_a_file_nobody_accepted_says_so_where_no_server_ran()
    {
        _fixture.Projects.Wait("p1");

        (await _fixture.Servers.CallAsync(Theirs, "facts", "any", JsonElement.Parse("{}"), _ => Task.FromResult<string?>(null), _ => { }, Token)).ShouldBe(new ConnectionCallFailed(ConnectionCodes.NotAccepted));
        _fixture.Marks.Noted.ShouldBeEmpty();
    }

    /// <summary>
    /// The file, or the user's answer, goes while the values are read, which can be long: a prompt was open. The project removed while its server
    /// starts is the same: nothing of its file counts from that moment.
    /// </summary>
    [Theory]
    [InlineData("another", ConnectionCodes.NotAccepted)]
    [InlineData("removed", ConnectionCodes.Unknown)]
    [InlineData("mistake", ConnectionCodes.FileProblem)]
    [InlineData("command", ConnectionCodes.Changed)]
    public async Task What_the_projects_file_is_by_the_time_the_values_are_read_is_what_counts(string change, string problem)
    {
        _fixture.Values.There["TOKEN"] = Canary;
        _fixture.Projects.Accept("p1", Definition() with { EnvironmentNames = ["TOKEN"] });
        _fixture.Values.AfterRead = () =>
        {
            switch (change)
            {
                case "another":
                    _fixture.Projects.Wait("p1", tell: false);
                    break;
                case "removed":
                    _fixture.Projects.Set("p1", ConnectionsRead.Nothing, tell: false);
                    break;
                case "mistake":
                    _fixture.Projects.Set("p1", new ConnectionsRead([], [new ConnectionProblem(null, 1, "A slip.") { ProjectId = "p1" }]), tell: false);
                    break;
                default:
                    _fixture.Projects.Set("p1", new ConnectionsRead([Definition("more") with { ProjectId = "p1", EnvironmentNames = ["TOKEN"] }], []), tell: false);
                    break;
            }

            return Task.CompletedTask;
        };

        (await OfferAsync()).Problem.ShouldBe(problem);

        _fixture.Marks.Noted.ShouldBeEmpty();
        _fixture.Values.Prompts.ShouldBe([SecretPrompt.Never]);
    }

    /// <summary>As the page removes a project: it closes the file, then ends what there is. A start that had found the file accepted is told no at its last look.</summary>
    [Fact]
    public async Task A_project_removed_while_its_server_starts_leaves_none_running()
    {
        _fixture.Values.There["TOKEN"] = Canary;
        _fixture.Projects.Accept("p1", Definition() with { EnvironmentNames = ["TOKEN"] });
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Values.AfterRead = () =>
        {
            reading.TrySetResult();
            return read.Task;
        };
        Task<ConnectionOffer> offer = OfferAsync();
        await reading.Task.WaitAsync(Patience.Limit, Token);

        _fixture.Projects.Set("p1", ConnectionsRead.Nothing);
        Task ended = _fixture.Servers.EndAsync(Theirs, forget: true, Token);
        read.SetResult();
        await ended.WaitAsync(Patience.Limit, Token);

        (await offer).Problem.ShouldNotBeNull();
        _fixture.Marks.Noted.ShouldBeEmpty();
        _fixture.Servers.Statuses.ShouldBeEmpty();
    }

    /// <summary>AC-22 and AC-23: a mistake in one file, or agents who can write the user's, takes nothing from the other's servers.</summary>
    [Fact]
    public async Task A_mistake_in_one_file_ends_nothing_of_the_others()
    {
        await _fixture.WriteAsync(_fixture.Connection(ServersFixture.Id));
        _fixture.Projects.Accept("p1", Definition());
        ConnectionOffer users = await OfferAsync(ConnectionRef.User(ServersFixture.Id));
        ConnectionOffer theirs = await OfferAsync();

        await _fixture.WriteAsync("  notes: [\n");
        (await CallAsync(theirs, "facts")).ShouldBeOfType<ConnectionAnswer>();
        (await CallAsync(users, "facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.FileProblem));

        await _fixture.WriteAsync(_fixture.Connection(ServersFixture.Id));
        _fixture.Projects.Set("p1", new ConnectionsRead([], [new ConnectionProblem(null, 1, "A slip.") { ProjectId = "p1" }]));
        (await CallAsync(theirs, "facts")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.FileProblem));
        (await CallAsync(users, "facts")).ShouldBeOfType<ConnectionAnswer>();
    }

    /// <summary>AC-24: accepted or not, a program an agent can change isn't run.</summary>
    [Fact]
    public async Task A_program_in_the_project_is_refused_as_the_users_own_is()
    {
        string project = Directory.CreateDirectory(Path.Combine(_fixture.Home, "project")).FullName;
        _fixture.AgentFolderPaths.Add(project);
        string program = Path.Combine(project, "server");
        File.CreateSymbolicLink(program, "/usr/bin/true");
        _fixture.Projects.Accept("p1", new ConnectionDefinition(ServersFixture.Id, program, [], new Dictionary<string, ConnectionSwitch>(), [], []));

        (await OfferAsync()).Problem.ShouldBe(ConnectionCodes.AgentsCanChange);

        _fixture.Marks.Noted.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("true", "/usr/bin/true")]
    [InlineData("no-such-program-anywhere", null)]
    [InlineData("/usr/bin/true", null)]
    [InlineData("./true", null)]
    public void Only_a_bare_name_is_looked_for_and_only_on_the_users_path(string command, string? found) => _fixture.Servers.WhereIs(command).ShouldBe(found);

    private async Task<ConnectionServerStatus> StandsAsync(ConnectionRef connection, ConnectionServerStage stage)
    {
        SemaphoreSlim changed = new(0);
        void Tell() => changed.Release();
        _fixture.Servers.Changed += Tell;
        try
        {
            while (true)
            {
                if (_fixture.Servers.Statuses.FirstOrDefault(status => status.Definition.Ref == connection) is ConnectionServerStatus now && now.Stage == stage)
                {
                    return now;
                }

                (await changed.WaitAsync(Patience.Limit, Token)).ShouldBeTrue("the server never stood so");
            }
        }
        finally
        {
            _fixture.Servers.Changed -= Tell;
        }
    }
}
