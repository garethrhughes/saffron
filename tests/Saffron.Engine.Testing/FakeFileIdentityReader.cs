using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Diagnostics;

namespace Saffron.Engine.Testing;

/// <summary>
/// File identities for the engine tests (feature 0004, section 2.2) over real folders: whether a path is a folder, a file
/// or a link comes from the file system; the owner is the user unless a test says otherwise; the device and inode come
/// from the path, until <see cref="Replace"/> makes the folder at a path a different one (O-9).
/// </summary>
public sealed class FakeFileIdentityReader : IFileIdentityReader
{
    public const uint UserId = 1000;
    public const uint SomeoneElse = 1001;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, uint> _owners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _generations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _notRegular = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _links = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unreadable = new(StringComparer.Ordinal);

    public bool IsSupported => true;

    /// <summary>
    /// Called with each path before it is looked up: a test can change the folders in the window between a check of
    /// Saffron's and its write, as a running command could (infosec 3e, M-1).
    /// </summary>
    public Action<string>? Looking { get; set; }

    public uint CurrentUserId => UserId;

    /// <summary>Makes <paramref name="path"/> owned by someone else.</summary>
    public void OwnedBySomeoneElse(string path)
    {
        lock (_gate)
        {
            _owners[path] = SomeoneElse;
        }
    }

    /// <summary>The file at <paramref name="path"/> is not a regular file (a pipe, say), as statx would say.</summary>
    public void NotRegular(string path)
    {
        lock (_gate)
        {
            _notRegular.Add(path);
        }
    }

    /// <summary>What is at <paramref name="path"/> can't be read, so the system doesn't say whether anything is there.</summary>
    public void Unreadable(string path)
    {
        lock (_gate)
        {
            _unreadable.Add(path);
        }
    }

    /// <summary>The file at <paramref name="path"/> has a second name somewhere, as statx would say; or with 0, statx didn't say how many it has.</summary>
    public void HardLinked(string path, ulong names = 2)
    {
        lock (_gate)
        {
            _links[path] = names;
        }
    }

    /// <summary>The folder at <paramref name="path"/> is now another folder: its inode changes.</summary>
    public void Replace(string path)
    {
        lock (_gate)
        {
            _generations[path] = _generations.GetValueOrDefault(path) + 1;
        }
    }

    public FileIdentity? Read(string path) => Lookup(path).Identity;

    /// <summary>The fake looks and then opens: no test of it races the open (the Linux reader's tests do).</summary>
    public FileOpening OpenRegularFile(string root, string relative)
    {
        string path = Path.Combine(root, relative);
        switch (Read(path))
        {
            case null:
                return FileOpening.Refused(FileOpenRefusal.Missing);
            case { IsDirectory: true }:
                return FileOpening.Refused(FileOpenRefusal.Folder);
            case not { IsRegularFile: true, IsLink: false }:
                return FileOpening.Refused(FileOpenRefusal.NotRegular);
        }

        try
        {
            lock (_gate)
            {
                return new FileOpening(File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { Links = _links.GetValueOrDefault(path, 1u) };
            }
        }
        catch (UnauthorizedAccessException)
        {
            return FileOpening.Refused(FileOpenRefusal.NotAllowed);
        }
        catch (IOException)
        {
            return FileOpening.Refused(FileOpenRefusal.NotRegular);
        }
    }

    /// <summary>The fake looks at each step, and then opens.</summary>
    public FileOpening OpenWithoutLinks(string root, string relative)
    {
        string at = root;
        foreach (string name in relative.Split('/'))
        {
            at = Path.Combine(at, name);
            if (Read(at) is null or { IsLink: true })
            {
                return FileOpening.Refused(FileOpenRefusal.Missing);
            }
        }

        return OpenRegularFile(root, relative);
    }

    public FileLookup Lookup(string path)
    {
        Looking?.Invoke(path);
        FileInfo info = new(path);
        bool link = info.Exists || Directory.Exists(path) ? info.LinkTarget is not null : info.LinkTarget is not null;
        bool folder = !link && Directory.Exists(path);
        bool file = !link && File.Exists(path);
        bool regular;
        lock (_gate)
        {
            if (_unreadable.Contains(path))
            {
                return new FileLookup(null, IsAbsent: false);
            }

            regular = file && !_notRegular.Contains(path);
        }

        if (!link && !folder && !file)
        {
            return new FileLookup(null, IsAbsent: true);
        }

        lock (_gate)
        {
            ulong inode = BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(path)), 0) + _generations.GetValueOrDefault(path);
            return new FileLookup(new FileIdentity(link, regular, folder, _owners.GetValueOrDefault(path, UserId), UserId, 0x1C0, Device: 7, inode, Size: 0, ModifiedUnixMs: 0), IsAbsent: false);
        }
    }

    public bool IsPrivateGroup(uint groupId) => groupId == UserId;
}
