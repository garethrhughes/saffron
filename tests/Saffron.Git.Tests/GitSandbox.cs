using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Files;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Throwaway repositories in a temporary folder, made with plain git (the test's own, not Saffron's), and a
/// <see cref="GitTool"/> whose home is an empty folder there, so the user's own git configuration plays no part.
/// </summary>
public sealed class GitSandbox : IDisposable
{
    public const string Identity = "user.name=Saffron Test";
    public const string Email = "user.email=test@example.invalid";

    public GitSandbox()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Saffron's git is built and run on Linux in slice 2c.");
        Root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-git-").FullName)!;
        Home = Combine("home");
        Directory.CreateDirectory(Home);
        Markers = Combine("markers");
        Directory.CreateDirectory(Markers);
        PathValue = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
    }

    public string Root { get; }

    public string Home { get; }

    /// <summary>Where a hostile repository's programs leave a file when they run.</summary>
    public string Markers { get; }

    public string PathValue { get; }

    public CapturingLogger<GitTool> Logger { get; } = new();

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>Saffron's git, resolved, with this sandbox's home. <paramref name="testVariables"/> are added for the test only.</summary>
    public async Task<GitTool> ToolAsync(IReadOnlyDictionary<string, string>? testVariables = null, Func<GitOptions, GitOptions>? change = null)
    {
        GitOptions options = new()
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = PathValue, ["HOME"] = Home },
            TestVariables = testVariables,
        };
        GitTool tool = new(change?.Invoke(options) ?? options, new StatxFileIdentityReader(), Logger);
        await tool.ResolveAsync(Token);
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

    public (int Exit, string Output, string Error) PlainGit(string folder, params string[] arguments)
    {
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
    public string MarkerScript(string marker)
    {
        string body = marker.StartsWith("filter-", StringComparison.Ordinal) ? "cat\n" : "exit 0\n";
        string script = Combine("bin", marker + ".sh");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, $"#!/bin/sh\ntouch '{Path.Combine(Markers, marker)}'\n" + body);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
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
