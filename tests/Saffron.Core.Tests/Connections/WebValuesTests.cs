using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0042, AC-5 and AC-15: a web server's key belongs to where it was entered for, whatever the file or the page says later.</summary>
public sealed class WebValuesTests : IAsyncLifetime
{
    private const string Canary = "made-up-value-91d0";
    private const string Key = "authorization";

    private static readonly ConnectionDefinition Docs = At("https://example.com/mcp");

    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-web-values-").FullName;
    private readonly InMemorySecretStore _keychain = new();
    private SqliteThreadStore _database = null!;
    private InterceptingStore _store = null!;
    private ConnectionValues _values = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = Path.Combine(_folder, "saffron.db") }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        await _database.OpenAsync(Token);
        _store = new InterceptingStore(_database);
        await LoadAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _database.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task LoadAsync()
    {
        _values = new ConnectionValues(_keychain, _store, TimeProvider.System);
        await _values.LoadAsync(Token);
    }

    private static ConnectionDefinition At(string address, string? project = null)
    {
        WebAddress.TryRead(address, out WebAddress? read, out _).ShouldBeTrue();
        return ConnectionDefinition.OfWeb("docs", new ConnectionWeb(read!, ["Authorization"]), new Dictionary<string, ConnectionSwitch>(), []) with { ProjectId = project };
    }

    private static ConnectionDefinition Command(string? project = null) => new("docs", "server", [], new Dictionary<string, ConnectionSwitch>(), [], [Key]) { ProjectId = project };

    private Task<SecretStoreProblem> SaveAsync(ConnectionDefinition connection, string value = Canary) => _values.SaveAsync(connection, Key, new SecretText(value), null, Token);

    private async Task<string?> GivenAsync(ConnectionDefinition connection) =>
        (await _values.ReadAsync(connection, SecretPrompt.Never, Token)) is { Problem: null } read ? read.Values[Key].Reveal() : null;

    private async Task<ConnectionValueState> StateAsync(ConnectionDefinition connection) => (await _values.StateAsync(connection, Key, SecretPrompt.Never, Token)).State;

    [Fact]
    public async Task A_key_is_given_to_the_address_it_was_entered_for_also_after_a_restart()
    {
        (await SaveAsync(Docs)).ShouldBe(SecretStoreProblem.None);
        await LoadAsync();

        (await GivenAsync(Docs)).ShouldBe(Canary);
        (await StateAsync(Docs)).ShouldBe(ConnectionValueState.Kept);
        _values.OtherAddressOf(Docs, Key).ShouldBeNull();
    }

    /// <summary>The user's word is asked for another path, with both addresses to show; for another place there is no such word.</summary>
    [Theory]
    [InlineData("https://example.com/v2", true)]
    [InlineData("https://example.com/mcp?a=1", true)]
    [InlineData("https://example.org/mcp", false)]
    [InlineData("https://docs.example.com/mcp", false)]
    [InlineData("https://example.com:8443/mcp", false)]
    public async Task Another_address_does_not_get_it_until_the_user_says_so_and_another_place_never_does(string address, bool canFollow)
    {
        await SaveAsync(Docs);
        ConnectionDefinition now = At(address);

        (await GivenAsync(now)).ShouldBeNull();
        (await StateAsync(now)).ShouldBe(canFollow ? ConnectionValueState.ForAnotherCommand : ConnectionValueState.ForAnotherPlace);
        _values.OtherAddressOf(now, Key).ShouldBe("https://example.com/mcp");
        await _values.UseKeptAsync(now, Token);
        await LoadAsync();

        (await GivenAsync(now)).ShouldBe(canFollow ? Canary : null);
        (await GivenAsync(Docs)).ShouldBe(canFollow ? null : Canary);
    }

    [Fact]
    public async Task In_a_projects_file_no_key_is_used_after_any_change_of_the_address()
    {
        await SaveAsync(At("https://example.com/mcp", "p1"));
        ConnectionDefinition now = At("https://example.com/v2", "p1");

        (await StateAsync(now)).ShouldBe(ConnectionValueState.ForAnotherPlace);
        await _values.UseKeptAsync(now, Token);

        (await GivenAsync(now)).ShouldBeNull();
        (await GivenAsync(At("https://example.com/mcp"))).ShouldBeNull();
        (await GivenAsync(At("https://example.com/mcp", "p1"))).ShouldBe(Canary);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_value_of_one_kind_is_never_the_others(bool wasWeb)
    {
        (ConnectionDefinition was, ConnectionDefinition now) = wasWeb ? (Docs, Command()) : (Command(), Docs);
        await SaveAsync(was);

        (await StateAsync(now)).ShouldBe(ConnectionValueState.ForAnotherPlace);
        await _values.UseKeptAsync(now, Token);
        await _values.FollowAsync(was, now, Token);

        (await GivenAsync(now)).ShouldBeNull();
        (await GivenAsync(was)).ShouldBe(Canary);
    }

    [Fact]
    public async Task A_key_follows_another_list_of_headers_and_no_other_address()
    {
        await SaveAsync(Docs);
        await _values.FollowAsync(Docs, At("https://example.com/v2"), Token);
        (await GivenAsync(At("https://example.com/v2"))).ShouldBeNull();
        ConnectionDefinition listing = Docs.Listing(["Authorization", "X-Other"]);

        await _values.FollowAsync(Docs, listing, Token);

        (await StateAsync(listing)).ShouldBe(ConnectionValueState.Kept);
    }

    /// <summary>The keychain has the old key or the new one and nobody can say which: whatever stops Saffron there, neither place is sent it, nor offered it.</summary>
    [Theory]
    [InlineData("https://example.org/mcp", true)]
    [InlineData("https://example.org/mcp", false)]
    [InlineData("https://example.com/v2", true)]
    [InlineData("https://example.com/v2", false)]
    public async Task A_new_key_that_was_cut_short_is_given_to_neither_place(string address, bool inKeychain)
    {
        await SaveAsync(Docs, "old");
        ConnectionDefinition now = At(address);
        int writes = 0;
        _store.FailWrite = _ => ++writes > 1;
        _keychain.AnswerSet = inKeychain ? null : _ => throw new OperationCanceledException();
        await Should.ThrowAsync<Exception>(() => SaveAsync(now));
        _store.FailWrite = null;
        _keychain.AnswerSet = null;
        await LoadAsync();
        await _values.UseKeptAsync(now, Token);
        await _values.UseKeptAsync(Docs, Token);

        (await GivenAsync(Docs)).ShouldBeNull();
        (await GivenAsync(now)).ShouldBeNull();
        (await StateAsync(now)).ShouldBe(ConnectionValueState.ForAnotherPlace);
        _values.OtherAddressOf(now, Key).ShouldBeNull();
        (await SaveAsync(now)).ShouldBe(SecretStoreProblem.None);
        (await GivenAsync(now)).ShouldBe(Canary);
    }

    /// <summary>A keychain that says no has kept nothing: the older key is still there, and still for its own address.</summary>
    [Theory]
    [InlineData("https://example.org/mcp")]
    [InlineData("https://example.com/v2")]
    public async Task A_new_key_the_keychain_does_not_take_leaves_the_older_one_as_it_was(string address)
    {
        await SaveAsync(Docs, "old");
        _keychain.AnswerSet = _ => (SecretStoreProblem.Locked, false);

        (await SaveAsync(At(address))).ShouldBe(SecretStoreProblem.Locked);

        await LoadAsync();
        (await GivenAsync(Docs)).ShouldBe("old");
        (await GivenAsync(At(address))).ShouldBeNull();
    }

    /// <summary>AC-5: another program can change what the keychain has.</summary>
    [Theory]
    [InlineData("one\r\nX: two")]
    [InlineData("é")]
    [InlineData("")]
    public async Task What_can_not_be_in_a_header_is_not_given(string value)
    {
        await SaveAsync(Docs);
        _keychain.Put(ConnectionValues.KeyOf(Docs.Ref, Key), value);

        (await GivenAsync(Docs)).ShouldBeNull();
    }
}
