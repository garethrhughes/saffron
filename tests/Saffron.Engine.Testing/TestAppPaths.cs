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

    public string ProviderStateDirectory(string providerId, string threadId) => Path.Combine(ProviderDirectory(providerId), "threads", threadId);

    public string BlobRoot => Path.Combine(DataDirectory, "blobs");

    public string BlobDirectory(string threadId) => Path.Combine(BlobRoot, threadId);

    public string WorktreeRoot => Path.Combine(DataDirectory, "worktrees");

    public string WorktreeDirectory(string projectId, string threadId) => Path.Combine(WorktreeRoot, projectId, threadId);

    public string SnapshotRoot => Path.Combine(DataDirectory, "snapshots");

    public string SnapshotDirectory(string threadId) => Path.Combine(SnapshotRoot, threadId);
}
