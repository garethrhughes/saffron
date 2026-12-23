using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>
/// Feature 0040, AC-29 and AC-30: a turn or a call that read the file before it was changed says nothing of the connection as it is now. In the
/// engine the file is another only between two reads, so what the second one finds is given here.
/// </summary>
public sealed class SeenConnectionToolsTests : IAsyncLifetime
{
    private static readonly ConnectionDefinition Before = new("notes", "server", [], new Dictionary<string, ConnectionSwitch> { ["find"] = ConnectionSwitch.Allow }, [], []);
    private static readonly ConnectionDefinition After = Before with { Command = "another" };
    private static readonly ConnectionTool Old = Described("old");
    private static readonly ConnectionTool New = Described("new");

    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-seen-").FullName;
    private SqliteThreadStore _database = null!;
    private InterceptingStore _store = null!;
    private SeenConnectionTools _seen = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Path.Combine(_folder, "saffron.db") }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        (await _database.OpenAsync(Token)).ShouldBe(Saffron.Core.Storage.StoreOpenOutcome.Ready);
        _store = new InterceptingStore(_database);
        _seen = Restarted();
    }

    public async ValueTask DisposeAsync()
    {
        await _database.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>As Saffron has it after a start: only what the database holds.</summary>
    private SeenConnectionTools Restarted() => new(_store, TimeProvider.System);

    private static readonly ConnectionDefinition Named = Before with { EnvironmentNames = ["TOKEN"] };

    private Task<ConnectionChange> ChangeAsync(string what, Func<Task<ConnectionChange>> write) => what switch
    {
        "command" => _seen.ReplaceAsync(After, write, Token),
        "name" => _seen.CarryAsync(Before, Named, write, Token),
        _ => _seen.AllowAsync(Before, "find", New, write, Token),
    };

    private static ConnectionDefinition Meant(string what) => what switch { "command" => After, "name" => Named, _ => Before };

    /// <summary>Saffron may end just before the file is moved, or just after: whichever of the two is there then, the next call asks.</summary>
    [Theory]
    [InlineData("command")]
    [InlineData("name")]
    [InlineData("allow")]
    public async Task A_crash_while_the_file_is_written_makes_the_next_call_ask(string what)
    {
        await CallAsync(Before, Old, Before);
        ConnectionToolChange? withTheOldFile = null;
        ConnectionToolChange? withTheNewFile = null;

        await ChangeAsync(what, async () =>
        {
            withTheOldFile = await Restarted().ChangeAsync(Before, New, FileHas(Before), Token);
            withTheNewFile = await Restarted().ChangeAsync(Meant(what), New, FileHas(Meant(what)), Token);
            return ConnectionChange.Done;
        });

        withTheOldFile.ShouldNotBeNull().IsNew.ShouldBeTrue();
        withTheNewFile.ShouldNotBeNull().IsNew.ShouldBeTrue();
    }

    /// <summary>The file wasn't written, and then the database refuses what was there before; or the file was, and it refuses what comes after.</summary>
    [Theory]
    [InlineData("command", false)]
    [InlineData("command", true)]
    [InlineData("name", false)]
    [InlineData("name", true)]
    [InlineData("allow", false)]
    [InlineData("allow", true)]
    public async Task When_the_database_refuses_the_last_word_the_next_call_asks(string what, bool written)
    {
        await CallAsync(Before, Old, Before);
        ConnectionChange answer = written ? ConnectionChange.Done : new ConnectionChange(ConnectionChangeOutcome.NotWritten);

        ConnectionChange told = await ChangeAsync(what, () =>
        {
            _store.FailWrite = _ => true;
            return Task.FromResult(answer);
        });

        told.ShouldBe(answer);
        ConnectionDefinition now = written ? Meant(what) : Before;
        (await CallAsync(now, New, now)).ShouldNotBeNull().IsNew.ShouldBeTrue();
        _seen = Restarted();
        (await CallAsync(now, New, now)).ShouldNotBeNull().IsNew.ShouldBeTrue();

        // The user's answer settles it.
        await _seen.AcceptedAsync(SeenConnectionTools.Kept(New, now.RunsAsDigest()), FileHas(now));
        (await CallAsync(now, New, now)).ShouldBeNull();
        (await CallAsync(now, Old, now)).ShouldNotBeNull();
    }

    /// <summary>An old card, answered when the last word on the new command could not be written: it says nothing of the new one.</summary>
    [Fact]
    public async Task An_old_cards_answer_is_not_for_the_new_command()
    {
        await CallAsync(Before, Old, Before);
        await ChangeAsync("command", () =>
        {
            _store.FailWrite = _ => true;
            return Task.FromResult(ConnectionChange.Done);
        });

        await _seen.AcceptedAsync(SeenConnectionTools.Kept(New, Before.RunsAsDigest()), FileHas(After));

        (await CallAsync(After, New, After)).ShouldNotBeNull().IsNew.ShouldBeTrue();
    }

    /// <summary>Nothing is kept of a tool that isn't on Allow, so what an old card says of it does not wait there for the next Allow.</summary>
    [Fact]
    public async Task An_old_cards_answer_is_not_for_a_tool_taken_off_allow_since()
    {
        ConnectionDefinition asked = Before with { Tools = new Dictionary<string, ConnectionSwitch> { ["find"] = ConnectionSwitch.Ask } };

        await _seen.AcceptedAsync(SeenConnectionTools.Kept(Old, Before.RunsAsDigest()), FileHas(asked));

        (await CallAsync(Before, New, Before)).ShouldBeNull();
    }

    private static ConnectionTool Described(string how) => FakeConnectionServers.Tool("notes", "find", how) with { Definition = how, DescriptionDigest = how, SchemaDigest = how };

    private static Func<CancellationToken, Task<ConnectionsRead>> FileHas(params ConnectionDefinition[] connections) => _ => Task.FromResult(new ConnectionsRead(connections, []));

    private Task<ConnectionToolChange?> CallAsync(ConnectionDefinition connection, ConnectionTool tool, params ConnectionDefinition[] file) => _seen.ChangeAsync(connection, tool, FileHas(file), Token);

    [Fact]
    public async Task A_call_to_the_old_command_does_not_take_the_place_of_what_the_page_put_down()
    {
        (await _seen.ReplaceAsync(After, () => Task.FromResult(ConnectionChange.Done), Token)).IsDone.ShouldBeTrue();

        (await CallAsync(Before, Old, After)).ShouldNotBeNull().IsNew.ShouldBeTrue();

        (await CallAsync(After, New, After)).ShouldNotBeNull().IsNew.ShouldBeTrue();
    }

    [Fact]
    public async Task What_the_old_commands_server_offered_is_not_seen_for_the_new_one()
    {
        await _seen.OfferedAsync([Before], [new OfferedConnectionTool(Old, ConnectionSwitch.Allow)], FileHas(After), Token);

        (await CallAsync(After, New, After)).ShouldBeNull();
    }

    /// <summary>It is not on Allow any more, or not there: a first look now would be there still when the user sets it to Allow again.</summary>
    [Fact]
    public async Task A_tool_taken_off_allow_since_is_not_seen()
    {
        ConnectionDefinition asked = Before with { Tools = new Dictionary<string, ConnectionSwitch> { ["find"] = ConnectionSwitch.Ask } };
        (await CallAsync(Before, Old, asked)).ShouldNotBeNull().IsNew.ShouldBeTrue();
        (await CallAsync(Before, Old)).ShouldNotBeNull().IsNew.ShouldBeTrue();
        await _seen.OfferedAsync([Before], [new OfferedConnectionTool(Old, ConnectionSwitch.Allow)], FileHas(asked), Token);

        (await CallAsync(Before, New, Before)).ShouldBeNull();
        (await CallAsync(Before, New, Before)).ShouldBeNull();
    }
}
