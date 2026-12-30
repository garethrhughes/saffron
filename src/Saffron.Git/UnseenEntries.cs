using System.Text;
using Saffron.Core.Diagnostics;

namespace Saffron.Git;

/// <summary>
/// Whether a work tree holds something no snapshot looks into (feature 0051, infosec of ce897a38, M-1): a submodule that isn't empty, whose files are its own repository's, or a file git
/// was told not to look at (skip-worktree, assume-unchanged) that is there. A change in either leaves the tree as it was. Whatever can't be told counts as held.
/// </summary>
internal static class UnseenEntries
{
    /// <summary>The letter for an entry with neither flag; <c>M</c> is one of a conflict. A small letter is assume-unchanged, <c>S</c> skip-worktree.</summary>
    private const string Looked = "HM";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <param name="output">What <see cref="GitCommands.Entries"/> prints: a letter, a space, the mode, the id, the stage, a tab, the path's bytes and a NUL for each entry.</param>
    public static bool AnyIn(string workTree, ReadOnlySpan<byte> output, IFileIdentityReader files)
    {
        ReadOnlySpan<byte> gitLink = "160000 "u8;
        Dictionary<string, bool> absentFolders = new(StringComparer.Ordinal);
        while (output.Length > 0)
        {
            int end = output.IndexOf((byte)0);
            int tab = output.IndexOf((byte)'\t');
            if (end < 0 || tab < 0 || tab >= end - 1 || output[1] != (byte)' ')
            {
                return true;
            }

            bool isGitLink = output[2..tab].StartsWith(gitLink);
            if (isGitLink || !Looked.Contains((char)output[0], StringComparison.Ordinal))
            {
                if (PathOf(workTree, output[(tab + 1)..end]) is not string path || (!IsBelowNothing(path, absentFolders, files) && IsHeld(path, isGitLink, files)))
                {
                    return true;
                }
            }

            output = output[(end + 1)..];
        }

        return false;
    }

    private static string? PathOf(string workTree, ReadOnlySpan<byte> path)
    {
        try
        {
            return Path.Combine(workTree, StrictUtf8.GetString(path));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A sparse checkout has many files in few folders, and none of them is there: each folder is looked for once.</summary>
    private static bool IsBelowNothing(string path, Dictionary<string, bool> absentFolders, IFileIdentityReader files)
    {
        string folder = Path.GetDirectoryName(path)!;
        if (!absentFolders.TryGetValue(folder, out bool absent))
        {
            absent = files.Lookup(folder).IsAbsent;
            absentFolders[folder] = absent;
        }

        return absent;
    }

    private static bool IsHeld(string path, bool isGitLink, IFileIdentityReader files)
    {
        FileLookup lookup = files.Lookup(path);
        if (lookup.IsAbsent)
        {
            return false;
        }

        if (!isGitLink || lookup.Identity is not { IsDirectory: true, IsLink: false })
        {
            return true;
        }

        try
        {
            return Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
