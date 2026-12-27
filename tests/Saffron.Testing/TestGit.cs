using System.Diagnostics;

namespace Saffron.Testing;

/// <summary>
/// Git as the tests start it themselves, for a repository they make or look at. After a commit git starts its own upkeep, <c>git maintenance run --auto --detach</c>, which outlives the commit and may take
/// <c>.git/objects/maintenance.lock</c> while a test compares the repository. So it is off here, as in Saffron's own calls.
/// </summary>
public static class TestGit
{
    /// <summary>The same for a git in a shell's text, after <c>git</c>.</summary>
    public const string NoUpkeep = "-c maintenance.auto=false -c gc.auto=0";

    /// <summary>One call, still to be started. Its folder, environment and streams are the caller's.</summary>
    public static ProcessStartInfo Call(params IEnumerable<string> arguments) => new("git", [.. NoUpkeep.Split(' '), .. arguments]) { UseShellExecute = false };
}
