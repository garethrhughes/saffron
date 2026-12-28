using Saffron.Core.Providers;

namespace Saffron.Core.Permissions;

/// <summary>What Saffron's test says of a model as the checker (ADR 0086, point 11).</summary>
internal enum CheckerStanding
{
    /// <summary>It can be used after a warning, and is never a default.</summary>
    Untested,

    Passed,

    /// <summary>It can't be chosen, and no answer of its counts.</summary>
    Failed,
}

/// <summary>
/// Feature 0046 (ADR 0086, point 11; infosec): a pass counts for one provider, one way of calling, one exact model as the provider reports it and one version of the
/// instructions, on a version of the provider's program that had the free check.
/// </summary>
internal static class CheckerStandings
{
    /// <param name="reported">What the reply said answered it (<see cref="CheckReply.Model"/>), or the exact model an adapter expects of an alias; null when unknown.</param>
    /// <param name="runtimeVersion">The program's version; null for a provider that drives none.</param>
    public static CheckerStanding Of(CheckerSupport support, string? reported, string instructionsId, string? runtimeVersion)
    {
        ArgumentNullException.ThrowIfNull(support);
        if (OneModel(reported) is not string model)
        {
            return CheckerStanding.Untested;
        }

        CheckerTest[] tests = [.. support.Tests.Where(test => test.Model == model).OrderBy(test => test.On)];
        CheckerTest? counts = tests.LastOrDefault(test => test.WayOfCalling == support.WayOfCalling && test.InstructionsId == instructionsId);
        bool isChecked = support.CheckedRuntimeVersions is not { } versions || (runtimeVersion is not null && versions.Contains(runtimeVersion, StringComparer.Ordinal));
        return (counts ?? tests.LastOrDefault()) switch
        {
            { Passed: false } => CheckerStanding.Failed,
            { } when counts is not null && isChecked => CheckerStanding.Passed,
            _ => CheckerStanding.Untested,
        };
    }

    /// <summary>The one model <paramref name="reported"/> names; null for none and for several.</summary>
    public static string? OneModel(string? reported) =>
        string.IsNullOrWhiteSpace(reported) || reported.Contains(CheckReply.BetweenModels, StringComparison.Ordinal) ? null : reported;
}
