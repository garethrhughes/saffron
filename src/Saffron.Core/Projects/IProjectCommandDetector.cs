namespace Saffron.Core.Projects;

/// <summary>
/// Finds a project's commands from the marker files at its root (feature 0034, ADR 0074 points 1 to 4). Every line is
/// Saffron's own text, chosen from a fixed template; nothing is written into the project. Neither a line nor a file's
/// content is ever logged.
/// </summary>
public interface IProjectCommandDetector
{
    /// <summary>
    /// A fingerprint of the marker files of every part (their names, sizes and contents): detection runs again only when it changes. With it, how
    /// the parts were looked for (feature 0051, AC-3), which can change while the fingerprint does not.
    /// </summary>
    Task<ProjectFingerprint> FingerprintAsync(string projectRoot, CancellationToken cancellationToken);

    /// <summary>The commands the marker files give, with the fingerprint they were found under and the toolchain that gave them.</summary>
    Task<ProjectCommandDetection> DetectAsync(string projectRoot, CancellationToken cancellationToken);
}

/// <summary>One named project command: <c>install</c>, <c>build</c>, <c>lint</c>, <c>test</c> or <c>check</c>, and its one line.</summary>
public sealed record ProjectCommandLine(string Name, string Line)
{
    /// <summary>The part it belongs to: the folder it starts in, never text in the line (feature 0051; ADR 0089, point 2).</summary>
    public string Folder { get; init; } = ProjectPart.Top;
}

/// <param name="Value">The same as <see cref="ProjectCommandDetection.Fingerprint"/> of the same files.</param>
public sealed record ProjectFingerprint(string Value, ProjectPartsLook Look)
{
    /// <summary>The commands that the same look found, so that a project that changed isn't looked through twice at a thread's start.</summary>
    public required Func<CancellationToken, Task<ProjectCommandDetection>> DetectAsync { get; init; }
}

/// <param name="Toolchain">What gave the commands, for the log (for example <c>dotnet</c> or <c>npm</c>); empty when nothing did.</param>
public sealed record ProjectCommandDetection(IReadOnlyList<ProjectCommandLine> Commands, string Fingerprint, string Toolchain)
{
    /// <summary>The parts in the order of their folders; none when no folder has project files.</summary>
    public IReadOnlyList<ProjectPart> Parts { get; init; } = [];

    public ProjectPartsLook Look { get; init; } = ProjectPartsLook.Whole;
}
