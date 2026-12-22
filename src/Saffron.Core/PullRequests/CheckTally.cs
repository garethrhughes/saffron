using Saffron.Contracts.Commits;
using Saffron.Core.Text;

namespace Saffron.Core.PullRequests;

/// <summary>
/// The checks reported for a commit, counted (feature 0036, AC-10). The failed checks' names are for the panel only, drawn with hidden
/// characters as U+FFFD and cut short: never stored, logged or written to an event.
/// </summary>
internal sealed record CheckTally(int Total, int Passed, int Failed, int Running, IReadOnlyList<string> FailedNames)
{
    /// <summary>Every check has finished, at least one was reported, and none is left unread: the wait can end.</summary>
    public bool Finished => Total > 0 && Running == 0 && !MoreThanRead;

    /// <summary>The host reported more checks than Saffron reads: it cannot say they all passed.</summary>
    public bool MoreThanRead { get; init; }

    public static CheckTally Of(ChecksReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        int passed = report.Checks.Count(check => check.State == CheckState.Passed);
        int running = report.Checks.Count(check => check.State == CheckState.Running);
        List<string> named = [.. report.Checks.Where(check => check.State == CheckState.Failed).Take(ChecksLine.MostFailedNames).Select(check => Shown(check.Name))];
        int failed = report.Checks.Count - passed - running;
        return new CheckTally(report.Checks.Count, passed, failed, running, named) { MoreThanRead = report.MoreThanRead };
    }

    /// <summary>The panel's line: failed as soon as one failed and the rest finished, passed once all passed, running otherwise.</summary>
    public ChecksLine Line()
    {
        ChecksStatus status = !Finished ? ChecksStatus.Running : Failed > 0 ? ChecksStatus.Failed : ChecksStatus.Passed;
        return new ChecksLine(status, Total, Passed, Failed, Running, FailedNames);
    }

    private static string Shown(string name)
    {
        string drawn = HiddenCharacters.Replace(name);
        return drawn.Length <= ChecksLine.MostNameCharacters ? drawn : drawn[..ChecksLine.MostNameCharacters];
    }
}
