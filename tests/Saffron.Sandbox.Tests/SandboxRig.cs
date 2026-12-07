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
    public SandboxRig()
    {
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
        Sandbox = new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance);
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
    public static List<ProcessExitHandle> Watch(string tag)
    {
        List<ProcessExitHandle> watched = [];
        foreach (int pid in Running(tag))
        {
            ProcessExitHandle? handle = ProcessExit.Watch(pid);
            if (handle is null)
            {
                continue;
            }

            if (Holds(pid, tag))
            {
                watched.Add(handle);
            }
            else
            {
                handle.Dispose();
            }
        }

        return watched;
    }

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
    public static List<int> Running(string tag)
    {
        List<int> found = [];
        foreach (string folder in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(folder), out int pid) || pid == Environment.ProcessId)
            {
                continue;
            }

            if (Holds(pid, tag))
            {
                found.Add(pid);
            }
        }

        return found;
    }

    /// <summary>True when the command line of <paramref name="pid"/> holds <paramref name="tag"/> (a process that has ended has none).</summary>
    private static bool Holds(int pid, string tag)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/cmdline").Contains(tag, StringComparison.Ordinal);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Gone, or not ours.
            return false;
        }
    }

    public void Dispose()
    {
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
