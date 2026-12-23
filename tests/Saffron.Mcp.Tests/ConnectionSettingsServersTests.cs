using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0040, AC-3, AC-4 and AC-12 to AC-17, against a real server: its values, the user's Start and Restart, and how it stands.</summary>
public sealed class ConnectionSettingsServersTests : IAsyncDisposable
{
    private const string Canary = "made-up-value-3b9d";

    private static readonly ConnectionRef Notes = ConnectionRef.User(ServersFixture.Id);

    private readonly ServersFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private Task WriteAsync(string more = "    env: [TOKEN]\n", params string[] words) => _fixture.WriteAsync(_fixture.Connection(ServersFixture.Id, words) + more);

    // Values

    [Fact]
    public async Task A_value_is_in_its_servers_environment_and_nowhere_else()
    {
        _fixture.Values.There["TOKEN"] = Canary;
        await WriteAsync();

        ConnectionOffer offer = await _fixture.OfferAsync();
        JsonElement facts = await _fixture.FactsAsync();

        facts.GetProperty("environment").GetProperty("TOKEN").GetString().ShouldBe(Canary);
        facts.GetProperty("arguments").GetRawText().ShouldNotContain(Canary);
        JsonSerializer.Serialize(offer.Tools.Select(tool => tool.ToString())).ShouldNotContain(Canary);
        string.Join('\n', _fixture.Servers.Statuses).ShouldNotContain(Canary);
        await _fixture.Servers.EndAsync(Notes, forget: true, Token);
        _fixture.Log.All.ShouldNotContain(Canary);
        _fixture.Log.All.ShouldNotContain("TOKEN");
        _fixture.LogFiles().ShouldNotContain(Canary);
        foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(_fixture.Paths.DataDirectory)!, "*", SearchOption.AllDirectories).Where(file => !file.StartsWith(_fixture.Signals, StringComparison.Ordinal)))
        {
            (await File.ReadAllTextAsync(file, Token)).ShouldNotContain(Canary, customMessage: file);
        }
    }

    /// <summary>AC-14: neither a process nor a prompt.</summary>
    [Fact]
    public async Task Without_a_value_no_server_is_started_and_a_turn_asks_for_no_prompt()
    {
        await WriteAsync();

        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.NeedsValues);

        _fixture.Marks.Noted.ShouldBeEmpty();
        _fixture.Values.Prompts.ShouldBe([SecretPrompt.Never]);
        (await _fixture.StandsAsync(status => status.Stage == ConnectionServerStage.Gone)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
    }

    /// <summary>AC-16: the names the file refuses can't be all there are, so what Saffron sets is set last.</summary>
    [Fact]
    public async Task A_value_does_not_replace_what_Saffron_sets()
    {
        _fixture.Environment["LANG"] = "C.UTF-8";
        _fixture.Values.There["LANG"] = Canary;
        await WriteAsync("    env: [LANG]\n");
        await _fixture.OfferAsync();

        (await _fixture.FactsAsync()).GetProperty("environment").GetProperty("LANG").GetString().ShouldBe("C.UTF-8");
    }

    [Fact]
    public async Task A_value_that_leads_where_agents_write_starts_nothing()
    {
        string project = Path.Combine(_fixture.Home, "project");
        Directory.CreateDirectory(project);
        _fixture.AgentFolderPaths.Add(project);
        _fixture.Environment["HOME"] = _fixture.Home;
        _fixture.Values.There["TOKEN"] = "~/project/plugin.js";
        await WriteAsync();

        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.ValueMayBeCode);

        _fixture.Marks.Noted.ShouldBeEmpty();
    }

    /// <summary>The file is looked at once more when the values are in hand, which can be long after it was read: a prompt was open.</summary>
    [Theory]
    [InlineData("command", ConnectionCodes.Changed)]
    [InlineData("gone", ConnectionCodes.Unknown)]
    [InlineData("mistake", ConnectionCodes.FileProblem)]
    public async Task What_the_file_says_by_the_time_the_values_are_read_is_what_counts(string change, string problem)
    {
        _fixture.Values.There["TOKEN"] = Canary;
        await WriteAsync();
        _fixture.Values.AfterRead = () => change switch
        {
            "command" => _fixture.WriteAsync(ServersFixture.Entry(ServersFixture.Id, "/usr/bin/env") + "    env: [TOKEN]\n"),
            "gone" => _fixture.WriteAsync(ServersFixture.Entry("other", "/usr/bin/env")),
            _ => WriteAsync("    env: TOKEN\n"),
        };

        await _fixture.Servers.RestartAsync(Notes, cutOffCalls: false, Token);

        (await _fixture.StandsAsync(status => status.Stage == ConnectionServerStage.Gone)).Problem.ShouldBe(problem);
        _fixture.Marks.Noted.ShouldBeEmpty();
    }

    /// <summary>AC-15, Replace: what runs is let finish, nothing new reaches the old one, and the next use has the new value.</summary>
    [Fact]
    public async Task A_replaced_value_ends_the_server_that_has_the_old_one_when_its_call_is_done()
    {
        string full = _fixture.Pipe("full");
        string release = _fixture.Pipe("release");
        _fixture.Values.There["TOKEN"] = "old";
        await WriteAsync();
        await _fixture.OfferAsync();
        Task<ConnectionCallResult>[] running = [.. Enumerable.Range(0, 8).Select(_ => _fixture.CallAsync("hold"))];
        await NamedPipe.ReadAsync(full, Token);

        _fixture.Values.There["TOKEN"] = Canary;
        _fixture.Servers.ValuesChanged(Notes);

        (await _fixture.CallAsync("echo")).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Changed));
        await NamedPipe.WriteAsync(release, "x", Token);
        (await Task.WhenAll(running)).ShouldAllBe(result => result is ConnectionAnswer);
        await _fixture.OfferAsync();
        (await _fixture.FactsAsync()).GetProperty("environment").GetProperty("TOKEN").GetString().ShouldBe(Canary);
    }

    /// <summary>AC-15, Delete, and AC-5: at once, whatever runs.</summary>
    [Fact]
    public async Task A_server_told_to_end_is_gone_when_that_returns()
    {
        string reached = _fixture.Pipe("reached");
        await _fixture.StartAsync();
        ProcessExitHandle server = await _fixture.WatchServerAsync();
        Task<ConnectionCallResult> running = _fixture.CallAsync("never");
        await NamedPipe.ReadAsync(reached, Token);

        await _fixture.Servers.EndAsync(Notes, forget: false, Token).WaitAsync(Patience.Limit, Token);

        _fixture.Marks.There.ShouldBeEmpty();
        await server.EndedAsync(Patience.Limit);
        (await running).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Ended));
        _fixture.Servers.Statuses.ShouldHaveSingleItem().Listed.ShouldNotBeNull();
        await _fixture.Servers.EndAsync(Notes, forget: true, Token);
        _fixture.Servers.Statuses.ShouldBeEmpty();
    }

    // Start and Restart

    /// <summary>AC-3: a press starts it, may ask the user for the keychain, and lists its tools without a turn.</summary>
    [Fact]
    public async Task Start_starts_the_server_once_and_lists_its_tools()
    {
        _fixture.Values.There["TOKEN"] = Canary;
        await WriteAsync();
        _fixture.Servers.Statuses.ShouldBeEmpty();

        (await _fixture.Servers.RestartAsync(Notes, cutOffCalls: false, Token)).ShouldBeTrue();

        ConnectionServerStatus running = await _fixture.StandsAsync(status => status.Listed is not null);
        running.Stage.ShouldBe(ConnectionServerStage.Running);
        running.Problem.ShouldBeNull();
        running.Listed!.Tools.Select(tool => tool.Tool).ShouldContain("facts");
        _fixture.Values.Prompts.ShouldBe([SecretPrompt.Allowed]);
        await _fixture.OfferAsync();
        _fixture.Marks.Noted.Count.ShouldBe(1);
    }

    /// <summary>AC-4: a running call is not cut off unasked.</summary>
    [Fact]
    public async Task Restart_leaves_a_running_call_be_until_it_is_told_to_cut_it_off()
    {
        string reached = _fixture.Pipe("reached");
        await _fixture.StartAsync();
        int before = (await _fixture.FactsAsync()).GetProperty("pid").GetInt32();
        Task<ConnectionCallResult> running = _fixture.CallAsync("never");
        await NamedPipe.ReadAsync(reached, Token);
        _fixture.Servers.Statuses.ShouldHaveSingleItem().Calls.ShouldBe(1);

        (await _fixture.Servers.RestartAsync(Notes, cutOffCalls: false, Token)).ShouldBeFalse();
        running.IsCompleted.ShouldBeFalse();
        (await _fixture.FactsAsync()).GetProperty("pid").GetInt32().ShouldBe(before);

        (await _fixture.Servers.RestartAsync(Notes, cutOffCalls: true, Token)).ShouldBeTrue();
        (await running).ShouldBe(new ConnectionCallFailed(ConnectionCodes.Ended));
        await _fixture.OfferAsync();
        (await _fixture.FactsAsync()).GetProperty("pid").GetInt32().ShouldNotBe(before);
        _fixture.Servers.Statuses.ShouldHaveSingleItem().Calls.ShouldBe(0);
    }

    /// <summary>AC-4: the old one is gone, its record too, before there is a new one or the press is answered.</summary>
    [Fact]
    public async Task Restart_is_answered_when_the_old_server_is_gone()
    {
        await _fixture.StartAsync();
        TaskCompletionSource ending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Marks.BeforeForgotten = () =>
        {
            ending.TrySetResult();
            return end.Task;
        };

        Task<bool> restart = _fixture.Servers.RestartAsync(Notes, cutOffCalls: false, Token);
        await ending.Task.WaitAsync(Patience.Limit, Token);
        bool early = restart.IsCompleted;
        int started = _fixture.Marks.Noted.Count;
        end.SetResult();

        (await restart.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
        (early, started).ShouldBe((false, 1));
        await _fixture.OfferAsync();
        _fixture.Marks.Noted.Count.ShouldBe(2);
    }

    /// <summary>A value entered while no server runs: why the last one didn't start is no longer so, and what it listed before is still there to be set.</summary>
    [Fact]
    public async Task A_value_entered_while_nothing_runs_takes_the_reason_away_and_leaves_the_tools()
    {
        _fixture.Values.There["TOKEN"] = "old";
        await WriteAsync();
        int tools = (await _fixture.OfferAsync()).Tools.Count;
        await _fixture.Servers.EndAsync(Notes, forget: false, Token);
        _fixture.Values.There.Clear();
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.NeedsValues);
        await _fixture.StandsAsync(status => status.Problem is not null);

        _fixture.Servers.ValuesChanged(Notes);

        ConnectionServerStatus now = _fixture.Servers.Statuses.ShouldHaveSingleItem();
        (now.Stage, now.Problem, now.Listed?.Tools.Count).ShouldBe((ConnectionServerStage.Gone, null, tools));
        (await _fixture.OfferAsync()).Problem.ShouldBe(ConnectionCodes.NeedsValues);
        _fixture.Servers.Statuses.ShouldHaveSingleItem().Problem.ShouldBe(ConnectionCodes.NeedsValues);

        // Excused for that reason only, and never one that runs.
        _fixture.Servers.Excuse(Notes, ConnectionCodes.Ended);
        _fixture.Servers.Statuses.ShouldHaveSingleItem().Problem.ShouldBe(ConnectionCodes.NeedsValues);
        _fixture.Servers.Excuse(Notes, ConnectionCodes.NeedsValues);
        _fixture.Servers.Statuses.ShouldHaveSingleItem().Problem.ShouldBeNull();
        _fixture.Values.There["TOKEN"] = "new";
        await _fixture.OfferAsync();
        _fixture.Servers.Excuse(Notes, ConnectionCodes.NeedsValues);
        (await _fixture.FactsAsync()).GetProperty("environment").GetProperty("TOKEN").GetString().ShouldBe("new");
    }

    [Fact]
    public async Task A_folder_that_is_not_allowed_is_named_and_the_same_checks_hold_for_a_press()
    {
        string project = Path.Combine(_fixture.Home, "project");
        Directory.CreateDirectory(project);
        _fixture.AgentFolderPaths.Add(project);
        await _fixture.WriteAsync(ServersFixture.Entry(ServersFixture.Id, "/usr/bin/true", project));

        await _fixture.Servers.RestartAsync(Notes, cutOffCalls: false, Token);

        ConnectionServerStatus refused = await _fixture.StandsAsync(status => status.Stage == ConnectionServerStage.Gone);
        refused.Problem.ShouldBe(ConnectionCodes.FolderNotAllowed);
        refused.Folders.ShouldBe([project]);
        _fixture.Marks.Noted.ShouldBeEmpty();
    }

    /// <summary>What it listed is still shown when it has ended, and while the next one starts; not once it is run in another way.</summary>
    [Fact]
    public async Task The_last_listing_is_remembered_for_as_long_as_it_is_run_in_the_same_way()
    {
        await _fixture.StartAsync();
        await _fixture.Servers.EndAsync(Notes, forget: false, Token);
        _fixture.Servers.Statuses.ShouldHaveSingleItem().Listed.ShouldNotBeNull();

        await _fixture.WriteAsync(ServersFixture.Entry(ServersFixture.Id, "/usr/bin/true"));
        await _fixture.OfferAsync();

        _fixture.Servers.Statuses.ShouldHaveSingleItem().Listed.ShouldBeNull();
    }
}
