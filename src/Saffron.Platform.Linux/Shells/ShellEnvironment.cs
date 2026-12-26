using System.Text;

namespace Saffron.Platform.Linux.Shells;

/// <summary>
/// The environment of the user's shells (feature 0045, AC-3): the block the system recorded as Saffron's own process started, which nothing Saffron or a library sets later is in, less what is Saffron's,
/// the agent runtime's and the launcher's. Kept as bytes, as a value can be any. No name or value of it is ever in a message, an argument or a log.
/// </summary>
public sealed class ShellEnvironment
{
    private const string OwnBlock = "/proc/self/environ";

    private static readonly string[] DroppedPrefixes = ["SAFFRON_", "CLAUDE", "ANTHROPIC_", "GIO_LAUNCHED_DESKTOP_FILE", "LISTEN_"];
    private static readonly string[] DroppedNames = ["DESKTOP_STARTUP_ID", "XDG_ACTIVATION_TOKEN", "NOTIFY_SOCKET", "INVOCATION_ID", "JOURNAL_STREAM", "SHELL", "TERM", "COLORTERM"];

    private readonly byte[][] _kept;

    private ShellEnvironment(byte[][] kept) => _kept = kept;

    /// <summary>This process's; called once, as the head starts. Null when it can't be read: then no shell starts.</summary>
    public static ShellEnvironment? ReadOwn()
    {
        try
        {
            return From(File.ReadAllBytes(OwnBlock));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <param name="block">Entries, each ended by a zero byte.</param>
    public static ShellEnvironment From(ReadOnlySpan<byte> block)
    {
        List<byte[]> kept = [];
        foreach (Range entry in block.Split((byte)0))
        {
            ReadOnlySpan<byte> pair = block[entry];
            int equals = pair.IndexOf((byte)'=');
            if (equals > 0 && !IsDropped(Encoding.UTF8.GetString(pair[..equals])))
            {
                kept.Add(pair.ToArray());
            }
        }

        return new ShellEnvironment([.. kept]);
    }

    /// <summary>The whole of it for one shell, with what every shell of Saffron's is told of its terminal.</summary>
    internal IReadOnlyList<byte[]> For(string shell) =>
        [.. _kept, Encoding.UTF8.GetBytes("SHELL=" + shell), "TERM=xterm-256color"u8.ToArray(), "COLORTERM=truecolor"u8.ToArray()];

    public override string ToString() => nameof(ShellEnvironment);

    private static bool IsDropped(string name) =>
        DroppedNames.Contains(name, StringComparer.Ordinal) || DroppedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
}
