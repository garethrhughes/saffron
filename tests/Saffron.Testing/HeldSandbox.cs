using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Saffron.Testing;

/// <summary>
/// A process of a sandbox whose parent is outside it, and stopped: killed with the rest, it stays until that parent is gone, and the
/// sandbox's first process with it (pid_namespaces(7)).
/// </summary>
[SupportedOSPlatform("linux")]
public sealed partial class HeldSandbox : IDisposable
{
    private const nuint OwningUserNamespace = 0xb701;
    private const int SignalStop = 19;
    private const int ByProcess = 1;
    private const int HasStopped = 2;

    private readonly Process _parent;
    private readonly int _child;

    private HeldSandbox(Process parent, int child) => (_parent, _child) = (parent, child);

    /// <summary>It is there, ended or not.</summary>
    public bool IsThere => Directory.Exists($"/proc/{_child}");

    /// <summary>Enters the sandbox of the process whose command line holds <paramref name="tag"/>.</summary>
    public static async Task<HeldSandbox> EnterAsync(string tag, CancellationToken cancellationToken)
    {
        string ours = new FileInfo("/proc/self/ns/pid").LinkTarget!;
        int target = Directory.EnumerateDirectories("/proc").Select(Path.GetFileName).Where(name => int.TryParse(name, out int _)).Select(name => int.Parse(name!, CultureInfo.InvariantCulture))
            .First(pid => Read($"/proc/{pid}/cmdline").Contains(tag, StringComparison.Ordinal) && new FileInfo($"/proc/{pid}/ns/pid").LinkTarget is string its && its != ours);
        using SafeFileHandle processes = File.OpenHandle($"/proc/{target}/ns/pid");
        using SafeFileHandle users = new(ioctl(processes, OwningUserNamespace), ownsHandle: true);
        if (users.IsInvalid)
        {
            throw new InvalidOperationException($"The sandbox's user namespace could not be opened (errno {Marshal.GetLastPInvokeError()}).");
        }

        ProcessStartInfo start = new(
            "/usr/bin/nsenter",
            [$"--user=/proc/self/fd/{users.DangerousGetHandle()}", $"--pid=/proc/self/fd/{processes.DangerousGetHandle()}", "--preserve-credentials", "sh", "-c", "echo in; exec sleep infinity"])
        {
            RedirectStandardOutput = true,
            KillOnParentExit = true,
            InheritedHandles = [users, processes],
        };
        Process parent = Process.Start(start)!;
        if (await parent.StandardOutput.ReadLineAsync(cancellationToken) != "in")
        {
            parent.Kill();
            throw new InvalidOperationException("The sandbox could not be entered.");
        }

        int child = int.Parse(Read($"/proc/{parent.Id}/task/{parent.Id}/children").Trim(), CultureInfo.InvariantCulture);
        // Sent is not stopped yet: until it is, it could still see its child end, and nothing would be held.
        if (kill(parent.Id, SignalStop) != 0 || waitid(ByProcess, parent.Id, IntPtr.Zero, HasStopped) != 0)
        {
            throw new InvalidOperationException($"The process outside could not be stopped (errno {Marshal.GetLastPInvokeError()}).");
        }

        return new HeldSandbox(parent, child);
    }

    /// <summary>With its parent gone, the system ends it for good.</summary>
    public void LetGo() => _parent.Kill();

    public void Dispose()
    {
        _parent.Kill();
        _parent.Dispose();
    }

    private static string Read(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static partial int ioctl(SafeFileHandle descriptor, nuint request);

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static partial int kill(int process, int signal);

    [LibraryImport("libc", EntryPoint = "waitid", SetLastError = true)]
    private static partial int waitid(int kind, int process, IntPtr information, int options);
}
