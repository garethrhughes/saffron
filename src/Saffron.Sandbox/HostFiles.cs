using System.Text;
using Saffron.Core.Diagnostics;

namespace Saffron.Sandbox;

/// <summary>What the host-socket cover reads of the host's files; a test stands in for it.</summary>
internal interface IHostFiles
{
    /// <summary>The entry at <paramref name="path"/>, not followed; null when there is none. Throws <see cref="UnauthorizedAccessException"/> when a folder on the way cannot be searched.</summary>
    EntryStat? Lstat(string path);

    /// <summary>The folder as the kernel reaches it, links followed (<see cref="FolderPaths.Resolved"/>); null when it cannot be resolved.</summary>
    string? Resolved(string folder);

    /// <summary>This user may not look at <paramref name="path"/>: a folder on the way to it cannot be searched.</summary>
    bool OutOfReach(string path);

    /// <summary>Each entry of the folder, by its raw name, with what <c>statx</c> says of it, not followed.</summary>
    IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder);
}

/// <summary>The host's own files, through <see cref="Posix"/>.</summary>
internal sealed class SystemHostFiles : IHostFiles
{
    public static SystemHostFiles Instance { get; } = new();

    public EntryStat? Lstat(string path) => Posix.Lstat(path);

    public string? Resolved(string folder) => FolderPaths.Resolved(folder);

    public bool OutOfReach(string path)
    {
        try
        {
            _ = Posix.Lstat(path);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder)
    {
        int descriptor = Posix.OpenFolder(Posix.FromRoot, Encoding.UTF8.GetBytes(folder));
        if (descriptor < 0)
        {
            throw new IOException("The folder could not be opened.");
        }

        try
        {
            List<(byte[], EntryStat)> entries = [];
            foreach ((byte[] name, _) in Posix.Entries(descriptor))
            {
                // An entry gone since the folder was read is not there to reach.
                if (Posix.LstatAt(descriptor, name) is EntryStat stat)
                {
                    entries.Add((name, stat));
                }
            }

            return entries;
        }
        finally
        {
            Posix.Close(descriptor);
        }
    }
}
