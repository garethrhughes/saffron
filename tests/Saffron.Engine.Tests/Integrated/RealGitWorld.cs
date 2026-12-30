using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Changes;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Git;
using Saffron.Platform.Linux.Files;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// The three streams of slice 2d together (feature 0005, section 14.1): the engine, a real SQLite file, the fake
/// provider, and Saffron's real git against a real repository in a temporary folder. Nothing here stands in for git:
/// what a test sees of a snapshot or a diff is what the app would record and show. The repository is made with plain
/// git (the test's own), with an empty home, so the developer's own configuration plays no part.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class RealGitWorld : IAsyncDisposable
{
    public const string Identity = "user.name=Saffron Test";
    public const string Email = "user.email=test@example.invalid";

    private readonly Func<GitOptions, GitOptions>? _change;
    private readonly SnapshotWorld _world;

    /// <param name="change">Changes the options Saffron's git is made with: a stand-in git, for a test that needs git to die or to wait.</param>
    /// <param name="wrapStore">Stands between the engine and its store, as <see cref="EngineFixture.WrapStore"/>.</param>
    /// <param name="realDetector">Saffron finds the projects and their commands itself.</param>
    /// <param name="time">The engine's clock: a manual one for the waits of feature 0036; the system's by default.</param>
    public RealGitWorld(
        Func<GitOptions, GitOptions>? change = null, ChangesOptions? changes = null, Func<Saffron.Core.Storage.IThreadStore, Saffron.Core.Storage.IThreadStore>? wrapStore = null,
        TimeProvider? time = null, bool realDetector = false)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Saffron's git is built and run on Linux in slice 2d.");
        _change = change;
        Fixture = new EngineFixture(time) { RealGit = MakeGit, RealFiles = new StatxFileIdentityReader(), WrapStore = wrapStore, RealCommandDetector = realDetector };
        if (changes is not null)
        {
            Fixture.Changes = changes;
        }

        _world = new SnapshotWorld(Fixture);
        Root = FolderPaths.Resolved(Fixture.Root)!;
        Home = Path.Combine(Root, "home");
        Directory.CreateDirectory(Home);
        Markers = Path.Combine(Root, "markers");
        Directory.CreateDirectory(Markers);
        Repository = Path.Combine(Root, "projects", "saffron-project");
        PathValue = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
    }

    public EngineFixture Fixture { get; }

    public string Root { get; }

    /// <summary>The home Saffron's git and the test's own git are given: empty unless a test plants a configuration there.</summary>
    public string Home { get; }

    /// <summary>Where a hostile repository's programs leave a file when they run.</summary>
    public string Markers { get; }

    /// <summary>The user's repository: one commit on <c>main</c>.</summary>
    public string Repository { get; }

    public string PathValue { get; }

    public string ProjectId { get; private set; } = string.Empty;

    /// <summary>The real tool the engine was last made with.</summary>
    public GitTool Git { get; private set; } = null!;

    public IThreadService Threads => Fixture.Engine.Threads;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => Fixture.DisposeAsync();

    /// <summary>Makes the repository (<c>README.md</c>, <c>src/a.txt</c>, <c>gone.txt</c>, and a <c>.gitignore</c> for <c>*.log</c> and <c>ignored/</c>), without starting anything.</summary>
    public void MakeRepository()
    {
        Directory.CreateDirectory(Path.Combine(Repository, "src"));
        PlainGit(Repository, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(Repository, "README.md"), "hello\n");
        File.WriteAllText(Path.Combine(Repository, "src", "a.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(Repository, "gone.txt"), "soon gone\n");
        File.WriteAllText(Path.Combine(Repository, ".gitignore"), "*.log\nignored/\n");
        Commit("first");
    }

    public void Commit(string message)
    {
        PlainGit(Repository, "add", "-A");
        PlainGit(Repository, "-c", Identity, "-c", Email, "commit", "-q", "--allow-empty", "-m", message);
    }

    /// <summary>Starts the engine and opens <paramref name="folder"/> (by default the repository) as the project.</summary>
    public async Task StartAsync(string? folder = null)
    {
        await Fixture.StartAsync();
        ProjectId = (await Fixture.Engine.Workspace.AddProjectAsync(folder ?? Repository, Token)).ShouldBeOfType<ProjectAdded>().ProjectId;
        _world.Use(ProjectId, folder ?? Repository);
    }

    public FakeTurn Editing(Action<string> act) => _world.Editing(act);

    public FakeTurn Acting(Action<string> act) => _world.Acting(act);

    public Task<ThreadId> RunAsync(Placement placement, string text = "Hello", ThreadState state = ThreadState.Done) => _world.RunAsync(placement, text, state);

    public Task<ThreadId> BeginAsync(Placement placement, string text = "Hello") => _world.BeginAsync(placement, text);

    public Task SendAsync(ThreadId thread, int turn, string text = "More", ThreadState state = ThreadState.Done) => _world.SendAsync(thread, turn, text, state);

    public Task<List<Saffron.Core.Threads.SnapshotPayload>> AttemptsAsync(ThreadId thread, int attempts) => _world.AttemptsAsync(thread, attempts);

    public Task<IReadOnlyList<SnapshotRecord>> RowsAsync(ThreadId thread, int attempts) => _world.RowsAsync(thread, attempts);

    public Task<Saffron.Contracts.Changes.ChangesSnapshot> ListAsync(ThreadId thread, Saffron.Contracts.Changes.ChangesScope scope) => _world.ListAsync(thread, scope);

    public Task<List<Saffron.Contracts.Changes.FileDiffBatch>> OpenAsync(ThreadId thread, Saffron.Contracts.Changes.ChangesScope scope, string fileId) => _world.OpenAsync(thread, scope, fileId);

    public string WorkingDirectory(ThreadId thread) => _world.WorkingDirectory(thread);

    /// <summary>The same, read while no engine has the database open or after it closed.</summary>
    public string WorkingDirectoryOf(ThreadId thread) => _world.WorkingDirectory(thread);

    /// <summary>The thread's snapshot folder in the data folder: <c>store.git</c> and <c>index</c>.</summary>
    public string SnapshotFolder(ThreadId thread) => Fixture.Paths.SnapshotDirectory(thread.Value);

    public string Store(ThreadId thread) => Path.Combine(SnapshotFolder(thread), "store.git");

    /// <summary>Plain git reading a thread's store by name. Throws on failure.</summary>
    public string StoreGit(ThreadId thread, params string[] arguments) => PlainGit(Root, ["--git-dir=" + Store(thread), .. arguments]);

    /// <summary>Plain git, the test's own: the inherited environment dropped, this world's home, no system configuration. Throws on failure.</summary>
    public string PlainGit(string folder, params string[] arguments)
    {
        (int exit, string output, string error) = TryPlainGit(folder, arguments);
        return exit == 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
    }

    public (int Exit, string Output, string Error) TryPlainGit(string folder, params string[] arguments)
    {
        ProcessStartInfo start = TestGit.Call(["-C", folder, .. arguments]);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.RedirectStandardInput = true;
        start.Environment.Clear();
        start.Environment["PATH"] = PathValue;
        start.Environment["HOME"] = Home;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["LC_ALL"] = "C";
        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Plain git did not finish in 30 s.");
        }

        return (process.ExitCode, output.Result, error.Result);
    }

    /// <summary>A shell script that leaves <paramref name="marker"/> in <see cref="Markers"/>; a filter's passes its input through.</summary>
    public string MarkerScript(string marker, string? at = null)
    {
        string body = marker.StartsWith("filter-", StringComparison.Ordinal) ? "cat\n" : "exit 0\n";
        string script = at ?? Path.Combine(Root, "bin", marker + ".sh");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        StandInExecutable.Write(script, $"#!/bin/sh\ntouch '{Path.Combine(Markers, marker)}'\n" + body);
        return script;
    }

    private GitTool MakeGit(ILoggerFactory loggers)
    {
        GitOptions options = new() { PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = PathValue, ["HOME"] = Home } };
        Git = new GitTool(_change?.Invoke(options) ?? options, new StatxFileIdentityReader(), loggers.CreateLogger<GitTool>());
        return Git;
    }
}
