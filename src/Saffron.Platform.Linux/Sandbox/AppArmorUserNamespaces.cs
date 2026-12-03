namespace Saffron.Platform.Linux.Sandbox;

/// <summary>
/// R-056 (ADR 0046): whether AppArmor keeps a program with no profile out of user namespaces here (Ubuntu 24.04 and
/// later set <c>kernel.apparmor_restrict_unprivileged_userns</c>), and where this build's AppArmor profile for bwrap is.
/// Read by the head for Core, which reads no file of the system itself. Nothing here changes the system.
/// </summary>
public static class AppArmorUserNamespaces
{
    public const string RestrictionFile = "/proc/sys/kernel/apparmor_restrict_unprivileged_userns";

    /// <summary>Where the build copies the profile, under the app's own folder.</summary>
    public const string ProfileFolder = "apparmor";

    public const string ProfileFileName = "saffron-bwrap";

    /// <summary>Asked when the sandbox reports user namespaces off.</summary>
    public static bool Restricted() => Restricted(RestrictionFile);

    /// <summary>True only when <paramref name="file"/> says 1; a kernel without the setting does not restrict.</summary>
    public static bool Restricted(string file)
    {
        try
        {
            return File.ReadAllText(file).Trim() == "1";
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The profile beside the app in <paramref name="appDirectory"/>, or null when this build has none.</summary>
    public static string? ShippedProfile(string appDirectory)
    {
        string path = Path.Combine(appDirectory, ProfileFolder, ProfileFileName);
        return File.Exists(path) ? path : null;
    }
}
