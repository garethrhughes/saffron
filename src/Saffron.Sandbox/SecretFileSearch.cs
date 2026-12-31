using System.Text;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>
/// Feature 0056, AC-20a: what the walk of a command's folders (<see cref="SocketWalk"/>) finds of the files that <see cref="SandboxPolicy.SecretFiles"/> asks to be shown empty: each
/// file of such a name that isn't committed, in the working folder, the rest of its work tree and the repository's main one (<see cref="SecretFiles.MainWorkTree"/>); and what a link of such a name leads to, wherever that is, unless it is
/// committed, or the system's own (root's, in none of those folders). A <c>.pem</c> of nothing but certificates and public keys is shown. The inside of a git folder is left alone: its files are git's, named by
/// branches among others; so is that of a package folder (<see cref="PackageFolders"/>): its files are the packages', and an installer couldn't replace one with a mount in it.
/// One with a name bwrap can't be given, or that can't be looked at, refuses the command (<see cref="SandboxReasons.SecretFilesUnlisted"/>); so do more than <see cref="Most"/>
/// (<see cref="SandboxReasons.TooManySecretFiles"/>). It can't know a secret under another name: a hard link, a copy, one put into a package folder, a file reached only through a folder that is a link, or one put in a hidden file's
/// place from outside while the command runs: the kernel then takes the cover away with the file that was there.
/// </summary>
/// <param name="committed">The path on the host of each committed file, which is shown.</param>
/// <param name="roots">The folders it looks in, resolved; it leaves any other the walk goes through alone.</param>
/// <param name="unseen">Folders in them that the command is shown empty (<see cref="NestedWorktrees"/>).</param>
internal sealed class SecretFileSearch(IReadOnlySet<string> committed, IReadOnlyList<string> roots, IReadOnlyList<string>? unseen = null)
{
    /// <summary>The most files hidden from one command: each is a mount, and bwrap takes longer over each than the last.</summary>
    public const int Most = 500;

    /// <summary>The most bytes of a <c>.pem</c> that are read to see that it holds no secret, about four times a system's whole list of authorities; a larger one is hidden.</summary>
    public const int LargestPem = 1024 * 1024;

    /// <summary>The most <c>.pem</c> files read for one command; those past it are hidden.</summary>
    public const int MostPemsRead = 500;

    /// <summary>Where npm and Python's installers put packages.</summary>
    private static readonly string[] PackageFolders = ["node_modules", "site-packages", "dist-packages"];

    /// <summary>The steps nothing below which is hidden: git's folder, and <see cref="PackageFolders"/>.</summary>
    private static readonly byte[][] LeftAlone = [.. PackageFolders.Prepend(".git").Select(name => Encoding.UTF8.GetBytes("/" + name + "/"))];

    private const byte UnknownType = 0;
    private const byte FolderType = 4;
    private const byte LinkType = 10;
    private const byte SocketType = 12;

    /// <summary>ELOOP: a link that leads to itself, which no command can read through either.</summary>
    private const int LinksInALoop = 40;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[][] _roots = [.. roots.Select(root => Encoding.UTF8.GetBytes(root.TrimEnd('/')))];
    private readonly byte[][] _unseen = [.. (unseen ?? []).Select(Encoding.UTF8.GetBytes)];
    private readonly IReadOnlyList<string> _folders = roots;
    private readonly HashSet<string> _found = new(StringComparer.Ordinal);
    private int _pemsRead;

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
            if ((type == LinkType ? LedTo(place) : place) is string file && !committed.Contains(file) && !IsPublic(place, file) && _found.Add(file) && _found.Count > Most)
            {
                throw new SandboxStartException(SandboxReasons.TooManySecretFiles);
            }
        }
    }

    /// <summary>The file a link leads to; null when it leads to none that a command could read, to a folder, or to one of the system's own.</summary>
    private string? LedTo(string link)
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

        if (stat is not EntryStat { IsRegular: true } target)
        {
            return null;
        }

        string file = FolderPaths.Resolved(link) is string resolved && !resolved.Any(char.IsControl) ? resolved : throw new SandboxStartException(SandboxReasons.SecretFilesUnlisted);
        return target.Uid == 0 && !_folders.Any(folder => BwrapArguments.IsInside(file, folder)) ? null : file;
    }

    /// <summary>Read once Saffron has the folder's turn, so no command changes it before it is shown.</summary>
    private bool IsPublic(string place, string file) =>
        (place.EndsWith(".pem", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".pem", StringComparison.OrdinalIgnoreCase))
        && _pemsRead++ < MostPemsRead && Posix.ReadRegularFile(file, LargestPem) is byte[] content && SecretFiles.IsPublicPem(content);

    /// <summary>The folder at <paramref name="path"/> is one it looks in, and not in a git or a package folder there.</summary>
    private bool IsSearched(byte[] path)
    {
        if (_unseen.Any(folder => IsAtOrBelow(path, folder)))
        {
            return false;
        }

        foreach (byte[] root in _roots)
        {
            if (IsAtOrBelow(path, root))
            {
                byte[] below = [.. path.AsSpan(root.Length), (byte)'/'];
                return !LeftAlone.Any(step => below.AsSpan().IndexOf(step) >= 0);
            }
        }

        return false;
    }

    private static bool IsAtOrBelow(byte[] path, byte[] folder) => path.AsSpan().StartsWith(folder) && (path.Length == folder.Length || path[folder.Length] == (byte)'/');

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
