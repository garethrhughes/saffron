using System.Globalization;
using System.Text.Json;
using Saffron.Core.Projects;

namespace Saffron.Core.Workflows;

/// <summary>What <see cref="CheckCoverage"/> is told of a check beside how each project's ended (feature 0051, AC-14, AC-15 and AC-20).</summary>
/// <param name="NotRun">The projects a loop's round left out: neither covered nor without a check.</param>
/// <param name="LastWhole">With <paramref name="NotRun"/>: when every project's check last ran, as a sentence.</param>
/// <param name="Changes">What the thread changed; null when that can't be told, and then nothing is said of it.</param>
/// <param name="FilesChanged">The files weren't the same after the last project of the loop's last check as before the first; null when that can't be told.</param>
public sealed record CheckRound(IReadOnlyList<string> NotRun, string LastWhole, CheckChanges? Changes, bool? FilesChanged = false)
{
    public override string ToString() => $"{nameof(CheckRound)} {{ {NotRun.Count}, {FilesChanged} }}";
}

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

    private const string ChangedByThread = "which this thread changed";
    private const string CoveredField = "covered";
    private const string NotCoveredField = "not_covered";

    public static CheckCoverage None { get; } = new([], []);

    public IEnumerable<string> Sentences => Covered.Concat(NotCovered);

    public override string ToString() => $"{nameof(CheckCoverage)} {{ {Covered.Count}, {NotCovered.Count} }}";

    /// <summary>A folder as a sentence names it: "backend/", or "the top folder".</summary>
    public static string FolderName(string folder) => folder.Length == 0 ? TopFolder : Quoted(Text.HiddenCharacters.Replace(folder), "/");

    /// <summary>A folder in a sentence about its project: without the slash.</summary>
    internal static string ProjectName(string folder) => folder.Length == 0 ? TopFolder : Quoted(Text.HiddenCharacters.Replace(folder), string.Empty);

    /// <summary>
    /// <paramref name="drawn"/> as it stands in a sentence of Saffron's (infosec M-2): in double quotes unless it is made of letters, digits, ".", "_", "-" and "/" alone, so that no name reads
    /// as a list, as how a check ended or as the top folder, whose words hold spaces. A quote inside is U+FFFD.
    /// </summary>
    internal static string Quoted(string drawn, string end) => drawn.All(character => char.IsLetterOrDigit(character) || character is '.' or '_' or '-' or '/')
        ? drawn + end
        : $"\"{drawn.Replace('"', Text.HiddenCharacters.Replacement)}{end}\"";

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
    /// <param name="forAgents">
    /// For what later steps' agents, and so the provider, are given: a folder that isn't among what the thread keeps of the last commit, an ignored one for example, is only
    /// counted. The user's row names it.
    /// </param>
    /// <param name="round">What else is known of a check in a loop, and of what the thread changed; null for nothing.</param>
    public static CheckCoverage? Of(ProjectCommandSet set, IReadOnlyList<CheckPart> ran, ProjectLook? look, bool forAgents = false, CheckRound? round = null)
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
        if (round is { NotRun: { Count: > 0 } notRun })
        {
            warnings.Add($"Not run this round: {Listed([.. notRun.Select(FolderName)], 0)}.");
            warnings.Add(round.LastWhole);
        }

        HashSet<string> toRun = [.. ran.Select(part => part.Folder), .. round?.NotRun ?? []];
        List<ProjectPart> rest = [.. set.Parts.Parts.Where(part => !toRun.Contains(part.Folder))];
        HashSet<string> absent = [.. set.Parts.Look?.Absent ?? []];
        List<ProjectPart> pastCap = [.. rest.Where(part => part.PastCap)];
        Say(rest.Where(part => !part.PastCap && part.LeftOut), "left out in Settings", "left out in Settings");
        Say(rest.Where(part => !part.PastCap && !part.LeftOut && absent.Contains(part.Folder)), "which wasn't there when this thread started", "which weren't there when this thread started");
        Say(rest.Where(part => !part.PastCap && !part.LeftOut && !absent.Contains(part.Folder)), "which has no check", "which have no check");
        Say(pastCap, "more than Saffron takes", "more than Saffron takes", OverOf(set) - pastCap.Count);
        CheckChanges? changes = round?.Changes;
        if (changes is not null && !isAlone)
        {
            Say(rest.Where(part => changes.Parts.Contains(part.Folder)), ChangedByThread, ChangedByThread);
            SaySkipped(changes.Skipped);
            if (changes.OfNoProject > 0)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture, $"{changes.OfNoProject} changed {(changes.OfNoProject == 1 ? "file belongs" : "files belong")} to no project."));
            }
        }

        if (look is not null)
        {
            HashSet<string> known = [.. set.Parts.Parts.Select(part => part.Folder)];
            ProjectPart[] others = [.. look.Parts.Where(part => !known.Contains(part.Folder))];

            // Those past the look's cap that have no name here, but for as many as the thread knows of itself.
            int unnamed = Math.Max(0, look.Over - look.Parts.Count(part => part.PastCap) - (OverOf(set) - set.Parts.Parts.Count(part => part.PastCap)));
            if (forAgents)
            {
                Members(set, ran, look, isAlone, warnings, others.Length + unnamed, round);
            }
            else
            {
                Say(others, "not among this thread's projects", "not among this thread's projects", unnamed);
                Members(set, ran, look, isAlone, warnings, notKept: null, round);
            }

            Count(look.TooDeep, "folder with project files, too far down", "folders with project files, too far down");
            Count(look.Unread, "folder that Saffron couldn't read", "folders that Saffron couldn't read");
            Count(look.NotText, "folder whose name isn't text", "folders whose names aren't text");

            // Of a project of one part this would be said at every check of a large repository, with nothing wrong; what the look did find is named above all the same.
            if (look.State != PartsLookState.Whole && !(isAlone && look.State == PartsLookState.Cut))
            {
                warnings.Add(look.State switch
                {
                    PartsLookState.Cut => "This folder has more files than Saffron lists, so it didn't look for other projects.",
                    PartsLookState.Late => "Looking for other projects took too long, so there may be some that weren't checked.",
                    _ => "Saffron couldn't look for other projects, so there may be some that weren't checked.",
                });
            }
        }

        if (round is { FilesChanged: not false })
        {
            warnings.Add(round.FilesChanged == true ? "Files changed while the check ran." : "Saffron couldn't tell whether files changed while the check ran.");
        }

        if (isAlone && warnings.Count == 0)
        {
            return null;
        }

        List<string> covered = [];
        if (ran.Where(part => part.Earlier).Select(part => ProjectName(part.Folder)).ToArray() is { Length: > 0 } earlier)
        {
            covered.Add($"Passed before, on the same files: {Listed(earlier, 0)}.");
        }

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

        void Count(int count, string one, string many)
        {
            if (count > 0)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Not covered: {count} {(count == 1 ? one : many)}."));
            }
        }

        // An agent is given a count, as of any folder whose name the thread keeps nothing of.
        void SaySkipped(IReadOnlyList<string> folders)
        {
            if (folders.Count > 0)
            {
                string named = forAgents ? string.Create(CultureInfo.InvariantCulture, $"{folders.Count} {(folders.Count == 1 ? "folder" : "folders")}")
                    : Listed([.. folders.Select(FolderName)], 0) + (folders.Count == 1 ? ", a folder" : ", folders");
                warnings.Add($"Not covered: {named} Saffron skips, {ChangedByThread}.");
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

    /// <summary>
    /// The folders and tests that depend on a part's own check. <paramref name="look"/> goes by the lines the thread kept (<see cref="KeptLines"/>); here is only whether each ran.
    /// </summary>
    /// <param name="notKept">
    /// For agents: how many other folders the thread keeps no name of. The members it keeps none of are counted with them. Null for the user's row, which names each.
    /// </param>
    private static void Members(ProjectCommandSet set, IReadOnlyList<CheckPart> ran, ProjectLook look, bool isAlone, List<string> warnings, int? notKept, CheckRound? round)
    {
        // Only Saffron's own line is known to build and test them: not the user's in its place, nor an agent's.
        HashSet<string> ranIn = [.. ran.Where(part => part.End != CheckPartEnd.Lost).Select(part => part.Folder)];
        HashSet<string> detected = [.. set.Checks.Where(check => check.Source == ProjectCommandSource.Detected).Select(check => check.Folder).Where(ranIn.Contains)];

        // What goes with a part where nothing ran is run by nobody, whatever its files say.
        // Not those of one that only wasn't run this round: it is said to be, and they go with it.
        HashSet<string> notNow = [.. round?.NotRun ?? []];
        PartMember[] untested = [.. look.Known.Where(member => !detected.Contains(member.Of) && !notNow.Contains(member.Of)), .. look.NotKnown.Where(member => !MayHaveRun(member) && !notNow.Contains(member.Of))];
        HashSet<string> atStart = [.. set.Parts.Look?.Members.Select(member => member.Folder) ?? []];

        // The thread keeps the names of those not known to be covered, and none of those a check covers: only the first are known to be in the last commit.
        Name("Not covered", untested, 0, notKept ?? 0);

        // Of a project of one part this is only said of a changed one (AC-4, AC-18), and of one its line may not take in since what is beside it changed.
        PartMember[] notKnown =
        [
            .. look.NotKnown.Where(member => MayHaveRun(member)
                && (!isAlone || round?.Changes?.IsIn(member.Folder) == true || (look.Changed.Contains(member.Of) && !atStart.Contains(member.Folder)))),
        ];
        Name("Not known to be covered", notKnown, isAlone ? 0 : look.MoreNotKnown, 0);

        foreach (UntestedKinds left in look.Untested.Where(left => detected.Contains(left.Folder)))
        {
            warnings.Add($"{(left.IsKnown ? "Not covered" : "Not known to be covered")}: the {PartKinds.Shown(left.Kinds).Replace(", ", " and ", StringComparison.Ordinal)} tests in {FolderName(left.Folder)}.");
        }

        // Tests below a pytest: the nearest one may not have run, and one from further up still goes there.
        bool MayHaveRun(PartMember member) => ranIn.Contains(member.Of)
            || (member.IsBelowPytest && set.Checks.Any(check => ranIn.Contains(check.Folder) && check.Line.Contains("pytest", StringComparison.Ordinal)
                && (check.Folder.Length == 0 || member.Folder.StartsWith(check.Folder + "/", StringComparison.Ordinal))));

        void Name(string lead, PartMember[] members, int more, int others)
        {
            bool isForAgents = notKept is not null;
            PartMember[] named = isForAgents ? [.. members.Where(member => atStart.Contains(member.Folder))] : members;
            IGrouping<(string Of, bool IsBelowPytest), PartMember>[] groups = [.. named.GroupBy(member => (member.IsBelowPytest ? string.Empty : member.Of, member.IsBelowPytest))];
            for (int index = 0; index < groups.Length; index++)
            {
                warnings.Add($"{lead}: {Of(groups[index], !isForAgents && index == groups.Length - 1 ? more : 0)}.");
            }

            if (isForAgents)
            {
                CountNotKept(lead, members.Length - named.Length + more + others);
            }
        }

        void CountNotKept(string lead, int count)
        {
            if (count > 0)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture, $"{lead}: {count} {(count == 1 ? "folder with project files that isn't" : "folders with project files that aren't")} among this thread's projects."));
            }
        }

        static string Of(IEnumerable<PartMember> members, int more)
        {
            PartMember[] all = [.. members];
            string names = Listed([.. all.Select(member => FolderName(member.Folder))], more);
            return all[0].IsBelowPytest ? names + ", below a folder that runs pytest"
                : $"{names}, {(all.Length + more == 1 ? "a member" : "members")} of {ProjectName(all[0].Of)}'s workspace";
        }
    }

    private static string Listed(string[] names, int more)
    {
        int left = more + Math.Max(0, names.Length - MostNamed);
        return string.Join(", ", names.Take(MostNamed)) + (left > 0 ? " and " + Counted(left) : string.Empty);
    }

    private static string Counted(int more) => string.Create(CultureInfo.InvariantCulture, $"{more} more");

    /// <summary>A folder where a sentence begins, as the brief names it: without its slash.</summary>
    private static string Start(string folder) => folder.Length == 0 ? "The top folder" : ProjectName(folder);

    internal void Write(Utf8JsonWriter writer, string name)
    {
        writer.WriteStartObject(name);
        RunStepOutput.WriteNames(writer, CoveredField, Covered);
        RunStepOutput.WriteNames(writer, NotCoveredField, NotCovered);
        writer.WriteEndObject();
    }
}
