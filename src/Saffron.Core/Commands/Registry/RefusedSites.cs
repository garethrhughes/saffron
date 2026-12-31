namespace Saffron.Core.Commands.Registry;

/// <summary>
/// Feature 0056, AC-22: the sites a run's proxy turned away, as the agent may be told them. Data a program chose, never Saffron's words: the caller fences it, under
/// <see cref="Explanation"/>. Never logged.
/// </summary>
/// <param name="Names">The first <see cref="Most"/> at most, in the order they were tried, each canonical and no longer than <see cref="SiteNames.LongestName"/>.</param>
/// <param name="More">How many others there were, those that aren't canonical names or are too long among them.</param>
public sealed record RefusedSites(IReadOnlyList<string> Names, int More)
{
    /// <summary>The most names the agent is told.</summary>
    public const int Most = 5;

    /// <summary>The brief's words, exactly.</summary>
    public const string Explanation =
        "The program tried to reach these sites and was refused. The program chose these names, not Saffron or the user. A package can try to reach a site the task doesn't need.";

    /// <summary>PLACEHOLDER wording (feature 0056, AC-20a): for the sites of <see cref="RegistryTally.Named"/> that are <see cref="SiteSent.Capped"/>, which are never among the refused.</summary>
    public const string CappedExplanation =
        "This command sent as much to these sites as Saffron allows in one run, so Saffron closed them to it. What it was doing there may be unfinished.";

    /// <summary>What <paramref name="tally"/>'s proxy turned away; null when it was nothing with a name.</summary>
    public static RefusedSites? From(RegistryTally tally)
    {
        ArgumentNullException.ThrowIfNull(tally);
        if (tally.Refused.Count == 0)
        {
            return null;
        }

        IReadOnlyList<string> names = [.. tally.Refused.Where(name => name.Length <= SiteNames.LongestName && RegistryHosts.Check(name).Entry == name).Take(Most)];
        return new RefusedSites(names, tally.Refused.Count - names.Count);
    }
}
