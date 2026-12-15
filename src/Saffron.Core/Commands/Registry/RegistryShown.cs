using Saffron.Contracts.Threads;
using Saffron.Core.Text;

namespace Saffron.Core.Commands.Registry;

/// <summary>
/// Feature 0025, AC-10: what a run's row is given of its proxy's hosts. Each list is cleaned of hidden characters (as a
/// program's name is, feature 0023), kept distinct after, and cut to its first <see cref="MostShown"/> names with a count of the
/// rest. For the user only: never in what the agent is told, never logged.
/// </summary>
public static class RegistryShown
{
    /// <summary>The most names a row shows of each list.</summary>
    public const int MostShown = 10;

    /// <summary>The row's hosts from <paramref name="tally"/>; null when the run had no proxy or the proxy saw no request with a name.</summary>
    public static RegistryUse? From(RegistryTally? tally)
    {
        if (tally is null || (tally.Reached.Count == 0 && tally.Refused.Count == 0))
        {
            return null;
        }

        (IReadOnlyList<string> reached, int reachedMore) = Cut(tally.Reached);
        (IReadOnlyList<string> refused, int refusedMore) = Cut(tally.Refused);
        return new RegistryUse(reached, reachedMore, refused, refusedMore);
    }

    private static (IReadOnlyList<string> Shown, int More) Cut(IReadOnlyList<string> names)
    {
        List<string> distinct = [.. names.Select(name => HiddenCharacters.Replace(name)).Distinct(StringComparer.Ordinal)];
        return ([.. distinct.Take(MostShown)], Math.Max(0, distinct.Count - MostShown));
    }
}
