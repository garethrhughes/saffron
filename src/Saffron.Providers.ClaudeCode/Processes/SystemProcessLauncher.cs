using System.Diagnostics;
using System.Text;

namespace Saffron.Providers.ClaudeCode.Processes;

/// <summary>
/// The real launcher. Arguments go as a list, never through a shell; the environment is cleared and then set,
/// so nothing of the app's own environment reaches the child (feature brief 0001, sections 4.1 and 4.2).
/// <see cref="IChildProcess.KillTree"/> is <c>Process.Kill(entireProcessTree: true)</c>; from slice 2b the adapter also
/// kills the process group and every session a descendant leads (feature 0003, section 7.2), through the process inspector.
/// </summary>
public sealed class SystemProcessLauncher : IProcessLauncher
{
    public IChildProcess Start(ProcessStart start)
    {
        ArgumentNullException.ThrowIfNull(start);
        if ((start.OwnSession || start.KillOnParentExit) && !(OperatingSystem.IsLinux() || OperatingSystem.IsWindows()))
        {
            // Feature 0003, section 7.1: macOS has no parent-exit kill; a turn there is refused until slice 9.
            throw new PlatformNotSupportedException("A session of its own and a parent-exit kill are not available on this platform.");
        }

        UTF8Encoding utf8 = new(encoderShouldEmitUTF8Identifier: false);
        ProcessStartInfo info = new(start.FileName)
        {
            WorkingDirectory = start.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,

            // Feature 0003, section 7.1 (.NET 11): a session leader, so its group and session are its pid; ended by the
            // operating system when the app ends (PR_SET_PDEATHSIG on Linux, a kill-on-close job object on Windows).
            StartDetached = start.OwnSession,
        };
        if (start.KillOnParentExit && (OperatingSystem.IsLinux() || OperatingSystem.IsWindows()))
        {
            info.KillOnParentExit = true;
        }
        foreach (string argument in start.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach ((string name, string value) in start.Environment)
        {
            info.Environment[name] = value;
        }

        Process process = new() { StartInfo = info };
        try
        {
            process.Start();
        }
        catch
        {
            process.Dispose();
            throw;
        }

        return new SystemChildProcess(process);
    }

    private sealed class SystemChildProcess(Process process) : IChildProcess
    {
        private int _inputClosed;

        public bool HasExited => process.HasExited;

        public int Id => process.Id;

        public async ValueTask WriteLineAsync(string line, CancellationToken cancellationToken)
        {
            await process.StandardInput.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        public void CloseInput()
        {
            if (Interlocked.Exchange(ref _inputClosed, 1) != 0)
            {
                return;
            }

            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The process has gone and took the pipe with it.
            }
        }

        public ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => process.StandardOutput.ReadLineAsync(cancellationToken);

        public ValueTask<string?> ReadErrorLineAsync(CancellationToken cancellationToken) => process.StandardError.ReadLineAsync(cancellationToken);

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode;
        }

        public void KillTree()
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // It ended between the check and the kill.
            }
        }

        public ValueTask DisposeAsync()
        {
            KillTree();
            process.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
