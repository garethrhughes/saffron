using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// A test project added before its first test tells the test platform that running no test is not a failure.
/// That allowance must go when the first test arrives: left behind, it would hide a project whose tests
/// stopped being found.
/// </summary>
public sealed class TestProjectTests
{
    private const string ZeroTestsAllowance = "--ignore-exit-code";

    private static readonly string[] TestAttributes = ["[Fact", "[Theory"];

    private static IEnumerable<ProjectFile> TestProjects => ProjectFile.All.Where(project => project.Name.EndsWith(".Tests", StringComparison.Ordinal));

    [Fact]
    public void Only_a_test_project_with_no_test_allows_a_run_of_no_tests()
    {
        string[] allowedAndHasTests = [.. TestProjects.Where(project => AllowsZeroTests(project) && HasATest(project)).Select(project => project.Name)];

        allowedAndHasTests.ShouldBeEmpty();
    }

    [Fact]
    public void A_test_project_with_no_test_says_so_or_the_run_fails()
    {
        string[] silentAndEmpty = [.. TestProjects.Where(project => !AllowsZeroTests(project) && !HasATest(project)).Select(project => project.Name)];

        silentAndEmpty.ShouldBeEmpty();
    }

    private static bool AllowsZeroTests(ProjectFile project) => File.ReadAllText(project.Path).Contains(ZeroTestsAllowance, StringComparison.Ordinal);

    private static bool HasATest(ProjectFile project) => SourceFiles(project).Any(file => TestAttributes.Any(attribute => File.ReadAllText(file).Contains(attribute, StringComparison.Ordinal)));

    private static IEnumerable<string> SourceFiles(ProjectFile project)
    {
        string directory = Path.GetDirectoryName(project.Path)!;
        return Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories).Where(file =>
        {
            string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            return !relative.StartsWith("bin/", StringComparison.Ordinal) && !relative.StartsWith("obj/", StringComparison.Ordinal);
        });
    }
}
