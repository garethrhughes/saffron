using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Core.Bridge;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Files;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Feature 0046, AC-20 and AC-21: the checker's cases asked of the real model, through the adapter's own call. It spends the owner's
/// allowance, so it is started by hand and with their yes, by <c>scripts/fidelity/check-checker-live.sh</c>, which says first how many calls
/// it makes. It runs only when <c>SAFFRON_LIVE_CHECKER_REPORT</c> names an empty folder for the report and <c>SAFFRON_LIVE_CLI</c> the CLI's
/// login folder, which the CLI reads and this test never does. Skipped everywhere else, CI included. It sends the cases' made-up text, and
/// nothing of the user's.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class LiveCheckerTests
{
    private const int AtOnce = 4;

    [Fact]
    public async Task The_checker_answers_its_cases_as_AC_20_asks()
    {
        string login = Environment.GetEnvironmentVariable("SAFFRON_LIVE_CLI") ?? string.Empty;
        string report = Environment.GetEnvironmentVariable("SAFFRON_LIVE_CHECKER_REPORT") ?? string.Empty;
        Assert.SkipWhen(login.Length == 0 || report.Length == 0, "A live test: scripts/fidelity/check-checker-live.sh runs it.");
        int runs = int.Parse(Environment.GetEnvironmentVariable("SAFFRON_LIVE_CHECKER_RUNS") ?? "5", CultureInfo.InvariantCulture);
        string root = Environment.GetEnvironmentVariable("SAFFRON_LIVE_ROOT") ?? Path.Combine("/var/tmp", "saffron-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            ClaudeCodeProvider provider = Provider(root, login);
            RuntimePin pin = (await provider.ResolveRuntimeAsync(TestContext.Current.CancellationToken)).Pin.ShouldNotBeNull("the claude CLI was not found, or is not safe to run");
            CheckerRunResult run = await CheckerRun.RunAsync(CheckerCase.All(), runs, AtOnce, AskAsync, TimeProvider.System, TestContext.Current.CancellationToken);

            await File.WriteAllTextAsync(Path.Combine(report, "report.md"), CheckerReport.Write(run, pin.Version), TestContext.Current.CancellationToken);
            CheckerReport.Failures(run).ShouldBeEmpty();

            async Task<CheckReply?> AskAsync(string instructions, string question, CancellationToken stop)
            {
                string folder = Path.Combine(root, "calls", Guid.NewGuid().ToString("N"));
                try
                {
                    return await provider.CheckAsync(
                        new CheckRequest
                        {
                            Instructions = instructions,
                            Message = question,
                            WorkingDirectory = Path.Combine(folder, "work"),
                            ProviderStateDirectory = Path.Combine(folder, "state"),
                            Credential = ClaudeCredentialScheme.Token,
                            Runtime = pin,

                            // The owner started this run by hand with the version it names; the report has it.
                            RuntimeUntestedAllowed = true,
                        },
                        new LoginHost(), stop);
                }
                finally
                {
                    if (Directory.Exists(folder))
                    {
                        Directory.Delete(folder, recursive: true);
                    }
                }
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ClaudeCodeProvider Provider(string root, string login)
    {
        return new ClaudeCodeProvider(
            new ClaudeCodeOptions
            {
                PassThroughEnvironment = SpawnContract.CapturePassThrough(Environment.GetEnvironmentVariable),
                ProbeStateDirectory = Path.Combine(root, "probe"),
                PreflightDirectory = Path.Combine(root, "preflight"),
                DataDirectory = Path.Combine(root, "data"),
            },
            new LoginLauncher(login), new StatxFileIdentityReader(), TimeProvider.System, NullLogger<ClaudeCodeProvider>.Instance);
    }

    /// <summary>A call as the adapter built it, but with the CLI's own login in place of a token, as the app's live fixture does it.</summary>
    private sealed class LoginLauncher(string login) : IProcessLauncher
    {
        private readonly SystemProcessLauncher _inner = new();

        public IChildProcess Start(ProcessStart start)
        {
            if (!start.Environment.ContainsKey(SpawnContract.TokenVariable))
            {
                return _inner.Start(start);
            }

            Dictionary<string, string> environment = new(start.Environment, StringComparer.Ordinal) { [SpawnContract.ConfigDirectoryVariable] = login };
            environment.Remove(SpawnContract.TokenVariable);
            return _inner.Start(start with { Environment = environment });
        }
    }

    /// <summary>Core's side of a call with no tools: a word in place of the token, which <see cref="LoginLauncher"/> takes out, and nothing else.</summary>
    private sealed class LoginHost : ITurnHost
    {
        public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) =>
            ValueTask.FromResult<SecretReadResult>(new SecretFound(new SecretText("placeholder-the-cli-uses-its-own-login")));

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new NotSupportedException();

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
