using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Settings;

/// <summary>The words of Settings, Projects (SettingsProjectCommands; feature 0047, round D), in infosec's wording where the brief replaced the designer's.</summary>
public static class ProjectSentences
{
    public const string Title = "Projects";
    public const string Subtitle = "Folders Saffron can work in, and where new threads run.";
    public const string Label = "PROJECTS";
    public const string RemoveNote = "Remove is available once a project has no threads. Removing never touches the folder.";
    public const string OpenFolder = "Open folder…";
    public const string NoProjects = "No projects yet. Open a folder to add one.";

    public const string NewThreadsIn = "New threads in";
    public const string Remove = "Remove…";
    public const string RemoveAnswer = "Remove";
    public const string Cancel = "Cancel";

    public const string Rule = "Review rule";
    public const string Change = "Change";

    public const string Commands = "Commands";
    public const string CommandsIntro = "What workflows run to check this project, and what agents are told to use. A change counts from the next thread.";
    public const string DetectAgain = "Detect again";
    public const string NotSet = "Not set";
    public const string NotAcceptedYet = ", not accepted yet";
    public const string UseMyOwn = "Use my own";
    public const string Set = "Set";
    public const string Clear = "Clear";
    public const string Save = "Save";
    public const string OwnLine = "One line, used in place of any other of this name from the next thread on. Agents are told it, and you can allow it for a thread.";
    public const string CheckIsSeparate = "Joined from the stages Saffron detected. Your own commands above aren't in it.";

    /// <summary>Not drawn by the designer yet: the acceptance of a file's or an agent's commands taken back (ADR 0074; R-085).</summary>
    public const string Accepted = "You accepted commands from this project's file or an agent. Withdraw takes back both, and the next thread asks again. Threads that have begun keep theirs.";
    public const string Withdraw = "Withdraw acceptance";

    public const string CouldNotSave = "Couldn't save the change.";
    /// <summary>In capitals here: the Linux backend draws no text transform.</summary>
    public const string MissingBadge = "MISSING";
    public const string CouldNotRemove = "Couldn't remove this project.";
    public const string CouldNotRead = "Couldn't read this project's settings.";

    public static string Threads(int count) => count == 1 ? " · 1 thread" : $" · {count} threads";

    public static string Source(ProjectCommandOrigin origin) => RunSentences.CommandSource(origin);

    /// <summary>Asked once (DQ-52): Cancel has the focus.</summary>
    public static DialogRequest RemoveDialog(string project) => new(
        $"Remove {project} from Saffron?",
        [new DialogRun("Its folder isn't touched.")],
        [],
        [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(RemoveAnswer, DialogButtonKind.Danger)],
        FocusedButton: 0,
        CancelButton: 0);
}
