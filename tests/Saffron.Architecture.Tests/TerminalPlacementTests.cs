using System.Text.RegularExpressions;
using System.Xml.Linq;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// <c>Saffron.Terminal</c> is the only place the terminal engine appears (feature 0045, AC-6), as <c>Saffron.Mcp</c> is for the MCP client; and the engine is held to one exact
/// version, so that a new one is a deliberate change with its checks run.
/// </summary>
public sealed partial class TerminalPlacementTests
{
    private const string TerminalProject = "Saffron.Terminal";

    private static readonly string[] SourcePatterns = ["*.cs", "*.xaml", "*.csproj"];

    [GeneratedRegex(@"\bXTerm\b")]
    private static partial Regex EngineWord();

    [Fact]
    public void The_terminal_engine_is_used_nowhere_but_in_Saffron_Terminal()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != TerminalProject))
        {
            foreach (string file in SourceFiles(project))
            {
                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (EngineWord().IsMatch(lines[index]))
                    {
                        found.Add($"{Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/')}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        found.ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the same search finds it where it is allowed to be.</summary>
    [Fact]
    public void The_search_finds_it_in_Saffron_Terminal_itself() =>
        EngineWord().IsMatch(string.Concat(SourceFiles(RepositoryRoot.Combine("src", TerminalProject)).Select(File.ReadAllText))).ShouldBeTrue();

    [Fact]
    public void The_engine_is_pinned_to_one_exact_version() =>
        XDocument.Load(RepositoryRoot.Combine("Directory.Packages.props")).Descendants("PackageVersion").Single(package => package.Attribute("Include")?.Value == "XTerm.NET")
            .Attribute("Version")!.Value.ShouldMatch(@"^\[\d+\.\d+\.\d+\]$");

    /// <summary>What a program prints and what the user types is never logged (AC-8): the project has no logger at all.</summary>
    [Fact]
    public void The_terminal_logs_nothing() =>
        string.Concat(SourceFiles(RepositoryRoot.Combine("src", TerminalProject)).Select(File.ReadAllText)).ShouldNotContain("Microsoft.Extensions.Logging", Case.Sensitive);

    private static IEnumerable<string> SourceFiles(string project) =>
        SourcePatterns.SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
