using System.IO.Enumeration;
using Saffron.Core.Commands;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// ADR 0081: the repositories in a folder that the CLI's search does not know for one, having no <c>.git</c> in their path (bare ones),
/// looked at for a user name, a password or a header in their settings or reflogs. No link is followed. A <c>.git</c> folder is
/// not entered: the search passes it over.
/// </summary>
internal static class UnnamedGitFolders
{
    /// <summary>As many entries as a command's folder may have; past it the answer is that there may be one.</summary>
    private const int MostEntries = 1_000_000;

    /// <summary>The largest settings file or reflog looked through; past it, there may be a secret in it.</summary>
    private const int LargestFile = 16 * 1024 * 1024;

    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };

    public static bool HoldSecret(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }

        int seen = 0;
        FileSystemEnumerable<string> heads = new(folder, (ref FileSystemEntry entry) => entry.ToFullPath(), Everything)
        {
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !IsLink(ref entry) && !entry.FileName.SequenceEqual(".git"),
            ShouldIncludePredicate = (ref FileSystemEntry entry) => ++seen > MostEntries || entry.FileName.SequenceEqual("HEAD"),
        };
        foreach (string head in heads)
        {
            if (seen > MostEntries)
            {
                return true;
            }

            string repository = Path.GetDirectoryName(head)!;
            if (FolderToolPolicy.IsRepository(repository) && (SettingsHoldSecret(Path.Combine(repository, "config")) || AnyReflogHoldsSecret(repository)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLink(ref FileSystemEntry entry) => (entry.Attributes & FileAttributes.ReparsePoint) != 0;

    private static bool AnyReflogHoldsSecret(string repository)
    {
        string logs = Path.Combine(repository, "logs");
        return Directory.Exists(logs) && new FileSystemEnumerable<string>(logs, (ref FileSystemEntry entry) => entry.ToFullPath(), Everything)
        {
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !IsLink(ref entry),
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory && !IsLink(ref entry),
        }.Any(ReflogHoldsSecret);
    }

    private static bool SettingsHoldSecret(string file) =>
        Read(file) is byte[] content && (content.Length > LargestFile || AddressSecrets.Holds(content) || System.Text.Encoding.Latin1.GetString(content).Contains("extraheader", StringComparison.OrdinalIgnoreCase));

    private static bool ReflogHoldsSecret(string file) =>
        Read(file) is byte[] content && (content.Length > LargestFile || AddressSecrets.OfReflog(content) is not null);

    /// <summary>The file's content, or one byte more than is looked through; null for one that is not there or cannot be read, by the search either.</summary>
    private static byte[]? Read(string file)
    {
        try
        {
            FileInfo info = new(file);
            if (!info.Exists || info.Length == 0)
            {
                // Empty, or no regular file: a pipe a command left would never open.
                return null;
            }

            using FileStream stream = info.OpenRead();
            byte[] content = new byte[Math.Min(stream.Length, LargestFile + 1L)];
            int read = stream.ReadAtLeast(content, content.Length, throwOnEndOfStream: false);
            return read == content.Length ? content : content[..read];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
