namespace Saffron.Core.Projects;

/// <summary>
/// Finds a project's commands from the marker files at its root (feature 0034, ADR 0074 points 1 to 4). Every line is
/// Saffron's own text, chosen from a fixed template; nothing is written into the project. Neither a line nor a file's
/// content is ever logged.
/// </summary>
public interface IProjectCommandDetector
{
    /// <summary>A fingerprint of the marker files (their names, sizes and contents): detection runs again only when it changes.</summary>
    Task<string> FingerprintAsync(string projectRoot, CancellationToken cancellationToken);

    /// <summary>The commands the marker files give, with the fingerprint they were found under and the toolchain that gave them.</summary>
    Task<ProjectCommandDetection> DetectAsync(string projectRoot, CancellationToken cancellationToken);
}

/// <summary>One named project command: <c>install</c>, <c>build</c>, <c>lint</c>, <c>test</c> or <c>check</c>, and its one line.</summary>
public sealed record ProjectCommandLine(string Name, string Line);

/// <param name="Toolchain">What gave the commands, for the log (for example <c>dotnet</c> or <c>npm</c>); empty when nothing did.</param>
public sealed record ProjectCommandDetection(IReadOnlyList<ProjectCommandLine> Commands, string Fingerprint, string Toolchain);
