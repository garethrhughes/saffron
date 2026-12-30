using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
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
    /// <summary>Under the empty field of a line that is the repository's or an agent's (DQ-500), in infosec's words.</summary>
    public const string StartsEmpty = "It starts empty, as that line isn't yours. What you save here counts as yours: no thread asks you to accept it first.";
    public const string NeedsARepository = "New worktree needs a git repository.";
    public const string CheckIsSeparate = "Joined from the stages Saffron detected. Your own commands above aren't in it.";

    /// <summary>The one command a workflow runs by its name.</summary>
    internal const string CheckName = "check";

    /// <summary>The repository's own folder, over its commands (DQ-552).</summary>
    public const string TopFolder = "Top folder";

    /// <summary>Beside a folder whose switch is off (feature 0051, AC-24; not drawn by the designer yet).</summary>
    public const string LeftOut = "Left out of the check";

    /// <summary>The same by the top folder while the user's own check, or the one in the project's file, runs all the same (AC-11).</summary>
    public const string DetectedLeftOut = "Only the detected check is left out";

    /// <summary>Which check runs, under a project's commands while it has more than one folder with project files (feature 0051; not the designer's words yet).</summary>
    public const string OwnCheckOnly = "A workflow's check runs this project's own check only.";
    public const string EachFoldersCheck = "A workflow's check runs the check of each folder that has one and isn't left out.";
    public const string OnlyLeftOutHaveCheck = "Only folders that are left out have a check, so no check runs.";

    /// <summary>In place of the sentences above when no folder has a check: Saffron's own step may look for one then (AC-8).</summary>
    public const string NoFolderHasCheck = "No folder has a check. When a workflow needs one, Saffron may ask an agent to look for one first.";

    /// <summary>What agents are told of the commands (<c>SaffronPreamble</c> has the number).</summary>
    public const string MostAgentsAreTold = "Agents are told at most 20 of these commands, the top folder's first.";

    public const string NoneLeft = "Every folder is left out, so this project has no check.";

    /// <summary>Not drawn by the designer yet: the acceptance of a file's or an agent's commands taken back (ADR 0074; R-085).</summary>
    public const string Accepted = "You accepted commands from this project's file or an agent. Withdraw takes back both, and the next thread asks again. Threads that have begun keep theirs.";
    public const string Withdraw = "Withdraw acceptance";

    public const string CouldNotSave = "Couldn't save the change.";
    /// <summary>In capitals here: the Linux backend draws no text transform.</summary>
    public const string MissingBadge = "MISSING";
    public const string CouldNotRemove = "Couldn't remove this project.";
    public const string CouldNotRead = "Couldn't read this project's settings.";

    public const string OwnCommands = "Your own commands for it";
    public const string LeftOutFolders = "Which folders you left out of its check";
    public const string ItsRule = "Its review rule";
    public const string WhatYouAccepted = "What you accepted for it";
    public const string ConnectionValues = "The values and sign-ins you gave its connections";
    public const string Choices = "Its choices for new threads, git hooks, pushes and pull requests";
    public const string Draft = "The message you haven't sent";

    private const string FolderStays = "The folder and its files stay.";

    public static string Threads(int count) => count == 1 ? " · 1 thread" : $" · {count} threads";

    /// <summary>A screen reader's name for a folder's switch: what it does, and how it stands. Not that the folder is checked: it may have no check.</summary>
    public static string LeaveOutName(string folder, bool isLeftOut) => $"Leave {folder} out of the check: {(isLeftOut ? "yes" : "no")}";

    public static string LeaveDetectedOutName(bool isLeftOut) => $"Leave the top folder's detected check out: {(isLeftOut ? "yes" : "no")}";

    /// <summary>Feature 0051, AC-11.</summary>
    public static string OwnCheck(int folders) =>
        $"A check of your own here, or one in this project's file, is this project's own check: the only one that runs. Saffron found {Counted(folders, "project", "projects")} here, and can't tell which of them it covers.";

    /// <summary>What Saffron didn't take when it looked for the project's folders (feature 0051, AC-2 to AC-5), a sentence each. The words are not the designer's yet.</summary>
    public static IEnumerable<string> FolderNotes(ProjectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ProjectPartsNotes notes = settings.Notes;
        if (settings.Parts.Any(part => part.Folder.Length > 0))
        {
            yield return WhatCheckRuns(settings);
            yield return MostAgentsAreTold;
        }

        if (notes.NotLookedFor != PartsNotLookedFor.None)
        {
            yield return notes.NotLookedFor switch
            {
                PartsNotLookedFor.TooManyFiles => "This repository has more files than Saffron lists, so it looked for projects in the top folder only.",
                PartsNotLookedFor.TookTooLong => "Listing this repository's files took too long, so Saffron looked for projects in the top folder only.",
                _ => "Saffron couldn't list this repository's files, so it looked for projects in the top folder only.",
            };
        }

        if (notes.KeptFromBefore)
        {
            yield return "Saffron couldn't look for projects when the last thread started, so it took the ones found before.";
        }

        if (notes.PastCap > 0)
        {
            yield return $"{Counted(notes.PastCap, "more folder has", "more folders have")} project files. Saffron takes no more than it lists here, so {(notes.PastCap == 1 ? "it has" : "they have")} no commands.";
        }

        if (notes.TooDeep > 0)
        {
            yield return $"{Counted(notes.TooDeep, "folder", "folders")} with project files {(notes.TooDeep == 1 ? "is" : "are")} too far down, and left out.";
        }

        if (notes.Skipped > 0)
        {
            yield return $"{Counted(notes.Skipped, "folder", "folders")} with project files {(notes.Skipped == 1 ? "is" : "are")} in folders Saffron skips, such as examples and vendor.";
        }

        if (notes.NotText > 0)
        {
            yield return $"{Counted(notes.NotText, "file name isn't", "file names aren't")} valid text, and left out.";
        }

        if (notes.NotThere > 0)
        {
            yield return $"{Counted(notes.NotThere, "folder", "folders")} had project files in the last commit that aren't there now, or that a link stands in for, and {(notes.NotThere == 1 ? "is" : "are")} left out.";
        }

        if (notes.Unread > 0)
        {
            yield return $"{Counted(notes.Unread, "folder", "folders")} with project files couldn't be read, and {(notes.Unread == 1 ? "is" : "are")} left out.";
        }

        foreach (NotKnownCovered part in notes.NotKnown)
        {
            string names = string.Join(", ", part.Folders) + (part.More > 0 ? $" and {part.More} more" : string.Empty);
            string members = part.Folders.Count + part.More == 1 ? "a member" : "members";
            string why = part.IsBelowPytest ? "below a folder that runs pytest" : $"{members} of {(part.Of.Length == 0 ? "the top folder" : part.Of)}'s workspace";
            yield return $"Not known to be covered: {names}, {why}.";
        }
    }

    /// <summary>Feature 0051, AC-11 and AC-14: which of the checks run.</summary>
    private static string WhatCheckRuns(ProjectSettings settings) =>
        settings.Parts.All(part => part.IsLeftOut) ? NoneLeft
            : OwnCheckRuns(settings) ? OwnCheckOnly
            : !settings.Commands.Any(command => command.Name == CheckName) ? NoFolderHasCheck
            : settings.Commands.Any(command => command.Name == CheckName && !settings.Parts.Any(part => part.Folder == command.Folder && part.IsLeftOut)) ? EachFoldersCheck
            : OnlyLeftOutHaveCheck;

    /// <summary>Whether the check that runs is the project's own: the user's for the top folder or the repository's file's, unless every folder is left out.</summary>
    internal static bool OwnCheckRuns(ProjectSettings settings) =>
        !settings.Parts.All(part => part.IsLeftOut) && TopCheck(settings)?.Origin is ProjectCommandOrigin.User or ProjectCommandOrigin.Repository;

    private static ProjectCommandRow? TopCheck(ProjectSettings settings) => settings.Commands.FirstOrDefault(command => command.Folder.Length == 0 && command.Name == CheckName);

    private static string Counted(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    public static string Source(ProjectCommandOrigin origin) => RunSentences.CommandSource(origin);

    /// <summary>Asked once (DQ-52, DQ-503): Cancel has the focus, and what goes with the project is named, one point each.</summary>
    public static DialogRequest RemoveDialog(string project, IReadOnlyList<string> goes) => new(
        $"Remove {project} from Saffron?",
        [new DialogRun(goes.Count == 0 ? FolderStays : $"{FolderStays} What goes:")],
        [],
        [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(RemoveAnswer, DialogButtonKind.Danger)],
        FocusedButton: 0,
        CancelButton: 0)
    {
        Points = goes,
    };
}
