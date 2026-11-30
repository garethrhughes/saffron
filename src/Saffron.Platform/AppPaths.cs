using Saffron.Core.Diagnostics;

namespace Saffron.Platform;

/// <summary>
/// The OS default app-data location: <c>$XDG_DATA_HOME/saffron</c> on Linux (default
/// <c>~/.local/share/saffron</c>), <c>~/Library/Application Support/Saffron</c> on macOS and
/// <c>%LOCALAPPDATA%\Saffron</c> on Windows (proposal 0001, section 7).
/// </summary>
public sealed class AppPaths : IAppPaths
{
    private const string LinuxFolderName = "saffron";
    private const string FolderName = "Saffron";

    private AppPaths(string dataDirectory) => DataDirectory = dataDirectory;

    public string DataDirectory { get; }

    /// <summary>
    /// Resolves the folder for this machine. .NET maps <see cref="Environment.SpecialFolder.LocalApplicationData"/>
    /// to each of the three locations above, including XDG_DATA_HOME, so no environment variable is read here.
    /// </summary>
    public static AppPaths ForThisMachine() => Under(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        OperatingSystem.IsLinux());

    public static AppPaths Under(string localApplicationData, bool linuxNaming)
    {
        if (!Path.IsPathFullyQualified(localApplicationData))
        {
            // No home directory: writing relative to the working directory could put logs in a project folder.
            throw new InvalidOperationException("The operating system reported no per-user application data folder.");
        }

        return new AppPaths(Path.Combine(localApplicationData, linuxNaming ? LinuxFolderName : FolderName));
    }
}
