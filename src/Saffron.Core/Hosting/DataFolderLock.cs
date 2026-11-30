using Saffron.Core.Diagnostics;

namespace Saffron.Core.Hosting;

/// <summary>
/// One engine per data folder. The lock is a file in the data folder held open with no sharing, which the
/// operating system enforces between processes and within one, and lets go of when the holder closes it or
/// dies. Two engines on one database would each allocate sequence numbers and each "recover" the other's
/// running threads as crashed.
/// </summary>
public sealed class DataFolderLock : IDisposable
{
    public const string FileName = "saffron.lock";

    private readonly FileStream _held;

    private DataFolderLock(FileStream held) => _held = held;

    /// <summary>The lock, or null when another engine holds it.</summary>
    public static DataFolderLock? TryAcquire(string dataDirectory)
    {
        string path = Path.Combine(dataDirectory, FileName);
        try
        {
            FileStream held = new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.None);
            PrivateFiles.Narrow(path);
            return new DataFolderLock(held);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose() => _held.Dispose();
}
