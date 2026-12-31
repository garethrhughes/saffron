using Saffron.Core.Diagnostics;

namespace Saffron.Engine.Testing;

/// <summary>The layout of feature brief 0001, section 3.1 under a folder the test owns.</summary>
public sealed class TestAppPaths(string dataDirectory) : IAppPaths
{
    public string DataDirectory { get; } = dataDirectory;

    public string DatabaseFile => Path.Combine(DataDirectory, "saffron.db");

    public string ScratchRoot => Path.Combine(DataDirectory, "scratch");

    public string ProviderRoot => Path.Combine(DataDirectory, "provider");

    public string ScratchDirectory(string threadId) => Path.Combine(ScratchRoot, threadId);

    public string ProviderDirectory(string providerId) => Path.Combine(ProviderRoot, providerId);

    /// <summary>
    /// A thread whose provider folder cannot be named: asking for it throws, as the real layout does for a provider id
    /// that cannot be a folder's name. Null: every thread's can.
    /// </summary>
    public string? UnnameableThread { get; set; }

    public string ProviderStateDirectory(string providerId, string threadId) => threadId == UnnameableThread
        ? throw new ArgumentException("The test made this thread's provider folder unnameable.", nameof(threadId))
        : Path.Combine(ProviderDirectory(providerId), "threads", threadId);

    public string BlobRoot => Path.Combine(DataDirectory, "blobs");

    public string BlobDirectory(string threadId) => Path.Combine(BlobRoot, threadId);

    public string WorktreeRoot => Path.Combine(DataDirectory, "worktrees");

    public string WorktreeDirectory(string projectId, string threadId) => Path.Combine(WorktreeRoot, projectId, threadId);

    public string SnapshotRoot => Path.Combine(DataDirectory, "snapshots");

    public string SnapshotDirectory(string threadId) => Path.Combine(SnapshotRoot, threadId);

    public string RunRoot => Path.Combine(DataDirectory, "runs");

    /// <summary>One run folder's name for whatever thread asks, so that a file written before the thread is made can name it. Null: each has its own.</summary>
    public string? OnlyRunFolder { get; set; }

    public string RunDirectory(string threadId) => Path.Combine(RunRoot, OnlyRunFolder ?? threadId);

    public string ReportRoot => Path.Combine(DataDirectory, "reports");

    public string ReportDirectory(string threadId) => Path.Combine(ReportRoot, threadId);

    public string TemporaryRoot => Path.Combine(DataDirectory, "tmp");

    public string TemporaryDirectory(string threadId) => Path.Combine(TemporaryRoot, threadId);

    public string ConnectionRoot => Path.Combine(DataDirectory, "connections");

    public string ConnectionDirectory(string folderName) => Path.Combine(ConnectionRoot, folderName);
}
