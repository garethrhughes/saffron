using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Core.Projects;

/// <summary>
/// The engine's detector (feature 0034, ADR 0074 points 1 to 4; feature 0051): the parts <see cref="ProjectPartFinder"/> finds, their marker
/// files read with the app's file identities, then <see cref="CommandDetection"/>'s fixed templates, the same in every folder. The fingerprint and
/// the commands come from one reading, so they always agree. Neither a line, a folder nor a file's content is logged.
/// </summary>
internal sealed class ProjectCommandDetector(IFileIdentityReader files, IGitTool git) : IProjectCommandDetector
{
    private readonly ProjectPartFinder _finder = new(files, git);

    public async Task<ProjectFingerprint> FingerprintAsync(string projectRoot, CancellationToken cancellationToken)
    {
        FoundParts found = await _finder.FindAsync(projectRoot, cancellationToken).ConfigureAwait(false);
        ProjectCommandDetection detection = DetectionOf(found);
        return new ProjectFingerprint(detection.Fingerprint, found.Look) { DetectAsync = _ => Task.FromResult(detection) };
    }

    public async Task<ProjectCommandDetection> DetectAsync(string projectRoot, CancellationToken cancellationToken) =>
        DetectionOf(await _finder.FindAsync(projectRoot, cancellationToken).ConfigureAwait(false));

    public Task<ProjectLook> LookAsync(string folder, ProjectCommandSet kept, CancellationToken cancellationToken) => _finder.LookAsync(folder, kept, cancellationToken);

    public Task<bool> IsThereAsync(string folder, ProjectCommand command, CancellationToken cancellationToken) => _finder.IsThereAsync(folder, command, cancellationToken);

    private static ProjectCommandDetection DetectionOf(FoundParts found) =>
        new([.. found.Parts.SelectMany(part => part.Detected.Commands.Select(command => new ProjectCommandLine(command.Name, command.Line) { Folder = part.Folder }))],
            FingerprintOf(found), string.Join('+', found.Parts.SelectMany(part => part.Detected.Toolchains).Distinct(StringComparer.Ordinal)))
        {
            Parts = [.. found.Parts.Select(part => new ProjectPart(part.Folder, part.Kind) { PastCap = part.PastCap })],
            Look = found.Look,
        };

    private static string FingerprintOf(FoundParts found) =>
        CommandDetection.Fingerprint(CommandDetection.Fingerprint(found.Top), [.. found.Parts.Where(part => part.Folder.Length > 0).Select(part => (part.Folder, part.Fingerprint))]);
}
