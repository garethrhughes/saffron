using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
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

    /// <summary>Waits up to ten seconds for no host process to hold <paramref name="tag"/>; true when none does.</summary>
    public static async Task<bool> GoneAsync(string tag)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (Running(tag).Count > 0)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(10))
            {
                return false;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        return true;
    }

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

            try
            {
                if (File.ReadAllText(Path.Combine(folder, "cmdline")).Contains(tag, StringComparison.Ordinal))
                {
                    found.Add(pid);
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Gone, or not ours.
            }
        }

        return found;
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
