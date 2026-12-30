using System.Text;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// Feature 0056, AC-20a: what the walk of a command's folders (<see cref="SocketWalk"/>) finds of the files that <see cref="SandboxPolicy.SecretFiles"/> asks to be shown empty: each
/// file of such a name that isn't committed, in the working folder and the rest of its work tree; and what a link of such a name leads to, wherever that is, unless it is
/// committed or the system's own (root's). The inside of a git folder is left alone: its files are git's, named by branches among others.
/// One with a name bwrap can't be given, or that can't be looked at, refuses the command (<see cref="SandboxReasons.SecretFilesUnlisted"/>); so do more than <see cref="Most"/>
/// (<see cref="SandboxReasons.TooManySecretFiles"/>). It can't know a secret under another name: a hard link, a copy, or a file reached only through a folder that is a link.
/// </summary>
/// <param name="committed">The path on the host of each committed file, which is shown.</param>
/// <param name="roots">The folders it looks in, resolved; it leaves any other the walk goes through alone.</param>
internal sealed class SecretFileSearch(IReadOnlySet<string> committed, IReadOnlyList<string> roots)
{
    /// <summary>The most files hidden from one command: each is a mount, and bwrap takes longer over each than the last.</summary>
    public const int Most = 500;

    private const byte UnknownType = 0;
    private const byte FolderType = 4;
    private const byte LinkType = 10;
    private const byte SocketType = 12;

    /// <summary>ELOOP: a link that leads to itself, which no command can read through either.</summary>
    private const int LinksInALoop = 40;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[][] _roots = [.. roots.Select(root => Encoding.UTF8.GetBytes(root.TrimEnd('/')))];
    private readonly HashSet<string> _found = new(StringComparer.Ordinal);

    /// <summary>The path on the host of each file to hide.</summary>
    public IReadOnlyCollection<string> Found => _found;

    /// <summary>Looks at one folder the walk has listed, open at <paramref name="folder"/>.</summary>
    public void Look(int folder, byte[] path, IReadOnlyList<(byte[] Name, byte Type)> entries)
    {
        // Found out only for a folder that has one: almost none does.
        bool? searched = null;
        foreach ((byte[] name, byte listed) in entries)
        {
            if (listed is FolderType or SocketType || !SecretFiles.IsSecretName(name) || !(searched ??= IsSearched(path)))
            {
                continue;
            }

            byte type = listed;
            if (type == UnknownType)
            {
                if (Posix.LstatAt(folder, name) is not EntryStat stat || stat.IsDirectory || stat.IsSocket)
                {
                    continue;
                }

                type = stat.IsLink ? LinkType : type;
            }

            string place = Named([.. path, (byte)'/', .. name]);
            if ((type == LinkType ? LedTo(place) : place) is string file && !committed.Contains(file) && _found.Add(file) && _found.Count > Most)
            {
                throw new SandboxStartException(SandboxReasons.TooManySecretFiles);
            }
        }
    }

    /// <summary>The file a link leads to; null when it leads to none that a command could read, to a folder, or to one of the system's own.</summary>
    private static string? LedTo(string link)
    {
        EntryStat? stat;
        try
        {
            stat = Posix.Stat(link);
        }
        catch (UnauthorizedAccessException)
        {
            // Not this user's to reach, nor so a command's.
            return null;
        }
        catch (IOException failure) when (failure.HResult == LinksInALoop)
        {
            return null;
        }

        if (stat is not EntryStat { IsRegular: true, Uid: not 0 })
        {
            return null;
        }

        return FolderPaths.Resolved(link) is string file && !file.Any(char.IsControl) ? file : throw new SandboxStartException(SandboxReasons.SecretFilesUnlisted);
    }

    /// <summary>The folder at <paramref name="path"/> is one it looks in, and not in a git folder there.</summary>
    private bool IsSearched(byte[] path)
    {
        foreach (byte[] root in _roots)
        {
            if (path.AsSpan().StartsWith(root) && (path.Length == root.Length || path[root.Length] == (byte)'/'))
            {
                ReadOnlySpan<byte> below = path.AsSpan(root.Length);
                return below.IndexOf("/.git/"u8) < 0 && !below.EndsWith("/.git"u8);
            }
        }

        return false;
    }

    private static string Named(byte[] path)
    {
        try
        {
            string text = StrictUtf8.GetString(path);
            return text.Any(char.IsControl) ? throw new SandboxStartException(SandboxReasons.SecretFilesUnlisted) : text;
        }
        catch (DecoderFallbackException failure)
        {
            throw new SandboxStartException(SandboxReasons.SecretFilesUnlisted, failure);
        }
    }
}
