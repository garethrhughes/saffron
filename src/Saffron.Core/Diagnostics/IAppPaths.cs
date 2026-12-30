namespace Saffron.Core.Diagnostics;

/// <summary>
/// Where Saffron keeps its own files on this machine (proposal 0001, section 7; feature brief 0001, section
/// 3.1). Nothing outside the implementation builds these paths.
/// </summary>
public interface IAppPaths
{
    /// <summary>The app-data folder: the database, the thread folders and the logs live under it.</summary>
    string DataDirectory { get; }

    /// <summary>The database file. Its write-ahead log and shared-memory files sit beside it.</summary>
    string DatabaseFile { get; }

    /// <summary>The folder that holds one working directory per thread.</summary>
    string ScratchRoot { get; }

    /// <summary>The folder that holds what each provider's runtime keeps.</summary>
    string ProviderRoot { get; }

    /// <summary>A thread's working directory. Empty in slice 1: the agent has no tools.</summary>
    string ScratchDirectory(string threadId);

    /// <summary>Everything one provider's runtime keeps, for all threads.</summary>
    string ProviderDirectory(string providerId);

    /// <summary>The folder a provider's runtime keeps its files in for one thread, so deleting the thread is deleting this folder.</summary>
    string ProviderStateDirectory(string providerId, string threadId);

    /// <summary>The folder that holds one blob folder per thread (feature 0002, section 4.3, D-8).</summary>
    string BlobRoot { get; }

    /// <summary>A thread's blobs, each named by the SHA-256 of its content, so deleting the thread's blobs is deleting this folder.</summary>
    string BlobDirectory(string threadId);

    /// <summary>The folder that holds one folder per project, each holding one worktree per thread (feature 0004, section 4.1).</summary>
    string WorktreeRoot { get; }

    /// <summary>Where the worktree of <paramref name="threadId"/> in <paramref name="projectId"/> is made. Git makes the folder itself.</summary>
    string WorktreeDirectory(string projectId, string threadId);

    /// <summary>The folder that holds one snapshot folder per thread (feature 0005, section 7.3).</summary>
    string SnapshotRoot { get; }

    /// <summary>
    /// A thread's snapshot store and private index, so deleting the thread's snapshots is deleting this folder. Confidential:
    /// it holds file contents and the path of every tracked file.
    /// </summary>
    string SnapshotDirectory(string threadId);

    /// <summary>The folder that holds one run folder per thread with an agent (feature 0007, section 3).</summary>
    string RunRoot { get; }

    /// <summary>
    /// A thread's instructions file and skill files, written from its copy before a turn: a cache of the database's
    /// record. Internal (definitions may hold project details). Goes with the thread.
    /// </summary>
    string RunDirectory(string threadId);

    /// <summary>The folder that holds one reports folder per thread (ADR 0063, point 10).</summary>
    string ReportRoot { get; }

    /// <summary>
    /// A workflow thread's reports, Saffron's record of its runs, kept out of the project so a report written after the review
    /// does not change the tree the review covered. Confidential (a report names steps and what they returned). Goes with the thread.
    /// </summary>
    string ReportDirectory(string threadId);

    /// <summary>The folder that holds one kept <c>/tmp</c> per thread (feature 0054, AC-14). Emptied at every start.</summary>
    string TemporaryRoot { get; }

    /// <summary>
    /// What the agents of a thread left in <c>/tmp</c>, for its later commands. Confidential: it can hold anything the project holds. Goes with the thread, and never
    /// outlives the run of the app.
    /// </summary>
    string TemporaryDirectory(string threadId);

    /// <summary>The folder that holds one folder per connection whose server runs (feature 0039, AC-12).</summary>
    string ConnectionRoot { get; }

    /// <summary>
    /// The empty folder a connection's server is started in, by the one name that is that connection's (<c>ConnectionScope.FolderName</c>), made at each start and deleted when it ends; what
    /// a crash left goes at the next start of the app. Confidential: a server can write what it likes there.
    /// </summary>
    string ConnectionDirectory(string folderName);
}
