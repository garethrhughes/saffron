using Saffron.Core.Diagnostics;

namespace Saffron.Core.Projects;

/// <summary>
/// The engine's detector (feature 0034, ADR 0074 points 1 to 4): the project root's marker files, read through
/// <see cref="MarkerFileReader"/> with the app's file identities, then <see cref="CommandDetection"/>'s fixed templates. The
/// fingerprint and the commands come from one reading, so they always agree. Neither a line nor a file's content is logged.
/// </summary>
internal sealed class ProjectCommandDetector(IFileIdentityReader files) : IProjectCommandDetector
{
    private readonly MarkerFileReader _reader = new(files);

    public async Task<string> FingerprintAsync(string projectRoot, CancellationToken cancellationToken) =>
        CommandDetection.Fingerprint(await _reader.ReadAsync(projectRoot, cancellationToken).ConfigureAwait(false));

    public async Task<ProjectCommandDetection> DetectAsync(string projectRoot, CancellationToken cancellationToken)
    {
        MarkerFiles markers = await _reader.ReadAsync(projectRoot, cancellationToken).ConfigureAwait(false);
        CommandDetectionResult result = CommandDetection.Detect(markers);
        return new ProjectCommandDetection(
            [.. result.Commands.Select(command => new ProjectCommandLine(command.Name, command.Line))], CommandDetection.Fingerprint(markers), string.Join('+', result.Toolchains));
    }
}
