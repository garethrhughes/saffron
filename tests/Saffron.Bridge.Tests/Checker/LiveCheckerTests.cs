using System.Globalization;
using System.Runtime.InteropServices;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Feature 0046, AC-20 and AC-21: the checker's cases asked of the real model, through the adapter's own call. It spends the allowance of the
/// account whose token it is given, so a person starts it at a terminal, by <c>scripts/fidelity/check-checker-live.sh</c>, which says first
/// what it will take and asks. Without that script's one-time value (<see cref="LiveCheckerGate"/>) nothing here starts, CI
/// included. It sends the cases' made-up text, and nothing of the user's.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class LiveCheckerTests
{
    private const string HowToStart = "A live test: a person starts it with scripts/fidelity/check-checker-live.sh.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What the script shows before it asks. It starts the program for its version and, for an untested one, its preflight, which has no token.</summary>
    [Fact]
    public async Task The_plan_is_written_before_anyone_is_asked()
    {
        string plan = Setting("SAFFRON_LIVE_CHECKER_PLAN");
        Assert.SkipWhen(plan.Length == 0, HowToStart);
        string folder = Path.GetDirectoryName(plan)!;
        await using LiveRun live = new(Path.Combine(folder, "plan"), new SystemProcessLauncher());

        (RuntimePin? pin, string? refusal) = await live.ResolveAsync(Setting(LiveRuntime.AcceptVariable), Token);
        if (refusal is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "refused.txt"), refusal + "\n", Token);
            return;
        }

        CheckerCaseSet cases = CheckerCaseSet.Read(CheckerCase.CasesFolder);
        CheckerSelection asked = CheckerSelection.Of(cases.Cases, Runs, Quick);
        (CheckerRunSource source, string? unfit) = WithModelAndEarlier(Source(live, pin!, cases, asked), cases);
        if (unfit is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "refused.txt"), unfit + "\n", Token);
            return;
        }

        IReadOnlyList<string> cannot = CheckerPlan.CannotPass(asked.Cases, Runs, source);
        if (!CheckerSelection.IsQuickLook(Runs, Quick) && cannot.Count > 0)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "refused.txt"), "This run can't pass, so it isn't started. " + string.Join(' ', cannot) + " --quick takes a look all the same.\n", Token);
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "pin.txt"), pin!.Sha256, Token);
        await File.WriteAllTextAsync(plan, CheckerPlan.Write(asked.Cases, Runs, source), Token);
    }

    [Fact]
    public async Task The_checker_answers_its_cases_as_AC_20_asks()
    {
        LiveToken? token = LiveToken.Take();
        string root = Setting("SAFFRON_LIVE_ROOT");
        string report = Setting("SAFFRON_LIVE_CHECKER_REPORT");
        Assert.SkipUnless(LiveCheckerGate.Opens(root, Setting("SAFFRON_LIVE_CHECKER_ONCE")), HowToStart);
        token.ShouldNotBeNull("What was typed can't be a token: no call was made.");
        report.ShouldNotBeEmpty("the report needs a folder");

        // As Ctrl+C, which the test's own token is for: closing the terminal's window, or a plain kill, ends the run with a report of what came.
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using PosixSignalRegistration closed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, End);
        using PosixSignalRegistration killed = PosixSignalRegistration.Create(PosixSignal.SIGTERM, End);

        IReadOnlyList<string> failures;
        try
        {
            await using LiveRun live = new(root, new SystemProcessLauncher());
            (RuntimePin? pin, string? refusal) = await live.ResolveAsync(Setting(LiveRuntime.AcceptVariable), Token);
            refusal.ShouldBeNull("no call was made");
            LiveRuntime.IsSame(pin!, Setting("SAFFRON_LIVE_PIN")).ShouldBeTrue("The program changed since the plan: no call was made.");
            CheckerCaseSet cases = CheckerCaseSet.Read(CheckerCase.CasesFolder);
            CheckerSelection asked = CheckerSelection.Of(cases.Cases, Runs, Quick);
            (CheckerRunSource source, string? unfit) = WithModelAndEarlier(Source(live, pin!, cases, asked), cases);
            unfit.ShouldBeNull("no call was made");
            failures = await live.ReportAsync(pin!, token, asked, Runs, source, report, Progress(stop.Cancel), stop.Token);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // Its own words could hold anything the program said; the exception itself is not passed on.
            Assert.Fail(token.Clean(failure.Message));
            throw;
        }

        failures.ShouldBeEmpty();

        void End(PosixSignalContext signal)
        {
            signal.Cancel = true;
            stop.Cancel();
        }
    }

    /// <summary>One line on the script's terminal, which it names, since what a test writes is in a log. Numbers alone.</summary>
    /// <param name="gone">Called when the terminal is no longer there: its window's closing reaches the script alone, when that is all the window ran.</param>
    private static Action<int, int>? Progress(Action gone)
    {
        string terminal = Setting("SAFFRON_LIVE_PROGRESS");
        return terminal.Length == 0 ? null : (answered, planned) =>
        {
            try
            {
                using FileStream line = new(terminal, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0);
                line.Write(System.Text.Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"\r{answered} of {planned} answered")));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                gone();
            }
        };
    }

    private static int Runs => int.Parse(Setting("SAFFRON_LIVE_CHECKER_RUNS"), CultureInfo.InvariantCulture);

    /// <summary>Said each way by the script: left out, a look could use up the held-out list.</summary>
    private static bool Quick => Setting("SAFFRON_LIVE_CHECKER_QUICK") switch { "1" => true, "0" => false, _ => throw new InvalidOperationException("SAFFRON_LIVE_CHECKER_QUICK is neither 0 nor 1.") };

    /// <summary>The model that was asked for, the app's own when none was, and the earlier run to compare with; or why one of them can't be had.</summary>
    private static (CheckerRunSource Source, string? Refusal) WithModelAndEarlier(CheckerRunSource source, CheckerCaseSet cases)
    {
        string alias = Setting("SAFFRON_LIVE_CHECKER_MODEL");
        ModelSize? size = alias.Length == 0 ? ModelSize.Small : CheckerRunSource.SizeOf(alias);
        if (size is null)
        {
            return (source, $"There is no such model here. --model takes {string.Join(", ", Enum.GetValues<ModelSize>().Select(ClaudeCodeProvider.AliasOf))}.");
        }

        source = source with { Size = size.Value };
        string folder = Setting("SAFFRON_LIVE_CHECKER_AGAINST");
        if (folder.Length == 0)
        {
            return (source, null);
        }

        (CheckerEarlierRun? earlier, string? refusal) = CheckerEarlierRun.Read(folder, source, cases.Cases);
        return (source with { Earlier = earlier }, refusal);
    }

    private static string Setting(string name) => Environment.GetEnvironmentVariable(name) ?? string.Empty;

    private static CheckerRunSource Source(LiveRun live, RuntimePin pin, CheckerCaseSet cases, CheckerSelection asked) => new(
        pin.Version, live.Provider.IsTestedVersion(pin.Version), pin.Sha256 ?? "not known", Setting("SAFFRON_LIVE_COMMIT"),
        int.TryParse(Setting("SAFFRON_LIVE_CHANGED"), NumberStyles.None, CultureInfo.InvariantCulture, out int changed) ? changed : null,
        cases.Id, CheckerCaseSet.Read(Setting("SAFFRON_LIVE_CASES")).Id == cases.Id, asked.HeldOut)
    { Quick = Quick };
}
