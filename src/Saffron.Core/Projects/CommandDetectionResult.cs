namespace Saffron.Core.Projects;

/// <summary>
/// One detected command (ADR 0074, point 2): <paramref name="Line"/> is Saffron's own fixed text, with at most a safe-named
/// solution file in it. <paramref name="Toolchain"/> is a fixed label such as <c>dotnet</c> or <c>npm</c>, never the
/// repository's text, so it may be logged; the line may not.
/// </summary>
public sealed record DetectedCommand(string Name, string Line, string Toolchain)
{
    /// <summary>The name and toolchain only: a line is never written out by accident (a log, an assertion message).</summary>
    public override string ToString() => $"{nameof(DetectedCommand)} {{ {nameof(Name)} = {Name}, {nameof(Toolchain)} = {Toolchain} }}";
}

/// <summary>What <see cref="CommandDetection.Detect"/> found: the commands in the order install, build, lint, test, check.</summary>
public sealed record CommandDetectionResult(IReadOnlyList<DetectedCommand> Commands)
{
    public static CommandDetectionResult None { get; } = new([]);

    public bool IsEmpty => Commands.Count == 0;

    /// <summary>The distinct toolchain labels of the commands, in their order; for the log.</summary>
    public IReadOnlyList<string> Toolchains =>
        [.. Commands.SelectMany(command => command.Toolchain.Split('+')).Distinct(StringComparer.Ordinal)];

    /// <summary>The line for <paramref name="name"/>, or null when it was not detected.</summary>
    public string? Line(string name) => Commands.FirstOrDefault(command => command.Name == name)?.Line;
}
