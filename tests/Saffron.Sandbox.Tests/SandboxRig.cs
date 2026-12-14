using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// A folder for one probe test: a repository to work in (a My checkout: its <c>.git</c> read-only), and a stand-in for
/// Saffron's data folder holding a database file and a snapshot store, which a command must not see (R-052).
/// </summary>
internal sealed class SandboxRig : IDisposable
{
    private readonly List<string> _tags = [];

    /// <param name="inSandbox">Whether the tests run inside Saffron's sandbox (feature 0023, AC-13): the rig is then refused.</param>
    /// <param name="hideSharedFolders">
    /// As every command is (ADR 0067, point 2, as built), <c>/var/tmp</c>, where the rig lives, is hidden. False for a probe
    /// that must see the rig's data folder hidden by its own rule, not by <c>/var/tmp</c>'s.
    /// </param>
    public SandboxRig(bool? inSandbox = null, bool hideSharedFolders = true)
    {
        InSandbox.Refuse(inSandbox ?? InSandbox.Now);
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists(LinuxCommandSandbox.BwrapPath), "bwrap is not installed at " + LinuxCommandSandbox.BwrapPath + ".");
        // Not under /tmp, which every sandbox replaces with its own: the data folder must be hidden by its own rule for
        // F2 and R052 to test it (review M3). Not under the home folder either.
        Root = Path.Combine("/var/tmp", "saffron-sandbox-" + Guid.NewGuid().ToString("N"));
        Work = Path.Combine(Root, "work");
        Data = Path.Combine(Root, "data");
        Database = Path.Combine(Data, "saffron.db");
        Snapshots = Path.Combine(Data, "snapshots", "t");
        Directory.CreateDirectory(Work);
        Directory.CreateDirectory(Snapshots);
        File.WriteAllText(Database, "not a database");
        File.WriteAllText(Path.Combine(Work, "hello.txt"), "hello\n");
        Git(Work, "init", "-q");
        Git(Work, "add", ".");
        Git(Work, "-c", "user.name=probe", "-c", "user.email=probe@invalid", "commit", "-qm", "init");
        Git(Snapshots, "init", "-q", "--bare");
        Sandbox = hideSharedFolders
            ? new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance)
            : new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, HostSocketSources.System with { SharedFolderCandidates = [] });
        Runner = new CommandRunner(Sandbox, NullLogger.Instance);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Policy = CommandPolicy.For(Work, [Path.Combine(Work, ".git")], home, Data, Path.Combine(Work, ".git"), Work);
    }

    public string Root { get; }

    public string Work { get; }

    public string Data { get; }

    public string Database { get; }

    public string Snapshots { get; }

    public LinuxCommandSandbox Sandbox { get; }

    public CommandRunner Runner { get; }

    public SandboxPolicy Policy { get; }

    public Task<CommandResult> ShAsync(string command) =>
        Runner.RunAsync(Policy, command, Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

    /// <summary>Only turns a process that never ends into a failure; nothing waits it out to let something catch up.</summary>
    public static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Issue #19: a watch on every host process whose command line holds <paramref name="tag"/> now, each opened while it
    /// still holds the tag (a pid reused after it ended is never watched).
    /// </summary>
    public static List<ProcessExitHandle> Watch(string tag) => ProcessExit.WatchTagged(tag);

    /// <summary>Completes when every process in <paramref name="watched"/> has ended, on the kernel's signal; fails when one does not.</summary>
    public static async Task EndedAsync(List<ProcessExitHandle> watched)
    {
        try
        {
            await ProcessExit.WhenAllEndedAsync(watched, HangGuard);
        }
        finally
        {
            watched.ForEach(handle => handle.Dispose());
        }
    }

    /// <summary>Every host process that holds <paramref name="tag"/> now has ended (or ends): fails when one does not.</summary>
    public static Task GoneAsync(string tag) => EndedAsync(Watch(tag));

    /// <summary>The pids of host processes whose command line holds <paramref name="tag"/>.</summary>
    public static List<int> Running(string tag) => ProcessExit.Tagged(tag);

    /// <summary>
    /// A tag unique to this test for the processes it starts: whatever still holds it when the test ends, passed or
    /// failed, is killed then, so a held command never outlives its test (corrections-log pattern 9).
    /// </summary>
    public string NewTag(string prefix)
    {
        string tag = prefix + Guid.NewGuid().ToString("N")[..8];
        _tags.Add(tag);
        return tag;
    }

    public void Dispose()
    {
        _tags.ForEach(ProcessExit.KillTagged);
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A temp folder left behind.
        }
    }

    public static void Git(string folder, params string[] arguments)
    {
        ProcessStartInfo info = new("git") { UseShellExecute = false, WorkingDirectory = folder };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info)!;
        process.WaitForExit();
    }
}
