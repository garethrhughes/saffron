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
    private int _looks;

    /// <summary>What a folder with nothing set gives: nothing, under an empty fingerprint.</summary>
    public ProjectCommandDetection Default { get; set; } = new([], string.Empty, string.Empty);

    /// <summary>When set, detection throws it (the fingerprint does not).</summary>
    public Exception? DetectFails { get; set; }

    /// <summary>When set, the fingerprint throws it (detection does not).</summary>
    public Exception? FingerprintFails { get; set; }

    /// <summary>When set, detection waits for it before it answers, so a test can show that nothing waits on detection.</summary>
    public Task? Held { get; set; }

    /// <summary>Completed each time a detection begins.</summary>
    public TaskCompletionSource Began { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>How many times the commands were asked for, from a look of their own or from a fingerprint's.</summary>
    public int Detections => Volatile.Read(ref _detections);

    /// <summary>How many times the project was looked through: once for a fingerprint, whose detection is the same look's.</summary>
    public int Looks => Volatile.Read(ref _looks);

    /// <summary>The folder gives <paramref name="commands"/> under <paramref name="fingerprint"/> from now on.</summary>
    public void Set(string projectRoot, string fingerprint, params (string Name, string Line)[] commands)
    {
        lock (_gate)
        {
            _byFolder[projectRoot] = new ProjectCommandDetection([.. commands.Select(command => new ProjectCommandLine(command.Name, command.Line))], fingerprint, "fake");
        }
    }

    /// <summary>The folder gives <paramref name="detection"/> as it is, toolchain and all, from now on.</summary>
    public void Set(string projectRoot, ProjectCommandDetection detection)
    {
        lock (_gate)
        {
            _byFolder[projectRoot] = detection;
        }
    }

    /// <summary>
    /// When set, the fingerprint waits for it before it answers, and does not heed its token: a reader stuck on the disk, which
    /// a cancelled start must not wait for.
    /// </summary>
    public Task? FingerprintHeld { get; set; }

    /// <summary>Completed each time a fingerprint begins.</summary>
    public TaskCompletionSource FingerprintBegan { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<ProjectFingerprint> FingerprintAsync(string projectRoot, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _looks);
        FingerprintBegan.TrySetResult();
        if (FingerprintHeld is Task held)
        {
            await held.ConfigureAwait(false);
        }

        return FingerprintFails is Exception failure ? throw failure : new ProjectFingerprint(For(projectRoot).Fingerprint, For(projectRoot).Look) { DetectAsync = stop => GiveAsync(projectRoot, stop) };
    }

    public Task<ProjectCommandDetection> DetectAsync(string projectRoot, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _looks);
        return GiveAsync(projectRoot, cancellationToken);
    }

    /// <summary>What a check finds in the thread's folder; by default the detector's own parts and nothing else.</summary>
    public Func<string, ProjectLook> LookGives { get; set; } = _ => new ProjectLook(PartsLookState.Whole);

    /// <summary>Whether a part's command can start in the thread's folder; by default whether its folder is there.</summary>
    public Func<string, ProjectCommand, bool> IsThere { get; set; } = (folder, command) => Directory.Exists(Path.Combine(folder, command.Folder));

    /// <summary>When set, a check's look waits for it, and does not heed its token.</summary>
    public Task? LookHeld { get; set; }

    public async Task<ProjectLook> LookAsync(string folder, ProjectCommandSet kept, CancellationToken cancellationToken)
    {
        if (LookHeld is Task held)
        {
            await held.ConfigureAwait(false);
        }

        return LookGives(folder);
    }

    /// <summary>When it gives a task for a part's command, the look at that part waits for it: a test can act between two parts.</summary>
    public Func<ProjectCommand, Task?>? IsThereHeld { get; set; }

    public async Task<bool> IsThereAsync(string folder, ProjectCommand command, CancellationToken cancellationToken)
    {
        if (IsThereHeld?.Invoke(command) is Task held)
        {
            await held.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return IsThere(folder, command);
    }

    private async Task<ProjectCommandDetection> GiveAsync(string projectRoot, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _detections);
        Began.TrySetResult();
        if (Held is Task held)
        {
            await held.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return DetectFails is Exception failure ? throw failure : For(projectRoot);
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
