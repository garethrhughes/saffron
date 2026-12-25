using System.ComponentModel;
using System.Diagnostics;
using ModelContextProtocol.Client;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;

namespace Saffron.Mcp;

/// <summary>
/// A server that is a program of the user's (feature 0039, AC-12 to AC-15). The process is Saffron's own: a session leader with an environment and a folder of
/// its own, ended by the system if Saffron dies, and on record before it is sent a word.
/// </summary>
/// <param name="environment">What the server's environment is made of.</param>
internal sealed class ProcessSide(ConnectionDefinition definition, IReadOnlyDictionary<string, string> environment, ConnectionHost host) : IServerSide
{
    private readonly RunId _mark = new("connection-" + Guid.NewGuid().ToString("N"));

    private Process? _process;
    private ProcessTree? _tree;
    private ServerTransport? _transport;
    private bool _marked;

    /// <summary>The entries of the connection's project folders this start needed; null until that is known.</summary>
    private volatile IReadOnlyList<string>? _granted;
    private volatile IReadOnlyList<string> _notAllowed = [];

    public string ClientVersion => typeof(ProcessSide).Assembly.GetName().Version?.ToString(3) ?? "0";

    public IReadOnlyList<string> NotAllowed => _notAllowed;

    public int Left { get; private set; }

    public bool HasGone => _process?.HasExited == true;

    public Task Gone => _process!.WaitForExitAsync(CancellationToken.None);

    /// <summary>
    /// Run in the same way, and given no folder of a project's that is no longer allowed. One it was not started with is nothing to it, once that can be told.
    /// </summary>
    public bool Serves(ConnectionDefinition now) =>
        now.RunsAs(definition) && !(_granted ?? definition.ProjectFolders).Except(now.ProjectFolders, StringComparer.Ordinal).Any();

    public void Remember() => _tree?.Remember();

    public void Dispose() => _process?.Dispose();

    /// <summary>Ends the process and everything it started, then takes its record and its folder away.</summary>
    public async Task EndAsync(string code, McpClient? client)
    {
        bool gone = true;
        if (_process is not null)
        {
            Left = await EndProcessAsync(gently: code is ConnectionCodes.Changed or ConnectionCodes.Unavailable, client).ConfigureAwait(false);
            gone = _process.HasExited;
        }

        if (_marked && gone)
        {
            await host.Marks.ForgetAsync(_mark).ConfigureAwait(false);
        }

        // When either can't go, the record stays for the next start's sweep, or the folder for the next start of this connection or of Saffron.
        PrivateFiles.DeleteDirectoryOfAnother(host.Paths.ConnectionDirectory(ConnectionScope.FolderName(definition.Ref)));
    }

    public Task<string?> PrepareAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public async Task<(IServerTransport? Transport, string? Problem)> OpenAsync(IStart start, Action<string> end, CancellationToken stopping)
    {
        string? problem = await StartAsync(start, stopping).ConfigureAwait(false);
        return problem is null ? (_transport = new ServerTransport(_process!.StandardInput.BaseStream, _process.StandardOutput.BaseStream, host.Time, end), null) : (null, problem);
    }

    /// <summary>Starts the process and puts it on record. Null, or why not.</summary>
    private async Task<string?> StartAsync(IStart start, CancellationToken stopping)
    {
        // Here, on a thread of its own: a folder of PATH can be on a network that does not answer.
        string? path = environment.GetValueOrDefault(ConnectionEnvironment.PathVariable);
        if (CommandPath.Find(definition.Command, path) is not string program)
        {
            return ConnectionCodes.CommandNotFound;
        }

        string folder = host.Paths.ConnectionDirectory(ConnectionScope.FolderName(definition.Ref));
        try
        {
            PrivateFiles.CreateDirectory(host.Paths.ConnectionRoot);
            PrivateFiles.DeleteDirectoryOfAnother(folder);
            PrivateFiles.CreateDirectory(folder);
            ConnectionValuesRead read = await start.ValuesAsync().ConfigureAwait(false);
            if (read.Problem is string missing)
            {
                return missing;
            }

            Dictionary<string, string> values = read.Values.ToDictionary(value => value.Key, value => value.Value.Reveal(), StringComparer.Ordinal);
            ProgramVerdict verdict = ProgramRule.Check(
                program, definition.Arguments, definition.ProjectFolders, [.. values.Values], environment.GetValueOrDefault("HOME"), folder, path, host.Agents, host.OpenRegular);
            _granted = verdict.Granted;
            _notAllowed = verdict.NotAllowed;
            if (verdict.Refusal is string refused)
            {
                return refused;
            }

            // Last of all: reading the values can have waited for the user.
            if (await start.LastLookAsync(stopping).ConfigureAwait(false) is string notNow)
            {
                return notNow;
            }

            _process = StartProcess(program, folder, values);
        }
        catch (OperationCanceledException)
        {
            // It is being ended, and that has its own code.
            return ConnectionCodes.NotStarted;
        }
        catch (Exception failure) when (failure is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            return ConnectionCodes.NotStarted;
        }

        // Read and thrown away (AC-14): it can hold anything, and a server whose error output nobody reads stops when the pipe is full.
        LooseEnds.Forget(_process.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None));
        if (host.Processes.BootId is not string boot || host.Processes.Read(_process.Id) is not ProcessFacts facts)
        {
            return _process.HasExited ? ConnectionCodes.Ended : ConnectionCodes.NotRecorded;
        }

        _tree = new ProcessTree(host.Processes, _process.Id, facts.UserId, facts.StartTicks);
        try
        {
            await host.Marks.NoteAsync(new ProcessMark(_mark, _process.Id, _process.Id, facts.StartTicks, boot), stopping).ConfigureAwait(false);
            _marked = true;
        }
        catch (Exception)
        {
            // Whatever stopped the write, a process no sweep would find is not kept. The row may be there all the same.
            _marked = true;
            return ConnectionCodes.NotRecorded;
        }

        return null;
    }

    /// <param name="values">The one place they go: into the process's environment, before what Saffron sets, which none of them replaces (feature 0040, AC-13 and AC-16).</param>
    private Process StartProcess(string program, string folder, IReadOnlyDictionary<string, string> values)
    {
        ProcessStartInfo info = new(program, definition.Arguments)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,

            // As the runtime's CLI (ADR 0025, point 9): a session leader, so its session and group are its pid; ended by the system when
            // Saffron ends, however it ends.
            StartDetached = true,

            // Its three streams and nothing else Saffron has open.
            InheritedHandles = [],
        };
        if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
        {
            info.KillOnParentExit = true;
        }
        else
        {
            throw new PlatformNotSupportedException("A server that would outlive Saffron is not started.");
        }

        info.Environment.Clear();
        foreach ((string name, string value) in values)
        {
            info.Environment[name] = value;
        }

        foreach (string name in ConnectionEnvironment.Names)
        {
            if (environment.TryGetValue(name, out string? value))
            {
                info.Environment[name] = value;
            }
        }

        // What the server starts by name is not Saffron's to check, so it finds none where agents write. No PATH, not an empty one: that
        // is the folder the program is in.
        if (environment.TryGetValue(ConnectionEnvironment.PathVariable, out string? path))
        {
            string kept = ProgramRule.WithoutAgentFolders(path, host.Agents);
            _ = info.Environment.Remove(ConnectionEnvironment.PathVariable);
            if (kept.Length > 0)
            {
                info.Environment[ConnectionEnvironment.PathVariable] = kept;
            }
        }

        return Process.Start(info) ?? throw new InvalidOperationException("No process was started.");
    }

    /// <summary>
    /// How many processes were still there after the server's own was gone. <paramref name="gently"/>: its input is closed first, which the
    /// protocol says ends a server, and it has a moment to finish what it was writing.
    /// </summary>
    private async Task<int> EndProcessAsync(bool gently, McpClient? client)
    {
        if (gently && client is not null && !_process!.HasExited)
        {
            // While it is there to have them: a child of one that has ended is nobody's.
            _tree!.Remember();
            if (_transport!.CloseInput())
            {
                await LooseEnds.WithinAsync(_process.WaitForExitAsync(CancellationToken.None), ConnectionLimits.Close, host.Time).ConfigureAwait(false);
            }
        }

        if (!_process!.HasExited)
        {
            if (_tree is null)
            {
                _process.Kill(entireProcessTree: true);
            }
            else
            {
                _tree.Kill();
            }

            await LooseEnds.WithinAsync(_process.WaitForExitAsync(CancellationToken.None), ConnectionLimits.End, host.Time).ConfigureAwait(false);
        }

        int left = _tree?.Sweep() ?? 0;
        if (client is not null)
        {
            // Its last words first: an answer already in the pipe when the server went is still an answer.
            await LooseEnds.WithinAsync(client.Completion, ConnectionLimits.End, host.Time).ConfigureAwait(false);
            await LooseEnds.WithinAsync(client.DisposeAsync().AsTask(), ConnectionLimits.End, host.Time).ConfigureAwait(false);
        }

        return left;
    }
}
