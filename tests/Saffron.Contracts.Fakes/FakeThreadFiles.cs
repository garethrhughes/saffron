using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The file view's reads (feature 0018, section 4), as a test or a fixture sets them: a path nothing was set for is
/// <see cref="FileViewRefusal.Missing"/>, as the engine says of a file that is not there. Every read is remembered.
/// </summary>
public sealed class FakeThreadFiles : IThreadFiles
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(ThreadId Thread, string Path), FileViewResult> _files = [];
    private readonly List<(ThreadId Thread, string Path)> _reads = [];

    /// <summary>What reading <paramref name="path"/> in <paramref name="thread"/> answers.</summary>
    public void Set(ThreadId thread, string path, FileViewResult result)
    {
        lock (_gate)
        {
            _files[(thread, path)] = result;
        }
    }

    /// <summary>Every read so far, in order.</summary>
    public IReadOnlyList<(ThreadId Thread, string Path)> Reads
    {
        get
        {
            lock (_gate)
            {
                return [.. _reads];
            }
        }
    }

    public Task<FileViewResult> ReadForViewAsync(ThreadId thread, string path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _reads.Add((thread, path));
            return Task.FromResult(_files.TryGetValue((thread, path), out FileViewResult? result) ? result : new FileViewRefused(FileViewRefusal.Missing));
        }
    }
}
