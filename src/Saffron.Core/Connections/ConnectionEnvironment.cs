namespace Saffron.Core.Connections;

/// <summary>
/// The whole environment of a connection's server (feature 0039, AC-12): where programs are, the user's home folder and name, their
/// language and their time zone. No token, proxy setting or address of the bridge has a name here.
/// </summary>
public static class ConnectionEnvironment
{
    public const string PathVariable = "PATH";

    public static IReadOnlyList<string> Names { get; } = [PathVariable, "HOME", "USER", "LOGNAME", "LANG", "LANGUAGE", "LC_ALL", "LC_CTYPE", "TZ"];

    /// <summary>What <paramref name="read"/> has under <see cref="Names"/>, and nothing else. Called once, by the head, at start-up.</summary>
    public static IReadOnlyDictionary<string, string> Capture(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Dictionary<string, string> captured = new(StringComparer.Ordinal);
        foreach (string name in Names)
        {
            if (read(name) is { Length: > 0 } value)
            {
                captured[name] = value;
            }
        }

        return captured;
    }
}
