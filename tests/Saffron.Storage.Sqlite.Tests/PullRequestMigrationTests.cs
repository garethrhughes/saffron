using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Feature 0036, AC-13: a thread's pull request, one row per thread, every column read back, replaced in place, and deleted with
/// the thread. No token, title or body has a column.
/// </summary>
public sealed class PullRequestMigrationTests : IAsyncDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PullRequestRecord Record(string thread) => new(
        thread, "github.com", "octo/repo", 12, "https://github.com/octo/repo/pull/12", new string('a', 40), new string('b', 40), At, Draft: true,
        AlreadyOpen: true, RemoveWhenMerged: true, ChecksUntil: At.AddMinutes(60), WatchUntil: At.AddDays(14), PullRequestStates.Removed);

    [Fact]
    public void The_script_is_the_fifteenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[14].Name.ShouldBe("0015_pull_requests");
        MigrationScripts.ShippedSha256[15].ShouldBe(MigrationScripts.Embedded[14].Sha256);
    }

    [Fact]
    public async Task Every_column_is_read_back()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new SetThreadPullRequest(Record("t1")));

        (await store.ReadPullRequestsAsync(Token)).ShouldBe([Record("t1")]);
    }

    [Fact]
    public async Task A_row_written_again_replaces_the_threads_one_and_an_unset_wait_reads_as_none()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new SetThreadPullRequest(Record("t1")));

        PullRequestRecord changed = Record("t1") with { ChecksUntil = null, RemoveWhenMerged = false, State = PullRequestStates.Removed, PushedCommit = new string('c', 40) };
        await WriteAsync(store, new SetThreadPullRequest(changed));

        (await store.ReadPullRequestsAsync(Token)).ShouldBe([changed]);
    }

    [Fact]
    public async Task The_row_goes_with_its_thread()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")), new InsertThread(_fixture.Thread("t2")), new SetThreadPullRequest(Record("t1")), new SetThreadPullRequest(Record("t2")));

        await WriteAsync(store, new DeleteThread("t1"));

        (await store.ReadPullRequestsAsync(Token)).Select(row => row.ThreadId).ShouldBe(["t2"]);
    }

    [Fact]
    public async Task A_state_outside_the_five_is_refused_by_the_table()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await WriteAsync(store, new InsertThread(_fixture.Thread("t1")));

        await Should.ThrowAsync<StoreWriteException>(() => WriteAsync(store, new SetThreadPullRequest(Record("t1") with { State = "pending" })));
    }

    [Fact]
    public void The_table_has_no_column_for_a_token_a_title_or_a_body()
    {
        string sql = MigrationScripts.Embedded[14].Sql;
        string table = sql[sql.IndexOf("CREATE TABLE", StringComparison.Ordinal)..];

        foreach (string column in (string[])["token", "title", "body"])
        {
            table.ShouldNotContain(column, Case.Insensitive);
        }
    }

    private static async Task WriteAsync(SqliteThreadStore store, params WriteOp[] ops) => await store.WriteAsync(new WriteCommand(ops, Flush: true), Token);
}
