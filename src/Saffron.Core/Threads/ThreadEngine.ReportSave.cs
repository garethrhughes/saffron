using Microsoft.Extensions.Logging;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Saving a workflow's report into the project (feature 0020, AC-13; ADR 0063, point 10): the user's action, never a workflow's. The
/// report is read from the thread's folder of Saffron's store, by its file name alone, and written through the report folder policy
/// (<see cref="ReportFile.WriteAsync"/>) into the thread's working folder: a new file, never replacing one, in folders made one at a
/// time, none a link, none a git folder or a folder the thread may not write. Under <c>.saffron/</c> only <c>reports</c> may be named,
/// so a report can never land among the project's agents, skills or workflows. It is written behind the thread's snapshot gate, so
/// no snapshot is half taken around it. Logs the outcome only: never the name, the folder or the content.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>The one folder under <c>.saffron/</c> a report may be saved into.</summary>
    private const string ReportsFolder = "reports";

    public async Task<ReportSaveResult> SaveReportToProjectAsync(ThreadId thread, string report, string folder, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(folder);
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            return NotSaved(ReportSaveRefusal.NoReport);
        }

        WorkspaceRecord? workspace;
        lock (entry.Gate)
        {
            workspace = entry.Workspace;
        }

        if (workspace is null || workspace.Kind == WorkspaceKind.Scratchpad)
        {
            return NotSaved(ReportSaveRefusal.NoProject);
        }

        if (report.Length == 0 || report is "." or ".." || !string.Equals(Path.GetFileName(report), report, StringComparison.Ordinal)
            || report.Contains('\\', StringComparison.Ordinal) || report.Contains('\0', StringComparison.Ordinal))
        {
            return NotSaved(ReportSaveRefusal.NoReport);
        }

        if (!AllowedReportFolder(folder))
        {
            return NotSaved(ReportSaveRefusal.FolderRefused);
        }

        byte[]? content = await Task.Run(() => ReadStoredReport(entry.Id, report), cancellationToken).ConfigureAwait(false);
        if (content is null)
        {
            return NotSaved(ReportSaveRefusal.NoReport);
        }

        await entry.SnapshotGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TurnFolder place = await TurnFolderAsync(entry, cancellationToken).ConfigureAwait(false);
            if (place.Problem is not null)
            {
                return NotSaved(ReportSaveRefusal.FolderRefused);
            }

            // The folder's gate, as a commit takes it (reviewer, minor), keyed as a commit and a turn key it, by the work tree (infosec
            // re-check, N-2): a turn of any thread given this folder waits for the save, and a commit in it waits too, so the report is
            // never written into a tree being committed.
            string workTree = PlaceOf(entry)?.WorkTree ?? place.WorkingDirectory;
            using CommitFolderHold folderHold = await HoldCommitFolderAsync(workTree, cancellationToken, Signals.ReportSaveFolderAwaited).ConfigureAwait(false);

            string? written = await ReportFile.WriteAsync(place.WorkingDirectory, folder, report, content, place.WriteProtected, cancellationToken).ConfigureAwait(false);
            if (written is null)
            {
                return NotSaved(ReportSaveRefusal.FolderRefused);
            }

            ReportSavedLog(logger, content.Length);
            return new ReportSaved(written);
        }
        finally
        {
            entry.SnapshotGate.Release();
        }
    }

    /// <summary>
    /// A folder relative to the working folder that names no <c>.saffron/</c> but its <c>reports</c> (and what is under it). The rest of
    /// the policy (rooted, <c>..</c>, <c>.git</c>, links, protected folders) is <see cref="ReportFile.WriteAsync"/>'s.
    /// </summary>
    private static bool AllowedReportFolder(string folder)
    {
        if (folder.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = folder.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        int[] named = [.. parts.Index().Where(part => string.Equals(part.Item, Contracts.Hosting.AppIdentity.ProjectFolderName, StringComparison.OrdinalIgnoreCase)).Select(part => part.Index)];

        // None, or the project's own .saffron/reports alone: a .saffron further down (docs/.saffron, .saffron/reports/.saffron) is a
        // definitions folder of its own to whatever reads that folder as a project (reviewer, R6).
        return named.Length == 0
            || (named is [0] && parts.Length > 1 && string.Equals(parts[1], ReportsFolder, StringComparison.Ordinal));
    }

    /// <summary>
    /// The thread's report of that name, as a regular file of at most the file view's size; null otherwise. Opened beneath the reports
    /// folder without following a link and without waiting, and the open file checked as regular, so a link, a pipe or a device put
    /// there in its place is refused, never followed or waited on (infosec, Info).
    /// </summary>
    private byte[]? ReadStoredReport(string threadId, string name)
    {
        string folder = paths.ReportDirectory(threadId);
        if (projects.RegularFileOpener is not { } openRegular || DefinitionStore.IsLink(folder) || !Directory.Exists(folder))
        {
            return null;
        }

        try
        {
            Diagnostics.FileOpening opening = openRegular(folder, name);
            if (opening.Handle is not Microsoft.Win32.SafeHandles.SafeFileHandle handle)
            {
                return null;
            }

            FileStream stream;
            try
            {
                stream = new(handle, FileAccess.Read, bufferSize: 1);
            }
            catch
            {
                handle.Dispose();
                throw;
            }

            using (stream)
            {
                if (!stream.CanSeek || stream.Length > FileViewText.MaxBytes)
                {
                    return null;
                }

                byte[] content = new byte[stream.Length];
                stream.ReadExactly(content);
                return content;
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private ReportNotSaved NotSaved(ReportSaveRefusal reason)
    {
        ReportNotSavedLog(logger, reason);
        return new ReportNotSaved(reason);
    }

    [LoggerMessage(EventId = 1247, Level = LogLevel.Information, Message = "Report saved into the project: {Bytes} bytes")]
    private static partial void ReportSavedLog(ILogger logger, int bytes);

    [LoggerMessage(EventId = 1248, Level = LogLevel.Information, Message = "Report not saved into the project: {Reason}")]
    private static partial void ReportNotSavedLog(ILogger logger, ReportSaveRefusal reason);
}
