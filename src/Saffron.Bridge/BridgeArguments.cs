using System.Globalization;

namespace Saffron.Bridge;

/// <summary><c>saffron-bridge serve [--progress-seconds N]</c>, N at least 1 (feature 0003, section 12, AC-5). Nothing else is accepted.</summary>
public static class BridgeArguments
{
    public const int DefaultProgressSeconds = 60;

    public static bool TryParse(IReadOnlyList<string> args, out TimeSpan progressInterval)
    {
        ArgumentNullException.ThrowIfNull(args);
        progressInterval = TimeSpan.FromSeconds(DefaultProgressSeconds);
        if (args.Count == 0 || args[0] != "serve")
        {
            return false;
        }

        if (args.Count == 1)
        {
            return true;
        }

        if (args.Count != 3 || args[1] != "--progress-seconds"
            || !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) || seconds < 1)
        {
            return false;
        }

        progressInterval = TimeSpan.FromSeconds(seconds);
        return true;
    }
}
