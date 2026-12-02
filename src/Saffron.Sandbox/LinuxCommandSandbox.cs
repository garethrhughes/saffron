using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// The command sandbox on Linux (proposal 0002, section 4; ADR 0038; feature 0006, section 3.2): bwrap for the
/// namespaces and mounts, libseccomp for the filter, as Flatpak does. bwrap is the one at <see cref="BwrapPath"/>: the
/// distribution's, which is the one Ubuntu's AppArmor profile is attached to and which a user cannot replace. It is
/// started with an empty environment, standard input <c>/dev/null</c>, the filter's memfd as its only extra file, and
/// is killed with the app (<c>KillOnParentExit</c>, and bwrap's own <c>--die-with-parent</c> inside). The pid namespace
/// ends every process of a command when it ends (S10 P2, P3).
/// </summary>
[SupportedOSPlatform("linux")]
public sealed partial class LinuxCommandSandbox(ILogger<LinuxCommandSandbox> logger) : ICommandSandbox
{
    /// <summary>The distribution's bwrap. Never looked up on PATH.</summary>
    public const string BwrapPath = "/usr/bin/bwrap";

    /// <summary>The oldest bwrap Saffron needs (<c>--clearenv</c> came in 0.5.0).</summary>
    public static readonly Version OldestBwrap = new(0, 5, 0);

    private static readonly TimeSpan VersionWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A command runs; a nested bwrap (the CLI's route) and <c>unshare -U</c> are refused; a TCP connection fails; the home
    /// folder's <c>.ssh</c> and Saffron's database are not there (proposal 0002, section 4; S10 A1, S1, S3, N1, F2).
    /// </summary>
    public string SelfTestScript =>
        "echo saffron-sandbox-ok\n"
        + "if bwrap --ro-bind / / true 2>/dev/null; then echo FAIL:nested; fi\n"
        + "if command -v unshare >/dev/null && unshare -U true 2>/dev/null; then echo FAIL:unshare; fi\n"
        + "if timeout 5 bash -c 'exec 3<>/dev/tcp/1.1.1.1/80' 2>/dev/null; then echo FAIL:network; fi\n"
        + "if [ -e \"$HOME/.ssh\" ]; then echo FAIL:home; fi\n"
        + "if [ -e \"$1\" ]; then echo FAIL:data; fi\n";

    public string? Unavailable()
    {
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
        {
            return Logged(SandboxReasons.UnsupportedPlatform);
        }

        if (!File.Exists(BwrapPath))
        {
            return Logged(SandboxReasons.BwrapMissing);
        }

        if (BwrapVersion() is not Version bwrap || bwrap < OldestBwrap)
        {
            return Logged(SandboxReasons.BwrapTooOld);
        }

        if (SeccompProgram.InstalledVersion() is not Version seccomp || seccomp < SeccompProgram.Oldest)
        {
            return Logged(SandboxReasons.SeccompMissing);
        }

        if (ReadNumber("/proc/sys/user/max_user_namespaces") == 0 || ReadNumber("/proc/sys/kernel/unprivileged_userns_clone") == 0)
        {
            return Logged(SandboxReasons.NamespacesOff);
        }

        try
        {
            SeccompProgram.Compiled();
        }
        catch (SandboxStartException problem)
        {
            return Logged(problem.Reason);
        }

        return null;
    }

    public ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);
        SandboxPolicy resolved = Resolve(policy);
        using SafeFileHandle filter = SeccompProgram.Handle();
        using SafeFileHandle nothing = File.OpenHandle("/dev/null", FileMode.Open, FileAccess.Read);
        ProcessStartInfo info = new(BwrapPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputHandle = nothing,
            WorkingDirectory = "/",
            KillOnParentExit = true,
            InheritedHandles = [filter],
        };
        foreach (string argument in BwrapArguments.For(resolved, (int)filter.DangerousGetHandle(), program, arguments))
        {
            info.ArgumentList.Add(argument);
        }

        // bwrap needs nothing of Saffron's environment, and the command gets only the policy's (--clearenv, --setenv).
        info.Environment.Clear();
        Process process = new() { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            throw new SandboxStartException(SandboxReasons.BwrapMissing, failure);
        }

        return new BwrapProcess(process);
    }

    public string? ReasonFor(string controlText)
    {
        ArgumentNullException.ThrowIfNull(controlText);
        foreach (string line in controlText.Split('\n'))
        {
            if (!line.StartsWith("bwrap: ", StringComparison.Ordinal))
            {
                continue;
            }

            // bwrap's own messages: the user namespace could not be made, an option this bwrap does not know, anything else.
            if (line.Contains("namespace", StringComparison.OrdinalIgnoreCase) || line.Contains("uid map", StringComparison.Ordinal))
            {
                return SandboxReasons.NamespacesOff;
            }

            return line.Contains("Unknown option", StringComparison.Ordinal) ? SandboxReasons.BwrapTooOld : SandboxReasons.StartFailed;
        }

        return null;
    }

    /// <summary>
    /// Every folder resolved through its links (bwrap mounts at a path, and a link on the way would put the mount
    /// elsewhere). A hidden or read-only folder that does not exist is left out; a read-only file is kept as it is unless it
    /// is itself a link; the working folder must exist.
    /// </summary>
    private static SandboxPolicy Resolve(SandboxPolicy policy)
    {
        string work = FolderPaths.Resolved(policy.WorkingDirectory) is string resolved && Directory.Exists(resolved)
            ? resolved
            : throw new SandboxStartException(SandboxReasons.StartFailed);
        // A read-only entry may be a file (a worktree's .git link); one that is a link is left out, not followed out of the folder.
        List<string> readOnly = [.. policy.ReadOnlyInside.Where(path => File.Exists(path) && !IsLink(path)).Concat(policy.ReadOnlyInside.Select(FolderPaths.Resolved).OfType<string>().Where(Directory.Exists)).Distinct(StringComparer.Ordinal)];
        List<string> hidden = [.. policy.Hidden.Select(FolderPaths.Resolved).OfType<string>().Where(Directory.Exists)];
        return policy with { WorkingDirectory = work, ReadOnlyInside = readOnly, Hidden = hidden };
    }

    private static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    private static Version? BwrapVersion()
    {
        try
        {
            ProcessStartInfo info = new(BwrapPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = "/" };
            info.ArgumentList.Add("--version");
            info.Environment.Clear();
            using Process process = Process.Start(info)!;
            string text = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(VersionWait))
            {
                process.Kill();
                return null;
            }

            // "bubblewrap 0.11.1"
            string[] words = text.Trim().Split(' ');
            return words.Length == 2 && Version.TryParse(words[1], out Version? version) ? version : null;
        }
        catch (Exception failure) when (failure is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static long? ReadNumber(string path)
    {
        try
        {
            return long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string Logged(string reason)
    {
        Unavailable(logger, reason);
        return reason;
    }

    [LoggerMessage(EventId = 7000, Level = LogLevel.Warning, Message = "Command sandbox unavailable: {Reason}")]
    private static partial void Unavailable(ILogger logger, string reason);

    private sealed class BwrapProcess(Process process) : ISandboxProcess
    {
        public Stream Output => process.StandardOutput.BaseStream;

        public Stream Control => process.StandardError.BaseStream;

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode;
        }

        public void Kill()
        {
            try
            {
                // SIGKILL to bwrap alone: its child, started with --die-with-parent, dies with it, and as the pid namespace's
                // init takes every process of the command with it (S10 P3). Not the whole tree: walking every process on
                // the machine to find bwrap's costs far more than a command's start (C-6).
                process.Kill();
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!process.HasExited)
            {
                Kill();
            }

            process.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
