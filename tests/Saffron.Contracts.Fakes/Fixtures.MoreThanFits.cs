using System.Globalization;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>Feature 0050: every list of the window with more in it than fits, each tried with real input by check-scrolling.sh.</summary>
public static partial class Fixtures
{
    /// <summary>A thread that changed forty files, in a window with many projects, a workflow of many steps and the tabs of many commands; the Changes panel open.</summary>
    public const string MoreThanFits = "changes-more-than-fits";

    /// <summary>
    /// Forty changed files under each other, as an owner's round had them (feature 0050, AC-13): of different lengths, one deleted, one over a thousand lines, one binary, one
    /// too large and one that can't be read. Each line says which it is of which file.
    /// </summary>
    public const string ManyFiles = "changes-many-files";

    /// <summary>Those of <see cref="ManyFiles"/> that aren't open lines: by their number.</summary>
    public const int DeletedNumber = 12;
    public const int LongNumber = 25;
    public const int LongNumberLines = 1204;
    public const int BinaryNumber = 30;
    public const int LargeNumber = 31;
    public const int UnreadableNumber = 33;

    /// <summary>The same with the workflow and the terminal in the middle of what they have: every fade of the app is drawn, whose colour check-geometry.sh samples.</summary>
    public const string Fades = "changes-fades";

    /// <summary>The skill caveman open, with many files, among many agents.</summary>
    public const string SkillsMoreThanFit = "skills-more-than-fit";

    /// <summary>The files of <see cref="MoreThanFits"/>'s round; the whole thread has <see cref="FilesOfTheThread"/>.</summary>
    public const int FilesOfTheRound = 40;

    public const int FilesOfTheThread = 45;

    private const int LinesOfEach = 120;
    private const int ManyProjects = 30;
    private const int ManySteps = 16;
    public const int ManyCommands = 16;
    private const int ManyAgents = 40;
    private const int ManySkillFiles = 60;

    private static string Numbered(string before, int number, string after = "") => string.Create(CultureInfo.InvariantCulture, $"{before}{number:D2}{after}");

    private static FakeWorld WithMoreThanFits(TimeProvider? time, int currentStep = 1)
    {
        FakeWorld world = TerminalThread(
            time, ThreadState.Done, [.. Enumerable.Range(1, ManyCommands).Select(number => Command(100 + number, Numbered("npm test -- part-", number), ToolCallStatus.Running, CommandState.Running))],
            SendBlock.None);

        ChangedFile[] files = [.. Enumerable.Range(1, FilesOfTheThread).Select(number => new ChangedFile(FileId(number), ChangeKind.Modified, Numbered("src/part/file-", number, ".ts")))];
        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.ThisRound, files[..FilesOfTheRound]));
        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.WholeThread, files));
        foreach ((ChangedFile file, int index) in files.Select(static (file, index) => (file, index + 1)))
        {
            world.Changes.SetFile(TextHeader(index, file.Path, ChangeKind.Modified, 4_000, 5_000),
            [
                new DiffLine(DiffLineKind.Hunk, "@@ -1,120 +1,120 @@"),
                .. Enumerable.Range(1, LinesOfEach).Select(line => new DiffLine(DiffLineKind.Added, Numbered("export const line", line, " = ['a name long enough to go on past the right edge of the panel', 'and of the window', 'whatever its width is', 'to its end'].join(' ')"), NewNumber: line)),
            ]);
        }

        world.Workspace.Publish([.. Enumerable.Range(1, ManyProjects).Select(number => new ProjectChanged(new ProjectRow(Numbered("project-", number), Numbered("project-", number), []), 2 + number))]);
        world.Stages.Publish(MainThread, StripView with
        {
            Pills = [.. Enumerable.Range(1, ManySteps).Select(number => new StripPill(
                Numbered("step-", number), StageKind.Agent, Numbered("Step ", number), number == currentStep ? StageMark.Working : StageMark.NotYet, IsCurrent: number == currentStep, null))],
        });
        return world;
    }

    /// <summary>How many lines a file of <see cref="ManyFiles"/> has.</summary>
    public static int LinesOfFile(int number) => number == LongNumber ? LongNumberLines : 6 + (number * 7 % 40);

    private static FakeWorld WithManyFiles(TimeProvider? time)
    {
        FakeWorld world = WithMoreThanFits(time);
        ChangedFile[] files =
        [
            .. Enumerable.Range(1, FilesOfTheThread).Select(number =>
                new ChangedFile(FileId(100 + number), number == DeletedNumber ? ChangeKind.Deleted : ChangeKind.Modified, Numbered("src/part/file-", number, ".ts"))),
        ];
        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.ThisRound, files[..FilesOfTheRound]));
        world.Changes.Set(MainThread, FakeChangesService.Listing(ChangesScope.WholeThread, files));
        for (int number = 1; number <= files.Length; number++)
        {
            ChangedFile file = files[number - 1];
            FileDiffHeader header = TextHeader(100 + number, file.Path, file.Kind, 4_000, 5L * 1024 * 1024);
            int current = number;
            if (number is BinaryNumber or LargeNumber)
            {
                world.Changes.SetFile(header with { Kind = number == BinaryNumber ? FileDiffKind.Binary : FileDiffKind.TooLarge }, []);
            }
            else if (number != UnreadableNumber)
            {
                DiffLineKind kind = file.Kind == ChangeKind.Deleted ? DiffLineKind.Removed : DiffLineKind.Added;
                world.Changes.SetFile(header, [new DiffLine(DiffLineKind.Hunk, "@@ -1 +1 @@", 1, 1),
                    .. Enumerable.Range(1, LinesOfFile(number)).Select(line => new DiffLine(kind, string.Create(CultureInfo.InvariantCulture, $"export const line{line} = 'of file {current}'"), NewNumber: line))]);
            }
        }

        return world;
    }

    private static FakeWorld WithManySkillFiles(TimeProvider? time)
    {
        FakeWorld world = SkillPage(time);
        DefinitionCatalog few = world.Threads.Definitions;
        world.Threads.Definitions = few with
        {
            Agents = [.. few.Agents, .. Enumerable.Range(1, ManyAgents).Select(number => new DefinitionRow(new DefinitionRef(DefinitionKind.Agent, Numbered("agent-", number), AgentOrigin.Project), "sonnet", null))],
        };
        world.Threads.SkillFolders[OpenSkill] = world.Threads.SkillFolders[OpenSkill] with
        {
            Files = [new SkillFileRow("SKILL.md", SkillFileKind.Text), .. Enumerable.Range(1, ManySkillFiles).Select(number => new SkillFileRow(Numbered("notes/part-", number, ".md"), SkillFileKind.Text))],
        };
        return world;
    }
}
