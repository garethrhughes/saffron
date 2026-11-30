using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Common;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Hosting;
using Saffron.Core.Secrets;
using Saffron.Platform;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Logging;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Storage.Sqlite;
using ThreadState = Saffron.Contracts.Threads.ThreadState;

namespace Saffron.Engine.Harness;

/// <summary>
/// The engine composed as the Linux head composes it, driven from a terminal: one turn against the real CLI,
/// and the checks around it (what the CLI was started with, what it loaded, what is left after a delete).
/// </summary>
internal static class EngineCommands
{
    private const string DummyToken = "no-token-run-placeholder";

    public static async Task<int> RunAsync(string command, string[] arguments, Func<string, string?> environment)
    {
        string? dataParent = Option(arguments, "--data");
        if (dataParent is null)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        bool noToken = arguments.Contains("--no-token");
        string? token = environment(SpawnContract.TokenVariable);
        if (command == "turn" && !noToken && string.IsNullOrEmpty(token))
        {
            Console.Error.WriteLine($"{SpawnContract.TokenVariable} is not set in this terminal. Export it, or pass --no-token.");
            return 2;
        }

        AppPaths paths = AppPaths.Under(Path.GetFullPath(dataParent), linuxNaming: true);
        MemorySecretStore secrets = new();
        if (command == "turn")
        {
            secrets.Put(ClaudeCredentialScheme.Token.Key, noToken ? DummyToken : token!);
        }

        string? record = Option(arguments, "--record");
        RecordingLauncher launcher = new(new SystemProcessLauncher(), record, noToken, noToken ? DummyToken : token);
        using ILoggerFactory loggers = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(new LoggingOptions { MinimumLevel = LogLevel.Debug }, paths));
        ClaudeCodeProvider provider = new(
            new ClaudeCodeOptions
            {
                PassThroughEnvironment = SpawnContract.CapturePassThrough(environment),
                ProbeStateDirectory = Path.Combine(paths.ProviderDirectory("claude"), "probe"),
                PreflightDirectory = Path.Combine(paths.ProviderRoot, "preflight"),
            },
            launcher, new StatxFileIdentityReader(), TimeProvider.System, loggers.CreateLogger<ClaudeCodeProvider>());
        SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = paths.DatabaseFile }, TimeProvider.System, loggers.CreateLogger<SqliteThreadStore>());
        await using SaffronEngine engine = new(new EngineOptions(paths, SaffronFileLogging.LogDirectory(new LoggingOptions(), paths)), store, provider, secrets, TimeProvider.System, loggers);
        EngineStart start = await engine.StartAsync(CancellationToken.None);
        Console.WriteLine($"engine: {start.Outcome}; data {paths.DataDirectory}");
        if (start.Outcome != EngineStartOutcome.Ready)
        {
            return 1;
        }

        return command switch
        {
            "probe" => await ProbeAsync(engine),
            "threads" => await ThreadsAsync(engine),
            "delete" => await DeleteAsync(engine, paths, arguments),
            _ => await TurnAsync(engine, paths, arguments, launcher),
        };
    }

    private static async Task<int> ProbeAsync(SaffronEngine engine)
    {
        ProviderCard card = await FirstAsync(engine.Providers.ObserveAsync(CancellationToken.None), cards => cards[0]);
        Console.WriteLine($"provider: {card.Name}; connection {card.Connection}; runtime {card.Runtime?.Name}: {card.Runtime?.State} {card.Runtime?.Version} tested={card.Runtime?.IsTestedVersion}");
        Console.WriteLine($"runtime trust: {card.Runtime?.Trust} {card.Runtime?.ProblemCode}; found {card.Runtime?.FoundPath} -> {card.Runtime?.ResolvedPath ?? "(same)"}");
        return 0;
    }

    private static async Task<int> ThreadsAsync(SaffronEngine engine)
    {
        WorkspaceSnapshot snapshot = await FirstAsync(engine.Workspace.ObserveAsync(CancellationToken.None), batch => ((WorkspaceReset)batch.Deltas[0]).Snapshot);
        foreach (ThreadRow row in snapshot.Scratchpad)
        {
            Console.WriteLine($"{row.Id.Value}  {row.State}/{row.Reason}  {row.Title}");
        }

        Console.WriteLine($"{snapshot.Scratchpad.Count} threads");
        return 0;
    }

    private static async Task<int> TurnAsync(SaffronEngine engine, AppPaths paths, string[] arguments, RecordingLauncher launcher)
    {
        string? message = Option(arguments, "--message");
        if (message is null)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        Stopwatch watch = Stopwatch.StartNew();
        ThreadId thread;
        if (Option(arguments, "--thread") is string existing)
        {
            thread = new ThreadId(existing);
            SendBlock block = await engine.Threads.SendAsync(thread, message, CancellationToken.None);
            if (block != SendBlock.None)
            {
                Console.WriteLine($"refused: {block}");
                return 1;
            }
        }
        else
        {
            StartThreadResult started = await engine.Threads.StartAsync(new ScratchpadSource(), message, CancellationToken.None);
            if (started is not ThreadStarted created)
            {
                Console.WriteLine($"refused: {((ThreadRefused)started).Reason}");
                return 1;
            }

            thread = created.Id;
        }

        Console.WriteLine($"thread: {thread.Value}");
        using CancellationTokenSource interrupt = new();
        Console.CancelKeyPress += (_, pressed) =>
        {
            // Ctrl+C is Pause: the turn is stopped the way the app stops it, and the harness then ends normally.
            pressed.Cancel = true;
            _ = engine.Threads.PauseAsync(thread, CancellationToken.None);
        };
        long? firstText = null;
        int batches = 0;
        ThreadState state = ThreadState.Working;
        await foreach (ThreadDeltaBatch batch in engine.Threads.ObserveAsync(thread, 50, interrupt.Token))
        {
            batches++;
            foreach (ThreadDelta delta in batch.Deltas)
            {
                switch (delta)
                {
                    case ThreadReset reset:
                        state = reset.Snapshot.Header.State;
                        break;
                    case HeaderChanged header:
                        state = header.Header.State;
                        break;
                    case TailTextAppended text:
                        firstText ??= watch.ElapsedMilliseconds;
                        Console.Write(text.Text);
                        break;
                    case BlockClosed:
                        Console.WriteLine();
                        break;
                    case ItemsAppended appended:
                        foreach (RunErrorItem error in appended.Items.OfType<RunErrorItem>())
                        {
                            Console.WriteLine($"error row: {error.Kind} retryable={error.Retryable} retryAfter={error.RetryAfter:O}");
                        }

                        foreach (ToolCallItem call in appended.Items.OfType<ToolCallItem>())
                        {
                            Console.WriteLine($"tool row {call.Seq}: {call.Tool} {call.Target} {call.Status}");
                        }

                        break;
                    case ItemReplaced { Item: ToolCallItem call }:
                        Console.WriteLine($"tool row {call.Seq}: {call.Tool} {call.Status}{(call.Tail is null ? string.Empty : " | " + call.Tail.Replace('\n', ' '))}");
                        break;
                    case FailureChanged failure:
                        Console.WriteLine($"failure card: {failure.Card?.Kind} canRetry={failure.Card?.CanRetry} finished={failure.Card?.ToolCallsFinished}");
                        break;
                    default:
                        break;
                }
            }

            if (state != ThreadState.Working)
            {
                break;
            }
        }

        Console.WriteLine();
        Console.WriteLine($"state: {state}; {batches} batches; first text after {(firstText?.ToString(CultureInfo.InvariantCulture) ?? "-")} ms; turn took {watch.ElapsedMilliseconds} ms");
        EventLogBatch log = await FirstAsync(engine.Threads.ObserveEventLogAsync(thread, 20, CancellationToken.None), batch => batch);
        foreach (EventLogRow row in log.Rows)
        {
            Console.WriteLine($"  {row.Seq,3} {row.Kind,-14} {string.Join(' ', row.Fields.Select(field => field.Name + "=" + field.Value))}");
        }

        launcher.Report();
        string configFolder = paths.ProviderStateDirectory("claude", thread.Value);
        Console.WriteLine($"config folder: {FolderSize(configFolder)} bytes in {FileCount(configFolder)} files");
        Console.WriteLine($"temp folders naming the thread: {TempFolders(thread.Value).Count}");
        return state is ThreadState.Done or ThreadState.Stopped ? 0 : 1;
    }

    /// <summary>Manual check M4: delete the thread, then count what is left of it. Only counts are printed.</summary>
    private static async Task<int> DeleteAsync(SaffronEngine engine, AppPaths paths, string[] arguments)
    {
        string? id = Option(arguments, "--thread");
        if (id is null)
        {
            Console.Error.WriteLine(Usage.Text);
            return 2;
        }

        string state = paths.ProviderStateDirectory("claude", id);
        List<string> sessions = Directory.Exists(state)
            ? [.. Directory.EnumerateFiles(state, "*.jsonl", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(name => Guid.TryParse(name, out _)).Distinct()]
            : [];
        await engine.Threads.DeleteAsync(new ThreadId(id), CancellationToken.None);
        await engine.StopAsync(CancellationToken.None);

        string logs = Path.Combine(paths.DataDirectory, new LoggingOptions().DirectoryName);
        List<string> needles = [id, .. sessions];
        if (Option(arguments, "--canary") is string canary)
        {
            needles.Add(canary);
        }

        int left = 0;
        foreach (string needle in needles)
        {
            int outsideLogs = FilesContaining(paths.DataDirectory, needle).Count(file => !file.StartsWith(logs, StringComparison.Ordinal));
            int inLogs = FilesContaining(logs, needle).Count;
            string label = needle == id ? "thread id" : sessions.Contains(needle) ? "session id" : "canary";
            Console.WriteLine($"{label}: {outsideLogs} files outside logs, {inLogs} log files");
            left += outsideLogs + (needle == id ? 0 : inLogs);
        }

        int temp = TempFolders(id).Count;
        Console.WriteLine($"temp folders naming the thread: {temp}");
        Console.WriteLine($"scratch folder exists: {Directory.Exists(paths.ScratchDirectory(id))}; config folder exists: {Directory.Exists(state)}");
        Console.WriteLine(left + temp == 0 ? "M4: nothing left" : "M4: SOMETHING IS LEFT");
        return left + temp == 0 ? 0 : 1;
    }

    private static List<string> TempFolders(string threadId)
    {
        List<string> found = [];
        foreach (string root in (string[])["/tmp", Path.TrimEndingDirectorySeparator(Path.GetTempPath())])
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string owner in Directory.GetDirectories(root, "claude-*"))
            {
                try
                {
                    found.AddRange(Directory.GetDirectories(owner, "*" + threadId + "*"));
                }
                catch (UnauthorizedAccessException)
                {
                    // Another account's folder.
                }
            }
        }

        return [.. found.Distinct()];
    }

    private static List<string> FilesContaining(string folder, string needle)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(needle);
        return Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(file => File.ReadAllBytes(file).AsSpan().IndexOf(bytes) >= 0)]
            : [];
    }

    private static long FolderSize(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0;

    private static int FileCount(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count() : 0;

    private static string? Option(string[] arguments, string name)
    {
        int index = Array.IndexOf(arguments, name);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private static async Task<TResult> FirstAsync<T, TResult>(IAsyncEnumerable<T> stream, Func<T, TResult> select)
    {
        await foreach (T value in stream)
        {
            return select(value);
        }

        throw new InvalidOperationException("The stream was empty.");
    }

    /// <summary>The token of this run, in memory. Nothing is read from or written to a keychain.</summary>
    private sealed class MemorySecretStore : ISecretStore
    {
        private readonly Dictionary<SecretKey, string> _items = [];

        public void Put(SecretKey key, string value) => _items[key] = value;

        public Task<SecretPresence> ExistsAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) =>
            Task.FromResult<SecretPresence>(_items.ContainsKey(key) ? new SecretPresent() : new SecretAbsent());

        public Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) =>
            Task.FromResult<SecretReadResult>(_items.TryGetValue(key, out string? value) ? new SecretFound(new SecretText(value)) : new SecretNotFound());

        public Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken)
        {
            _items[key] = value.Reveal();
            return Task.FromResult(SecretStoreProblem.None);
        }

        public Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
        {
            _items.Remove(key);
            return Task.FromResult(SecretStoreProblem.None);
        }
    }

    /// <summary>
    /// Stands between the adapter and the real launcher to see what a test cannot: what the CLI was started with
    /// (argument list and the names of its variables, never a value) and what its init said. With a record file
    /// it also keeps every line the CLI wrote, with the token's value replaced should it ever appear.
    /// </summary>
    private sealed class RecordingLauncher(IProcessLauncher inner, string? recordFile, bool stripToken, string? token) : IProcessLauncher
    {
        private readonly List<string> _report = [];

        public IChildProcess Start(ProcessStart start)
        {
            if (stripToken)
            {
                Dictionary<string, string> environment = new(start.Environment);
                environment.Remove(SpawnContract.TokenVariable);
                start = start with { Environment = environment };
            }

            if (start.Arguments.Count > 1)
            {
                _report.Add("arguments: " + string.Join(' ', start.Arguments.Select(argument => argument.Length == 0 ? "\"\"" : argument)));
                _report.Add("environment names: " + string.Join(' ', start.Environment.Keys.Order(StringComparer.Ordinal)));
            }

            return new Recorded(inner.Start(start), this);
        }

        public void Report()
        {
            foreach (string line in _report)
            {
                Console.WriteLine(line);
            }
        }

        private void Saw(string line)
        {
            string safe = string.IsNullOrEmpty(token) ? line : line.Replace(token, "[redacted]", StringComparison.Ordinal);
            if (recordFile is not null)
            {
                File.AppendAllText(recordFile, safe + "\n");
            }

            if (!safe.Contains("\"subtype\":\"init\"", StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(safe);
                JsonElement root = document.RootElement;
                List<string> facts = [];
                foreach (string name in (string[])["claude_code_version", "tools", "mcp_servers", "skills", "slash_commands", "agents", "plugins", "memory_paths", "apiKeySource", "analytics_disabled", "product_feedback_disabled", "sandbox_enabled"])
                {
                    facts.Add(name + "=" + (root.TryGetProperty(name, out JsonElement value) ? Short(value) : "<absent>"));
                }

                _report.Add("init: " + string.Join("; ", facts));
            }
            catch (JsonException)
            {
                _report.Add("init: not JSON");
            }
        }

        private static string Short(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Array when value.GetArrayLength() == 0 => "[]",
            JsonValueKind.Array => "[" + string.Join(',', value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out JsonElement name) ? name.ToString() : item.ToString())) + "]",
            JsonValueKind.Object => "{" + string.Join(',', value.EnumerateObject().Select(property => property.Name)) + "}",
            _ => value.ToString(),
        };

        private sealed class Recorded(IChildProcess child, RecordingLauncher owner) : IChildProcess
        {
            public bool HasExited => child.HasExited;

            public int Id => child.Id;

            public ValueTask WriteLineAsync(string line, CancellationToken cancellationToken) => child.WriteLineAsync(line, cancellationToken);

            public void CloseInput() => child.CloseInput();

            public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
            {
                string? line = await child.ReadLineAsync(cancellationToken);
                if (line is not null)
                {
                    owner.Saw(line);
                }

                return line;
            }

            public ValueTask<string?> ReadErrorLineAsync(CancellationToken cancellationToken) => child.ReadErrorLineAsync(cancellationToken);

            public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => child.WaitForExitAsync(cancellationToken);

            public void KillTree() => child.KillTree();

            public ValueTask DisposeAsync() => child.DisposeAsync();
        }
    }
}
