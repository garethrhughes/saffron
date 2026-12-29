using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Feature 0034, AC-8: the marker files' fingerprint <c>command-finder</c> last ran under, kept with the project's commands'
/// state, and a thread's copy of its project's commands taken again once the agent named some.
/// </summary>
public sealed class CommandFinderMigrationTests : IAsyncDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_fourteenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[13].Name.ShouldBe("0014_command_finder");
        MigrationScripts.ShippedSha256[14].ShouldBe(MigrationScripts.Embedded[13].Sha256);
    }

    [Fact]
    public async Task A_database_from_before_keeps_each_projects_state_with_no_mark()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(13)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            await WriteAsync(old, new InsertProject(Project("p1")));
        }

        // By hand: a detection writes today's columns, which a database of the older scripts does not have (feature 0051).
        _fixture.Execute($"INSERT INTO project_commands_state (project_id, fingerprint, detected_at, accepted_agent_sha256) VALUES ('p1', 'fp-1', {At.ToUnixTimeMilliseconds()}, 'h')");

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        ProjectCommandsState state = (await store.ReadProjectCommandsAsync("p1", Token)).State;
        (state, state.FinderFingerprint).ShouldBe((new ProjectCommandsState("fp-1", At, null, "h"), (string?)null));
    }

    [Fact]
    public async Task The_mark_is_read_back_and_the_rest_of_the_state_is_kept()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [], "fp-1", At), new AcceptProjectCommandsFile("p1", "file"), new AcceptAgentProjectCommands("p1", "agent"));

        await WriteAsync(store, new RecordCommandFinderRan("p1", "fp-1"));
        ProjectCommandsState state = (await store.ReadProjectCommandsAsync("p1", Token)).State;

        (state with { FinderFingerprint = null }, state.FinderFingerprint).ShouldBe((new ProjectCommandsState("fp-1", At, "file", "agent"), "fp-1"));
    }

    [Fact]
    public async Task A_mark_with_nothing_detected_is_kept_with_no_fingerprint()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();

        await WriteAsync(store, new RecordCommandFinderRan("p1", string.Empty));
        ProjectCommandsState state = (await store.ReadProjectCommandsAsync("p1", Token)).State;

        (state.Fingerprint, state.FinderFingerprint).ShouldBe(((string?)null, string.Empty));
    }

    [Fact]
    public async Task Detecting_again_keeps_the_mark()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(store, new RecordCommandFinderRan("p1", "fp-1"));

        await WriteAsync(store, new ReplaceDetectedProjectCommands("p1", [], "fp-2", At));
        ProjectCommandsState state = (await store.ReadProjectCommandsAsync("p1", Token)).State;

        (state.Fingerprint, state.FinderFingerprint).ShouldBe(("fp-2", "fp-1"));
    }

    [Fact]
    public async Task No_mark_is_stored_for_a_project_that_is_not_there()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();

        await WriteAsync(store, new RecordCommandFinderRan("gone", "fp"));

        _fixture.Count("project_commands_state", "project_id = 'gone'").ShouldBe(0);
    }

    [Fact]
    public async Task A_threads_copy_taken_again_is_exactly_the_new_set()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        await WriteAsync(
            store, new InsertThread(_fixture.Thread("t1")),
            new InsertThreadProjectCommands("t1", [new("build", "dotnet build", ProjectCommandSource.Detected, true), new("lint", "old", ProjectCommandSource.Agent, false)]));
        ProjectCommand[] taken =
        [
            new("build", "dotnet build", ProjectCommandSource.Detected, true), new("test", "make test", ProjectCommandSource.Agent, false),
            new("check", "make test", ProjectCommandSource.Agent, false),
        ];

        await WriteAsync(store, new ReplaceThreadProjectCommands("t1", taken));

        (await store.ReadThreadProjectCommandsAsync("t1", Token)).ShouldBe(taken);
    }

    [Fact]
    public async Task A_threads_copy_taken_again_leaves_another_threads_alone()
    {
        SqliteThreadStore store = await OpenWithProjectAsync();
        ProjectCommand[] other = [new("test", "npm test", ProjectCommandSource.Detected, true)];
        await WriteAsync(
            store, new InsertThread(_fixture.Thread("t1")), new InsertThreadProjectCommands("t1", []),
            new InsertThread(_fixture.Thread("t2")), new InsertThreadProjectCommands("t2", other));

        await WriteAsync(store, new ReplaceThreadProjectCommands("t1", [new("test", "make test", ProjectCommandSource.Agent, false)]));

        (await store.ReadThreadProjectCommandsAsync("t2", Token)).ShouldBe(other);
    }

    private async Task<SqliteThreadStore> OpenWithProjectAsync()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertProject(Project("p1")));
        return store;
    }

    private static async Task WriteAsync(SqliteThreadStore store, params WriteOp[] ops) => await store.WriteAsync(new WriteCommand(ops, Flush: true), Token);

    private static ProjectRecord Project(string id) => new(id, "/home/someone/" + id, id, 1, (ulong)id.GetHashCode(StringComparison.Ordinal) & 0xffff, 0, At);
}
