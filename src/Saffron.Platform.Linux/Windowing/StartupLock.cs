namespace Saffron.Platform.Linux.Windowing;

/// <summary>
/// Held by a launch from before it looks for a running instance until it is the running instance. Without
/// it two launches started together could both find nobody, and the slower one's activation would then be
/// forwarded to the faster one as a second activation. The lock is a file held open for exclusive access:
/// it is released when disposed and by the operating system if the process dies.
/// </summary>
public sealed class StartupLock : IDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(25);

    private FileStream? _file;

    private StartupLock(FileStream file) => _file = file;

    /// <summary>
    /// Takes the lock at <paramref name="path"/>, waiting up to <paramref name="patience"/> for another launch
    /// to let go of it. Returns null when it could not be taken: the caller goes on without it, because a
    /// lock that cannot be taken must never stop the app from starting.
    /// </summary>
    public static StartupLock? Acquire(string path, TimeSpan patience, TimeProvider time)
    {
        long started = time.GetTimestamp();
        while (true)
        {
            try
            {
                return new StartupLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.None));
            }
            catch (IOException) when (time.GetElapsedTime(started) < patience)
            {
                Thread.Sleep(RetryInterval);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    public void Dispose()
    {
        _file?.Dispose();
        _file = null;
    }
}
