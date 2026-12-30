using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Commits;
using Saffron.Core.Definitions;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Storage;
using Saffron.Core.Text;
using Saffron.Core.Workflows;

namespace Saffron.Core.Projects;

/// <summary>What of a project's <c>.saffron/commands.yml</c> could be read, and why not when it couldn't.</summary>
internal sealed record CommandsFileRead(LoadedCommands? File, string? Problem);

/// <summary>
/// Settings, Projects (feature 0047, round D; D-S1 to D-S9): a project's commands as the next thread would take them, and the user's own among them. It writes only
/// Saffron's store. The file is read through the definitions' bounded loader. No name, line, hash or path is logged.
/// </summary>
/// <param name="readFile">Reads the commands file of a project's folder.</param>
/// <param name="git">Says whether a project's folder is a repository.</param>
/// <param name="myCheckout">Which projects' new threads start in the checkout (<see cref="PushSwitches.MyCheckoutPrefix"/>).</param>
internal sealed class ProjectSettingsService(
    IThreadStore store, ProjectService projects, Func<string, CancellationToken, Task<CommandsFileRead>> readFile, IGitTool git,
    PushSwitches myCheckout, TimeProvider time) : IProjectSettings
{
    internal const string Empty = "Type the command first.";
    internal const string OneLine = "Type one line. A command can't have a line break.";
    internal const string Hidden = "This line has a character that can't be seen. Type the command instead of pasting it.";
    internal const string NotAName = "This name can't have a command.";
    internal const string CouldNotDetect = "Saffron couldn't look at this project's files. Its commands are as they were.";
    internal const string NoSuchPart = "That folder has no project files now.";
    internal const string CouldNotRead = "Couldn't read this project's settings.";
    internal static readonly string TooLong = $"A command can have {CommandsFile.MaxCommandLength:N0} characters at most.";

    public Task<ProjectSettings?> ReadAsync(string projectId, CancellationToken cancellationToken) => ViewAsync(projectId, problem: null, cancellationToken);

    public async Task<ProjectSettings?> SetCommandAsync(string projectId, string folder, string name, string line, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(line);
        string typed = line.Trim();
        if (WhyNot(name, typed) is string refused)
        {
            return await ViewAsync(projectId, refused, cancellationToken).ConfigureAwait(false);
        }

        return await WriteAsync(projectId, folder, new SetUserProjectCommand(projectId, name, typed) { Folder = folder }, cancellationToken).ConfigureAwait(false);
    }

    public Task<ProjectSettings?> ClearCommandAsync(string projectId, string folder, string name, CancellationToken cancellationToken) =>
        WriteAsync(projectId, folder, new ClearUserProjectCommand(projectId, name) { Folder = folder }, cancellationToken, takesBack: true);

    public Task<ProjectSettings?> SetPartLeftOutAsync(string projectId, string folder, bool leftOut, CancellationToken cancellationToken) =>
        WriteAsync(projectId, folder, new SetProjectPartLeftOut(projectId, folder, leftOut), cancellationToken, takesBack: !leftOut);

    public async Task<ProjectSettings?> DetectAgainAsync(string projectId, CancellationToken cancellationToken)
    {
        // Only the look has a limit: what it found is written with the caller's own token, so the answer is never "as they were" for a write still on its way.
        bool looked = projects.Find(projectId) is ProjectRecord project
            && await FolderLook.AtMostAsync(async stop => projects.IsAvailable(project) ? await projects.DetectAsync(project, stop).ConfigureAwait(false) : null, late: null, time, cancellationToken)
                .ConfigureAwait(false) is { } found
            && await projects.StoreDetectedAsync(project, found, namesInLog: false, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(projectId, looked ? null : CouldNotDetect, cancellationToken).ConfigureAwait(false);
    }

    public Task<ProjectSettings?> WithdrawAcceptanceAsync(string projectId, CancellationToken cancellationToken) =>
        WriteAsync(projectId, ProjectPart.Top, new WithdrawProjectCommandsAcceptance(projectId), cancellationToken);

    public async Task<ProjectSettings?> SetNewThreadsInAsync(string projectId, WorkspaceKind kind, CancellationToken cancellationToken)
    {
        if (projects.Find(projectId) is not null)
        {
            await myCheckout.SetAsync(projectId, kind == WorkspaceKind.Checkout, cancellationToken).ConfigureAwait(false);
        }

        return await ViewAsync(projectId, problem: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>D-S4: why the line can't be the user's own, or null. Nothing here gives it a privilege: it is asked about, sandboxed and guarded as any other.</summary>
    private static string? WhyNot(string name, string line) =>
        line.Length == 0 ? Empty
        : line.AsSpan().ContainsAny('\n', '\r') ? OneLine
        : line.Length > CommandsFile.MaxCommandLength ? TooLong
        : HiddenCharacters.Replace(line) != line ? Hidden
        : ProjectCommandSets.IsUsable(name, line) ? null : NotAName;

    /// <param name="folder">The part it is about: one that isn't there now is refused.</param>
    /// <param name="takesBack">It takes away what was set before: also for a folder that is no part now, or it would count again when the folder comes back (infosec L-5).</param>
    private async Task<ProjectSettings?> WriteAsync(string projectId, string folder, WriteOp change, CancellationToken cancellationToken, bool takesBack = false)
    {
        if (!takesBack && folder != ProjectPart.Top && !(await projects.ReadCommandsAsync(projectId, cancellationToken).ConfigureAwait(false)).Parts.Any(part => part.Folder == folder && !part.PastCap))
        {
            return await ViewAsync(projectId, NoSuchPart, cancellationToken).ConfigureAwait(false);
        }

        if (projects.Find(projectId) is not null)
        {
            await store.WriteAsync(new WriteCommand([change], Flush: true), cancellationToken).ConfigureAwait(false);
        }

        return await ViewAsync(projectId, problem: null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ProjectSettings?> ViewAsync(string projectId, string? problem, CancellationToken cancellationToken)
    {
        if (projects.Find(projectId) is not ProjectRecord project)
        {
            return null;
        }

        StoredProjectCommands stored = await projects.ReadCommandsAsync(projectId, cancellationToken).ConfigureAwait(false);
        (CommandsFileRead read, bool isRepository) = await FolderLook.AtMostAsync(
            async stop => projects.IsAvailable(project)
                ? (await readFile(project.Path, stop).ConfigureAwait(false), await git.ProbeAsync(project.Path, stop).ConfigureAwait(false) is not NotUsable { Reason: WorktreeUnavailable.NotARepository })
                : (new CommandsFileRead(null, null), true),
            (new CommandsFileRead(null, CouldNotRead), true), time, cancellationToken).ConfigureAwait(false);
        ProjectCommandSet set = ProjectCommandSets.Effective(stored, read.File);
        return new ProjectSettings(
            projectId,
            [.. set.All.Select(command => new ProjectCommandRow(
                HiddenCharacters.Replace(command.Name), HiddenCharacters.Replace(command.Line), ProjectCommandSets.OriginOf(command.Source), ProjectCommandSet.IsListed(command)) { Folder = command.Folder })],
            await myCheckout.ReadAsync(projectId, cancellationToken).ConfigureAwait(false) ? WorkspaceKind.Checkout : WorkspaceKind.Worktree,
            read.Problem is string why ? HiddenCharacters.Replace(why) : null,
            HasAcceptance: stored.State.AcceptedFileSha256 is not null || stored.State.AcceptedAgentSha256 is not null,
            problem)
        {
            Parts = [.. stored.Parts.Where(part => !part.PastCap).Select(part => new ProjectPartRow(part.Folder, Shown(part.Folder), PartKinds.Shown(part.Kind), part.LeftOut))],
            Notes = NotesOf(stored.State.Look),
            IsRepository = isRepository,
        };
    }

    /// <summary>The most folders a note names of one workspace; the rest are counted.</summary>
    private const int MostNamed = 3;

    private static string Shown(string folder) => folder.Length == 0 ? string.Empty : CommandRules.FolderForDisplay(folder) + "/";

    /// <summary>In a sentence, quoted as a check's sentences quote it (infosec M-2).</summary>
    private static string Named(string folder) => folder.Length == 0 ? string.Empty : CheckCoverage.Quoted(CommandRules.FolderForDisplay(folder), "/");

    private static ProjectPartsNotes NotesOf(ProjectPartsLook? look)
    {
        if (look is null)
        {
            return ProjectPartsNotes.None;
        }

        PartsNotLookedFor not = look.State switch
        {
            PartsLookState.Whole => PartsNotLookedFor.None,
            PartsLookState.Cut => PartsNotLookedFor.TooManyFiles,
            PartsLookState.Late => PartsNotLookedFor.TookTooLong,
            _ => PartsNotLookedFor.CouldNotList,
        };
        List<NotKnownCovered> notKnown = [.. look.Members.GroupBy(member => (member.IsBelowPytest, member.Of))
            .Select(of => new NotKnownCovered([.. of.Take(MostNamed).Select(member => Named(member.Folder))], Math.Max(0, of.Count() - MostNamed), Named(of.Key.Of)) { IsBelowPytest = of.Key.IsBelowPytest })];
        if (look.MoreMembers > 0 && notKnown.Count > 0)
        {
            notKnown[^1] = notKnown[^1] with { More = notKnown[^1].More + look.MoreMembers };
        }

        return new ProjectPartsNotes(not, look.Over, look.TooDeep, look.Skipped, look.NotText, look.KeptFromBefore) { NotKnown = notKnown, NotThere = look.NotThere, Unread = look.Unread };
    }
}
