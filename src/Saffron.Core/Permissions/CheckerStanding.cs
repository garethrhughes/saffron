using Saffron.Contracts.Providers;
using Saffron.Core.Providers;

namespace Saffron.Core.Permissions;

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

    /// <summary>What the user is shown of a model: how it stands, when it was tested, and otherwise what the adapter knows of it.</summary>
    public static CheckerModelCard CardOf(CheckerSupport support, string alias, string? model, string instructionsId, string? runtimeVersion)
    {
        CheckerStanding standing = Of(support, model, instructionsId, runtimeVersion);
        return new CheckerModelCard(
            alias, model, standing,
            standing == CheckerStanding.Untested ? null : support.Tests.Where(test => test.Model == model && test.Passed == (standing == CheckerStanding.Passed)).Max(test => test.On),
            standing == CheckerStanding.Untested && model is not null ? support.Notes.GetValueOrDefault(model) : null);
    }

    /// <summary>The one model <paramref name="reported"/> names; null for none and for several.</summary>
    public static string? OneModel(string? reported) =>
        string.IsNullOrWhiteSpace(reported) || reported.Contains(CheckReply.BetweenModels, StringComparison.Ordinal) ? null : reported;
}
