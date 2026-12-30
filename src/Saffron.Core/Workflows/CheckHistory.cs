using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace Saffron.Core.Workflows;

/// <summary>
/// What the runs of <c>project.commands.check</c> so far came to, project by project (feature 0051, AC-14 and AC-15): from the steps' own results, so a restart reads the same. Never
/// changed: a run that is taken gives another one. Its folders are the user's: never logged.
/// </summary>
public sealed class CheckHistory
{
    /// <param name="Passed">It ran to its end with 0.</param>
    /// <param name="Tree">The files it ran on, when they were the same before and after it.</param>
    private sealed record Latest(bool Passed, string? Tree);

    /// <param name="Loop">The run of the innermost loop it was in; null outside every loop.</param>
    /// <param name="Folders">Those whose check ended in it, or had passed on the same files.</param>
    private sealed record Run(string Step, string? Loop, int? Round, ImmutableHashSet<string> Folders);

    private readonly ImmutableDictionary<string, Latest> _latest;
    private readonly ImmutableList<Run> _runs;

    private CheckHistory(ImmutableDictionary<string, Latest> latest, ImmutableList<Run> runs) => (_latest, _runs) = (latest, runs);

    public static CheckHistory None { get; } = new(ImmutableDictionary.Create<string, Latest>(StringComparer.Ordinal), []);

    /// <summary>With a completed run of <paramref name="step"/> at <paramref name="at"/>. One of a single project counts for which check ran last, and no more.</summary>
    public CheckHistory With(string step, JsonElement output, IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(at);
        IReadOnlyList<CheckResult> results = CheckOutput.ResultsOf(output);
        (string? loop, int? round) = LoopOf(at);
        return new CheckHistory(
            _latest.SetItems(results.Select(result => KeyValuePair.Create(result.Folder, new Latest(result.Passed, result.Tree)))),
            _runs.Add(new Run(step, loop, round, [.. results.Where(result => !result.IsLost).Select(result => result.Folder)])));
    }

    /// <summary>The project's last run ended with 0, whatever has changed since.</summary>
    public bool HasPassed(string folder) => _latest.GetValueOrDefault(folder) is { Passed: true };

    public bool HasPassedOn(string folder, string tree) => _latest.GetValueOrDefault(folder) is { Passed: true, Tree: string on } && string.Equals(on, tree, StringComparison.Ordinal);

    /// <summary>AC-15: some project of <paramref name="folders"/> hasn't passed on the files as they are. While those can't be read, none is known to have.</summary>
    public bool IsOwed(IReadOnlyList<string> folders, string? tree)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return folders.Count > 0 && (tree is null || folders.Any(folder => !HasPassedOn(folder, tree)));
    }

    /// <summary>Where the step's last run stands among all of them, the later the higher; -1 for none.</summary>
    public int OrderOf(string step) => _runs.FindLastIndex(run => run.Step == step);

    /// <summary>When every one of <paramref name="folders"/> was last checked in one run, as a sentence for a run at <paramref name="at"/> that left some out.</summary>
    public string LastWhole(IReadOnlyList<string> folders, IReadOnlyList<Frame> at)
    {
        ArgumentNullException.ThrowIfNull(folders);
        const string Lead = "Every project's check last ran ";
        return _runs.FindLast(run => folders.All(run.Folders.Contains)) switch
        {
            null => "Not every project's check has run yet.",
            { Step: StartingCheck.StepId } => Lead + "before the change.",
            { Loop: string loop, Round: int round } when loop == LoopOf(at).Loop => string.Create(CultureInfo.InvariantCulture, $"{Lead}in round {round}."),
            _ => Lead + "before this loop.",
        };
    }

    private static (string? Loop, int? Round) LoopOf(IReadOnlyList<Frame> at)
    {
        for (int depth = at.Count - 1; depth >= 0; depth--)
        {
            if (at[depth].Round is int round)
            {
                return (RoundFingerprint.Key([.. at.Take(depth), new Frame(at[depth].Index)]), round);
            }
        }

        return (null, null);
    }
}
