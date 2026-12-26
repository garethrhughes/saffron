using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Saffron.Core.Storage;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// What a deletion left in the write-ahead log, when Saffron was killed before the log was truncated or a reader was in the way, goes when the store next
/// opens (feature brief 0001, section 3.5).
/// </summary>
public sealed class StoreOpenTruncationTests : IAsyncDisposable
{
    private const int WalNotTruncated = 3013;

    private readonly StoreFixture _killed = new();
    private readonly StoreFixture _next = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _next.DisposeAsync();
        await _killed.DisposeAsync();
    }

    [Fact]
    public async Task What_was_deleted_before_an_unclean_end_is_in_no_file_once_the_store_has_opened_again()
    {
        await LeaveADeletionInTheLogAsync();

        await _next.OpenAsync();

        FilesHoldingTheCanary().ShouldBeEmpty();
        _next.Count("thread").ShouldBe(1);
    }

    [Fact]
    public async Task A_reader_in_the_way_leaves_the_store_open_and_working_and_the_log_says_so()
    {
        await LeaveADeletionInTheLogAsync();
        await using SqliteConnection reader = new(new SqliteConnectionStringBuilder { DataSource = _next.DatabaseFile, Pooling = false }.ToString());
        await reader.OpenAsync(Token);
        await using SqliteTransaction reading = reader.BeginTransaction(deferred: true);
        await using SqliteCommand read = reader.CreateCommand();
        read.Transaction = reading;
        read.CommandText = "SELECT count(*) FROM thread";
        (await read.ExecuteScalarAsync(Token)).ShouldBe(1L);
        EventIds logged = new();
        SqliteThreadStore store = _next.Create(logger: logged);
        List<long> waits = [];
        logged.Logged = () => waits.Add(WaitForLocks(store));

        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        logged.Seen.ShouldBe([WalNotTruncated]);
        waits.ShouldBe([0], "the opening doesn't wait for the reader");
        WaitForLocks(store).ShouldBe(5000, "and a write waits for a lock again");
        await store.WriteAsync(new WriteCommand([new InsertThread(_next.Thread("t2"))], Flush: true), Token);
        _next.Count("thread").ShouldBe(2);
    }

    /// <summary>The files as a kill leaves them: copied while the store that wrote them is still open, so nothing was put away.</summary>
    private async Task LeaveADeletionInTheLogAsync()
    {
        SqliteThreadStore store = await _killed.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_killed.Thread("t1")), new SetSetting("k", "\"canary-words\"", _killed.Time.GetUtcNow())], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new SetSetting("k", ValueJson: null, _killed.Time.GetUtcNow())], Flush: true), Token);
        foreach (string suffix in (string[])["", "-wal"])
        {
            File.Copy(_killed.DatabaseFile + suffix, _next.DatabaseFile + suffix);
        }

        FilesHoldingTheCanary().ShouldBe(["saffron.db-wal"]);
    }

    /// <summary>How long the store's own writer waits for a lock now, in milliseconds. It is told by its connection alone, so that is asked.</summary>
    private static long WaitForLocks(SqliteThreadStore store)
    {
        SqliteConnection writer = (SqliteConnection)typeof(SqliteThreadStore).GetField("_writer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(store)!;
        using SqliteCommand ask = writer.CreateCommand();
        ask.CommandText = "PRAGMA busy_timeout;";
        return (long)ask.ExecuteScalar()!;
    }

    private string?[] FilesHoldingTheCanary() =>
        [.. Directory.EnumerateFiles(_next.Directory).Where(file => File.ReadAllBytes(file).AsSpan().IndexOf("canary-words"u8) >= 0).Select(Path.GetFileName)];

    private sealed class EventIds : ILogger<SqliteThreadStore>
    {
        public List<int> Seen { get; } = [];

        public Action Logged { get; set; } = () => { };

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Seen.Add(eventId.Id);
            Logged();
        }
    }
}
