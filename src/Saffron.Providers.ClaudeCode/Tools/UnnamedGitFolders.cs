using System.Collections.Concurrent;
using System.IO.Enumeration;
using Saffron.Core.Commands;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// ADR 0081: the repositories in a folder that the CLI's search does not know for one, having no <c>.git</c> in their path (bare ones),
/// looked at for a user name, a password or a header in their settings or reflogs. No link is followed. A <c>.git</c> folder is
/// not entered: the search passes it over.
/// </summary>
public static class UnnamedGitFolders
{
    /// <summary>As many entries as a command's folder may have; past it the answer is that there may be one.</summary>
    private const int MostEntries = 1_000_000;

    /// <summary>The largest settings file or reflog looked through; past it, there may be a secret in it.</summary>
    private const int LargestFile = 16 * 1024 * 1024;

    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };

    private static readonly EnumerationOptions OneFolder = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

    /// <summary>Whether one does. Ends at the first; the folders of one depth are listed side by side, as a large checkout has very many.</summary>
    /// <param name="folder">The folder searched.</param>
    /// <param name="mostEntries">Past so many entries the answer is yes.</param>
    public static bool HoldSecret(string folder, int mostEntries = MostEntries)
    {
        int seen = 0;
        bool found = false;
        ConcurrentBag<string> level = Directory.Exists(folder) ? [folder] : [];
        while (!level.IsEmpty && !found)
        {
            ConcurrentBag<string> next = [];
            Parallel.ForEach(level, (each, state) =>
            {
                if (Interlocked.Add(ref seen, Listed(each, next, out bool mayBeRepository)) > mostEntries
                    || (mayBeRepository && FolderToolPolicy.IsRepository(each) && (SettingsHoldSecret(Path.Combine(each, "config")) || AnyReflogHoldsSecret(each))))
                {
                    Volatile.Write(ref found, true);
                    state.Stop();
                }
            });
            level = next;
        }

        return found;
    }

    /// <summary>How many entries a folder has; its own folders go to <paramref name="next"/>, and a <c>HEAD</c> in it makes it one to look at.</summary>
    private static int Listed(string folder, ConcurrentBag<string> next, out bool hasHead)
    {
        int count = 0;
        bool head = false;
        try
        {
            foreach (string inner in new FileSystemEnumerable<string>(folder, (ref FileSystemEntry entry) => entry.ToFullPath(), OneFolder)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                {
                    count++;
                    head |= entry.FileName.SequenceEqual("HEAD");
                    return entry.IsDirectory && !IsLink(ref entry) && !entry.FileName.SequenceEqual(".git");
                },
            })
            {
                next.Add(inner);
            }
        }
        catch (IOException)
        {
            // Gone since its parent was listed: the search finds nothing in it either.
        }

        hasHead = head;
        return count;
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
