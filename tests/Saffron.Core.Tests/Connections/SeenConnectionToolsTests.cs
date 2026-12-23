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
    private SeenConnectionTools _seen = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Path.Combine(_folder, "saffron.db") }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        (await _database.OpenAsync(Token)).ShouldBe(Saffron.Core.Storage.StoreOpenOutcome.Ready);
        _seen = new SeenConnectionTools(_database, TimeProvider.System);
    }

    public async ValueTask DisposeAsync()
    {
        await _database.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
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
