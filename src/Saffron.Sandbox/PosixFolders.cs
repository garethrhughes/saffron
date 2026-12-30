using System.Runtime.InteropServices;

namespace Saffron.Sandbox;

/// <summary>What cleaning and deleting a folder a command wrote in needs (feature 0055, AC-14 and AC-15). By descriptors and raw names, and never through a link.</summary>
internal static unsafe partial class Posix
{
    private const int RemoveFolder = 0x200;
    private const uint BlockSize = 512;

    /// <summary>The entries of one open folder, read a few at a time, so a folder of millions costs no more than what is looked at.</summary>
    public sealed class FolderEntries : IDisposable
    {
        private nint _folder;

        private FolderEntries(int descriptor, nint folder)
        {
            Descriptor = descriptor;
            _folder = folder;
        }

        /// <summary>The folder itself, until this is disposed.</summary>
        public int Descriptor { get; }

        /// <summary>As <see cref="OpenFolder"/>; null when it is not a folder now, or cannot be opened.</summary>
        public static FolderEntries? Open(int parent, byte[] name)
        {
            int descriptor = OpenFolder(parent, name);
            if (descriptor < 0)
            {
                return null;
            }

            nint folder = fdopendir(descriptor);
            if (folder == 0)
            {
                _ = close(descriptor);
                return null;
            }

            return new FolderEntries(descriptor, folder);
        }

        /// <summary>The next entry's name, "." and ".." left out; null at the end.</summary>
        public byte[]? Next()
        {
            while (true)
            {
                Marshal.SetLastPInvokeError(0);
                Dirent* entry = readdir(_folder);
                if (entry is null)
                {
                    int error = Marshal.GetLastPInvokeError();
                    return error == 0 ? null : throw new IOException("readdir failed.", error);
                }

                ReadOnlySpan<byte> name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(&entry->Name);
                if (!name.SequenceEqual("."u8) && !name.SequenceEqual(".."u8))
                {
                    return name.ToArray();
                }
            }
        }

        /// <summary>From the start again.</summary>
        public void Rewind() => rewinddir(_folder);

        public void Dispose()
        {
            if (_folder != 0)
            {
                _ = closedir(_folder);
                _folder = 0;
            }
        }
    }

    /// <summary>The entry <paramref name="name"/> in the folder open at <paramref name="folder"/>, not followed, with its size and what it takes on disk, in bytes; null when there is none.</summary>
    public static (EntryStat Stat, ulong Size, ulong OnDisk)? SizeAt(int folder, byte[] name)
    {
        Statx buffer;
        fixed (byte* bytes = Terminated(name))
        {
            if (statx_bytes(folder, bytes, AtSymlinkNoFollow, StatxAsked, &buffer) != 0)
            {
                Failed(Marshal.GetLastPInvokeError());
                return null;
            }
        }

        return (Of(buffer), buffer.Size, buffer.Blocks * BlockSize);
    }

    /// <summary>
    /// Gives the file or folder <paramref name="name"/> in the folder open at <paramref name="folder"/> this mode, through a handle on the entry itself, so a link put in
    /// its place is never followed; false when it is neither now, or its mode cannot be changed.
    /// </summary>
    public static bool SetMode(int folder, byte[] name, uint mode)
    {
        int descriptor;
        fixed (byte* bytes = Terminated(name))
        {
            descriptor = openat(folder, bytes, PathOnly | NoFollow | CloseOnExec, 0);
        }

        if (descriptor < 0)
        {
            return false;
        }

        try
        {
            EntryStat entry = Fstat(descriptor);
            return (entry.IsRegular || entry.IsDirectory)
                && chmod(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"/proc/self/fd/{descriptor}"), mode) == 0;
        }
        finally
        {
            _ = close(descriptor);
        }
    }

    /// <summary>Removes the entry, a link itself and never what it names; true when it is not there now.</summary>
    public static bool Remove(int folder, byte[] name, bool isFolder)
    {
        fixed (byte* bytes = Terminated(name))
        {
            return unlinkat(folder, bytes, isFolder ? RemoveFolder : 0) == 0 || Marshal.GetLastPInvokeError() == NoSuchEntry;
        }
    }

    /// <summary>Moves the entry to another folder of the same file system; false when it could not be.</summary>
    public static bool Move(int folder, byte[] name, int toFolder, byte[] toName)
    {
        fixed (byte* from = Terminated(name))
        fixed (byte* to = Terminated(toName))
        {
            return renameat(folder, from, toFolder, to) == 0;
        }
    }

    [LibraryImport(LibC, EntryPoint = "rewinddir")]
    private static partial void rewinddir(nint folder);

    [LibraryImport(LibC, EntryPoint = "unlinkat", SetLastError = true)]
    private static partial int unlinkat(int directory, byte* path, int flags);

    [LibraryImport(LibC, EntryPoint = "renameat", SetLastError = true)]
    private static partial int renameat(int fromDirectory, byte* from, int toDirectory, byte* to);

    [LibraryImport(LibC, EntryPoint = "chmod", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int chmod(string path, uint mode);
}
