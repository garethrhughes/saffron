using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Threads;
using Saffron.Core.Connections;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Projects;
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
    /// <summary>A <c>thread_definition</c> row holding a workflow thread's copy of the project's commands (feature 0016, section 6).</summary>
    private const string CommandsKind = "commands";
    private const string CommandsFileName = "commands.yml";


    /// <summary>A project command's source as <c>project_command</c> and <c>thread_project_command</c> keep it (feature 0034).</summary>
    private const string SourceDetected = "detected";
    private const string SourceAgent = "agent";
    private const string SourceRepository = "repository";
    private const string SourceUser = "user";

    /// <summary>A project's command rows and state are written only while its row is there: a write for a removed project does nothing (feature 0034).</summary>
    private const string ProjectIsThere = "EXISTS (SELECT 1 FROM project WHERE id = $a)";

    /// <summary>
    /// How long a close waits for the reads on their way. Each is a page of rows, over in milliseconds; one that has not ended by then
    /// is left behind, as a quit must not wait for it. Well inside the time the app gives a quit.
    /// </summary>
    public static readonly TimeSpan ReadsPatience = TimeSpan.FromSeconds(2);

    private const int SqliteError = 1;
    private const string ImportSourceFolder = "folder";
    private const string ImportSourceFile = "file";
    private const string ImportSourceGit = "git";
    private const string MatchPrefix = "prefix";
    private const string MatchExact = "exact";
    private const string KindWorktree = "worktree";
    private const string KindCheckout = "checkout";
    private const string EventColumns = "thread_id, seq, step_execution_id, kind, ts, payload_json, blob_ref, ref_seq";

    private readonly SqliteStoreOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<SqliteThreadStore> _logger;
    private readonly Channel<Pending> _queue;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _reads = new();

    /// <summary>Set once the store closes: completes when the last read on its way has ended.</summary>
    private TaskCompletionSource? _readsEnded;
    private int _reading;
    private SqliteConnection? _writer;
    private Task? _writerLoop;
    private bool _disposed;
    private volatile bool _writerFailed;

    /// <summary>The batch the writer is gathering or committing. Touched only by the writer's task.</summary>
    private readonly List<Pending> _inHand = [];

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

    /// <summary>Raised on a read's own thread once its connection is open, before it reads. For tests, which hold a read there.</summary>
    public Action? ReadOpened { get; set; }

    public Task<StoreOpenOutcome> OpenAsync(CancellationToken cancellationToken) => Task.Run(Open, cancellationToken);

    public async ValueTask WriteAsync(WriteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (_writerLoop is null)
        {
            throw new InvalidOperationException("The store is not open.");
        }

        if (_writerFailed)
        {
            throw new StoreWriteException("The store's writer has stopped; nothing more can be written.");
        }

        Pending pending = new(command, _time.GetTimestamp(), command.Flush ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null);
        try
        {
            await _queue.Writer.WriteAsync(pending, cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException) when (_writerFailed)
        {
            throw new StoreWriteException("The store's writer has stopped; nothing more can be written.");
        }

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
            command.CommandText = "SELECT id, project_id, title, state, state_reason, provider_id, model_alias, provider_session, created_at, updated_at, title_source FROM thread ORDER BY created_at, id";
            using SqliteDataReader reader = command.ExecuteReader();
            List<ThreadRecord> threads = [];
            while (reader.Read())
            {
                threads.Add(new ThreadRecord(
                    reader.GetString(0), NullableString(reader, 1), reader.GetString(2), ThreadStateNames.State(reader.GetString(3)),
                    ThreadStateNames.Reason(NullableString(reader, 4)), reader.GetString(5), reader.GetString(6), NullableString(reader, 7),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(8)), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(9)),
                    ThreadStateNames.TitleSource(reader.GetString(10))));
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
                command.CommandText = "SELECT " + EventColumns + " FROM event WHERE thread_id = $thread AND seq < $before AND ($kinds IS NULL OR kind IN (SELECT value FROM json_each($kinds))) ORDER BY seq DESC LIMIT $count"; // nosemgrep: csharp-sqli (EventColumns is a constant; every value is a bound parameter)
                command.Parameters.AddWithValue("$kinds", kinds.Count == 0 ? DBNull.Value : JsonList(kinds));
                command.Parameters.AddWithValue("$thread", threadId);
                command.Parameters.AddWithValue("$before", beforeSeq);
                command.Parameters.AddWithValue("$count", count);
                using SqliteDataReader reader = command.ExecuteReader();
                List<StoredEvent> events = ReadEvents(reader);
                events.Reverse();
                return events;
            },
            cancellationToken);
    }

    public Task<IReadOnlyList<StoredEvent>> ReadEventsAfterAsync(string threadId, long afterSeq, int count, IReadOnlyList<string> kinds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        return Read<IReadOnlyList<StoredEvent>>(
            connection =>
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT " + EventColumns + " FROM event WHERE thread_id = $thread AND seq > $after AND ($kinds IS NULL OR kind IN (SELECT value FROM json_each($kinds))) ORDER BY seq LIMIT $count"; // nosemgrep: csharp-sqli (EventColumns is a constant; every value is a bound parameter)
                command.Parameters.AddWithValue("$kinds", kinds.Count == 0 ? DBNull.Value : JsonList(kinds));
                command.Parameters.AddWithValue("$thread", threadId);
                command.Parameters.AddWithValue("$after", afterSeq);
                command.Parameters.AddWithValue("$count", count);
                using SqliteDataReader reader = command.ExecuteReader();
                return ReadEvents(reader);
            },
            cancellationToken);
    }

    public Task<IReadOnlyList<StoredEvent>> ReadByRefAsync(string threadId, long fromRefSeq, long toRefSeq, string kind, CancellationToken cancellationToken) => Read<IReadOnlyList<StoredEvent>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            // One fixed statement, served by the partial index event_by_ref (0002_tool_events.sql).
            command.CommandText = "SELECT " + EventColumns + " FROM event WHERE thread_id = $thread AND ref_seq IS NOT NULL AND ref_seq BETWEEN $from AND $to AND kind = $kind ORDER BY seq"; // nosemgrep: csharp-sqli (EventColumns is a constant; every value is a bound parameter)
            command.Parameters.AddWithValue("$thread", threadId);
            command.Parameters.AddWithValue("$from", fromRefSeq);
            command.Parameters.AddWithValue("$to", toRefSeq);
            command.Parameters.AddWithValue("$kind", kind);
            using SqliteDataReader reader = command.ExecuteReader();
            return ReadEvents(reader);
        },
        cancellationToken);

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

    public Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync(string keyPrefix, CancellationToken cancellationToken) => Read<IReadOnlyDictionary<string, string>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT key, value_json FROM setting WHERE substr(key, 1, length($prefix)) = $prefix ORDER BY key";
            command.Parameters.AddWithValue("$prefix", keyPrefix);
            using SqliteDataReader reader = command.ExecuteReader();
            Dictionary<string, string> settings = new(StringComparer.Ordinal);
            while (reader.Read())
            {
                settings[reader.GetString(0)] = reader.GetString(1);
            }

            return settings;
        },
        cancellationToken);

    public Task<string?> ReadDraftAsync(string scope, CancellationToken cancellationToken) =>
        Read(connection => Scalar(connection, "SELECT text FROM draft WHERE scope = $key", scope), cancellationToken);

    public Task<IReadOnlyList<PermissionRuleRecord>> ReadRulesAsync(string threadId, CancellationToken cancellationToken) => Read<IReadOnlyList<PermissionRuleRecord>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT id, tool, match_kind, words_json, exact_text, created_at, decision_seq, folder FROM permission_rule WHERE thread_id = $thread ORDER BY decision_seq, id";
            command.Parameters.AddWithValue("$thread", threadId);
            using SqliteDataReader reader = command.ExecuteReader();
            List<PermissionRuleRecord> rules = [];
            while (reader.Read())
            {
                CommandRule rule = reader.GetString(2) == MatchPrefix
                    ? CommandRule.Prefix(reader.GetString(0), reader.GetString(1), ReadWords(reader.GetString(3)))
                    : CommandRule.Exact(reader.GetString(0), reader.GetString(1), reader.GetString(4));
                rules.Add(new PermissionRuleRecord(threadId, rule with { Folder = reader.GetString(7) }, DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)), reader.GetInt64(6)));
            }

            return rules;
        },
        cancellationToken);

    public Task<IReadOnlyList<Saffron.Contracts.Threads.ThreadAllowance>> ReadAllowancesAsync(string threadId, CancellationToken cancellationToken) =>
        Read<IReadOnlyList<Saffron.Contracts.Threads.ThreadAllowance>>(
            connection =>
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT allowance FROM thread_allowance WHERE thread_id = $thread ORDER BY decision_seq, allowance";
                command.Parameters.AddWithValue("$thread", threadId);
                using SqliteDataReader reader = command.ExecuteReader();
                List<Saffron.Contracts.Threads.ThreadAllowance> held = [];
                while (reader.Read())
                {
                    if (PermissionRules.AllowanceNamed(reader.GetString(0)) is Saffron.Contracts.Threads.ThreadAllowance allowance)
                    {
                        held.Add(allowance);
                    }
                }

                return held;
            },
            cancellationToken);

    public Task<ThreadCheckerRecord?> ReadCheckerAsync(string threadId, CancellationToken cancellationToken) =>
        Read<ThreadCheckerRecord?>(
            connection =>
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT model_alias, model, untested FROM thread_checker WHERE thread_id = $thread";
                command.Parameters.AddWithValue("$thread", threadId);
                using SqliteDataReader reader = command.ExecuteReader();
                return reader.Read() ? new ThreadCheckerRecord(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt64(2) != 0) : null;
            },
            cancellationToken);

    public Task<IReadOnlyList<KeptConnectionDefinition>> ReadConnectionDefinitionsAsync(CancellationToken cancellationToken) =>
        ReadRows(
            "SELECT scope, connection, tool, runs_as, definition, description, schema FROM connection_definition ORDER BY scope, connection, tool", threadId: null,
            reader => new KeptConnectionDefinition(ConnectionToolOf(reader, 0), reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6)), cancellationToken);

    public Task<IReadOnlyList<(ConnectionToolKey Key, string Definition)>> ReadConnectionAllowancesAsync(string threadId, CancellationToken cancellationToken) =>
        ReadRows(
            "SELECT scope, connection, tool, definition FROM thread_connection_allowance WHERE thread_id = $thread ORDER BY decision_seq, scope, connection, tool", threadId,
            reader => (ConnectionToolOf(reader, 0), reader.GetString(3)), cancellationToken);

    public Task<IReadOnlyList<(long CallSeq, ConnectionToolKey Key)>> ReadConnectionCallsAsync(string threadId, CancellationToken cancellationToken) =>
        ReadRows(
            "SELECT call_seq, scope, connection, tool FROM thread_connection_call WHERE thread_id = $thread ORDER BY call_seq", threadId,
            reader => (reader.GetInt64(0), ConnectionToolOf(reader, 1)), cancellationToken);

    /// <summary>The scope, connection and tool that begin at column <paramref name="first"/>.</summary>
    private static ConnectionToolKey ConnectionToolOf(SqliteDataReader reader, int first) =>
        new(ConnectionScope.Read(reader.GetString(first), reader.GetString(first + 1)), reader.GetString(first + 2));

    /// <param name="sql">Fixed text; <c>$thread</c> in it is <paramref name="threadId"/>.</param>
    private Task<IReadOnlyList<T>> ReadRows<T>(string sql, string? threadId, Func<SqliteDataReader, T> row, CancellationToken cancellationToken) => Read<IReadOnlyList<T>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql; // nosemgrep: csharp.lang.security.sqli.csharp-sqli.csharp-sqli (fixed text of the three callers above; the only value is a parameter)
            if (threadId is not null)
            {
                command.Parameters.AddWithValue("$thread", threadId);
            }

            using SqliteDataReader reader = command.ExecuteReader();
            List<T> rows = [];
            while (reader.Read())
            {
                rows.Add(row(reader));
            }

            return rows;
        },
        cancellationToken);

    public Task<IReadOnlyList<LiveProcessRecord>> ReadLiveProcessesAsync(CancellationToken cancellationToken) => Read<IReadOnlyList<LiveProcessRecord>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT run_id, thread_id, pid, session_id, start_ticks, boot_id, recorded_at FROM live_process ORDER BY recorded_at, run_id";
            using SqliteDataReader reader = command.ExecuteReader();
            List<LiveProcessRecord> processes = [];
            while (reader.Read())
            {
                processes.Add(new LiveProcessRecord(
                    reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3), unchecked((ulong)reader.GetInt64(4)), reader.GetString(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6))));
            }

            return processes;
        },
        cancellationToken);

    public Task<IReadOnlyList<ProjectRecord>> ReadProjectsAsync(CancellationToken cancellationToken) => Read<IReadOnlyList<ProjectRecord>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT id, path, name, device, inode, position, added_at FROM project ORDER BY position, id";
            using SqliteDataReader reader = command.ExecuteReader();
            List<ProjectRecord> projects = [];
            while (reader.Read())
            {
                projects.Add(new ProjectRecord(
                    reader.GetString(0), reader.GetString(1), reader.GetString(2), unchecked((ulong)reader.GetInt64(3)), unchecked((ulong)reader.GetInt64(4)), reader.GetInt32(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6))));
            }

            return projects;
        },
        cancellationToken);

    public Task<WorkspaceRecord?> ReadWorkspaceAsync(string threadId, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT kind, working_directory, repository_root, git_dir, common_dir, branch, base_ref, base_commit, created_at FROM thread_workspace WHERE thread_id = $thread";
            command.Parameters.AddWithValue("$thread", threadId);
            using SqliteDataReader reader = command.ExecuteReader();
            return reader.Read()
                ? new WorkspaceRecord(
                    threadId, reader.GetString(0) == KindWorktree ? WorkspaceKind.Worktree : WorkspaceKind.Checkout, reader.GetString(1), NullableString(reader, 2),
                    NullableString(reader, 3), NullableString(reader, 4), NullableString(reader, 5), NullableString(reader, 6), NullableString(reader, 7),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(8)))
                : null;
        },
        cancellationToken);

    public Task<IReadOnlyList<PullRequestRecord>> ReadPullRequestsAsync(CancellationToken cancellationToken) => Read<IReadOnlyList<PullRequestRecord>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT thread_id, host, repository, number, url, head_commit, pushed_commit, opened_at, draft, already_open, remove_when_merged, checks_until, watch_until, state FROM thread_pull_request ORDER BY thread_id";
            using SqliteDataReader reader = command.ExecuteReader();
            List<PullRequestRecord> rows = [];
            while (reader.Read())
            {
                rows.Add(new PullRequestRecord(
                    reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7)), reader.GetInt64(8) == 1, reader.GetInt64(9) == 1, reader.GetInt64(10) == 1,
                    reader.IsDBNull(11) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(11)), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(12)),
                    reader.GetString(13)));
            }

            return rows;
        },
        cancellationToken);

    public Task<IReadOnlyList<ImportOriginRecord>> ReadImportOriginsAsync(string root, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            // A prefix match by substr, not LIKE: a path may hold % or _.
            command.CommandText = "SELECT target, kind, source, source_hash, written_hash, rewritten, imported_at, source_kind, source_commit, source_folder FROM definition_import WHERE substr(target, 1, length($root)) = $root ORDER BY target";
            command.Parameters.AddWithValue("$root", root);
            using SqliteDataReader reader = command.ExecuteReader();
            List<ImportOriginRecord> origins = [];
            while (reader.Read())
            {
                origins.Add(new ImportOriginRecord(
                    reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetInt64(5) == 1,
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                    reader.GetString(7) switch { ImportSourceFile => ImportSourceKind.File, ImportSourceGit => ImportSourceKind.Git, _ => ImportSourceKind.Folder },
                    reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9)));
            }

            return (IReadOnlyList<ImportOriginRecord>)origins;
        },
        cancellationToken);

    public Task<ThreadCopyRecord?> ReadThreadCopyAsync(string threadId, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand definitions = connection.CreateCommand();
            definitions.CommandText = "SELECT d.kind, d.name, d.root, d.hash, c.bytes FROM thread_definition d LEFT JOIN definition_content c ON c.hash = d.hash WHERE d.thread_id = $thread ORDER BY d.kind, d.position";
            definitions.Parameters.AddWithValue("$thread", threadId);
            (string Name, string Root, DefinitionFileCopy File, bool Missing)? agent = null;
            List<(string Name, string Root, string Hash)> skills = [];
            using (SqliteDataReader reader = definitions.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (reader.GetString(0) == CommandsKind)
                    {
                        continue;
                    }

                    if (reader.GetString(0) == "agent")
                    {
                        // Review 0001, 3a nit: a content row that is gone is a copy that cannot be read, not a cast that throws.
                        bool missing = reader.IsDBNull(4);
                        byte[] bytes = missing ? Array.Empty<byte>() : (byte[])reader.GetValue(4);
                        agent = (reader.GetString(1), reader.GetString(2), new DefinitionFileCopy(reader.GetString(1) + ".md", reader.GetString(3), bytes), missing);
                    }
                    else
                    {
                        skills.Add((reader.GetString(1), reader.GetString(2), reader.GetString(3)));
                    }
                }
            }

            if (agent is not { } found || IsWorkflowThread(connection, threadId))
            {
                return null;
            }

            (Dictionary<string, List<DefinitionFileCopy>> bySkill, bool skillFileMissing, _) = ReadSkillFiles(connection, threadId);
            return (ThreadCopyRecord?)new ThreadCopyRecord(
                threadId, found.Name, found.Root, found.File,
                [.. skills.Select(skill => new SkillCopyRecord(skill.Name, skill.Root, skill.Hash, bySkill.GetValueOrDefault(skill.Name) ?? []))], found.Missing, skillFileMissing);
        },
        cancellationToken);

    public Task<IReadOnlyList<SkillCopyRecord>> ReadAssistantSkillsAsync(string threadId, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand definitions = connection.CreateCommand();
            definitions.CommandText = "SELECT kind, name, root, hash FROM thread_definition WHERE thread_id = $thread AND kind IN ('agent', 'skill') ORDER BY position";
            definitions.Parameters.AddWithValue("$thread", threadId);
            List<(string Name, string Root, string Hash)> skills = [];
            using (SqliteDataReader reader = definitions.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (reader.GetString(0) == "agent")
                    {
                        return (IReadOnlyList<SkillCopyRecord>)[];
                    }

                    skills.Add((reader.GetString(1), reader.GetString(2), reader.GetString(3)));
                }
            }

            if (skills.Count == 0 || IsWorkflowThread(connection, threadId))
            {
                return [];
            }

            (Dictionary<string, List<DefinitionFileCopy>> bySkill, _, HashSet<string> lost) = ReadSkillFiles(connection, threadId);
            return [.. skills.Where(skill => !lost.Contains(skill.Name) && bySkill.ContainsKey(skill.Name))
                .Select(skill => new SkillCopyRecord(skill.Name, skill.Root, skill.Hash, bySkill[skill.Name]))];
        },
        cancellationToken);

    public Task<DefinitionFileCopy?> ReadThreadCommandsAsync(string threadId, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT d.hash, c.bytes FROM thread_definition d LEFT JOIN definition_content c ON c.hash = d.hash WHERE d.thread_id = $thread AND d.kind = $kind";
            command.Parameters.AddWithValue("$thread", threadId);
            command.Parameters.AddWithValue("$kind", CommandsKind);
            using SqliteDataReader reader = command.ExecuteReader();
            return reader.Read()
                ? new DefinitionFileCopy(CommandsFileName, reader.GetString(0), reader.IsDBNull(1) ? Array.Empty<byte>() : (byte[])reader.GetValue(1))
                : (DefinitionFileCopy?)null;
        },
        cancellationToken);

    public Task<IReadOnlyList<ProjectCommand>?> ReadThreadProjectCommandsAsync(string threadId, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand taken = connection.CreateCommand();
            taken.CommandText = "SELECT 1 FROM thread_project_commands WHERE thread_id = $thread";
            taken.Parameters.AddWithValue("$thread", threadId);
            if (taken.ExecuteScalar() is null)
            {
                return null;
            }

            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT name, command, source, accepted, folder FROM thread_project_command WHERE thread_id = $thread ORDER BY position, name";
            command.Parameters.AddWithValue("$thread", threadId);
            using SqliteDataReader reader = command.ExecuteReader();
            List<ProjectCommand> commands = [];
            while (reader.Read())
            {
                // Feature 0034: a row that breaks the line rules, or of a source this build does not know, is dropped, never trusted.
                if (SourceOf(reader.GetString(2)) is ProjectCommandSource source && ProjectCommandSets.IsUsable(reader.GetString(0), reader.GetString(1)))
                {
                    commands.Add(new ProjectCommand(reader.GetString(0), reader.GetString(1), source, reader.GetInt64(3) == 1) { Folder = reader.GetString(4) });
                }
            }

            return (IReadOnlyList<ProjectCommand>?)commands;
        },
        cancellationToken);

    public Task<StoredProjectCommands> ReadProjectCommandsAsync(string projectId, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand rows = connection.CreateCommand();
            rows.CommandText = "SELECT name, command, source, folder FROM project_command WHERE project_id = $project ORDER BY position, name";
            rows.Parameters.AddWithValue("$project", projectId);
            List<StoredProjectCommand> commands = [];
            using (SqliteDataReader reader = rows.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (SourceOf(reader.GetString(2)) is ProjectCommandSource source and not ProjectCommandSource.Repository)
                    {
                        commands.Add(new StoredProjectCommand(reader.GetString(0), reader.GetString(1), source) { Folder = reader.GetString(3) });
                    }
                }
            }

            using SqliteCommand state = connection.CreateCommand();
            state.CommandText = "SELECT fingerprint, detected_at, accepted_file_sha256, accepted_agent_sha256, finder_fingerprint, parts_look FROM project_commands_state WHERE project_id = $project";
            state.Parameters.AddWithValue("$project", projectId);
            using SqliteDataReader read = state.ExecuteReader();
            ProjectCommandsState found = read.Read()
                ? new ProjectCommandsState(
                    NullableString(read, 0), read.IsDBNull(1) ? null : DateTimeOffset.FromUnixTimeMilliseconds(read.GetInt64(1)), NullableString(read, 2), NullableString(read, 3))
                {
                    FinderFingerprint = NullableString(read, 4),
                    Look = ProjectPartsLook.Read(NullableString(read, 5)),
                }
                : ProjectCommandsState.None;
            return new StoredProjectCommands(commands, found)
            {
                Parts = ReadParts(connection, "SELECT folder, kind, left_out, past_cap FROM project_part WHERE project_id = $owner AND found = 1 ORDER BY position, folder", projectId),
                HasLeftOut = Scalar(connection, "SELECT folder FROM project_part WHERE project_id = $key AND left_out = 1 LIMIT 1", projectId) is not null,
            };
        },
        cancellationToken);

    public Task<ThreadProjectParts> ReadThreadProjectPartsAsync(string threadId, CancellationToken cancellationToken) => Read(
        connection => new ThreadProjectParts(
            ReadParts(connection, "SELECT folder, kind, left_out, past_cap FROM thread_project_part WHERE thread_id = $owner ORDER BY position, folder", threadId),
            ProjectPartsLook.Read(Scalar(connection, "SELECT parts_look FROM thread_project_commands WHERE thread_id = $key", threadId))),
        cancellationToken);

    /// <param name="query">One of the two above: a constant.</param>
    private static List<ProjectPart> ReadParts(SqliteConnection connection, string query, string owner)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = query; // nosemgrep: csharp-sqli (a constant; the owner is a parameter)
        command.Parameters.AddWithValue("$owner", owner);
        using SqliteDataReader reader = command.ExecuteReader();
        List<ProjectPart> parts = [];
        while (reader.Read())
        {
            parts.Add(new ProjectPart(reader.GetString(0), reader.GetString(1)) { LeftOut = reader.GetInt64(2) == 1, PastCap = reader.GetInt64(3) == 1 });
        }

        return parts;
    }

    private static ProjectCommandSource? SourceOf(string name) => name switch
    {
        SourceDetected => ProjectCommandSource.Detected,
        SourceAgent => ProjectCommandSource.Agent,
        SourceRepository => ProjectCommandSource.Repository,
        SourceUser => ProjectCommandSource.User,
        _ => null,
    };


    /// <summary>Feature 0034, AC-4: a thread's copy's rows, in its order.</summary>
    private void InsertThreadCommandRows(SqliteTransaction transaction, string threadId, IReadOnlyList<ProjectCommand> commands)
    {
        for (int index = 0; index < commands.Count; index++)
        {
            ProjectCommand taken = commands[index];
            Execute(
                transaction, "INSERT INTO thread_project_command (thread_id, folder, name, command, source, accepted, position) VALUES ($a, $b, $c, $d, $e, $f, $g)",
                threadId, taken.Folder, taken.Name, taken.Line, NameOf(taken.Source), taken.Accepted ? 1 : 0, index);
        }
    }

    private void InsertThreadPartRows(SqliteTransaction transaction, string threadId, IReadOnlyList<ProjectPart> parts)
    {
        for (int index = 0; index < parts.Count; index++)
        {
            Execute(
                transaction, "INSERT INTO thread_project_part (thread_id, folder, kind, position, left_out, past_cap) VALUES ($a, $b, $c, $d, $e, $f)",
                threadId, parts[index].Folder, parts[index].Kind, index, parts[index].LeftOut ? 1 : 0, parts[index].PastCap ? 1 : 0);
        }
    }

    /// <summary>Feature 0051, AC-9 and AC-24: the parts are now those found. One the user left out keeps its row when it isn't found, so that it stays left out if it comes back.</summary>
    private void ReplaceParts(SqliteTransaction transaction, ReplaceDetectedProjectCommands detected)
    {
        Execute(transaction, "DELETE FROM project_part WHERE project_id = $a AND left_out = 0", detected.ProjectId);
        Execute(transaction, "UPDATE project_part SET found = 0 WHERE project_id = $a", detected.ProjectId);
        for (int index = 0; index < detected.Parts.Count; index++)
        {
            ProjectPart part = detected.Parts[index];
            Execute(
                transaction,
                "INSERT INTO project_part (project_id, folder, kind, position, past_cap) SELECT $a, $b, $c, $d, $e WHERE " + ProjectIsThere + " ON CONFLICT (project_id, folder) DO UPDATE SET kind = excluded.kind, position = excluded.position, past_cap = excluded.past_cap, found = 1", // nosemgrep: csharp-sqli (a constant; every value is a parameter)
                detected.ProjectId, part.Folder, part.Kind, index, part.PastCap ? 1 : 0);
        }
    }

    private static string NameOf(ProjectCommandSource source) => source switch
    {
        ProjectCommandSource.Detected => SourceDetected,
        ProjectCommandSource.Agent => SourceAgent,
        ProjectCommandSource.Repository => SourceRepository,
        ProjectCommandSource.User => SourceUser,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };

    public Task<WorkflowThreadRecord?> ReadWorkflowThreadAsync(string threadId, CancellationToken cancellationToken) => Read(
        connection =>
        {
            using SqliteCommand workflow = connection.CreateCommand();
            // Infosec, review 0001 fixes, M-1: a content row that is gone is a copy that cannot be read, never a thread that reads
            // as having no workflow (an inner join) or a cast that throws.
            workflow.CommandText = "SELECT w.name, w.root, w.hash, c.bytes, w.cursor FROM thread_workflow w LEFT JOIN definition_content c ON c.hash = w.hash WHERE w.thread_id = $thread";
            workflow.Parameters.AddWithValue("$thread", threadId);
            string name, root, hash, cursor;
            byte[] bytes;
            bool missing;
            using (SqliteDataReader reader = workflow.ExecuteReader())
            {
                if (!reader.Read())
                {
                    return null;
                }

                missing = reader.IsDBNull(3);
                (name, root, hash, bytes, cursor) = (reader.GetString(0), reader.GetString(1), reader.GetString(2), missing ? Array.Empty<byte>() : (byte[])reader.GetValue(3), reader.GetString(4));
            }

            using SqliteCommand definitions = connection.CreateCommand();
            definitions.CommandText = "SELECT d.kind, d.name, d.root, d.hash, c.bytes FROM thread_definition d LEFT JOIN definition_content c ON c.hash = d.hash WHERE d.thread_id = $thread ORDER BY d.kind, d.position";
            definitions.Parameters.AddWithValue("$thread", threadId);
            List<AgentCopyRecord> agents = [];
            List<(string Name, string Root, string Hash)> skills = [];
            DefinitionFileCopy? commands = null;
            using (SqliteDataReader reader = definitions.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (reader.GetString(0) == CommandsKind)
                    {
                        // Feature 0016, section 6: the project's commands as the thread started; gone content is a copy that cannot be read.
                        bool commandsMissing = reader.IsDBNull(4);
                        missing |= commandsMissing;
                        commands = new DefinitionFileCopy(CommandsFileName, reader.GetString(3), commandsMissing ? Array.Empty<byte>() : (byte[])reader.GetValue(4));
                    }
                    else if (reader.GetString(0) == "agent")
                    {
                        bool agentMissing = reader.IsDBNull(4);
                        missing |= agentMissing;
                        agents.Add(new AgentCopyRecord(reader.GetString(1), reader.GetString(2), new DefinitionFileCopy(reader.GetString(1) + ".md", reader.GetString(3), agentMissing ? Array.Empty<byte>() : (byte[])reader.GetValue(4))));
                    }
                    else
                    {
                        skills.Add((reader.GetString(1), reader.GetString(2), reader.GetString(3)));
                    }
                }
            }

            (Dictionary<string, List<DefinitionFileCopy>> bySkill, bool skillFileMissing, _) = ReadSkillFiles(connection, threadId);
            missing |= skillFileMissing;
            using SqliteCommand sessions = connection.CreateCommand();
            sessions.CommandText = "SELECT step_id, handle FROM thread_step_session WHERE thread_id = $thread";
            sessions.Parameters.AddWithValue("$thread", threadId);
            Dictionary<string, string> handles = new(StringComparer.Ordinal);
            using (SqliteDataReader reader = sessions.ExecuteReader())
            {
                while (reader.Read())
                {
                    handles[reader.GetString(0)] = reader.GetString(1);
                }
            }

            WorkflowCopyRecord copy = new(
                threadId, name, root, new DefinitionFileCopy(name + ".yml", hash, bytes), agents,
                [.. skills.Select(skill => new SkillCopyRecord(skill.Name, skill.Root, skill.Hash, bySkill.GetValueOrDefault(skill.Name) ?? []))], cursor, missing)
            {
                Commands = commands,
            };
            return (WorkflowThreadRecord?)new WorkflowThreadRecord(copy, handles);
        },
        cancellationToken);

    private static bool IsWorkflowThread(SqliteConnection connection, string threadId)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM thread_workflow WHERE thread_id = $thread";
        command.Parameters.AddWithValue("$thread", threadId);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// Each copied skill's files, whether any file's content row is gone, and the skills it is gone from. Such a file is kept
    /// with empty bytes, never dropped (infosec, review 0001 fixes, L-2), so the copy reads as one that cannot be read.
    /// </summary>
    private static (Dictionary<string, List<DefinitionFileCopy>> BySkill, bool Missing, HashSet<string> Lost) ReadSkillFiles(SqliteConnection connection, string threadId)
    {
        using SqliteCommand files = connection.CreateCommand();
        files.CommandText = "SELECT f.skill, f.path, f.hash, c.bytes FROM thread_definition_file f LEFT JOIN definition_content c ON c.hash = f.hash WHERE f.thread_id = $thread ORDER BY f.skill, f.path";
        files.Parameters.AddWithValue("$thread", threadId);
        Dictionary<string, List<DefinitionFileCopy>> bySkill = new(StringComparer.Ordinal);
        HashSet<string> lost = new(StringComparer.Ordinal);
        using SqliteDataReader reader = files.ExecuteReader();
        while (reader.Read())
        {
            string skill = reader.GetString(0);
            if (!bySkill.TryGetValue(skill, out List<DefinitionFileCopy>? list))
            {
                bySkill[skill] = list = [];
            }

            bool fileMissing = reader.IsDBNull(3);
            if (fileMissing)
            {
                lost.Add(skill);
            }

            list.Add(new DefinitionFileCopy(reader.GetString(1), reader.GetString(2), fileMissing ? Array.Empty<byte>() : (byte[])reader.GetValue(3)));
        }

        return (bySkill, lost.Count > 0, lost);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Task reads = RefuseReads();
        _queue.Writer.TryComplete();
        if (_writerLoop is not null)
        {
            await _writerLoop.ConfigureAwait(false);
        }

        await _stopping.CancelAsync().ConfigureAwait(false);
        _stopping.Dispose();
        try
        {
            // The writer's connection closes last: that is what puts the write-ahead log into the database and removes it. A reader
            // that closed after it would leave both files behind.
            await reads.WaitAsync(ReadsPatience, _time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            ReadsNotEnded(_logger);
        }

        _writer?.Dispose();
    }

    /// <summary>No read begins from here on; the task completes when those on their way have ended.</summary>
    private Task RefuseReads()
    {
        lock (_reads)
        {
            _readsEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_reading == 0)
            {
                _readsEnded.SetResult();
            }

            return _readsEnded.Task;
        }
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
            ScrubLeftFromLastTime(_writer);
            _writerLoop = Task.Run(RunWriterAsync);
            return StoreOpenOutcome.Ready;
        }
        catch (Exception failure) when (failure is SqliteException or IOException or UnauthorizedAccessException)
        {
            OpenFailed(_logger, failure.GetType().Name, (failure as SqliteException)?.SqliteErrorCode ?? 0);
            return StoreOpenOutcome.Unavailable;
        }
    }

    /// <summary>
    /// The writer's task. If the loop ever ends other than by the store being closed, that is said in the log,
    /// every write still waiting is failed, and every later write fails at once: nothing waits for ever on a
    /// writer that is not there.
    /// </summary>
    private async Task RunWriterAsync()
    {
        try
        {
            await DrainAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever ended the writer, the callers waiting on it must be told; there is nothing above this task to tell.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            _writerFailed = true;
            WriterStopped(_logger, failure.GetType().Name);
            _queue.Writer.TryComplete();

            // What the writer had taken from the queue and not yet committed, then what was still queued.
            foreach (Pending taken in _inHand)
            {
                Fail(taken, 0, failure);
            }

            _inHand.Clear();
            while (_queue.Reader.TryRead(out Pending? abandoned))
            {
                Fail(abandoned, 0, failure);
            }
        }
    }

    /// <summary>Tells whoever is waiting on a command that it was not written: its caller if it was flushed, its thread's run if not.</summary>
    private void Fail(Pending pending, int resultCode, Exception failure)
    {
        if (pending.Committed is not null)
        {
            pending.Committed.TrySetException(new StoreWriteException(resultCode, failure));
            return;
        }

        try
        {
            WriteFailed?.Invoke(new StoreWriteFailure(pending.Command.ThreadId, resultCode));
        }
#pragma warning disable CA1031 // A handler is the engine's code running on the writer's task: nothing it throws may stop the writer.
        catch (Exception thrown)
#pragma warning restore CA1031
        {
            HandlerThrew(_logger, nameof(WriteFailed), thrown.GetType().Name);
        }
    }

    private void Announce(int commands)
    {
        try
        {
            BatchCommitted?.Invoke(commands);
        }
#pragma warning disable CA1031 // As above: a handler may not stop the writer.
        catch (Exception thrown)
#pragma warning restore CA1031
        {
            HandlerThrew(_logger, nameof(BatchCommitted), thrown.GetType().Name);
        }
    }

    private async Task DrainAsync()
    {
        ChannelReader<Pending> reader = _queue.Reader;
        List<Pending> batch = _inHand;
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

            // Whatever was queued by the moment of the commit goes into it: the window may have ended while
            // the writer was waiting for its turn on a busy machine, after its last look at the queue.
            while (!flush && reader.TryRead(out Pending? late))
            {
                batch.Add(late);
                flush = late.Command.Flush;
            }

            Commit(batch);
            batch.Clear();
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
            List<Action> outcomes = CommitOneByOne(batch, superseded);
            Announce(batch.Count);
            foreach (Action tell in outcomes)
            {
                tell();
            }

            return;
        }
#pragma warning disable CA1031 // Anything else thrown while writing a batch (the connection gone, a fault in this file) fails that batch and is logged; the writer goes on, so later writes are not left waiting for ever.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            BatchFailed(_logger, failure.GetType().Name);
            foreach (Pending pending in batch)
            {
                Fail(pending, 0, failure);
            }

            return;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            BatchWritten(_logger, batch.Count, elapsed);
        }

        // The batch is announced before any caller waiting on it is released: whoever watches commits has seen
        // this one by the time a flushed write returns, so what it sees next is a later batch.
        Announce(batch.Count);
        foreach (Pending pending in batch)
        {
            pending.Committed?.TrySetResult();
        }
    }

    /// <summary>Returns what to tell each caller, to be told after the batch has been announced.</summary>
    private List<Action> CommitOneByOne(List<Pending> batch, HashSet<WriteOp> superseded)
    {
        List<Action> outcomes = [];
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
                outcomes.Add(() => pending.Committed?.TrySetResult());
            }
            catch (SqliteException failure)
            {
                WriteFailedWith(_logger, failure.SqliteErrorCode, failure.SqliteExtendedErrorCode);
                outcomes.Add(() => Fail(pending, failure.SqliteErrorCode, failure));
            }
        }

        return outcomes;
    }

    /// <summary>
    /// A deleted thread's rows are zeroed in the database file by secure_delete, but older copies of its pages
    /// are still in the write-ahead log. Checkpointing and truncating the log removes them, so a delete is
    /// complete when its write completes (section 3.5). So is any write that asks for it.
    /// </summary>
    private void ScrubAfterDelete(List<Pending> batch)
    {
        if (!batch.Exists(pending => pending.Command.Scrub || pending.Command.Ops.Any(op => op is DeleteThread)))
        {
            return;
        }

        TruncateLog(_writer!);
    }

    /// <summary>
    /// A deletion's words are still in the log when Saffron was killed before it was truncated, or a reader held it. It is tried again at each opening, which
    /// does not wait: with a reader in the way it is left for the next time.
    /// </summary>
    private void ScrubLeftFromLastTime(SqliteConnection writer)
    {
        SetPragma(writer, SqliteConnections.DoNotWaitForLocks);
        TruncateLog(writer);
        SetPragma(writer, SqliteConnections.WaitForLocks);
    }

    private static void SetPragma(SqliteConnection connection, string pragma)
    {
        using SqliteCommand command = connection.CreateCommand();
        // One of the constants of SqliteConnections.
        command.CommandText = pragma; // nosemgrep: csharp-sqli
        command.ExecuteNonQuery();
    }

    private void TruncateLog(SqliteConnection writer)
    {
        try
        {
            using SqliteCommand checkpoint = writer.CreateCommand();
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

    public Task<IReadOnlyList<SnapshotRecord>> ReadSnapshotsAsync(string threadId, CancellationToken cancellationToken) => Read<IReadOnlyList<SnapshotRecord>>(
        connection =>
        {
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT n, kind, commit_id, tree_id, head_commit, step_execution_id, event_seq, gap, skipped_large, skipped_nested, skipped_other, created_at, holds_unseen, own_work FROM git_snapshot WHERE thread_id = $thread ORDER BY n";
            command.Parameters.AddWithValue("$thread", threadId);
            using SqliteDataReader reader = command.ExecuteReader();
            List<SnapshotRecord> snapshots = [];
            while (reader.Read())
            {
                snapshots.Add(new SnapshotRecord(
                    threadId, reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), NullableString(reader, 4), NullableString(reader, 5),
                    reader.GetInt64(6), reader.GetInt64(7) != 0, new SnapshotSkips(reader.GetInt32(8), reader.GetInt32(9), reader.GetInt32(10)),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(11)))
                {
                    HoldsUnseen = reader.GetInt64(12) != 0,
                    OwnWork = reader.GetInt64(13) != 0,
                });
            }

            return snapshots;
        },
        cancellationToken);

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

    private void InsertSkills(SqliteTransaction transaction, string threadId, IReadOnlyList<SkillCopyRecord> skills)
    {
        for (int index = 0; index < skills.Count; index++)
        {
            SkillCopyRecord skill = skills[index];
            Execute(
                transaction, "INSERT INTO thread_definition (thread_id, kind, name, root, hash, position) VALUES ($a, 'skill', $b, $c, $d, $e)",
                threadId, skill.Name, skill.Root, skill.ManifestHash, index);
            foreach (DefinitionFileCopy file in skill.Files)
            {
                InsertContent(transaction, file);
                Execute(
                    transaction, "INSERT INTO thread_definition_file (thread_id, skill, path, hash) VALUES ($a, $b, $c, $d)",
                    threadId, skill.Name, file.Path, file.Hash);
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
                    "INSERT INTO thread (id, project_id, title, state, state_reason, provider_id, model_alias, provider_session, created_at, updated_at, title_source) VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j, $k)",
                    thread.Id, thread.ProjectId, thread.Title, ThreadStateNames.Of(thread.State), ThreadStateNames.Of(thread.Reason), thread.ProviderId, thread.ModelAlias,
                    thread.ProviderSession, thread.CreatedAt.ToUnixTimeMilliseconds(), thread.UpdatedAt.ToUnixTimeMilliseconds(), ThreadStateNames.Of(thread.TitleSource));
                break;
            case UpdateThreadState update:
                Execute(
                    transaction, "UPDATE thread SET state = $a, state_reason = $b, updated_at = $c WHERE id = $d",
                    ThreadStateNames.Of(update.State), ThreadStateNames.Of(update.Reason), update.At.ToUnixTimeMilliseconds(), update.ThreadId);
                break;
            case SetThreadTitle titled:
                // Feature 0029: not activity, so updated_at stays.
                Execute(transaction, "UPDATE thread SET title = $a, title_source = $b WHERE id = $c", titled.Title, ThreadStateNames.Of(ThreadTitleSource.Named), titled.ThreadId);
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
                // Feature 0007, AC-9: content no remaining thread copied goes with the last thread that did.
                Execute(
                    transaction,
                    "DELETE FROM definition_content WHERE hash NOT IN (SELECT hash FROM thread_definition WHERE kind IN ('agent', 'commands') UNION SELECT hash FROM thread_definition_file UNION SELECT hash FROM thread_workflow)");
                break;
            case InsertThreadCopy { Copy: var copy }:
                InsertContent(transaction, copy.AgentFile);
                Execute(
                    transaction, "INSERT INTO thread_definition (thread_id, kind, name, root, hash, position) VALUES ($a, 'agent', $b, $c, $d, 0)",
                    copy.ThreadId, copy.AgentName, copy.AgentRoot, copy.AgentFile.Hash);
                InsertSkills(transaction, copy.ThreadId, copy.Skills);
                break;
            case InsertAssistantSkills { ThreadId: var assistantThread, Skills: var assistantSkills }:
                InsertSkills(transaction, assistantThread, assistantSkills);
                break;
            case InsertThreadCommands { ThreadId: var commandsThread, File: var commandsFile }:
                InsertContent(transaction, commandsFile);
                Execute(
                    transaction, "INSERT INTO thread_definition (thread_id, kind, name, root, hash, position) VALUES ($a, 'commands', 'commands', 'project', $b, 0)",
                    commandsThread, commandsFile.Hash);
                break;
            case InsertWorkflowCopy { Copy: var workflow }:
                InsertContent(transaction, workflow.File);
                Execute(
                    transaction, "INSERT INTO thread_workflow (thread_id, name, root, hash, cursor) VALUES ($a, $b, $c, $d, $e)",
                    workflow.ThreadId, workflow.Name, workflow.Root, workflow.File.Hash, workflow.CursorJson);
                for (int index = 0; index < workflow.Agents.Count; index++)
                {
                    AgentCopyRecord agent = workflow.Agents[index];
                    InsertContent(transaction, agent.File);
                    Execute(
                        transaction, "INSERT INTO thread_definition (thread_id, kind, name, root, hash, position) VALUES ($a, 'agent', $b, $c, $d, $e)",
                        workflow.ThreadId, agent.Name, agent.Root, agent.File.Hash, index);
                }

                InsertSkills(transaction, workflow.ThreadId, workflow.Skills);
                if (workflow.Commands is DefinitionFileCopy commands)
                {
                    InsertContent(transaction, commands);
                    Execute(
                        transaction, "INSERT INTO thread_definition (thread_id, kind, name, root, hash, position) VALUES ($a, 'commands', 'commands', 'project', $b, 0)",
                        workflow.ThreadId, commands.Hash);
                }

                break;
            case SetWorkflowCursor cursor:
                Execute(transaction, "UPDATE thread_workflow SET cursor = $a WHERE thread_id = $b", cursor.CursorJson, cursor.ThreadId);
                break;
            case SetStepSession { Session: null } forget:
                Execute(transaction, "DELETE FROM thread_step_session WHERE thread_id = $a AND step_id = $b", forget.ThreadId, forget.StepId);
                break;
            case SetStepSession session:
                Execute(
                    transaction,
                    "INSERT INTO thread_step_session (thread_id, step_id, handle) VALUES ($a, $b, $c) ON CONFLICT (thread_id, step_id) DO UPDATE SET handle = excluded.handle",
                    session.ThreadId, session.StepId, session.Session);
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
            case AddPermissionRule { Rule: var added }:
                CommandRule rule = added.Rule;
                Execute(
                    transaction,
                    "INSERT INTO permission_rule (id, thread_id, tool, match_kind, words_json, exact_text, created_at, decision_seq, folder) VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i)",
                    rule.Id, added.ThreadId, rule.Tool, rule.Kind == CommandMatchKind.Prefix ? MatchPrefix : MatchExact,
                    rule.Kind == CommandMatchKind.Prefix ? JsonList(rule.Words ?? []) : null, rule.Kind == CommandMatchKind.Exact ? rule.ExactText : null,
                    added.CreatedAt.ToUnixTimeMilliseconds(), added.DecisionSeq, rule.Folder);
                break;
            case GiveThreadAllowance given:
                Execute(
                    transaction, "INSERT INTO thread_allowance (thread_id, allowance, given_at, decision_seq) VALUES ($a, $b, $c, $d) ON CONFLICT (thread_id, allowance) DO NOTHING",
                    given.ThreadId, PermissionRules.AllowanceName(given.Allowance), given.At.ToUnixTimeMilliseconds(), given.DecisionSeq);
                break;
            case WithdrawThreadAllowance withdrawn:
                Execute(transaction, "DELETE FROM thread_allowance WHERE thread_id = $a AND allowance = $b", withdrawn.ThreadId, PermissionRules.AllowanceName(withdrawn.Allowance));
                break;
            case TurnCheckerOn { Checker: var checker } on:
                Execute(
                    transaction,
                    "INSERT INTO thread_checker (thread_id, model_alias, model, untested, turned_on_at) VALUES ($a, $b, $c, $d, $e) ON CONFLICT (thread_id) DO UPDATE SET model_alias = excluded.model_alias, model = excluded.model, untested = excluded.untested, turned_on_at = excluded.turned_on_at",
                    on.ThreadId, checker.Alias, checker.Model, checker.Untested ? 1 : 0, on.At.ToUnixTimeMilliseconds());
                break;
            case TurnCheckerOff off:
                Execute(transaction, "DELETE FROM thread_checker WHERE thread_id = $a", off.ThreadId);
                break;
            case KeepConnectionDefinition { Kept: var kept } keep:
                Execute(
                    transaction,
                    "INSERT INTO connection_definition (scope, connection, tool, runs_as, definition, description, schema, kept_at) VALUES ($a, $b, $c, $d, $e, $f, $g, $h) ON CONFLICT (scope, connection, tool) DO UPDATE SET runs_as = excluded.runs_as, definition = excluded.definition, description = excluded.description, schema = excluded.schema, kept_at = excluded.kept_at",
                    ConnectionScope.Of(kept.Key.Connection), kept.Key.Connection.Id, kept.Key.Tool, kept.RunsAs, kept.Definition, kept.Description, kept.Schema, keep.At.ToUnixTimeMilliseconds());
                break;
            case ForgetConnectionDefinition { Key: var gone }:
                Execute(transaction, "DELETE FROM connection_definition WHERE scope = $a AND connection = $b AND tool = $c", ConnectionScope.Of(gone.Connection), gone.Connection.Id, gone.Tool);
                break;
            case GiveConnectionAllowance { Key: var allowed } giving:
                Execute(
                    transaction,
                    "INSERT INTO thread_connection_allowance (thread_id, scope, connection, tool, definition, given_at, decision_seq) VALUES ($a, $b, $c, $d, $e, $f, $g) ON CONFLICT (thread_id, scope, connection, tool) DO UPDATE SET definition = excluded.definition, given_at = excluded.given_at, decision_seq = excluded.decision_seq",
                    giving.ThreadId, ConnectionScope.Of(allowed.Connection), allowed.Connection.Id, allowed.Tool, giving.Definition, giving.At.ToUnixTimeMilliseconds(), giving.DecisionSeq);
                break;
            case WithdrawConnectionAllowance { Key: var taken } taking:
                Execute(transaction, "DELETE FROM thread_connection_allowance WHERE thread_id = $a AND scope = $b AND connection = $c AND tool = $d", taking.ThreadId, ConnectionScope.Of(taken.Connection), taken.Connection.Id, taken.Tool);
                break;
            case NoteConnectionCall { Key: var called } noted:
                Execute(transaction, "INSERT INTO thread_connection_call (thread_id, call_seq, scope, connection, tool) VALUES ($a, $b, $c, $d, $e)", noted.ThreadId, noted.CallSeq, ConnectionScope.Of(called.Connection), called.Connection.Id, called.Tool);
                break;
            case ForgetConnectionCall answered:
                Execute(transaction, "DELETE FROM thread_connection_call WHERE thread_id = $a AND call_seq = $b", answered.ThreadId, answered.CallSeq);
                break;
            case NoteLiveProcess { Process: var mark }:
                Execute(
                    transaction,
                    "INSERT INTO live_process (run_id, thread_id, pid, session_id, start_ticks, boot_id, recorded_at) VALUES ($a, $b, $c, $d, $e, $f, $g) ON CONFLICT (run_id) DO UPDATE SET pid = excluded.pid, session_id = excluded.session_id, start_ticks = excluded.start_ticks, boot_id = excluded.boot_id, recorded_at = excluded.recorded_at",
                    mark.RunId, mark.ThreadId, mark.Pid, mark.SessionId, unchecked((long)mark.StartTicks), mark.BootId, mark.RecordedAt.ToUnixTimeMilliseconds());
                break;
            case InsertProject { Project: var project }:
                Execute(
                    transaction, "INSERT INTO project (id, path, name, device, inode, position, added_at) VALUES ($a, $b, $c, $d, $e, $f, $g)",
                    project.Id, project.Path, project.Name, unchecked((long)project.Device), unchecked((long)project.Inode), project.Position, project.AddedAt.ToUnixTimeMilliseconds());
                break;
            case DeleteProject deleteProject:
                // Feature 0034: its commands and their state go with it (foreign keys are on; ON DELETE CASCADE).
                Execute(transaction, "DELETE FROM project WHERE id = $a", deleteProject.ProjectId);
                DeleteConnectionsOf(transaction, deleteProject.ProjectId);
                break;
            case ReplaceDetectedProjectCommands detected:
                Execute(transaction, "DELETE FROM project_command WHERE project_id = $a AND source = 'detected'", detected.ProjectId);
                for (int index = 0; index < detected.Commands.Count; index++)
                {
                    // Kept beside an agent's or the user's command of the name; which wins is decided when a thread starts.
                    Execute(
                        transaction,
                        "INSERT INTO project_command (project_id, folder, name, command, source, position) SELECT $a, $e, $b, $c, 'detected', $d WHERE " + ProjectIsThere + " ON CONFLICT (project_id, folder, name, source) DO NOTHING", // nosemgrep: csharp-sqli (a constant; every value is bound)
                        detected.ProjectId, detected.Commands[index].Name, detected.Commands[index].Line, index, detected.Commands[index].Folder);
                }

                Execute(
                    transaction,
                    "INSERT INTO project_commands_state (project_id, fingerprint, detected_at, parts_look) SELECT $a, $b, $c, $d WHERE " + ProjectIsThere + " ON CONFLICT (project_id) DO UPDATE SET fingerprint = excluded.fingerprint, detected_at = excluded.detected_at, parts_look = excluded.parts_look", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    detected.ProjectId, detected.Fingerprint, detected.At.ToUnixTimeMilliseconds(), detected.Look?.Write());
                ReplaceParts(transaction, detected);
                break;
            case SetProjectPartsLook looked:
                Execute(
                    transaction,
                    "INSERT INTO project_commands_state (project_id, parts_look) SELECT $a, $b WHERE " + ProjectIsThere + " ON CONFLICT (project_id) DO UPDATE SET parts_look = excluded.parts_look", // nosemgrep: csharp-sqli (a constant; every value is a parameter)
                    looked.ProjectId, looked.Look.Write());
                break;
            case SetProjectPartLeftOut part:
                // One that wasn't found again keeps its row only for the choice, which can be taken back; the next look takes the row away.
                Execute(transaction, "UPDATE project_part SET left_out = $c WHERE project_id = $a AND folder = $b AND (found = 1 OR $c = 0)", part.ProjectId, part.Folder, part.LeftOut ? 1 : 0);
                break;
            case SetAgentProjectCommands agentSet:
                Execute(transaction, "DELETE FROM project_command WHERE project_id = $a AND source = 'agent'", agentSet.ProjectId);
                for (int index = 0; index < agentSet.Commands.Count; index++)
                {
                    Execute(
                        transaction,
                        "INSERT INTO project_command (project_id, folder, name, command, source, position) SELECT $a, '', $b, $c, 'agent', $d WHERE " + ProjectIsThere + " ON CONFLICT (project_id, folder, name, source) DO NOTHING", // nosemgrep: csharp-sqli (a constant; every value is bound)
                        agentSet.ProjectId, agentSet.Commands[index].Name, agentSet.Commands[index].Line, index);
                }

                break;
            case SetUserProjectCommand user:
                Execute(
                    transaction,
                    "INSERT INTO project_command (project_id, folder, name, command, source, position) SELECT $a, $d, $b, $c, 'user', (SELECT COALESCE(MAX(position), -1) + 1 FROM project_command WHERE project_id = $a) WHERE " + ProjectIsThere + " ON CONFLICT (project_id, folder, name, source) DO UPDATE SET command = excluded.command", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    user.ProjectId, user.Name, user.Line, user.Folder);
                break;
            case ClearUserProjectCommand cleared:
                Execute(transaction, "DELETE FROM project_command WHERE project_id = $a AND name = $b AND folder = $c AND source = 'user'", cleared.ProjectId, cleared.Name, cleared.Folder);
                break;
            case AcceptProjectCommandsFile acceptedFile:
                Execute(
                    transaction,
                    "INSERT INTO project_commands_state (project_id, accepted_file_sha256) SELECT $a, $b WHERE " + ProjectIsThere + " ON CONFLICT (project_id) DO UPDATE SET accepted_file_sha256 = excluded.accepted_file_sha256", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    acceptedFile.ProjectId, acceptedFile.Sha256);
                break;
            case AcceptAgentProjectCommands acceptedAgents:
                Execute(
                    transaction,
                    "INSERT INTO project_commands_state (project_id, accepted_agent_sha256) SELECT $a, $b WHERE " + ProjectIsThere + " ON CONFLICT (project_id) DO UPDATE SET accepted_agent_sha256 = excluded.accepted_agent_sha256", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    acceptedAgents.ProjectId, acceptedAgents.Sha256);
                break;
            case WithdrawProjectCommandsAcceptance withdrawn:
                Execute(transaction, "UPDATE project_commands_state SET accepted_file_sha256 = NULL, accepted_agent_sha256 = NULL WHERE project_id = $a", withdrawn.ProjectId);
                break;
            case RecordCommandFinderRan ran:
                Execute(
                    transaction,
                    "INSERT INTO project_commands_state (project_id, finder_fingerprint) SELECT $a, $b WHERE " + ProjectIsThere + " ON CONFLICT (project_id) DO UPDATE SET finder_fingerprint = excluded.finder_fingerprint", // nosemgrep: csharp-sqli (a constant; every value is bound)
                    ran.ProjectId, ran.Fingerprint);
                break;
            case InsertThreadProjectCommands threadCommands:
                Execute(transaction, "INSERT INTO thread_project_commands (thread_id, parts_look) VALUES ($a, $b)", threadCommands.ThreadId, threadCommands.Parts.Look?.Write());
                InsertThreadCommandRows(transaction, threadCommands.ThreadId, threadCommands.Commands);
                InsertThreadPartRows(transaction, threadCommands.ThreadId, threadCommands.Parts.Parts);
                break;
            case ReplaceThreadProjectCommands replacedCommands:
                Execute(transaction, "INSERT INTO thread_project_commands (thread_id) VALUES ($a) ON CONFLICT (thread_id) DO NOTHING", replacedCommands.ThreadId);
                Execute(transaction, "DELETE FROM thread_project_command WHERE thread_id = $a", replacedCommands.ThreadId);
                InsertThreadCommandRows(transaction, replacedCommands.ThreadId, replacedCommands.Commands);
                break;
            case InsertWorkspace { Workspace: var workspace }:
                Execute(
                    transaction,
                    "INSERT INTO thread_workspace (thread_id, kind, working_directory, repository_root, git_dir, common_dir, branch, base_ref, base_commit, created_at) VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j)",
                    workspace.ThreadId, workspace.Kind == WorkspaceKind.Worktree ? KindWorktree : workspace.Kind == WorkspaceKind.Checkout ? KindCheckout : workspace.Kind.ToString(),
                    workspace.WorkingDirectory, workspace.RepositoryRoot, workspace.GitDirectory, workspace.CommonDirectory, workspace.Branch, workspace.BaseRef, workspace.BaseCommit,
                    workspace.CreatedAt.ToUnixTimeMilliseconds());
                break;
            case SetThreadPullRequest { PullRequest: var pull }:
                Execute(
                    transaction,
                    "INSERT INTO thread_pull_request (thread_id, host, repository, number, url, head_commit, pushed_commit, opened_at, draft, already_open, remove_when_merged, checks_until, watch_until, state) VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j, $k, $l, $m, $n) ON CONFLICT (thread_id) DO UPDATE SET host = excluded.host, repository = excluded.repository, number = excluded.number, url = excluded.url, head_commit = excluded.head_commit, pushed_commit = excluded.pushed_commit, opened_at = excluded.opened_at, draft = excluded.draft, already_open = excluded.already_open, remove_when_merged = excluded.remove_when_merged, checks_until = excluded.checks_until, watch_until = excluded.watch_until, state = excluded.state",
                    pull.ThreadId, pull.Host, pull.Repository, pull.Number, pull.Url, pull.HeadCommit, pull.PushedCommit, pull.OpenedAt.ToUnixTimeMilliseconds(), pull.Draft ? 1 : 0,
                    pull.AlreadyOpen ? 1 : 0, pull.RemoveWhenMerged ? 1 : 0, pull.ChecksUntil?.ToUnixTimeMilliseconds(), pull.WatchUntil.ToUnixTimeMilliseconds(), pull.State);
                break;
            case InsertSnapshot { Snapshot: var snapshot }:
                Execute(
                    transaction,
                    "INSERT INTO git_snapshot (thread_id, n, kind, commit_id, tree_id, head_commit, step_execution_id, event_seq, gap, skipped_large, skipped_nested, skipped_other, created_at, holds_unseen, own_work) VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j, $k, $l, $m, $n, $o)",
                    snapshot.ThreadId, snapshot.N, snapshot.Kind, snapshot.CommitId, snapshot.TreeId, snapshot.HeadCommit, snapshot.StepExecutionId, snapshot.EventSeq,
                    snapshot.Gap ? 1 : 0, snapshot.Skips.TooLarge, snapshot.Skips.Nested, snapshot.Skips.Other, snapshot.CreatedAt.ToUnixTimeMilliseconds(),
                    snapshot.HoldsUnseen ? 1 : 0, snapshot.OwnWork ? 1 : 0);
                break;
            case SetImportOrigin { Origin: var origin }:
                Execute(
                    transaction,
                    "INSERT INTO definition_import (target, kind, source, source_hash, written_hash, rewritten, imported_at, source_kind, source_commit, source_folder) VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j) ON CONFLICT (target) DO UPDATE SET kind = excluded.kind, source = excluded.source, source_hash = excluded.source_hash, written_hash = excluded.written_hash, rewritten = excluded.rewritten, imported_at = excluded.imported_at, source_kind = excluded.source_kind, source_commit = excluded.source_commit, source_folder = excluded.source_folder",
                    origin.Target, origin.Kind, origin.Source, origin.SourceHash, origin.WrittenHash, origin.Rewritten ? 1 : 0, origin.ImportedAt.ToUnixTimeMilliseconds(),
                    origin.SourceKind switch { ImportSourceKind.File => ImportSourceFile, ImportSourceKind.Git => ImportSourceGit, _ => ImportSourceFolder },
                    origin.SourceCommit, origin.SourceFolder);
                break;
            case ForgetImportOrigin forgetOrigin:
                Execute(transaction, "DELETE FROM definition_import WHERE target = $a", forgetOrigin.Target);
                break;
            case ForgetLiveProcess forget:
                Execute(transaction, "DELETE FROM live_process WHERE run_id = $a", forget.RunId);
                break;
            case WriteOp when ApplyProjectConnections(transaction, op):
                break;
            default:
                // A kind of write this store does not know is a fault in the build, not in the data: it is
                // reported the same way as a write the database refused.
                throw new SqliteException("Unknown write: " + op.GetType().Name, SqliteError);
        }
    }

    private void InsertContent(SqliteTransaction transaction, DefinitionFileCopy file) =>
        Execute(transaction, "INSERT INTO definition_content (hash, bytes) VALUES ($a, $b) ON CONFLICT (hash) DO NOTHING", file.Hash, file.Bytes);

    private void InsertEvent(SqliteTransaction transaction, StoredEvent stored) => Execute(
        transaction, "INSERT INTO event (thread_id, seq, step_execution_id, kind, ts, payload_json, blob_ref, ref_seq) VALUES ($a, $b, $c, $d, $e, $f, $g, $h)",
        stored.ThreadId, stored.Seq, stored.StepExecutionId, stored.Kind, stored.At.ToUnixTimeMilliseconds(), stored.PayloadJson, stored.BlobRef, stored.RefSeq);

    /// <summary>Rows selected with <see cref="EventColumns"/>, in the order read.</summary>
    private static List<StoredEvent> ReadEvents(SqliteDataReader reader)
    {
        List<StoredEvent> events = [];
        while (reader.Read())
        {
            events.Add(new StoredEvent(
                reader.GetString(0), reader.GetInt64(1), NullableString(reader, 2), reader.GetString(3), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)), reader.GetString(5),
                NullableString(reader, 6), reader.IsDBNull(7) ? null : reader.GetInt64(7)));
        }

        return events;
    }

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

    /// <summary>
    /// Runs a read on a connection of its own. Once the store closes a read is cancelled, not failed: whoever asked is being let go
    /// too, and has nothing to be told.
    /// </summary>
    private async Task<T> Read<T>(Func<SqliteConnection, T> read, CancellationToken cancellationToken)
    {
        lock (_reads)
        {
            if (_readsEnded is not null)
            {
                throw new OperationCanceledException("The store is closing.");
            }

            _reading++;
        }

        try
        {
            return await Task.Run(
                () =>
                {
                    using SqliteConnection connection = SqliteConnections.OpenReader(_options.DatabaseFile);
                    ReadOpened?.Invoke();
                    return read(connection);
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_reads)
            {
                if (--_reading == 0)
                {
                    _readsEnded?.TrySetResult();
                }
            }
        }
    }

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

    /// <summary>A prefix rule's words, stored as a JSON list of strings.</summary>
    private static List<string> ReadWords(string json)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(word => word.GetString() ?? string.Empty)];
    }

    private static string? NullableString(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private sealed record Pending(WriteCommand Command, long EnqueuedAt, TaskCompletionSource? Committed);

    [LoggerMessage(EventId = 3010, Level = LogLevel.Debug, Message = "Batch of {Commands} commands committed in {ElapsedMilliseconds} ms")]
    private static partial void BatchWritten(ILogger logger, int commands, double elapsedMilliseconds);

    [LoggerMessage(EventId = 3011, Level = LogLevel.Error, Message = "A write failed with SQLite result {ResultCode} ({ExtendedResultCode})")]
    private static partial void WriteFailedWith(ILogger logger, int resultCode, int extendedResultCode);

    [LoggerMessage(EventId = 3017, Level = LogLevel.Warning, Message = "A read had not ended when the store closed; it was left behind")]
    private static partial void ReadsNotEnded(ILogger logger);

    [LoggerMessage(EventId = 3013, Level = LogLevel.Warning, Message = "The write-ahead log could not be truncated after a delete: a reader held it. It is truncated at the next delete or clean close")]
    private static partial void WalNotTruncated(ILogger logger);

    [LoggerMessage(EventId = 3014, Level = LogLevel.Error, Message = "A handler of {Handler} threw {ExceptionType}; the writer goes on")]
    private static partial void HandlerThrew(ILogger logger, string handler, string exceptionType);

    [LoggerMessage(EventId = 3015, Level = LogLevel.Error, Message = "A batch could not be written ({ExceptionType}); its commands are reported as failed and the writer goes on")]
    private static partial void BatchFailed(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 3016, Level = LogLevel.Critical, Message = "The store's writer stopped ({ExceptionType}); every waiting and later write fails")]
    private static partial void WriterStopped(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 3012, Level = LogLevel.Error, Message = "The database could not be opened: {Failure}, SQLite result {ResultCode}")]
    private static partial void OpenFailed(ILogger logger, string failure, int resultCode);
}
