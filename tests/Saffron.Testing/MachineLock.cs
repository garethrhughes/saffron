using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Saffron.Testing;

/// <summary>
/// Issue #63, code review: one test run at a time on this computer, for this user, holds <c>name</c>. The kernel's own file lock
/// (<c>flock</c>): the wait ends when the other run lets go or its process ends, however it ends, so there is no time limit to
/// choose and nothing stale to clean up. The file is left where it is: removing it would let two runs lock two files.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed partial class MachineLock : IDisposable
{
    private const int ReadWrite = 0x2;
    private const int Create = 0x40;
    private const int CloseOnExec = 0x80000;
    private const uint OwnerOnly = 0x180;
    private const int Exclusive = 2;
    private const int WithoutWaiting = 4;
    private const int Interrupted = 4;
    private const int WouldWait = 11;

    private readonly SafeFileHandle _file;

    /// <summary>Waits until no other run holds <paramref name="name"/>, and says so on standard error first when one does.</summary>
    public MachineLock(string name)
    {
        // /var/tmp, where the rigs are: one place for every run, whatever its TMPDIR. Opened here, as .NET's own open takes a
        // lock on the file at once and throws where another holds it.
        string path = Path.Combine("/var/tmp", name + "-" + getuid().ToString(CultureInfo.InvariantCulture) + ".lock");
        _file = open(path, ReadWrite | Create | CloseOnExec, OwnerOnly);
        if (_file.IsInvalid)
        {
            throw new IOException($"{path} could not be opened: errno {Marshal.GetLastPInvokeError()}.");
        }

        int operation = Exclusive | WithoutWaiting;
        while (flock(_file, operation) != 0)
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == WouldWait && operation != Exclusive)
            {
                Console.Error.WriteLine($"Waiting for another test run to let go of {path}.");
                operation = Exclusive;
            }
            else if (error != Interrupted)
            {
                _file.Dispose();
                throw new IOException($"flock failed with errno {error}.");
            }
        }
    }

    public void Dispose() => _file.Dispose();

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial SafeFileHandle open(string path, int flags, uint mode);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int flock(SafeFileHandle descriptor, int operation);

    [LibraryImport("libc")]
    private static partial uint getuid();
}
