using System.Diagnostics;
using Saffron.Core.Commands;

namespace Saffron.Engine.Testing;

/// <summary>
/// A command sandbox for the engine's tests (feature 0006): it runs the program as an ordinary child process, with the
/// policy's environment and standard input empty, and no isolation at all. What it isolates is tested against the real
/// one in <c>Saffron.Sandbox.Tests</c>; here the engine's part is: the decision, the folder, the record, the stop.
/// </summary>
public sealed class FakeCommandSandbox : ICommandSandbox
{
    private readonly Lock _gate = new();
    private readonly List<SandboxPolicy> _started = [];

    /// <summary>What <see cref="Unavailable"/> answers: null, commands can run.</summary>
    public string? Missing { get; set; }

    /// <summary>When set, the self-test prints this in place of passing.</summary>
    public string? SelfTestOutput { get; set; }

    public int SelfTests { get; private set; }

    /// <summary>Every policy a program was started with, the self-test's included.</summary>
    public IReadOnlyList<SandboxPolicy> Started
    {
        get
        {
            lock (_gate)
            {
                return [.. _started];
            }
        }
    }

    public string SelfTestScript => "echo " + (SelfTestOutput ?? "saffron-sandbox-ok");

    public string? Unavailable() => Missing;

    public ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(policy);
        lock (_gate)
        {
            _started.Add(policy);
            if (arguments.Count > 2 && arguments[2] == "saffron-check")
            {
                SelfTests++;
            }
        }

        ProcessStartInfo info = new(program)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            WorkingDirectory = policy.WorkingDirectory,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach ((string name, string value) in policy.Environment)
        {
            info.Environment[name] = value;
        }

        Process process = Process.Start(info)!;
        process.StandardInput.Close();
        return new Running(process);
    }

    public string? ReasonFor(string controlText) => null;

    private sealed class Running(Process process) : ISandboxProcess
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
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Gone.
            }
        }

        public ValueTask DisposeAsync()
        {
            Kill();
            process.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
