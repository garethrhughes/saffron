namespace Saffron.Core.Projects;

/// <summary>Detects nothing: the engine's default until a head gives a detector (feature 0034).</summary>
internal sealed class NoProjectCommandDetector : IProjectCommandDetector
{
    public Task<string> FingerprintAsync(string projectRoot, CancellationToken cancellationToken) => Task.FromResult(string.Empty);

    public Task<ProjectCommandDetection> DetectAsync(string projectRoot, CancellationToken cancellationToken) =>
        Task.FromResult(new ProjectCommandDetection([], string.Empty, string.Empty));
}
