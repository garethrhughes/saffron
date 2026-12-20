using Saffron.Core.Projects;

namespace Saffron.Engine.Testing;

/// <summary>
/// A project command detector for the engine's tests (feature 0034): it gives what the test set, by project folder or for
/// every folder, and counts what it was asked. What the real detector finds is tested in <c>Saffron.Core.Tests</c>.
/// </summary>
public sealed class FakeProjectCommandDetector : IProjectCommandDetector
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ProjectCommandDetection> _byFolder = new(StringComparer.Ordinal);
    private int _detections;

    /// <summary>What a folder with nothing set gives: nothing, under an empty fingerprint.</summary>
    public ProjectCommandDetection Default { get; set; } = new([], string.Empty, string.Empty);

    /// <summary>When set, detection throws it (the fingerprint does not).</summary>
    public Exception? Fails { get; set; }

    /// <summary>When set, detection waits for it before it answers, so a test can show that nothing waits on detection.</summary>
    public Task? Held { get; set; }

    /// <summary>Completed each time a detection begins.</summary>
    public TaskCompletionSource Began { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>How many times <see cref="DetectAsync"/> was called.</summary>
    public int Detections => Volatile.Read(ref _detections);

    /// <summary>The folder gives <paramref name="commands"/> under <paramref name="fingerprint"/> from now on.</summary>
    public void Set(string projectRoot, string fingerprint, params (string Name, string Line)[] commands)
    {
        lock (_gate)
        {
            _byFolder[projectRoot] = new ProjectCommandDetection([.. commands.Select(command => new ProjectCommandLine(command.Name, command.Line))], fingerprint, "fake");
        }
    }

    public Task<string> FingerprintAsync(string projectRoot, CancellationToken cancellationToken) => Task.FromResult(For(projectRoot).Fingerprint);

    public async Task<ProjectCommandDetection> DetectAsync(string projectRoot, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _detections);
        Began.TrySetResult();
        if (Held is Task held)
        {
            await held.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Fails is Exception failure ? throw failure : For(projectRoot);
    }

    /// <summary>A fresh <see cref="Began"/>, for a test that waits for the next detection.</summary>
    public void ResetBegan() => Began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    private ProjectCommandDetection For(string projectRoot)
    {
        lock (_gate)
        {
            return _byFolder.GetValueOrDefault(projectRoot) ?? Default;
        }
    }
}
