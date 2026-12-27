using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// ADR 0075, amendment 8, point 4: a commit or a push without the hooks that changed is the user's press only. The Commit panel is the one place that asks for a commit or
/// a push at all, so no agent, workflow or setting can choose it; and nothing under <c>.saffron/</c>, which Core reads, has a word for it.
/// </summary>
public sealed partial class WithoutHooksPlacementTests
{
    [GeneratedRegex(@"\bnew\s+(Commit|Push)Request\s*\(|\b(Commit|Push)Request\s+\w+\s*=\s*new\b|\bWithoutChangedHooks\s*=")]
    private static partial Regex Asked();

    // Any value set, a variable's too; never a comparison.
    [GeneratedRegex(@"\bWithoutHooks\s*=(?!=)")]
    private static partial Regex Set();

    [Fact]
    public void Only_the_commit_panel_asks_for_one_and_only_the_engine_hands_it_to_git()
    {
        Matching(Asked()).ShouldBe(["CommitViewModel.cs", "CommitViewModel.cs", "ThreadEngine.Commits.cs", "ThreadEngine.Publish.cs"]);
    }

    /// <summary>The panel's two requests, and Core's own records of what was done: a file that sets it anywhere else is a second way to ask.</summary>
    [Fact]
    public void Nothing_else_sets_it_whatever_the_value() =>
        Matching(Set()).Distinct().ShouldBe(["CommitViewModel.cs", "EventPayloads.cs", "EventProjection.cs", "PublishOutput.cs", "ThreadEngine.Commits.cs", "ThreadEngine.Publish.cs"]);

    private static List<string> Matching(Regex pattern)
    {
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(RepositoryRoot.Combine("src"), "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/');
            if (!relative.Contains("/obj/", StringComparison.Ordinal))
            {
                found.AddRange(pattern.Matches(File.ReadAllText(file)).Select(_ => Path.GetFileName(relative)));
            }
        }

        return [.. found.Order(StringComparer.Ordinal)];
    }
}
