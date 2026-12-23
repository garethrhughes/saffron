namespace Saffron.Core.Diagnostics;

/// <summary>
/// Folders and files only this OS account may open (feature brief 0001, section 3.1: mode 0700 and 0600 on
/// Unix). Windows keeps the profile folder's own access list, which is already per user.
/// </summary>
public static class PrivateFiles
{
    public const UnixFileMode DirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    public const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Creates the folder if it is missing, and narrows it to the owner either way.</summary>
    public static void CreateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        Directory.CreateDirectory(path, DirectoryMode);
        File.SetUnixFileMode(path, DirectoryMode);
    }

    /// <summary>Creates an empty file only the owner can open, unless it already exists; narrows it either way.</summary>
    public static void EnsureFile(string path)
    {
        FileStreamOptions options = new() { Mode = System.IO.FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.ReadWrite };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = FileMode;
        }

        using (FileStream created = new(path, options))
        {
        }

        Narrow(path);
    }

    /// <summary>Writes <paramref name="bytes"/> to a file only the owner can open, replacing what was there.</summary>
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> bytes)
    {
        FileStreamOptions options = new() { Mode = System.IO.FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = FileMode;
        }

        using (FileStream stream = new(path, options))
        {
            stream.Write(bytes);
        }

        Narrow(path);
    }

    /// <summary>Narrows an existing file to the owner. A file that is not there is left alone.</summary>
    public static void Narrow(string path)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.SetUnixFileMode(path, FileMode);
        }
    }

    /// <summary>Removes a folder and everything in it. A folder that is not there is already removed.</summary>
    public static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    /// As <see cref="DeleteDirectory"/>, of a folder another program wrote in: one it left without the owner's right to change it is given
    /// that right first. A link is deleted and never followed.
    /// </summary>
    public static void DeleteDirectoryOfAnother(string path)
    {
        try
        {
            DeleteDirectory(path);
        }
        catch (Exception refused) when (refused is UnauthorizedAccessException or IOException && !OperatingSystem.IsWindows())
        {
            Reopen(path);
            DeleteDirectory(path);
        }
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void Reopen(string path)
    {
        EnumerationOptions all = new() { AttributesToSkip = FileAttributes.None, IgnoreInaccessible = false };
        Stack<DirectoryInfo> pending = new([new DirectoryInfo(path)]);
        while (pending.TryPop(out DirectoryInfo? folder))
        {
            if (!folder.Exists || folder.LinkTarget is not null)
            {
                continue;
            }

            File.SetUnixFileMode(folder.FullName, File.GetUnixFileMode(folder.FullName) | DirectoryMode);
            foreach (DirectoryInfo inside in folder.EnumerateDirectories("*", all))
            {
                pending.Push(inside);
            }
        }
    }
}
