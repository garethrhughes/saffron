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
