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

    /// <summary>The most parts of a result that are shown; the rest are only counted.</summary>
    public const int ResultParts = 1000;

    /// <summary>
    /// The most requests of a server's that wait for Saffron's reply to be written. Past it nothing more is read until one is, so a server
    /// that asks for ever and reads nothing fills no memory.
    /// </summary>
    public const int RequestsAtOnce = 16;

    /// <summary>The most bytes of a whole listing, all its pages together.</summary>
    public const int ListingBytes = 4 * 1024 * 1024;

    public const int CallsAtOnce = 8;

    /// <summary>
    /// The most tools one turn is offered, all its connections together. A runtime may be told each by name on its command line, where
    /// one argument holds 128 KB: 500 of the longest names are half of that (V6 saw 500 offered and sent).
    /// </summary>
    public const int TurnTools = 500;

    /// <summary>The most bytes of names, descriptions and schemas one turn is offered: they are sent to the model with every request.</summary>
    public const int TurnBytes = 256 * 1024;

    /// <summary>How deep a tool's schema may nest: what carries it to the runtime adds levels of its own, and 64 is the most that can be read.</summary>
    public const int SchemaDepth = 32;

    /// <summary>How long a turn waits for one connection to be ready with its tools, and how long one listing may take.</summary>
    public static TimeSpan Offer { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a server may take to start and answer for the first time. Longer than <see cref="Offer"/>: a server that fetches itself
    /// when first run is left out of that turn and is ready for a later one, where one ended at 10 seconds would never be.
    /// </summary>
    public static TimeSpan Start { get; } = TimeSpan.FromSeconds(60);

    public static TimeSpan Call { get; } = TimeSpan.FromMinutes(10);

    /// <summary>How long a server with <see cref="RequestsAtOnce"/> replies to read may leave them all unread.</summary>
    public static TimeSpan Replies { get; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long a connection must be gone from the file, or changed in it, before its server is ended: an editor that writes in place
    /// empties the file first, and an empty file is a right one.
    /// </summary>
    public static TimeSpan Settle { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a server whose input was closed has to end by itself.</summary>
    public static TimeSpan Close { get; } = TimeSpan.FromSeconds(1);

    /// <summary>How long Saffron's own end waits for all servers together. The system ends what is left as Saffron goes.</summary>
    public static TimeSpan Quit { get; } = TimeSpan.FromSeconds(5);

    /// <summary>How long the end of a process waits for what a kill should already have brought about.</summary>
    public static TimeSpan End { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The most bytes of one whole answer of a web server, all its events together, and the most events: small ones can't go on for ever (feature 0042, AC-8).
    /// Ten minutes of a word on its progress twenty times a second are in it.
    /// </summary>
    public const int AnswerBytes = 16 * 1024 * 1024;

    /// <inheritdoc cref="AnswerBytes"/>
    public const int AnswerEvents = 12_000;

    /// <summary>The most kilobytes of the headers of a web server's answer.</summary>
    public const int HeaderKilobytes = 32;

    /// <summary>The longest name a web server can give a session.</summary>
    public const int SessionLength = 512;

    /// <summary>How long reaching a web server may take, looking its name up and the encryption included.</summary>
    public static TimeSpan Connect { get; } = TimeSpan.FromSeconds(10);

    /// <summary>How long one address of a web server is tried by itself before the next is tried beside it: a name can have one that this network can't reach.</summary>
    public static TimeSpan NextPlace { get; } = TimeSpan.FromMilliseconds(250);

    /// <summary>How long the browser's answer is waited for (feature 0043, AC-11).</summary>
    public static TimeSpan SignIn { get; } = TimeSpan.FromMinutes(5);

    /// <summary>How long one request of a sign-in may take, and a renewal, which nobody's Stop ends (AC-18).</summary>
    public static TimeSpan SignInAnswer { get; } = TimeSpan.FromSeconds(30);

    /// <summary>How long a connection to a web server is kept for the next request. Short, as one the server has closed meanwhile costs the call its answer.</summary>
    public static TimeSpan Idle { get; } = TimeSpan.FromSeconds(15);
}
