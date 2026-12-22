using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// <c>Saffron.Hosts.GitHub</c> is the only place GitHub's API address, its headers and the JSON field names Saffron reads appear
/// (feature 0036, AC-16; ADR 0076, point 4), as <c>Saffron.Git</c> is for git's arguments and <c>Saffron.Sandbox</c> for bwrap's.
/// Core names no host; another host is a new adapter. A pull request's own link (<c>https://github.com/</c>) is not searched: the
/// engine checks a host's link prefix, which the adapter gives it.
/// </summary>
public sealed partial class HostPlacementTests
{
    private const string HostProject = "Saffron.Hosts.GitHub";

    private static readonly string[] SourcePatterns = ["*.cs", "*.xaml", "*.csproj", "*.json"];

    /// <summary>
    /// The API's address and headers, and GitHub's JSON field names where they are used as fields (a property name, or a property read):
    /// a plain <c>"merged"</c> string elsewhere, such as the engine's pull request state, is not GitHub's JSON (review of stream A2, m-2).
    /// </summary>
    [GeneratedRegex(@"api\.github\.com|application/vnd\.github|X-GitHub-Api-Version|JsonPropertyName\(""(?:default_branch|check_runs|merged)""\)|GetProperty\(""(?:default_branch|check_runs|merged)""\)", RegexOptions.IgnoreCase)]
    private static partial Regex HostWord();

    [Fact]
    public void No_github_api_address_header_or_json_field_is_written_outside_Saffron_Hosts_GitHub()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != HostProject))
        {
            foreach (string file in SourceFiles(project))
            {
                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (HostWord().IsMatch(lines[index]))
                    {
                        found.Add($"{Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/')}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        found.ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the same search finds them where they are allowed to be.</summary>
    [Fact]
    public void The_search_finds_them_in_Saffron_Hosts_GitHub_itself()
    {
        string host = string.Concat(SourceFiles(RepositoryRoot.Combine("src", HostProject)).Select(File.ReadAllText));

        foreach (string written in (string[])["api.github.com", "application/vnd.github", "X-GitHub-Api-Version", "JsonPropertyName(\"default_branch\")", "JsonPropertyName(\"check_runs\")", "JsonPropertyName(\"merged\")"])
        {
            HostWord().IsMatch(written).ShouldBeTrue(written);
            host.ShouldContain(written, Case.Sensitive);
        }

        HostWord().IsMatch("element.GetProperty(\"merged\")").ShouldBeTrue();
    }

    /// <summary>A state the engine names in its own words is not GitHub's JSON, so it is not searched for.</summary>
    [Fact]
    public void A_plain_merged_state_outside_a_json_field_is_allowed()
    {
        HostWord().IsMatch("public const string Merged = \"merged\";").ShouldBeFalse();
        HostWord().IsMatch("state is \"merged\" or \"closed\"").ShouldBeFalse();
    }

    private static IEnumerable<string> SourceFiles(string project) =>
        SourcePatterns.SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.EndsWith("packages.lock.json", StringComparison.Ordinal));
}
