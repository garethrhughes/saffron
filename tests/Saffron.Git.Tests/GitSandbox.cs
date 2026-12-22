using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Platform.Linux.Files;
using Saffron.Testing;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Throwaway repositories in a temporary folder, made with plain git (the test's own, not Saffron's), and a
/// <see cref="GitTool"/> whose home and system configuration are empty and there, so neither the user's own git configuration nor the
/// machine's (a git-lfs installed for everyone sets a filter in it) plays a part.
/// </summary>
public sealed class GitSandbox : IDisposable
{
    public const string Identity = "user.name=Saffron Test";
    public const string Email = "user.email=test@example.invalid";

    /// <param name="inSandbox">Whether the tests run inside Saffron's sandbox (feature 0023, AC-13): the real git is then refused.</param>
    public GitSandbox(bool? inSandbox = null)
    {
        InSandbox.Refuse(inSandbox ?? InSandbox.Now);
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Saffron's git is built and run on Linux in slice 2c.");
        Root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-git-").FullName)!;
        Home = Combine("home");
        Directory.CreateDirectory(Home);
        Markers = Combine("markers");
        Directory.CreateDirectory(Markers);
        SystemConfiguration = Combine("system.gitconfig");
        File.WriteAllText(SystemConfiguration, string.Empty);
        PathValue = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
    }

    public string Root { get; }

    public string Home { get; }

    /// <summary>Where a hostile repository's programs leave a file when they run.</summary>
    public string Markers { get; }

    public string PathValue { get; }

    /// <summary>What Saffron's git reads as the system's configuration, where it reads one: empty until a test writes it.</summary>
    public string SystemConfiguration { get; }

    public CapturingLogger<GitTool> Logger { get; } = new();

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary><paramref name="path"/> as <c>~name/../..</c>: git finds that user's home in the password database, not from <c>HOME</c>.</summary>
    public static string ByUserName(string path)
    {
        string home = File.ReadLines("/etc/passwd").Select(line => line.Split(':')).First(user => user[0] == Environment.UserName)[5];
        return "~" + Environment.UserName + "/" + Path.GetRelativePath(FolderPaths.Resolved(home)!, path);
    }

    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>Saffron's git, resolved, with this sandbox's home. <paramref name="testVariables"/> are added for the test only.</summary>
    public async Task<GitTool> ToolAsync(IReadOnlyDictionary<string, string>? testVariables = null, Func<GitOptions, GitOptions>? change = null, GitConsent? consent = null)
    {
        GitOptions options = new()
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = PathValue, ["HOME"] = Home },
            TestVariables = new Dictionary<string, string>(testVariables ?? new Dictionary<string, string>()) { ["GIT_CONFIG_SYSTEM"] = SystemConfiguration },
        };
        GitTool tool = new(change?.Invoke(options) ?? options, new StatxFileIdentityReader(), Logger);
        await tool.ResolveAsync(consent, Token);
        return tool;
    }

    /// <summary>A repository with one committed file on <c>main</c>.</summary>
    public string Repository(string name = "repo")
    {
        string folder = Combine(name);
        Directory.CreateDirectory(folder);
        Git(folder, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(folder, "README.md"), "hello\n");
        Commit(folder, "first");
        return folder;
    }

    /// <summary>
    /// Skips the test on a git older than <paramref name="major"/>.<paramref name="minor"/>, which lacks <paramref name="what"/>. Never on
    /// CI, whose git has it: there an old one fails the test.
    /// </summary>
    public void NeedsGit(int major, int minor, string what)
    {
        string said = Git(Root, "--version").Trim();
        string[] parts = said.Split(' ')[2].Split('.');
        Version have = new(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
        bool onCi = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        Assert.SkipUnless(onCi || have >= new Version(major, minor), $"Needs git {major}.{minor} or later ({what}); this is {said}.");
    }

    public void Commit(string folder, string message)
    {
        Git(folder, "add", "-A");
        Git(folder, "-c", Identity, "-c", Email, "commit", "-q", "--allow-empty", "-m", message);
    }

    /// <summary>Plain git, the test's own: the inherited environment dropped, an empty home, no system configuration. Throws on failure.</summary>
    public string Git(string folder, params string[] arguments)
    {
        (int exit, string output, string error) = PlainGit(folder, arguments);
        return exit == 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
    }

    public (int Exit, string Output, string Error) PlainGit(string folder, params string[] arguments) => PlainGitWith(new Dictionary<string, string>(), folder, arguments);

    /// <summary>Plain git with more variables in its environment (a private index, for a control).</summary>
    public (int Exit, string Output, string Error) PlainGitWith(IReadOnlyDictionary<string, string> variables, string folder, params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(variables);
        ProcessStartInfo start = new("git") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(folder);
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        start.Environment["PATH"] = PathValue;
        start.Environment["HOME"] = Home;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["LC_ALL"] = "C";
        foreach ((string name, string value) in variables)
        {
            start.Environment[name] = value;
        }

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

    /// <summary>
    /// Where a thread's snapshots of a main checkout go (feature 0005): a store and a private index in this sandbox's own
    /// data folder, as the app's data folder holds them.
    /// </summary>
    public SnapshotPlace Place(string repository, string thread = "t1", string scope = "") => new(
        thread, Combine("data", "snapshots", thread, "store.git"), Combine("data", "snapshots", thread, "index"), repository,
        Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), scope);

    /// <summary>The same for a linked worktree of <paramref name="repository"/> at <paramref name="worktree"/>.</summary>
    public SnapshotPlace WorktreePlace(string repository, string worktree, string thread = "t1") => new(
        thread, Combine("data", "snapshots", thread, "store.git"), Combine("data", "snapshots", thread, "index"), worktree,
        Path.Combine(repository, ".git", "worktrees", Path.GetFileName(worktree)), Path.Combine(repository, ".git"), string.Empty);

    /// <summary>Plain git reading a thread's store by name. Throws on failure.</summary>
    public string StoreGit(SnapshotPlace place, params string[] arguments) => Git(Root, ["--git-dir=" + place.StoreDirectory, .. arguments]);

    /// <summary>The paths in a commit's or a tree's whole tree, each with its mode and blob: <c>mode blob path</c>.</summary>
    public IReadOnlyList<string> TreeOf(SnapshotPlace place, string treeish) =>
        [.. StoreGit(place, "ls-tree", "-r", "-z", treeish).Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            string[] parts = line.Split('\t', 2);
            string[] meta = parts[0].Split(' ');
            return meta[0] + " " + meta[2] + " " + parts[1];
        })];

    /// <summary>The paths in a tree, sorted as git sorts them.</summary>
    public IReadOnlyList<string> PathsOf(SnapshotPlace place, string treeish) => [.. TreeOf(place, treeish).Select(line => line.Split(' ', 3)[2])];

    /// <summary>The id git gives a file's bytes as they are on disk, with no conversion: equal to a snapshot's blob only when the snapshot is byte-exact.</summary>
    public string BlobIdOf(string file) => Git(Root, "hash-object", "--no-filters", "--", file).Trim();

    /// <summary>A capture and its snapshot commit in one, as the engine does them.</summary>
    public static async Task<(TreeCapture Capture, string Commit)> SnapshotAsync(GitTool tool, SnapshotPlace place, int number, string? parent = null, string kind = SnapshotKinds.AfterTurn)
    {
        TreeCapture capture = await tool.CaptureTreeAsync(place, Token);
        string commit = await tool.WriteSnapshotAsync(place, number, kind, capture.Tree, parent, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000 + number), Token);
        return (capture, commit);
    }

    /// <summary>
    /// Writes a program this process, or a git it starts, is about to run. A child writes it, not this process: a file
    /// this process has open for writing is also open in every child another test forks at that moment, until that child
    /// execs, and running the file meanwhile fails with "Text file busy". That failed a stand-in git's version run about
    /// once in twenty times under load (feature 0005, X2d-I2).
    /// </summary>
    public static void WriteExecutable(string path, string text)
    {
        ProcessStartInfo start = new("/bin/sh") { RedirectStandardInput = true, UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("cat > \"$1\" && chmod 700 \"$1\"");
        start.ArgumentList.Add("sh");
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start)!;
        process.StandardInput.Write(text);
        process.StandardInput.Close();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)) || process.ExitCode != 0)
        {
            throw new InvalidOperationException("The executable could not be written.");
        }
    }

    /// <summary>
    /// A shell script that leaves <paramref name="marker"/> in <see cref="Markers"/>; a filter's passes its input through.
    /// Written at <paramref name="at"/> (a hook's place) when given.
    /// </summary>
    public string MarkerScript(string marker, string? at = null)
    {
        string body = marker.StartsWith("filter-", StringComparison.Ordinal) ? "cat\n" : "exit 0\n";
        string script = at ?? Combine("bin", marker + ".sh");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        WriteExecutable(script, $"#!/bin/sh\ntouch '{Path.Combine(Markers, marker)}'\n" + body);
        return script;
    }

    public IReadOnlyList<string> MarkersLeft() => [.. Directory.GetFiles(Markers).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            // A test may leave a folder read-only (an agent's plant); the sandbox goes whatever the test did.
            foreach (DirectoryInfo folder in new DirectoryInfo(Root).EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true }).Where(folder => folder.LinkTarget is null))
            {
                folder.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            }

            Directory.Delete(Root, recursive: true);
        }
    }
}

/// <summary>Every log line, rendered, so a test can search them for what must never be logged.</summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<(EventId Id, string Text)> _lines = new();

    public IReadOnlyList<(EventId Id, string Text)> Lines => [.. _lines];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _lines.Enqueue((eventId, formatter(state, exception)));
    }
}
