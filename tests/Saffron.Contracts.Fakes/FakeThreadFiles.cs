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
    private readonly HashSet<(ThreadId Thread, string Path)> _failing = [];
    private CancellationToken _lastToken;

    /// <summary>What reading <paramref name="path"/> in <paramref name="thread"/> answers.</summary>
    public void Set(ThreadId thread, string path, FileViewResult result)
    {
        lock (_gate)
        {
            _files[(thread, path)] = result;
        }
    }

    /// <summary>Reading <paramref name="path"/> throws, as a read the engine could not finish would.</summary>
    public void Fail(ThreadId thread, string path)
    {
        lock (_gate)
        {
            _failing.Add((thread, path));
        }
    }

    /// <summary>The token the last read was given.</summary>
    public CancellationToken LastToken
    {
        get
        {
            lock (_gate)
            {
                return _lastToken;
            }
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
            _lastToken = cancellationToken;
            if (_failing.Contains((thread, path)))
            {
                return Task.FromException<FileViewResult>(new IOException("The fake was told to fail this read."));
            }

            return Task.FromResult(_files.TryGetValue((thread, path), out FileViewResult? result) ? result : new FileViewRefused(FileViewRefusal.Missing));
        }
    }

    /// <summary>What saving a report answers: <see cref="ReportSaveRefusal.NotBuilt"/> unless a test sets it.</summary>
    public ReportSaveResult SaveAnswer { get; set; } = new ReportNotSaved(ReportSaveRefusal.NotBuilt);

    public Task<ReportSaveResult> SaveReportToProjectAsync(ThreadId thread, string report, string folder, CancellationToken cancellationToken) =>
        Task.FromResult(SaveAnswer);
}
