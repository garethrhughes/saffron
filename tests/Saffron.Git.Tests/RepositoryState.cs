using System.Security.Cryptography;
using Saffron.Platform.Linux.Files;

namespace Saffron.Git.Tests;

/// <summary>
/// Everything under some folders, for the proof that a snapshot leaves the user's repository and work tree alone
/// (feature 0005, section 3.7): for every file its bytes (SHA-256), for every link its text, for every folder its being
/// there, each by path; and for every entry but those under an <c>objects/</c> folder its modification time and inode.
/// The times of object and pack files are left out for good (Z2d-6): git sets them when a snapshot meets content the
/// repository already holds. Their bytes, names and number are compared.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public static class RepositoryState
{
    public static IReadOnlyList<string> Of(params string[] roots)
    {
        StatxFileIdentityReader reader = new();
        List<string> lines = [];
        foreach (string root in roots)
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(root).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            {
                string content = entry.LinkTarget is string target ? "link " + target
                    : entry is DirectoryInfo ? "folder"
                    : "file " + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(entry.FullName)));
                lines.Add(entry.FullName + " | " + content);
                if (!IsObjectFile(entry.FullName))
                {
                    lines.Add(entry.FullName + " | modified " + reader.Read(entry.FullName)!.ModifiedUnixMs + " inode " + reader.Read(entry.FullName)!.Inode);
                }
            }
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static bool IsObjectFile(string path) => path.Contains("/objects/", StringComparison.Ordinal) || path.EndsWith("/objects", StringComparison.Ordinal);
}
