using System.Text;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The files of a thread's snapshot store that Saffron writes itself (feature 0005, section 3.4, steps 2 and 3): the
/// marker, the attributes line, the alternates file, the copy of the user's exclude file, the sweep of what a killed
/// git left, and the copy of the checkout's index that seeds the private one. No git runs here. The user's repository
/// is only read.
/// </summary>
internal static class SnapshotStoreFiles
{
    /// <summary>Written last when a store is made: a store without it is made again from nothing.</summary>
    public const string Marker = "saffron-store";

    /// <summary>
    /// Written when the first snapshot's ref is in the store. Until then the store is new, whichever capture made it: one
    /// that made it and then failed, or was cut short, leaves a store that still holds no snapshot (X2d-I4).
    /// </summary>
    public const string SnapshotMarker = "saffron-snapshot";

    private const string Info = "info";
    private const string Objects = "objects";
    private const string Hooks = "hooks";
    private const string Template = "template";
    private const string Exclude = "exclude";
    private const string LockSuffix = ".lock";
    private const string TemporarySuffix = ".tmp";
    private const string TemporaryObject = "tmp_obj_";
    private const string TemporaryPack = "tmp_pack_";

    private static readonly string[] Redirects = ["commondir", "gitdir"];

    public static bool Exists(SnapshotPlace place) => File.Exists(Path.Combine(place.StoreDirectory, Marker));

    /// <summary>A snapshot has been written into this store.</summary>
    public static bool HoldsSnapshot(SnapshotPlace place) => File.Exists(Path.Combine(place.StoreDirectory, SnapshotMarker));

    /// <summary>Called once a snapshot's ref is written.</summary>
    public static void MarkSnapshot(SnapshotPlace place)
    {
        if (!HoldsSnapshot(place))
        {
            WritePrivate(Path.Combine(place.StoreDirectory, SnapshotMarker), []);
        }
    }

    /// <summary>The empty folder <c>init</c> is given as its template, beside the store, for the length of one <c>init</c>.</summary>
    public static string TemplateDirectory(SnapshotPlace place) => Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(place.StoreDirectory))!, Template);

    /// <summary>The user's object folder, which the store borrows from.</summary>
    public static string BorrowedObjects(SnapshotPlace place) => Path.Combine(place.CommonDirectory, Objects);

    /// <summary>Removes whatever is where the store and the private index go, and makes the folders for a new store, owner only.</summary>
    public static void Clear(SnapshotPlace place)
    {
        PrivateFiles.DeleteDirectory(place.StoreDirectory);
        PrivateFiles.DeleteDirectory(TemplateDirectory(place));
        PrivateFiles.CreateDirectory(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(place.StoreDirectory))!);
        PrivateFiles.CreateDirectory(Path.GetDirectoryName(place.IndexFile)!);
        File.Delete(place.IndexFile);
        File.Delete(place.IndexFile + TemporarySuffix);
        File.Delete(place.IndexFile + LockSuffix);
        PrivateFiles.CreateDirectory(TemplateDirectory(place));
        PrivateFiles.CreateDirectory(place.StoreDirectory);
    }

    /// <summary>
    /// After <c>init</c>: <c>info/</c> (the empty template gives none, Z2d-7), the attributes line, the alternates file,
    /// no <c>hooks/</c>, no template folder, and the marker last.
    /// </summary>
    /// <returns>False when the user's object folder cannot be named in an alternates file (its path holds a newline).</returns>
    public static bool Finish(SnapshotPlace place)
    {
        if (AlternatesText(place) is not string alternates)
        {
            return false;
        }

        string info = Path.Combine(place.StoreDirectory, Info);
        PrivateFiles.CreateDirectory(info);
        WritePrivate(Path.Combine(info, "attributes"), Encoding.UTF8.GetBytes(GitCommands.StoreAttributes + "\n"));
        string objectsInfo = Path.Combine(place.StoreDirectory, Objects, Info);
        PrivateFiles.CreateDirectory(objectsInfo);
        WritePrivate(Path.Combine(objectsInfo, "alternates"), Encoding.UTF8.GetBytes(alternates));
        PrivateFiles.DeleteDirectory(Path.Combine(place.StoreDirectory, Hooks));
        PrivateFiles.DeleteDirectory(TemplateDirectory(place));
        WritePrivate(Path.Combine(place.StoreDirectory, Marker), []);
        return true;
    }

    /// <summary>
    /// The alternates file still names the user's object folder, the attributes file is still Saffron's line, and the store
    /// has no file that sends git elsewhere for its objects, refs or configuration (infosec F-9): <c>init --bare</c> makes
    /// neither a <c>commondir</c> nor a <c>gitdir</c>.
    /// </summary>
    public static bool IsIntact(SnapshotPlace place) =>
        AlternatesText(place) is string alternates
        && !Redirects.Any(name => Path.Exists(Path.Combine(place.StoreDirectory, name)))
        && ReadSmall(Path.Combine(place.StoreDirectory, Objects, Info, "alternates")) == alternates
        && ReadSmall(Path.Combine(place.StoreDirectory, Info, "attributes")) == GitCommands.StoreAttributes + "\n";

    /// <summary>
    /// The user's <c>info/exclude</c> copied into the store, where git looks for it. Only a regular file within
    /// <paramref name="most"/> is copied, read without following a link and without waiting on what it is (infosec F-2):
    /// a FIFO there would block a capture for ever with the thread's gate held, a link would copy its target (any file
    /// the user can read) into the store, a device would fail every capture. Anything else is "the user has none", and
    /// the store's copy is removed.
    /// </summary>
    /// <returns>
    /// False when something is there and was not honoured (a link, a special file, a file over the bound, one that cannot
    /// be read): what it ignores is then recorded, and the caller says so in the log (review round 2, G-3). True when the
    /// file was copied or the user has none.
    /// </returns>
    public static bool CopyExclude(SnapshotPlace place, IFileIdentityReader files, long most)
    {
        string source = Path.Combine(place.CommonDirectory, Info, Exclude);
        string target = Path.Combine(place.StoreDirectory, Info, Exclude);
        if (files.ReadSmallRegularFile(source, most) is byte[] content)
        {
            WritePrivate(target, content);
            return true;
        }

        File.Delete(target);
        return files.Lookup(source).IsAbsent;
    }

    /// <summary>
    /// What a git that was killed or died left under the thread's snapshot folder (V2d-12, Z2d-2): any <c>*.lock</c>, and
    /// <c>tmp_obj_*</c> and <c>tmp_pack_*</c> under <c>objects/</c>. Saffron is the store's only writer and the engine
    /// holds the thread's gate, so nothing live owns them.
    /// </summary>
    public static int Sweep(SnapshotPlace place)
    {
        int swept = 0;
        string indexLock = place.IndexFile + LockSuffix;
        if (File.Exists(indexLock))
        {
            File.Delete(indexLock);
            swept++;
        }

        if (!Directory.Exists(place.StoreDirectory))
        {
            return swept;
        }

        string objects = Path.Combine(place.StoreDirectory, Objects) + Path.DirectorySeparatorChar;
        EnumerationOptions everyFile = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (string file in Directory.EnumerateFiles(place.StoreDirectory, "*", everyFile))
        {
            string name = Path.GetFileName(file);
            bool left = name.EndsWith(LockSuffix, StringComparison.Ordinal)
                || (file.StartsWith(objects, StringComparison.Ordinal)
                    && (name.StartsWith(TemporaryObject, StringComparison.Ordinal) || name.StartsWith(TemporaryPack, StringComparison.Ordinal)));
            if (left)
            {
                File.Delete(file);
                swept++;
            }
        }

        return swept;
    }

    /// <summary>
    /// Step 3a: the checkout's own index copied to the private index, when it is a regular file within the bound. The
    /// copy keeps the original's modification time (git compares file times against it) and is renamed into place. The
    /// user's git replaces its index by rename, so a copy never holds half of one.
    /// </summary>
    public static bool TryCopySeed(SnapshotPlace place, IFileIdentityReader files, long most)
    {
        string source = Path.Combine(place.SourceGitDirectory, "index");
        if (files.Read(source) is not { IsRegularFile: true } identity || identity.Size > most)
        {
            return false;
        }

        string temporary = place.IndexFile + TemporarySuffix;
        try
        {
            File.Copy(source, temporary, overwrite: true);
            PrivateFiles.Narrow(temporary);
            File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(source));
            File.Move(temporary, place.IndexFile, overwrite: true);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
            return false;
        }
    }

    /// <summary>The user's object folder as one line; null when the path cannot be written as one.</summary>
    private static string? AlternatesText(SnapshotPlace place)
    {
        string borrowed = BorrowedObjects(place);
        return borrowed.Contains('\n', StringComparison.Ordinal) || borrowed.Contains('\r', StringComparison.Ordinal) || borrowed.StartsWith('"') || borrowed.StartsWith('#')
            ? null
            : borrowed + "\n";
    }

    private static string? ReadSmall(string path)
    {
        FileInfo file = new(path);
        return file.Exists && file.LinkTarget is null && file.Length <= 64 * 1024 ? File.ReadAllText(path, Encoding.UTF8) : null;
    }

    private static void WritePrivate(string path, ReadOnlySpan<byte> content)
    {
        File.Delete(path);
        PrivateFiles.EnsureFile(path);
        File.WriteAllBytes(path, content);
    }
}
