using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0014 (infosec L-1): the engine's test signals are public, so that the test projects can set them; this keeps
/// them for tests. No project under <c>src/</c> other than <c>Saffron.Core</c>, which raises them, names
/// <c>EngineSignals</c> or touches a <c>Signals</c> property: the heads and every other assembly leave them unset, so
/// nothing the app runs is told when the engine waits.
/// </summary>
public sealed partial class EngineSignalsPlacementTests
{
    private const string CoreProject = "Saffron.Core";

    [GeneratedRegex(@"\bEngineSignals\b|\bSignals\s*=(?!=)|\.Signals\b")]
    private static partial Regex SignalsWord();

    [Fact]
    public void No_project_but_Saffron_Core_names_the_engine_signals()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != CoreProject))
        {
            foreach (string file in SourceFiles(project))
            {
                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (SignalsWord().IsMatch(lines[index]))
                    {
                        found.Add($"{Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/')}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        found.ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the same search finds them where they are made and passed on.</summary>
    [Fact]
    public void The_search_finds_them_in_Saffron_Core_itself()
    {
        string core = string.Concat(SourceFiles(RepositoryRoot.Combine("src", CoreProject)).Select(File.ReadAllText));

        foreach (string written in (string[])["public sealed class EngineSignals", "Signals = options.Signals", "options.Signals"])
        {
            SignalsWord().IsMatch(written).ShouldBeTrue(written);
            core.ShouldContain(written, Case.Sensitive);
        }
    }

    private static IEnumerable<string> SourceFiles(string project) =>
        Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
