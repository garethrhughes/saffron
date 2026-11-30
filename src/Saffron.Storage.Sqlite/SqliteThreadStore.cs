using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Saffron.Core.Storage;
using Saffron.Core.Timing;
using Saffron.Storage.Sqlite.Migrations;

namespace Saffron.Storage.Sqlite;

/// <summary>
/// The store on a SQLite file (feature brief 0001, section 3). One task owns the only write connection and
/// drains a bounded queue, grouping what is waiting into one transaction; a flushed command commits at once.
/// Every read opens its own read-only connection and runs off the caller's thread.
/// </summary>
public sealed partial class SqliteThreadStore : IThreadStore
{
    private const int SqliteError = 1;

    private readonly SqliteStoreOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<SqliteThreadStore> _logger;
    private readonly Channel<Pending> _queue;
    private readonly CancellationTokenSource _stopping = new();
    private SqliteConnection? _writer;
    private Task? _writerLoop;
    private bool _disposed;

    public SqliteThreadStore(SqliteStoreOptions options, TimeProvider time, ILogger<SqliteThreadStore> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _time = time;
        _logger = logger;
        _queue = Channel.CreateBounded<Pending>(new BoundedChannelOptions(options.QueueCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    }

    public Action<StoreWriteFailure>? WriteFailed { get; set; }

    /// <summary>Raised on the writer's task after each commit with the number of commands in it. For the log and for tests of the batch window.</summary>
    public Action<int>? BatchCommitted { get; set; }

    public Task<StoreOpenOutcome> OpenAsync(CancellationToken cancellationToken) => Task.Run(Open, cancellationToken);

    public async ValueTask WriteAsync(WriteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (_writerLoop is null)
        {
            throw new InvalidOperationException("The store is not open.");
        }

        Pending pending = new(command, _time.GetTimestamp(), command.Flush ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null);
        await _queue.Writer.WriteAsync(pending, cancellationToken).ConfigureAwait(false);
        if (pending.Committed is not null)
        {
            await pending.Committed.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task FlushAsync(CancellationToken cancellationToken) => WriteAsync(new WriteCommand([], Flush: true), cancellationToken).AsTask();

    public Task<IReadOnlyList<ThreadRecord>> ReadThreadsAsync(CancellationToken cancellationToken) => Read<IReadOnlyList<ThreadRecord>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT id, project_id, title, state, state_reason, provider_id, model_alias, provider_session, created_at, updated_at FROM thread ORDER BY created_at, id";
            using SqliteDataReader reader = command.ExecuteReader();
            List<ThreadRecord> threads = [];
            while (reader.Read())
            {
                threads.Add(new ThreadRecord(
                    reader.GetString(0), NullableString(reader, 1), reader.GetString(2), ThreadStateNames.State(reader.GetString(3)),
                    ThreadStateNames.Reason(NullableString(reader, 4)), reader.GetString(5), reader.GetString(6), NullableString(reader, 7),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(8)), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(9))));
            }

            return threads;
        },
        cancellationToken);

    public Task<IReadOnlyList<StoredEvent>> ReadEventsAsync(string threadId, long beforeSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        return Read<IReadOnlyList<StoredEvent>>(
            connection =>
            {
                using SqliteCommand command = connection.CreateCommand();
                // One fixed statement: the kinds, when there are any, are one bound value, a JSON list.
                command.CommandText = "SELECT thread_id, seq, step_execution_id, kind, ts, payload_json FROM event WHERE thread_id = $thread AND seq < $before AND ($kinds IS NULL OR kind IN (SELECT value FROM json_each($kinds))) ORDER BY seq DESC LIMIT $count";
                command.Parameters.AddWithValue("$kinds", kinds.Count == 0 ? DBNull.Value : JsonList(kinds));
                command.Parameters.AddWithValue("$thread", threadId);
                command.Parameters.AddWithValue("$before", beforeSeq);
                command.Parameters.AddWithValue("$count", count);
                using SqliteDataReader reader = command.ExecuteReader();
                List<StoredEvent> events = [];
                while (reader.Read())
                {
                    events.Add(new StoredEvent(reader.GetString(0), reader.GetInt64(1), NullableString(reader, 2), reader.GetString(3), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)), reader.GetString(5)));
                }

                events.Reverse();
                return events;
            },
            cancellationToken);
    }

    public Task<IReadOnlyList<InFlightMessage>> ReadInFlightAsync(CancellationToken cancellationToken) => Read<IReadOnlyList<InFlightMessage>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT thread_id, seq, step_execution_id, run_id, started_at, checkpointed_at, text FROM message_in_flight ORDER BY thread_id, seq";
            using SqliteDataReader reader = command.ExecuteReader();
            List<InFlightMessage> messages = [];
            while (reader.Read())
            {
                messages.Add(new InFlightMessage(
                    reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)), reader.GetString(6)));
            }

            return messages;
        },
        cancellationToken);

    public Task<IReadOnlyDictionary<string, long>> ReadHighestSeqAsync(CancellationToken cancellationToken) => Read<IReadOnlyDictionary<string, long>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT thread_id, max(seq) FROM (SELECT thread_id, seq FROM event UNION ALL SELECT thread_id, seq FROM message_in_flight) GROUP BY thread_id";
            using SqliteDataReader reader = command.ExecuteReader();
            Dictionary<string, long> highest = [];
            while (reader.Read())
            {
                highest[reader.GetString(0)] = reader.GetInt64(1);
            }

            return highest;
        },
        cancellationToken);

    public Task<string?> ReadSettingAsync(string key, CancellationToken cancellationToken) =>
        Read(connection => Scalar(connection, "SELECT value_json FROM setting WHERE key = $key", key), cancellationToken);

    public Task<string?> ReadDraftAsync(string scope, CancellationToken cancellationToken) =>
        Read(connection => Scalar(connection, "SELECT text FROM draft WHERE scope = $key", scope), cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.Writer.TryComplete();
        if (_writerLoop is not null)
        {
            await _writerLoop.ConfigureAwait(false);
        }

        await _stopping.CancelAsync().ConfigureAwait(false);
        _stopping.Dispose();
        _writer?.Dispose();
    }

    private StoreOpenOutcome Open()
    {
        try
        {
            StoreOpenOutcome outcome = Migrator.Run(_options, _time, _logger);
            if (outcome != StoreOpenOutcome.Ready)
            {
                return outcome;
            }

            _writer = SqliteConnections.OpenWriter(_options.DatabaseFile);
            _writerLoop = Task.Run(DrainAsync);
            return StoreOpenOutcome.Ready;
        }
        catch (Exception failure) when (failure is SqliteException or IOException or UnauthorizedAccessException)
        {
            OpenFailed(_logger, failure.GetType().Name, (failure as SqliteException)?.SqliteErrorCode ?? 0);
            return StoreOpenOutcome.Unavailable;
        }
    }

    private async Task DrainAsync()
    {
        ChannelReader<Pending> reader = _queue.Reader;
        List<Pending> batch = [];
        Task<bool>? more = null;
        while (true)
        {
            more ??= reader.WaitToReadAsync().AsTask();
            if (!await more.ConfigureAwait(false))
            {
                return;
            }

            more = null;
            if (!reader.TryRead(out Pending? first))
            {
                continue;
            }

            batch.Clear();
            batch.Add(first);
            bool flush = first.Command.Flush;
            long due = first.EnqueuedAt + Deadline.Ticks(_time, _options.BatchWindow);
            while (!flush)
            {
                while (!flush && reader.TryRead(out Pending? next))
                {
                    batch.Add(next);
                    flush = next.Command.Flush;
                }

                if (flush || Deadline.HasPassed(_time, due))
                {
                    break;
                }

                more ??= reader.WaitToReadAsync().AsTask();
                using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
                Task window = Deadline.WaitAsync(_time, due, waiting.Token);
                Task finished = await Task.WhenAny(more, window).ConfigureAwait(false);
                await waiting.CancelAsync().ConfigureAwait(false);
                if (finished == more)
                {
                    if (!await more.ConfigureAwait(false))
                    {
                        // The queue was closed: commit what is here and stop on the next turn of the outer loop.
                        more = Task.FromResult(false);
                        break;
                    }

                    more = null;
                }
            }

            Commit(batch);
        }
    }

    private void Commit(List<Pending> batch)
    {
        long started = Stopwatch.GetTimestamp();
        HashSet<WriteOp> superseded = SupersededCheckpoints(batch);
        try
        {
            using (SqliteTransaction transaction = _writer!.BeginTransaction())
            {
                foreach (Pending pending in batch)
                {
                    Apply(pending.Command, transaction, superseded);
                }

                transaction.Commit();
            }

            ScrubAfterDelete(batch);
        }
        catch (SqliteException)
        {
            // Something in the batch cannot be written. Each command is tried by itself, so only the one that
            // fails is lost, and its caller or its thread's run is told.
            CommitOneByOne(batch, superseded);
            BatchCommitted?.Invoke(batch.Count);
            return;
        }

        foreach (Pending pending in batch)
        {
            pending.Committed?.TrySetResult();
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            BatchWritten(_logger, batch.Count, elapsed);
        }

        BatchCommitted?.Invoke(batch.Count);
    }

    private void CommitOneByOne(List<Pending> batch, HashSet<WriteOp> superseded)
    {
        foreach (Pending pending in batch)
        {
            try
            {
                using (SqliteTransaction transaction = _writer!.BeginTransaction())
                {
                    Apply(pending.Command, transaction, superseded);
                    transaction.Commit();
                }

                ScrubAfterDelete([pending]);
                pending.Committed?.TrySetResult();
            }
            catch (SqliteException failure)
            {
                WriteFailedWith(_logger, failure.SqliteErrorCode, failure.SqliteExtendedErrorCode);
                if (pending.Committed is null)
                {
                    WriteFailed?.Invoke(new StoreWriteFailure(pending.Command.ThreadId, failure.SqliteErrorCode));
                }
                else
                {
                    pending.Committed.TrySetException(new StoreWriteException(failure.SqliteErrorCode, failure));
                }
            }
        }
    }

    /// <summary>
    /// A deleted thread's rows are zeroed in the database file by secure_delete, but older copies of its pages
    /// are still in the write-ahead log. Checkpointing and truncating the log removes them, so a delete is
    /// complete when its write completes (section 3.5).
    /// </summary>
    private void ScrubAfterDelete(List<Pending> batch)
    {
        if (!batch.Exists(pending => pending.Command.Ops.Any(op => op is DeleteThread)))
        {
            return;
        }

        try
        {
            using SqliteCommand checkpoint = _writer!.CreateCommand();
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            using SqliteDataReader result = checkpoint.ExecuteReader();
            if (result.Read() && result.GetInt64(0) != 0)
            {
                WalNotTruncated(_logger);
            }
        }
        catch (SqliteException)
        {
            // The delete itself is committed; only the scrub of the log did not happen.
            WalNotTruncated(_logger);
        }
    }

    /// <summary>Only the newest checkpoint of a message in a batch is written (section 3.3).</summary>
    private static HashSet<WriteOp> SupersededCheckpoints(List<Pending> batch)
    {
        Dictionary<(string, long), CheckpointInFlight> newest = [];
        HashSet<WriteOp> superseded = new(ReferenceEqualityComparer.Instance);
        foreach (Pending pending in batch)
        {
            foreach (WriteOp op in pending.Command.Ops)
            {
                if (op is CheckpointInFlight checkpoint)
                {
                    if (newest.TryGetValue((checkpoint.ThreadId, checkpoint.Seq), out CheckpointInFlight? older))
                    {
                        superseded.Add(older);
                    }

                    newest[(checkpoint.ThreadId, checkpoint.Seq)] = checkpoint;
                }
            }
        }

        return superseded;
    }

    private void Apply(WriteCommand command, SqliteTransaction transaction, HashSet<WriteOp> superseded)
    {
        foreach (WriteOp op in command.Ops)
        {
            if (!superseded.Contains(op))
            {
                Apply(op, transaction);
            }
        }
    }

    private void Apply(WriteOp op, SqliteTransaction transaction)
    {
        switch (op)
        {
            case InsertThread insert:
                ThreadRecord thread = insert.Thread;
                Execute(
                    transaction,
                    "INSERT INTO thread (id, project_id, title, state, state_reason, provider_id, model_alias, provider_session, created_at, updated_at) VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j)",
                    thread.Id, thread.ProjectId, thread.Title, ThreadStateNames.Of(thread.State), ThreadStateNames.Of(thread.Reason), thread.ProviderId, thread.ModelAlias,
                    thread.ProviderSession, thread.CreatedAt.ToUnixTimeMilliseconds(), thread.UpdatedAt.ToUnixTimeMilliseconds());
                break;
            case UpdateThreadState update:
                Execute(
                    transaction, "UPDATE thread SET state = $a, state_reason = $b, updated_at = $c WHERE id = $d",
                    ThreadStateNames.Of(update.State), ThreadStateNames.Of(update.Reason), update.At.ToUnixTimeMilliseconds(), update.ThreadId);
                break;
            case SetThreadSession session:
                Execute(transaction, "UPDATE thread SET provider_session = $a, updated_at = $b WHERE id = $c", session.Session, session.At.ToUnixTimeMilliseconds(), session.ThreadId);
                break;
            case AppendEvent append:
                InsertEvent(transaction, append.Event);
                break;
            case OpenInFlight open:
                InFlightMessage message = open.Message;
                Execute(
                    transaction,
                    "INSERT INTO message_in_flight (thread_id, seq, step_execution_id, run_id, started_at, checkpointed_at, text) VALUES ($a, $b, $c, $d, $e, $f, $g)",
                    message.ThreadId, message.Seq, message.StepExecutionId, message.RunId, message.StartedAt.ToUnixTimeMilliseconds(), message.CheckpointedAt.ToUnixTimeMilliseconds(), message.Text);
                break;
            case CheckpointInFlight checkpoint:
                Execute(
                    transaction, "UPDATE message_in_flight SET text = $a, checkpointed_at = $b WHERE thread_id = $c AND seq = $d",
                    checkpoint.Text, checkpoint.At.ToUnixTimeMilliseconds(), checkpoint.ThreadId, checkpoint.Seq);
                break;
            case CloseInFlight close:
                InsertEvent(transaction, close.Message);
                Execute(transaction, "DELETE FROM message_in_flight WHERE thread_id = $a AND seq = $b", close.Message.ThreadId, close.Message.Seq);
                break;
            case DeleteThread delete:
                Execute(transaction, "DELETE FROM thread WHERE id = $a", delete.ThreadId);
                break;
            case SetSetting { ValueJson: null } setting:
                Execute(transaction, "DELETE FROM setting WHERE key = $a", setting.Key);
                break;
            case SetSetting setting:
                Execute(
                    transaction, "INSERT INTO setting (key, value_json, updated_at) VALUES ($a, $b, $c) ON CONFLICT (key) DO UPDATE SET value_json = excluded.value_json, updated_at = excluded.updated_at",
                    setting.Key, setting.ValueJson, setting.At.ToUnixTimeMilliseconds());
                break;
            case SetDraft { Text.Length: 0 } draft:
                Execute(transaction, "DELETE FROM draft WHERE scope = $a", draft.Scope);
                break;
            case SetDraft draft:
                Execute(
                    transaction, "INSERT INTO draft (scope, text, updated_at) VALUES ($a, $b, $c) ON CONFLICT (scope) DO UPDATE SET text = excluded.text, updated_at = excluded.updated_at",
                    draft.Scope, draft.Text, draft.At.ToUnixTimeMilliseconds());
                break;
            default:
                // A kind of write this store does not know is a fault in the build, not in the data: it is
                // reported the same way as a write the database refused.
                throw new SqliteException("Unknown write: " + op.GetType().Name, SqliteError);
        }
    }

    private void InsertEvent(SqliteTransaction transaction, StoredEvent stored) => Execute(
        transaction, "INSERT INTO event (thread_id, seq, step_execution_id, kind, ts, payload_json) VALUES ($a, $b, $c, $d, $e, $f)",
        stored.ThreadId, stored.Seq, stored.StepExecutionId, stored.Kind, stored.At.ToUnixTimeMilliseconds(), stored.PayloadJson);

    /// <summary>Runs one statement. Parameters are named $a, $b, ... in the order given; every value is bound, none is in the text.</summary>
    private void Execute(SqliteTransaction transaction, string sql, params object?[] values)
    {
        using SqliteCommand command = _writer!.CreateCommand();
        command.Transaction = transaction;
        // Every caller passes a statement written in this file; values reach it only as bound parameters.
        command.CommandText = sql; // nosemgrep: csharp-sqli
        for (int index = 0; index < values.Length; index++)
        {
            command.Parameters.AddWithValue("$" + (char)('a' + index), values[index] ?? DBNull.Value);
        }

        command.ExecuteNonQuery();
    }

    private Task<T> Read<T>(Func<SqliteConnection, T> read, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            using SqliteConnection connection = SqliteConnections.OpenReader(_options.DatabaseFile);
            return read(connection);
        },
        cancellationToken);

    private static string? Scalar(SqliteConnection connection, string sql, string key)
    {
        using SqliteCommand command = connection.CreateCommand();
        // Every caller passes a statement written in this file; values reach it only as bound parameters.
        command.CommandText = sql; // nosemgrep: csharp-sqli
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    private static string JsonList(IReadOnlyList<string> values)
    {
        using MemoryStream buffer = new();
        using (System.Text.Json.Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();
            foreach (string value in values)
            {
                writer.WriteStringValue(value);
            }

            writer.WriteEndArray();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string? NullableString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private sealed record Pending(WriteCommand Command, long EnqueuedAt, TaskCompletionSource? Committed);

    [LoggerMessage(EventId = 3010, Level = LogLevel.Debug, Message = "Batch of {Commands} commands committed in {ElapsedMilliseconds} ms")]
    private static partial void BatchWritten(ILogger logger, int commands, double elapsedMilliseconds);

    [LoggerMessage(EventId = 3011, Level = LogLevel.Error, Message = "A write failed with SQLite result {ResultCode} ({ExtendedResultCode})")]
    private static partial void WriteFailedWith(ILogger logger, int resultCode, int extendedResultCode);

    [LoggerMessage(EventId = 3013, Level = LogLevel.Warning, Message = "The write-ahead log could not be truncated after a delete: a reader held it. It is truncated at the next delete or clean close")]
    private static partial void WalNotTruncated(ILogger logger);

    [LoggerMessage(EventId = 3012, Level = LogLevel.Error, Message = "The database could not be opened: {Failure}, SQLite result {ResultCode}")]
    private static partial void OpenFailed(ILogger logger, string failure, int resultCode);
}
