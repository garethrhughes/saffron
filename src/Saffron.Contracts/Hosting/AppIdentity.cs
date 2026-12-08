namespace Saffron.Contracts.Hosting;

/// <summary>
/// Who this build is (ADR 0044): the build channel and every per-install name that comes from it, so an installed
/// Saffron and a dev build beside it never open each other's data, keychain items, sockets, worktrees or window. The
/// channel is compiled in (Release <c>saffron</c>, Debug <c>saffron-dev</c>, <c>-p:SaffronChannel=</c> another); no
/// environment variable is read. A project's own <c>.saffron/</c> folder is a file format, not an install, and is the
/// same for every channel.
/// </summary>
public static class AppIdentity
{
    /// <summary>The channel a release is built on.</summary>
    public const string DefaultChannel = "saffron";

    /// <summary>The channel any build that is not a release is on unless another is named (<c>Directory.Build.props</c>).</summary>
    public const string DevChannel = "saffron-dev";

    /// <summary>
    /// The release and dev channels and this build's own, without repeats: what any of them keeps (its folder in the home
    /// folder, its data folder) is never shown to an agent command (ADR 0059, infosec F-4).
    /// </summary>
    public static IReadOnlyList<string> KnownChannels { get; } = [.. new[] { DefaultChannel, DevChannel, Channel }.Distinct(StringComparer.Ordinal)];

    /// <summary><c>saffron</c>, or <c>saffron-</c> and one lower-case word.</summary>
    public const string Channel = AppChannel.Name;

    public const bool IsDefaultChannel = Channel == DefaultChannel;

    /// <summary>The name in the window title, the notification and the desktop entry: "Saffron", or "Saffron Dev".</summary>
    public const string DisplayName = IsDefaultChannel ? "Saffron" : "Saffron " + AppChannel.Label;

    /// <summary>The GTK/GApplication id, the desktop entry's id and the single-instance name.</summary>
    public const string ApplicationId = IsDefaultChannel ? "dev.saffron.app" : "dev.saffron.app." + AppChannel.Suffix;

    /// <summary>The app-data folder's name on Linux (<c>~/.local/share/&lt;this&gt;</c>).</summary>
    public const string DataFolderName = Channel;

    /// <summary>The app-data folder's name on macOS and Windows.</summary>
    public const string ProductFolderName = DisplayName;

    /// <summary>
    /// The folder in the home folder for definitions every project shares (ADR 0005: <c>~/.saffron/</c> on the default
    /// channel). Reserved: slice 3 builds the store.
    /// </summary>
    public const string GlobalFolderName = "." + Channel;

    /// <summary>A project's own definitions folder: part of the file format, the same on every channel (ADR 0005).</summary>
    public const string ProjectFolderName = ".saffron";

    /// <summary>The Secret Service items' <c>service</c> attribute.</summary>
    public const string SecretService = Channel;

    /// <summary>The folder in <c>$XDG_RUNTIME_DIR</c> that holds the hub's socket.</summary>
    public const string RuntimeFolderName = Channel;

    /// <summary>The reason a worktree Saffron made is locked with, as <c>git worktree list</c> shows it.</summary>
    public const string WorktreeLockReason = Channel;

    /// <summary>What every branch Saffron makes for a New worktree thread starts with.</summary>
    public const string BranchPrefix = Channel + "/";
}
