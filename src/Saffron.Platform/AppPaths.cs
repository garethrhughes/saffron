using Saffron.Contracts.Hosting;
using Saffron.Core.Diagnostics;

namespace Saffron.Platform;

/// <summary>
/// The OS default app-data location: <c>$XDG_DATA_HOME/&lt;channel&gt;</c> on Linux (default
/// <c>~/.local/share/saffron</c> for a release, <c>saffron-dev</c> for a dev build), <c>~/Library/Application Support/Saffron</c>
/// on macOS and <c>%LOCALAPPDATA%\Saffron</c> on Windows (<c>Saffron Dev</c> for a dev build) (proposal 0001, section 7;
/// ADR 0044), and the files Saffron keeps under it (feature brief 0001, section 3.1).
/// </summary>
public sealed class AppPaths : IAppPaths
{
    private const string LinuxFolderName = AppIdentity.DataFolderName;
    private const string FolderName = AppIdentity.ProductFolderName;
    private const string DatabaseFileName = "saffron.db";
    private const string ScratchFolderName = "scratch";
    private const string ProviderFolderName = "provider";
    private const string ThreadsFolderName = "threads";
    private const string BlobsFolderName = "blobs";
    private const string WorktreesFolderName = "worktrees";
    private const string SnapshotsFolderName = "snapshots";
    private const string RunsFolderName = "runs";
    private const string ReportsFolderName = "reports";
    private const string ConnectionsFolderName = "connections";
    private const string TemporaryFolderName = "tmp";

    private AppPaths(string dataDirectory) => DataDirectory = dataDirectory;

    public string DataDirectory { get; }

    public string DatabaseFile => Path.Combine(DataDirectory, DatabaseFileName);

    public string ScratchRoot => Path.Combine(DataDirectory, ScratchFolderName);

    public string ProviderRoot => Path.Combine(DataDirectory, ProviderFolderName);

    public string BlobRoot => Path.Combine(DataDirectory, BlobsFolderName);

    /// <summary>
    /// Resolves the folder for this machine. On Linux and Windows .NET maps <see cref="Environment.SpecialFolder.LocalApplicationData"/>
    /// to the locations above, including XDG_DATA_HOME, so no environment variable is read here. In a Mac Catalyst app it gives
    /// <c>~/Documents</c> (issue #8), so on a Mac the folder is found from the home folder (<see cref="ApplicationSupport"/>).
    /// </summary>
    public static AppPaths ForThisMachine() => Under(
        AppData(
            OperatingSystem.IsLinux() || OperatingSystem.IsWindows(),
            Folder(Environment.SpecialFolder.UserProfile),
            Folder(Environment.SpecialFolder.LocalApplicationData)),
        OperatingSystem.IsLinux());

    /// <summary>.NET's own answer where it can be used, on Linux and Windows. Anything else is a Mac, as macOS or as Mac Catalyst, whose answer may be <c>~/Documents</c>.</summary>
    public static string AppData(bool isLinuxOrWindows, string home, string localApplicationData) =>
        isLinuxOrWindows ? localApplicationData : ApplicationSupport(home);

    /// <summary>Where a Mac keeps applications' data, in <paramref name="home"/>; no folder when there is no home, which <see cref="Under"/> refuses.</summary>
    public static string ApplicationSupport(string home) => home.Length == 0 ? string.Empty : Path.Combine(home, "Library", "Application Support");

    private static string Folder(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);

    public static AppPaths Under(string localApplicationData, bool linuxNaming)
    {
        if (!Path.IsPathFullyQualified(localApplicationData))
        {
            // No home directory: writing relative to the working directory could put logs in a project folder.
            throw new InvalidOperationException("The operating system reported no per-user application data folder.");
        }

        return new AppPaths(Path.Combine(localApplicationData, linuxNaming ? LinuxFolderName : FolderName));
    }

    public string ScratchDirectory(string threadId) => Path.Combine(ScratchRoot, FolderNameFrom(threadId));

    public string ProviderDirectory(string providerId) => Path.Combine(ProviderRoot, FolderNameFrom(providerId));

    public string ProviderStateDirectory(string providerId, string threadId) =>
        Path.Combine(ProviderDirectory(providerId), ThreadsFolderName, FolderNameFrom(threadId));

    public string BlobDirectory(string threadId) => Path.Combine(BlobRoot, FolderNameFrom(threadId));

    public string WorktreeRoot => Path.Combine(DataDirectory, WorktreesFolderName);

    public string WorktreeDirectory(string projectId, string threadId) => Path.Combine(WorktreeRoot, FolderNameFrom(projectId), FolderNameFrom(threadId));

    public string SnapshotRoot => Path.Combine(DataDirectory, SnapshotsFolderName);

    public string SnapshotDirectory(string threadId) => Path.Combine(SnapshotRoot, FolderNameFrom(threadId));

    public string RunRoot => Path.Combine(DataDirectory, RunsFolderName);

    public string RunDirectory(string threadId) => Path.Combine(RunRoot, FolderNameFrom(threadId));

    public string ReportRoot => Path.Combine(DataDirectory, ReportsFolderName);

    public string ReportDirectory(string threadId) => Path.Combine(ReportRoot, FolderNameFrom(threadId));

    public string TemporaryRoot => Path.Combine(DataDirectory, TemporaryFolderName);

    public string TemporaryDirectory(string threadId) => Path.Combine(TemporaryRoot, FolderNameFrom(threadId));

    public string ConnectionRoot => Path.Combine(DataDirectory, ConnectionsFolderName);

    public string ConnectionDirectory(string folderName) => Path.Combine(ConnectionRoot, FolderNameFrom(folderName));

    /// <summary>
    /// An id used as one folder name. Ids are made by Saffron (a thread id is 32 hex characters), so anything
    /// else is a fault: refusing it here means an id can never step outside the data folder.
    /// </summary>
    private static string FolderNameFrom(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        foreach (char c in id)
        {
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_'))
            {
                throw new ArgumentException("An id used as a folder name may hold only lower-case letters, digits, '-' and '_'.", nameof(id));
            }
        }

        return id;
    }
}
