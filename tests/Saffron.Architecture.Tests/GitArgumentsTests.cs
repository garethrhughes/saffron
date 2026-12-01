using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// <c>Saffron.Git</c> is the only place git arguments appear (feature 0004, section 3.3; D-6), as the adapter is for the
/// CLI's flags. Every other production project is searched for the options only Saffron's own git commands use and for
/// a process started as <c>git</c>. Git subcommand names alone are not searched: the permission guard lists them as
/// words to recognise in an agent's command (section 6.2), which is not running git.
/// </summary>
public sealed partial class GitArgumentsTests
{
    private const string GitProject = "Saffron.Git";

    /// <summary>
    /// The permission guard (feature 0004, section 6.2) lists git's global options to recognise them in an agent's command;
    /// it runs no git. Departure X2c-B6: exempt by name, and checked below to start no process.
    /// </summary>
    private const string Guard = "src/Saffron.Core/Permissions/GitGuard.cs";

    private static readonly string[] SourcePatterns = ["*.cs", "*.xaml", "*.csproj", "*.txt", "*.json"];

    [GeneratedRegex(@"""--(no-pager|path-format=|show-toplevel|git-common-dir|is-bare-repository|show-prefix|show-scope|porcelain|untracked-files=|sort=-committerdate|reason)|""worktree"",\s*""(add|remove|unlock|lock|prune|repair)""|(FileName\s*=|ProcessStartInfo\(|Process\.Start\()\s*""git""")]
    private static partial Regex GitArgument();

    [Fact]
    public void No_git_argument_is_written_outside_Saffron_Git()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != GitProject))
        {
            foreach (string file in SourceFiles(project).Where(file => Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/') != Guard))
            {
                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (GitArgument().IsMatch(lines[index]))
                    {
                        found.Add($"{Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/')}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        found.ShouldBeEmpty();
    }

    [Fact]
    public void The_permission_guard_starts_no_process()
    {
        string guard = File.ReadAllText(RepositoryRoot.Combine(Guard.Split('/')));

        guard.ShouldNotContain("Process.Start", Case.Sensitive);
        guard.ShouldNotContain("ProcessStartInfo", Case.Sensitive);
        guard.ShouldContain("\"--no-pager\"");
    }

    /// <summary>The guard on the guard: the same search finds the arguments where they are allowed to be.</summary>
    [Fact]
    public void The_search_finds_the_git_arguments_in_Saffron_Git_itself()
    {
        string git = string.Concat(SourceFiles(RepositoryRoot.Combine("src", GitProject)).Select(File.ReadAllText));

        GitArgument().Count(git).ShouldBeGreaterThan(5);
        foreach (string written in (string[])["\"--no-pager\"", "\"--show-toplevel\"", "\"worktree\", \"add\"", "\"worktree\", \"remove\"", "FileName = \"git\""])
        {
            GitArgument().IsMatch(written).ShouldBeTrue(written);
        }
    }

    private static IEnumerable<string> SourceFiles(string project) => SourcePatterns
        .SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
        .Where(file =>
        {
            string relative = Path.GetRelativePath(project, file).Replace('\\', '/');
            return !relative.StartsWith("bin/", StringComparison.Ordinal) && !relative.StartsWith("obj/", StringComparison.Ordinal);
        });
}
