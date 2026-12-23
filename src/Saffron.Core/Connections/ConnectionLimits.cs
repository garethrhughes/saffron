namespace Saffron.Core.Connections;

/// <summary>What a connection may take (feature 0039, AC-4 and AC-16). The client library caps nothing, so every limit is Saffron's (ADR 0083, point 8).</summary>
public static class ConnectionLimits
{
    /// <summary>The most bytes of one message, its line end included.</summary>
    public const int MessageBytes = 4 * 1024 * 1024;

    public const int Tools = 100;

    /// <summary>The most pages of a listing asked for: a server may give pages with nothing on them for ever.</summary>
    public const int ToolPages = 100;

    /// <summary>The longest name of a tool, as the server gives it, that is offered.</summary>
    public const int ToolNameLength = 256;

    public const int SchemaBytes = 32 * 1024;
    public const int DescriptionLength = 4096;
    public const int ResultLength = 30_000;
    public const int CallsAtOnce = 8;

    /// <summary>How long a turn waits for one connection to be ready with its tools, and how long one listing may take.</summary>
    public static TimeSpan Offer { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a server may take to start and answer for the first time. Longer than <see cref="Offer"/>: a server that fetches itself
    /// when first run is left out of that turn and is ready for a later one, where one ended at 10 seconds would never be.
    /// </summary>
    public static TimeSpan Start { get; } = TimeSpan.FromSeconds(60);

    public static TimeSpan Call { get; } = TimeSpan.FromMinutes(10);

    /// <summary>How long the end of a process waits for what a kill should already have brought about.</summary>
    public static TimeSpan End { get; } = TimeSpan.FromSeconds(5);
}
