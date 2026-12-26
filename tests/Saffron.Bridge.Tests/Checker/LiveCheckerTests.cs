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
/// Feature 0046, AC-20 and AC-21: the checker's cases asked of the real model, through the adapter's own call. It spends the
/// allowance of the login it is given, so a person starts it at a terminal, by <c>scripts/fidelity/check-checker-live.sh</c>, which says first
/// what it will take and asks. Without that script's one-time value (<see cref="LiveCheckerGate"/>) nothing here starts, CI
/// included. It sends the cases' made-up text, and nothing of the user's.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class LiveCheckerTests
{
    private const string HowToStart = "A live test: a person starts it with scripts/fidelity/check-checker-live.sh.";

    /// <summary>What the script shows before it asks. It starts the program for its version alone, and makes no call.</summary>
    [Fact]
    public async Task The_plan_is_written_before_anyone_is_asked()
    {
        string plan = Setting("SAFFRON_LIVE_CHECKER_PLAN");
        Assert.SkipWhen(plan.Length == 0, HowToStart);
        string root = Path.Combine(Path.GetDirectoryName(plan)!, "plan");

        RuntimePin pin = await TestedPinAsync(Provider(root, Setting("SAFFRON_LIVE_CLI")));

        await File.WriteAllTextAsync(plan, CheckerPlan.Write(CheckerCase.All(), Runs, pin.Version), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_checker_answers_its_cases_as_AC_20_asks()
    {
        string report = Setting("SAFFRON_LIVE_CHECKER_REPORT");
        string root = Setting("SAFFRON_LIVE_ROOT");
        Assert.SkipUnless(LiveCheckerGate.Opens(root, Setting("SAFFRON_LIVE_CHECKER_ONCE")), HowToStart);
        string login = Setting("SAFFRON_LIVE_CLI");
        login.ShouldNotBeEmpty("the login must be named");
        report.ShouldNotBeEmpty("the report needs a folder");

        ClaudeCodeProvider provider = Provider(root, login);
        RuntimePin pin = await TestedPinAsync(provider);
        CheckerRunResult run = await CheckerRun.RunAsync(CheckerCase.All(), Runs, CheckerRun.AtOnce, AskAsync, TimeProvider.System, TestContext.Current.CancellationToken);

        CheckerRunSource source = new(pin.Version, Setting("SAFFRON_LIVE_COMMIT"), Setting("SAFFRON_LIVE_TREE"));
        await File.WriteAllTextAsync(Path.Combine(report, "report.md"), CheckerReport.Write(run, source), TestContext.Current.CancellationToken);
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

    private static int Runs => int.Parse(Setting("SAFFRON_LIVE_CHECKER_RUNS"), CultureInfo.InvariantCulture);

    private static string Setting(string name) => Environment.GetEnvironmentVariable(name) ?? string.Empty;

    /// <summary>The program that is on PATH, of a version this adapter is tested with: what is measured is what Saffron will run.</summary>
    private static async Task<RuntimePin> TestedPinAsync(ClaudeCodeProvider provider)
    {
        RuntimePin pin = (await provider.ResolveRuntimeAsync(TestContext.Current.CancellationToken)).Pin.ShouldNotBeNull("the claude CLI was not found, or is not safe to run");
        provider.IsTestedVersion(pin.Version).ShouldBeTrue($"claude {pin.Version} is not a tested version; tested: {string.Join(", ", ClaudeCodeProvider.TestedVersions)}");
        return pin;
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
