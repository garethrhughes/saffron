using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Core.Diagnostics;
using Saffron.Core.Shells;
using Saffron.Platform.Linux.Processes;

namespace Saffron.Platform.Linux.Shells;

/// <summary>Core's <see cref="IShellHost"/> on Linux (feature 0045, AC-2, AC-3): a pseudo-terminal and <c>posix_spawn</c>, with no program of Saffron's in between.</summary>
/// <param name="environment">Read once as the head starts; null when it couldn't be, and then no shell starts.</param>
public sealed class LinuxShellHost(ShellEnvironment? environment, TimeProvider time) : IShellHost
{
    private const int CannotRunFormat = 8;
    private const string Bash = "bash";
    private const string Fish = "fish";

    private static readonly string[] NotShells = ["nologin", "false"];

    private readonly Lock _gate = new();
    private readonly List<LinuxShellProcess> _notReaped = [];

    public bool IsSupported => true;

    public ShellAccount? ReadAccount() => ShellNative.ReadAccount() is { } account ? new ShellAccount(account.Home, account.Shell) : null;

    public ShellStartResult Start(ShellStart start) => Start(start, []);

    /// <summary>For tests: bash and fish without anyone's start-up files.</summary>
    internal ShellStartResult Start(ShellStart start, IReadOnlyList<string> arguments)
    {
        ReapWhatEnded();
        if (environment is null)
        {
            return Refused(ShellRefusal.EnvironmentUnreadable);
        }

        if (start.Shell.Length == 0)
        {
            return Refused(ShellRefusal.NoShellInAccount);
        }

        string name = Path.GetFileName(start.Shell);
        if (!Path.IsPathRooted(start.Shell) || ShellNative.FileAt(start.Shell) is not FolderId program || !ShellNative.MayRun(start.Shell))
        {
            return Refused(NotShells.Contains(name) ? ShellRefusal.ShellNotAllowed : ShellRefusal.ShellMissing);
        }

        string realName = RealName(start.Shell);
        if (NotShells.Contains(name) || NotShells.Contains(realName))
        {
            return Refused(ShellRefusal.ShellNotAllowed);
        }

        int folder = ShellNative.OpenFolder(start.Folder);
        if (folder < 0)
        {
            // Something is there, and it is no folder: a link, which isn't followed, is that too.
            return Refused(Marshal.GetLastPInvokeError() is ShellNative.NotADirectory or ShellNative.TooManyLinks ? ShellRefusal.FolderChanged : ShellRefusal.FolderGone);
        }

        try
        {
            // Of the folder that is open, which is the one the shell starts in, whatever its name leads to by then.
            return ShellNative.Identity(folder) != start.FolderId ? Refused(ShellRefusal.FolderChanged)
                : !ShellNative.MayEnter(folder) ? Refused(ShellRefusal.FolderGone)
                : Start(start, arguments, name, KindOf(name, realName), program, folder);
        }
        finally
        {
            ShellNative.Close(folder);
        }
    }

    private ShellStartResult Start(ShellStart start, IReadOnlyList<string> arguments, string name, ShellKind kind, FolderId program, int folder)
    {
        int master = ShellNative.OpenTerminal();
        if (master < 0)
        {
            return Refused(ShellRefusal.StartFailed);
        }

        ShellNative.Resize(master, start.Size.Columns, start.Size.Rows);

        // The dash is how a shell is told that it is the login shell.
        int error = ShellNative.Spawn(
            start.Shell, [Encoding.UTF8.GetBytes("-" + name), .. arguments.Select(Encoding.UTF8.GetBytes)], environment!.For(start.Shell), folder, master, out int pid);
        if (error != 0)
        {
            ShellNative.Close(master);
            return Refused(error is ShellNative.NoSuchFile or ShellNative.AccessDenied or CannotRunFormat ? ShellRefusal.ShellMissing : ShellRefusal.StartFailed);
        }

        // It can't have been let go yet, so this is its own start, also when it has ended already.
        ProcessFacts? started = new ProcFsProcessInspector().Read(pid);
        int handle = ShellNative.OpenProcess(pid);
        int waker = ShellNative.NewWaker();
        LinuxShellProcess process = new(master, new ShellLeader(pid, started?.StartTicks ?? 0), handle, waker, kind, program, time, LeaveUnreaped);
        if (started is not null && handle >= 0 && waker >= 0)
        {
            return new ShellStartResult(process, null);
        }

        // Closing its terminal hangs it up; without a handle on it, or its start, nothing more is sent.
        process.Dispose();
        return Refused(ShellRefusal.StartFailed);
    }

    public bool IsUsed(string folder)
    {
        string looked = FolderPaths.Resolved(folder) ?? folder;
        foreach (string process in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(process), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                continue;
            }

            try
            {
                // The kernel's own words for where it works; a folder that was removed under it has another ending.
                if (new FileInfo(Path.Combine(process, "cwd")).LinkTarget is string at && (at == looked || at.StartsWith(looked + "/", StringComparison.Ordinal)))
                {
                    return true;
                }
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // It has ended, or is another user's.
            }
        }

        return false;
    }

    private static ShellStartResult Refused(ShellRefusal reason) => new(null, reason);

    /// <summary>The name of the file a shell's path leads to: <c>/bin/sh</c> can be bash, and then it isn't the bash that is known.</summary>
    private static string RealName(string shell)
    {
        try
        {
            return Path.GetFileName(File.ResolveLinkTarget(shell, returnFinalTarget: true)?.FullName ?? shell);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static ShellKind KindOf(string name, string realName) => name != realName ? ShellKind.Other
        : name == Bash ? ShellKind.Bash
        : name == Fish ? ShellKind.Fish
        : ShellKind.Other;

    /// <summary>A shell whose session still had something in it when its tab closed: its number is kept until that is gone, so that it can't become another program's (AC-5b).</summary>
    private void LeaveUnreaped(LinuxShellProcess process)
    {
        lock (_gate)
        {
            _notReaped.Add(process);
        }
    }

    private void ReapWhatEnded()
    {
        lock (_gate)
        {
            _notReaped.RemoveAll(process => process.TryReap());
        }
    }
}
