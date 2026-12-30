using System.Globalization;
using System.Text.Json;
using Saffron.Core.Projects;

namespace Saffron.Core.Workflows;

/// <summary>
/// What a check covered and what it didn't, in Saffron's sentences (feature 0051, AC-20 and AC-21): for the run's row, its step's summary and the report. Covered is only
/// said of a project whose own check ran and passed. A folder's name has U+FFFD for what wouldn't be seen; the sentences are the user's (confidential) for the names in them.
/// </summary>
/// <param name="Covered">What ran, as sentences.</param>
/// <param name="NotCovered">What didn't, or isn't known, as sentences.</param>
public sealed record CheckCoverage(IReadOnlyList<string> Covered, IReadOnlyList<string> NotCovered)
{
    /// <summary>The repository's own folder, in a sentence.</summary>
    public const string TopFolder = "the top folder";

    /// <summary>The most folders one sentence names; the rest are counted.</summary>
    public const int MostNamed = 16;

    private const string CoveredField = "covered";
    private const string NotCoveredField = "not_covered";

    public static CheckCoverage None { get; } = new([], []);

    public IEnumerable<string> Sentences => Covered.Concat(NotCovered);

    public override string ToString() => $"{nameof(CheckCoverage)} {{ {Covered.Count}, {NotCovered.Count} }}";

    /// <summary>A folder as a sentence names it: "backend/", or "the top folder".</summary>
    public static string FolderName(string folder) => folder.Length == 0 ? TopFolder : Text.HiddenCharacters.Replace(folder) + "/";

    /// <summary>How many projects Saffron found in <paramref name="set"/>, those past its cap too.</summary>
    public static int CountOf(ProjectCommandSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        HashSet<string> folders = [.. set.Parts.Parts.Select(part => part.Folder)];
        // One whose check an agent named, though it holds no project's files that Saffron knows.
        int others = folders.Count == 0 ? 0 : set.Checks.Where(check => check.Source == ProjectCommandSource.Agent).Select(check => check.Folder).Distinct().Count(folder => !folders.Contains(folder));
        return set.Parts.Parts.Count(part => !part.PastCap) + others + OverOf(set);
    }

    private static int OverOf(ProjectCommandSet set) => Math.Max(set.Parts.Look?.Over ?? 0, set.Parts.Parts.Count(part => part.PastCap));

    /// <summary>
    /// What is said of a check of <paramref name="set"/> whose <paramref name="ran"/> ended so; null when there is nothing to say but how it ended: a project of one part, all
    /// of it checked (AC-18), or a thread from before the parts.
    /// </summary>
    /// <param name="ran">The parts that were to run, in their order.</param>
    /// <param name="look">What is in the thread's folder now; null when it wasn't looked at.</param>
    public static CheckCoverage? Of(ProjectCommandSet set, IReadOnlyList<CheckPart> ran, ProjectLook? look)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(ran);
        int found = CountOf(set);
        bool isAlone = found == 1 && set.Parts.Parts[0].Folder == ProjectPart.Top;
        if (found == 0)
        {
            return null;
        }

        if (set.OwnCheck is not null)
        {
            // AC-11: it stands for all of them, and nothing says for which.
            return isAlone ? null
                : new CheckCoverage([], [string.Create(CultureInfo.InvariantCulture, $"This is the project's own check. Saffron found {found} {(found == 1 ? "project" : "projects")} here, and can't tell which of them it covers.")]);
        }

        List<string> warnings = [.. ran.Where(part => part.End == CheckPartEnd.Lost).Select(part => $"{Start(part.Folder)} is gone or can't be used, so it wasn't checked.")];
        HashSet<string> toRun = [.. ran.Select(part => part.Folder)];
        List<ProjectPart> rest = [.. set.Parts.Parts.Where(part => !toRun.Contains(part.Folder))];
        HashSet<string> absent = [.. set.Parts.Look?.Absent ?? []];
        List<ProjectPart> pastCap = [.. rest.Where(part => part.PastCap)];
        Say(rest.Where(part => !part.PastCap && part.LeftOut), "left out in Settings", "left out in Settings");
        Say(rest.Where(part => !part.PastCap && !part.LeftOut && absent.Contains(part.Folder)), "which isn't in this thread's folder", "which aren't in this thread's folder");
        Say(rest.Where(part => !part.PastCap && !part.LeftOut && !absent.Contains(part.Folder)), "which has no check", "which have no check");
        Say(pastCap, "more than Saffron takes", "more than Saffron takes", OverOf(set) - pastCap.Count);
        if (look is not null)
        {
            HashSet<string> known = [.. set.Parts.Parts.Select(part => part.Folder)];
            Say(look.Parts.Where(part => !known.Contains(part.Folder)), "not among this thread's projects", "not among this thread's projects");
            Members(set, ran, look, isAlone, warnings);
            if (look.State != PartsLookState.Whole)
            {
                warnings.Add(look.State switch
                {
                    PartsLookState.Cut => "This folder has more files than Saffron lists, so it didn't look for other projects.",
                    PartsLookState.Late => "Looking for other projects took too long, so there may be some that weren't checked.",
                    _ => "Saffron couldn't look for other projects, so there may be some that weren't checked.",
                });
            }
        }

        if (isAlone && warnings.Count == 0)
        {
            return null;
        }

        List<string> covered = [];
        Name("Covered: ", ran.Where(part => part.Passed));
        Name("Ran for: ", ran.Where(part => part is { Passed: false, End: not CheckPartEnd.Lost }));
        return new CheckCoverage(covered, warnings);

        void Name(string lead, IEnumerable<CheckPart> parts)
        {
            if (parts.Select(part => FolderName(part.Folder)).ToArray() is { Length: > 0 } names)
            {
                covered.Add(lead + Listed(names, 0) + ".");
            }
        }

        void Say(IEnumerable<ProjectPart> parts, string why, string whyAll, int more = 0)
        {
            string[] names = [.. parts.Select(part => FolderName(part.Folder) + (PartKinds.Shown(part.Kind) is { Length: > 0 } kind ? $" ({kind})" : string.Empty))];
            if (names.Length + more > 0)
            {
                warnings.Add($"Not covered: {(names.Length == 0 ? Counted(more) : Listed(names, more))}, {(names.Length + more == 1 ? why : whyAll)}.");
            }
        }
    }

    /// <summary>The folders and tests that depend on a part's own detected check.</summary>
    private static void Members(ProjectCommandSet set, IReadOnlyList<CheckPart> ran, ProjectLook look, bool isAlone, List<string> warnings)
    {
        // Only Saffron's own line is known to build and test them: not the user's in its place, nor an agent's.
        Dictionary<string, string> detected = new(StringComparer.Ordinal);
        foreach (ProjectCommand check in set.Checks.Where(check => check.Source == ProjectCommandSource.Detected && ran.Any(part => part.Folder == check.Folder && part.End != CheckPartEnd.Lost)))
        {
            detected.TryAdd(check.Folder, check.Line);
        }

        foreach (IGrouping<string, PartMember> members in look.Known.Where(member => !detected.ContainsKey(member.Of)).GroupBy(member => member.Of, StringComparer.Ordinal))
        {
            warnings.Add($"Not covered: {Of(members, 0)}.");
        }

        if (!isAlone)
        {
            // Of a project of one part this is only said of a changed one (AC-4, AC-18).
            IGrouping<(string Of, bool IsBelowPytest), PartMember>[] groups = [.. look.NotKnown.GroupBy(member => (member.IsBelowPytest ? string.Empty : member.Of, member.IsBelowPytest))];
            for (int index = 0; index < groups.Length; index++)
            {
                warnings.Add($"Not known to be covered: {Of(groups[index], index == groups.Length - 1 ? look.MoreNotKnown : 0)}.");
            }
        }

        foreach (UntestedKinds left in look.Untested.Where(left => detected.GetValueOrDefault(left.Folder) == left.Check))
        {
            warnings.Add($"Not covered: the {PartKinds.Shown(left.Kinds).Replace(", ", " and ", StringComparison.Ordinal)} tests in {FolderName(left.Folder)}.");
        }

        static string Of(IEnumerable<PartMember> members, int more)
        {
            PartMember[] all = [.. members];
            string names = Listed([.. all.Select(member => FolderName(member.Folder))], more);
            return all[0].IsBelowPytest ? names + ", below a folder that runs pytest"
                : $"{names}, {(all.Length + more == 1 ? "a member" : "members")} of {(all[0].Of.Length == 0 ? TopFolder : Text.HiddenCharacters.Replace(all[0].Of))}'s workspace";
        }
    }

    private static string Listed(string[] names, int more)
    {
        int left = more + Math.Max(0, names.Length - MostNamed);
        return string.Join(", ", names.Take(MostNamed)) + (left > 0 ? " and " + Counted(left) : string.Empty);
    }

    private static string Counted(int more) => string.Create(CultureInfo.InvariantCulture, $"{more} more");

    /// <summary>A folder where a sentence begins, as the brief names it: without its slash.</summary>
    private static string Start(string folder) => folder.Length == 0 ? "The top folder" : Text.HiddenCharacters.Replace(folder);

    internal void Write(Utf8JsonWriter writer, string name)
    {
        writer.WriteStartObject(name);
        RunStepOutput.WriteNames(writer, CoveredField, Covered);
        RunStepOutput.WriteNames(writer, NotCoveredField, NotCovered);
        writer.WriteEndObject();
    }
}
