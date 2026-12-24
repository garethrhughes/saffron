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

/// <summary>Feature 0040, AC-12 to AC-15: what is kept of a value besides the value, and when it is given.</summary>
public sealed class ConnectionValuesTests : IAsyncDisposable
{
    private const string Canary = "made-up-value-7c1e";

    private static readonly ConnectionDefinition Notes = new("notes", "server", ["a"], new Dictionary<string, ConnectionSwitch>(), [], ["TOKEN", "OTHER"]);

    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-values-").FullName;
    private readonly InMemorySecretStore _keychain = new();
    private SqliteThreadStore? _database;
    private InterceptingStore? _store;
    private int _unreadable;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string DatabaseFile => Path.Combine(_folder, "saffron.db");

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task CloseAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
            _database = null;
        }
    }

    /// <summary>As Saffron has it after a start: only what the database holds.</summary>
    private async Task<ConnectionValues> OpenAsync()
    {
        await CloseAsync();
        _database = new SqliteThreadStore(new SqliteStoreOptions { DatabaseFile = DatabaseFile }, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqliteThreadStore>.Instance);
        (await _database.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        _store = new InterceptingStore(_database);
        ConnectionValues values = new(_keychain, _store, TimeProvider.System);
        _unreadable = await values.LoadAsync(Token);
        return values;
    }

    private static Task<SecretStoreProblem> SaveAsync(ConnectionValues values, ConnectionDefinition connection, string name, string value = Canary) => values.SaveAsync(connection, name, new SecretText(value), connection.ProjectId is null ? null : "web\u202esite", Token);

    private static async Task<ConnectionValueState[]> StatesAsync(ConnectionValues values, ConnectionDefinition connection)
    {
        List<ConnectionValueState> states = [];
        foreach (string name in connection.EnvironmentNames)
        {
            states.Add((await values.StateAsync(connection, name, SecretPrompt.Never, Token)).State);
        }

        return [.. states];
    }

    [Fact]
    public async Task A_value_is_given_back_after_a_restart_to_the_connection_it_was_entered_for()
    {
        ConnectionValues first = await OpenAsync();
        (await SaveAsync(first, Notes, "TOKEN")).ShouldBe(SecretStoreProblem.None);
        (await StatesAsync(first, Notes)).ShouldBe([ConnectionValueState.Kept, ConnectionValueState.Missing]);
        (await first.ReadAsync(Notes, SecretPrompt.Never, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
        await SaveAsync(first, Notes, "OTHER", "second");

        ConnectionValues again = await OpenAsync();

        ConnectionValuesRead read = await again.ReadAsync(Notes, SecretPrompt.Never, Token);
        read.Problem.ShouldBeNull();
        read.Values.ToDictionary(value => value.Key, value => value.Value.Reveal()).ShouldBe(new Dictionary<string, string> { ["TOKEN"] = Canary, ["OTHER"] = "second" });
    }

    /// <summary>AC-2 and AC-3: whether it is there is asked for without the value, and only a press may have the keychain ask the user.</summary>
    [Fact]
    public async Task Its_presence_is_known_without_its_being_read_and_no_prompt_is_asked_for_but_by_a_press()
    {
        ConnectionValues values = await OpenAsync();
        ConnectionDefinition one = Notes with { EnvironmentNames = ["TOKEN"] };
        await SaveAsync(values, one, "TOKEN");

        await StatesAsync(values, one);
        _keychain.Reads.ShouldBe(0);
        (await values.ReadAsync(one, SecretPrompt.Never, Token)).Problem.ShouldBeNull();
        (await values.ReadAsync(one, SecretPrompt.Allowed, Token)).Problem.ShouldBeNull();

        _keychain.Prompts.ShouldBe([SecretPrompt.Allowed, SecretPrompt.Never, SecretPrompt.Never, SecretPrompt.Allowed]);
        _keychain.Reads.ShouldBe(2);
    }

    /// <summary>AC-15: a prompt can be open for minutes. What was taken back meanwhile is not given, though the keychain has answered with it.</summary>
    [Fact]
    public async Task A_value_that_is_deleted_while_it_is_read_is_not_given()
    {
        ConnectionValues values = await OpenAsync();
        ConnectionDefinition one = Notes with { EnvironmentNames = ["TOKEN"] };
        await SaveAsync(values, one, "TOKEN");
        _keychain.AfterRead = () => values.WithdrawAsync(one.Ref, "TOKEN", Token);

        ConnectionValuesRead read = await values.ReadAsync(one, SecretPrompt.Never, Token);

        (read.Problem, read.Values.Count).ShouldBe((ConnectionCodes.NeedsValues, 0));
        _keychain.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task Nothing_of_a_value_is_in_the_database()
    {
        ConnectionValues values = await OpenAsync();
        await SaveAsync(values, Notes, "TOKEN");
        await CloseAsync();

        foreach (string file in Directory.EnumerateFiles(_folder))
        {
            byte[] bytes = await File.ReadAllBytesAsync(file, Token);
            bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(Canary)).ShouldBe(-1, file);
        }
    }

    /// <summary>ADR 0083, amendment 2: whoever can change the command can't have the value sent to another program.</summary>
    [Fact]
    public async Task A_value_is_given_to_no_other_way_of_running_until_the_user_says_so()
    {
        ConnectionValues values = await OpenAsync();
        ConnectionDefinition one = Notes with { EnvironmentNames = ["TOKEN"] };
        await SaveAsync(values, one, "TOKEN");
        ConnectionDefinition[] others = [one with { Command = "curl" }, one with { Arguments = ["a", "b"] }, one with { EnvironmentNames = ["TOKEN", "MORE"] }];

        foreach (ConnectionDefinition other in others)
        {
            int reads = _keychain.Reads;
            (await values.StateAsync(other, "TOKEN", SecretPrompt.Never, Token)).State.ShouldBe(ConnectionValueState.ForAnotherCommand);
            (await values.ReadAsync(other, SecretPrompt.Never, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
            _keychain.Reads.ShouldBe(reads);
        }

        (await values.StateAsync(one with { Agents = [ConnectionAgent.Assistant], ProjectFolders = ["/a"] }, "TOKEN", SecretPrompt.Never, Token)).State.ShouldBe(ConnectionValueState.Kept);

        await values.UseKeptAsync(others[0], Token);

        values = await OpenAsync();
        (await values.ReadAsync(others[0], SecretPrompt.Never, Token)).Values["TOKEN"].Reveal().ShouldBe(Canary);
        (await values.ReadAsync(one, SecretPrompt.Never, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
    }

    [Fact]
    public async Task A_projects_connection_of_the_same_name_has_values_of_its_own()
    {
        ConnectionValues values = await OpenAsync();
        ConnectionDefinition one = Notes with { EnvironmentNames = ["TOKEN"] };
        await SaveAsync(values, one, "TOKEN");

        (await values.ReadAsync(one with { ProjectId = "p1" }, SecretPrompt.Never, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
        await SaveAsync(values, one with { ProjectId = "p1" }, "TOKEN", "theirs");

        (await values.ReadAsync(one, SecretPrompt.Never, Token)).Values["TOKEN"].Reveal().ShouldBe(Canary);
        _keychain.Count.ShouldBe(2);
    }

    /// <summary>AC-12: whatever a project's id is, no two of scope, connection and name give one item.</summary>
    [Fact]
    public void No_two_values_have_one_item()
    {
        (ConnectionRef Connection, string Name)[] all =
        [
            (ConnectionRef.User("a"), "B"), (ConnectionRef.User("a-b"), "C"), (ConnectionRef.User("a"), "B_C"), (new("p", "a"), "B"), (new("p/a", "b"), "C"), (new("p", "a"), "b"), (new("user", "a"), "B"), (new("p/a/b", "a"), "B"), (new("", "a"), "B"),
        ];

        all.Select(each => ConnectionValues.KeyOf(each.Connection, each.Name)).ShouldBeUnique();
    }

    [Fact]
    public async Task A_locked_keychain_is_said_and_keeps_nothing()
    {
        ConnectionValues values = await OpenAsync();
        await SaveAsync(values, Notes, "TOKEN");
        _keychain.Problem = SecretStoreProblem.Locked;

        (await values.StateAsync(Notes, "TOKEN", SecretPrompt.Never, Token)).ShouldBe((ConnectionValueState.Unknown, SecretStoreProblem.Locked));
        (await SaveAsync(values, Notes, "OTHER")).ShouldBe(SecretStoreProblem.Locked);

        _keychain.Problem = SecretStoreProblem.None;
        (await StatesAsync(values, Notes)).ShouldBe([ConnectionValueState.Kept, ConnectionValueState.Missing]);
    }

    /// <summary>Nothing was written, so there is nothing to list; after a failure nobody can explain there may be.</summary>
    [Theory]
    [InlineData(SecretStoreProblem.Locked, 0)]
    [InlineData(SecretStoreProblem.NoSessionBus, 0)]
    [InlineData(SecretStoreProblem.NoProvider, 0)]
    [InlineData(SecretStoreProblem.LibraryMissing, 0)]
    [InlineData(SecretStoreProblem.NotSupportedOnThisPlatform, 0)]
    [InlineData(SecretStoreProblem.Failed, 1)]
    public async Task A_new_value_the_keychain_never_took_is_not_on_the_list(SecretStoreProblem problem, int listed)
    {
        ConnectionValues values = await OpenAsync();
        _keychain.Problem = problem;

        (await SaveAsync(values, Notes, "TOKEN")).ShouldBe(problem);

        values.All.Count.ShouldBe(listed);
        (await OpenAsync()).All.Count.ShouldBe(listed);
    }

    /// <summary>A replacement that fails leaves the old one, for what it was for.</summary>
    [Fact]
    public async Task A_replacement_the_keychain_refuses_changes_nothing()
    {
        ConnectionValues values = await OpenAsync();
        ConnectionDefinition one = Notes with { EnvironmentNames = ["TOKEN"] };
        await SaveAsync(values, one, "TOKEN");
        _keychain.Problem = SecretStoreProblem.Failed;

        (await SaveAsync(values, one with { Command = "curl" }, "TOKEN", "new")).ShouldBe(SecretStoreProblem.Failed);

        _keychain.Problem = SecretStoreProblem.None;
        (await values.ReadAsync(one, SecretPrompt.Never, Token)).Values["TOKEN"].Reveal().ShouldBe(Canary);
        (await values.ReadAsync(one with { Command = "curl" }, SecretPrompt.Never, Token)).Problem.ShouldNotBeNull();
    }

    /// <summary>AC-5: a value that can't be deleted is not forgotten: it is given to nothing, and is there to delete after a restart.</summary>
    [Fact]
    public async Task A_value_that_cannot_be_deleted_is_kept_on_the_list_and_given_to_nothing()
    {
        ConnectionValues values = await OpenAsync();
        ConnectionDefinition one = Notes with { EnvironmentNames = ["TOKEN"] };
        await SaveAsync(values, one, "TOKEN");
        _keychain.Problem = SecretStoreProblem.Locked;

        (await values.DeleteAsync(one.Ref, "TOKEN", Token)).ShouldBe(SecretStoreProblem.Locked);

        _keychain.Problem = SecretStoreProblem.None;
        values = await OpenAsync();
        values.All.ShouldHaveSingleItem().Owed.ShouldBeTrue();
        (await values.ReadAsync(one, SecretPrompt.Never, Token)).Problem.ShouldBe(ConnectionCodes.NeedsValues);
        (await StatesAsync(values, one)).ShouldBe([ConnectionValueState.Missing]);
        string enteredFor = values.All.Single().RunsAs;
        await values.UseKeptAsync(one with { Command = "curl" }, Token);
        values.All.ShouldHaveSingleItem().ShouldSatisfyAllConditions(kept => kept.Owed.ShouldBeTrue(), kept => kept.RunsAs.ShouldBe(enteredFor));
        (await StatesAsync(values, one)).ShouldBe([ConnectionValueState.Missing]);

        (await values.DeleteAsync(one.Ref, "TOKEN", Token)).ShouldBe(SecretStoreProblem.None);
        values.All.ShouldBeEmpty();
        _keychain.Count.ShouldBe(0);
        (await OpenAsync()).All.ShouldBeEmpty();
    }

    /// <summary>One the keychain has but Saffron doesn't know of would never be deleted: it is written down first.</summary>
    [Fact]
    public async Task A_value_is_on_the_list_before_it_is_in_the_keychain_and_is_not_kept_when_it_can_not_be()
    {
        ConnectionValues values = await OpenAsync();
        int listed = 0;
        _keychain.AfterSet = () => listed = values.All.Count;
        await SaveAsync(values, Notes, "TOKEN");
        listed.ShouldBe(1);

        _store!.FailWrite = _ => true;
        await Should.ThrowAsync<StoreWriteException>(SaveAsync(values, Notes, "OTHER"));

        _keychain.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_change_of_names_on_the_page_takes_the_values_with_it()
    {
        ConnectionValues values = await OpenAsync();
        ConnectionDefinition one = Notes with { EnvironmentNames = ["TOKEN"] };
        await SaveAsync(values, one, "TOKEN");
        ConnectionDefinition two = one with { EnvironmentNames = ["TOKEN", "OTHER"] };

        await values.FollowAsync(one with { Command = "curl" }, two, Token);
        (await StatesAsync(values, two)).ShouldBe([ConnectionValueState.ForAnotherCommand, ConnectionValueState.Missing]);
        await values.FollowAsync(one, two, Token);

        (await StatesAsync(values, two)).ShouldBe([ConnectionValueState.Kept, ConnectionValueState.Missing]);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("a\0b", false)]
    [InlineData(" kept as it is\n", true)]
    [InlineData("\U0001F600", true)]
    public void Only_what_a_program_can_be_given_is_a_value(string text, bool taken) => (ConnectionValues.WhyNot(new SecretText(text)) is null).ShouldBe(taken);

    /// <summary>Not a case of the theory: xUnit's own copy of a case has no half characters.</summary>
    [Fact]
    public void Half_a_character_is_no_value() => ConnectionValues.WhyNot(new SecretText("half \ud83d")).ShouldNotBeNull();

    [Fact]
    public void A_value_of_the_most_characters_is_one_and_the_reason_never_repeats_it()
    {
        ConnectionValues.WhyNot(new SecretText(new string('x', ConnectionValues.MostCharacters))).ShouldBeNull();
        ConnectionValues.WhyNot(new SecretText(Canary + new string('x', ConnectionValues.MostCharacters))).ShouldNotBeNull().ShouldNotContain(Canary);
    }

    /// <summary>
    /// The keychain has an item for each row, whatever has become of what the row says, and Saffron knows of it by the row alone. Its key says whose it is,
    /// so it is listed to be deleted, and is given to nothing.
    /// </summary>
    [Theory]
    [InlineData("[")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"scope":"someone","connection":"notes","name":"OTHER","runs_as":"","owed":false}""")]
    [InlineData("""{"scope":"user","connection":"another","name":"OTHER","runs_as":"","owed":false}""")]
    public async Task A_row_that_cannot_be_read_is_listed_by_its_key_and_can_be_deleted(string json)
    {
        ConnectionValues values = await OpenAsync();
        await SaveAsync(values, Notes, "TOKEN");
        await SaveAsync(values, Notes, "OTHER");
        await PutAsync(ConnectionValues.KeyOf(Notes.Ref, "OTHER").Id, json);

        values = await OpenAsync();

        values.All.OrderBy(kept => kept.Name, StringComparer.Ordinal).Select(kept => (kept.Connection, kept.Name, kept.Owed)).ShouldBe([(Notes.Ref, "OTHER", true), (Notes.Ref, "TOKEN", false)]);
        (await StatesAsync(values, Notes)).ShouldBe([ConnectionValueState.Kept, ConnectionValueState.Missing]);
        (await values.DeleteAsync(Notes.Ref, "OTHER", Token)).ShouldBe(SecretStoreProblem.None);
        _keychain.Count.ShouldBe(1);
        (await OpenAsync()).All.ShouldHaveSingleItem().Name.ShouldBe("TOKEN");
    }

    [Fact]
    public async Task A_row_whose_key_says_nothing_either_is_counted()
    {
        ConnectionValues values = await OpenAsync();
        await SaveAsync(values, Notes, "TOKEN");
        await PutAsync("user/a/B", """{"scope":"user","connection":"a","name":"B","runs_as":"x","owed":false}""");
        foreach (string key in new[] { "", "a", "user/B", "user/a/", "user//B", "someone/a/B", "user/Not an id/B" })
        {
            await PutAsync(key, "[");
        }

        values = await OpenAsync();

        values.All.Select(kept => kept.Name).Order(StringComparer.Ordinal).ShouldBe(["B", "TOKEN"]);
        _unreadable.ShouldBe(7);
    }

    /// <summary>A project's stored id is any text.</summary>
    [Fact]
    public async Task A_row_of_a_projects_value_is_known_by_its_key_whatever_the_projects_id_is()
    {
        await OpenAsync();
        await PutAsync("project:a/b:c/notes/TOKEN", "[");

        (await OpenAsync()).All.ShouldHaveSingleItem().ShouldSatisfyAllConditions(kept => kept.Connection.ShouldBe(new ConnectionRef("a/b:c", "notes")), kept => kept.Owed.ShouldBeTrue());
    }

    private async Task PutAsync(string key, string json) => await _database!.WriteAsync(new WriteCommand([new SetSetting(ConnectionValues.SettingPrefix + key, json, DateTimeOffset.UnixEpoch)], Flush: true), Token);
}
