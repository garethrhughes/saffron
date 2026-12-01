using System.Runtime.InteropServices;
using Saffron.Core.Diagnostics;

namespace Saffron.Platform.Linux.Files;

/// <summary>
/// The preflight canary's <c>instructions</c> signal on Linux (feature 0004, section 7.3, tier 2 chosen by V2c-3, Z-2):
/// an inotify <c>IN_OPEN</c> watch on the canary's <c>CLAUDE.md</c> files and rules file, read after the CLI has gone.
/// One file, as the design names it; no package. Fails closed: a file whose watch could not be set, or a queue that
/// overflowed, counts as opened.
/// </summary>
public sealed unsafe partial class InotifyOpenWatch : IFileAccessWatch
{
    private const string LibC = "libc";

    private const int InNonBlock = 0x800;
    private const int InCloexec = 0x80000;
    private const uint InOpen = 0x20;
    private const uint InQueueOverflow = 0x4000;
    private const int EventHeader = 16;
    private const int BufferBytes = 64 * 1024;

    public bool IsSupported => Directory.Exists("/proc/sys/fs/inotify");

    public IFileAccessWatchHandle Watch(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        int descriptor = inotify_init1(InNonBlock | InCloexec);
        Dictionary<int, string> watches = [];
        List<string> unwatched = [];
        foreach (string file in files)
        {
            int watch = descriptor < 0 ? -1 : inotify_add_watch(descriptor, file, InOpen);
            if (watch < 0)
            {
                unwatched.Add(file);
            }
            else
            {
                watches[watch] = file;
            }
        }

        return new Handle(descriptor, watches, unwatched, files);
    }

    [LibraryImport(LibC, EntryPoint = "inotify_init1", SetLastError = true)]
    private static partial int inotify_init1(int flags);

    [LibraryImport(LibC, EntryPoint = "inotify_add_watch", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int inotify_add_watch(int descriptor, string path, uint mask);

    [LibraryImport(LibC, EntryPoint = "read", SetLastError = true)]
    private static partial nint read(int descriptor, byte* buffer, nuint count);

    [LibraryImport(LibC, EntryPoint = "close")]
    private static partial int close(int descriptor);

    private sealed class Handle(int descriptor, Dictionary<int, string> watches, List<string> unwatched, IReadOnlyList<string> files) : IFileAccessWatchHandle
    {
        private readonly HashSet<string> _opened = [.. unwatched];
        private bool _overflowed = descriptor < 0;
        private bool _closed;

        public IReadOnlyList<string> Opened()
        {
            Drain();
            return _overflowed ? [.. files] : [.. files.Where(_opened.Contains)];
        }

        public void Dispose()
        {
            if (!_closed && descriptor >= 0)
            {
                _ = close(descriptor);
            }

            _closed = true;
        }

        /// <summary>Reads every queued event; stops when the queue is empty (the descriptor is non-blocking).</summary>
        private void Drain()
        {
            if (_closed || descriptor < 0)
            {
                return;
            }

            byte[] buffer = new byte[BufferBytes];
            fixed (byte* start = buffer)
            {
                while (true)
                {
                    nint length = read(descriptor, start, (nuint)buffer.Length);
                    if (length <= 0)
                    {
                        return;
                    }

                    for (int offset = 0; offset + EventHeader <= length;)
                    {
                        int watch = BitConverter.ToInt32(buffer, offset);
                        uint mask = BitConverter.ToUInt32(buffer, offset + 4);
                        uint nameLength = BitConverter.ToUInt32(buffer, offset + 12);
                        if ((mask & InQueueOverflow) != 0)
                        {
                            _overflowed = true;
                        }
                        else if ((mask & InOpen) != 0 && watches.TryGetValue(watch, out string? file))
                        {
                            _opened.Add(file);
                        }

                        offset += EventHeader + (int)nameLength;
                    }
                }
            }
        }
    }
}
