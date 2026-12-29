using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>Commands Saffron didn't run (feature 0047, round I; RunAnswers.dc.html, a sheet), for the row that is opened.</summary>
public static partial class Fixtures
{
    /// <summary>DQ-506 and DQ-534: the first row, which the app opens as the fixture opens, says all of it once; the second keeps its two lines.</summary>
    public const string RefusedOpened = "refused-opened";

    /// <summary>The call of the row that is opened.</summary>
    public const long RefusedOpenedSeq = 2;

    private const string ProtectedFolderTold =
        "Saffron didn't run this command: a protected folder in this thread's folder (its .git, or the git hooks folder) is a link, or is missing where the repository's settings name it. Saffron needs a real folder there; the file tools still work.";

    private static FakeWorld WithRefusedRows(TimeProvider? time)
    {
        const string title = "Why won't it run?";
        WhyLines link = new("A protected folder in this thread's folder is a link, missing or moved.", "See what changed: it must be a real folder. The file tools still work.");
        const string git = "Saffron couldn't tell what this does with git, so it didn't run it.";
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [
                new UserMessageItem(1, "Run the tests."),
                ToolCall(RefusedOpenedSeq, "Bash", ToolKind.Command, "npm test", ToolCallStatus.Failed, ProtectedFolderTold) with { Why = link, Opened = new WhyOpened(ProtectedFolderTold, $"{link.First} See what changed: it must be a real folder.") },
                ToolCall(3, "Bash", ToolKind.Command, "npm run lint", ToolCallStatus.Failed, ProtectedFolderTold) with { Why = link, Opened = new WhyOpened(ProtectedFolderTold) },
                ToolCall(4, "Bash", ToolKind.Command, "git $(cat args) .", ToolCallStatus.Refused, git) with { Why = new WhyLines(git) },
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Done, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }
}
