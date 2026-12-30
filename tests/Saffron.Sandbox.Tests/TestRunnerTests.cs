using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// The rigs read the host's processes without the test runner's own (issue #31): see <see cref="TestRunner"/>.
/// </summary>
public sealed class TestRunnerTests : IDisposable
{
    private readonly string _proc = Directory.CreateTempSubdirectory("saffron-runner-proc-").FullName;

    public void Dispose() => Directory.Delete(_proc, recursive: true);

    [Fact]
    public void The_ancestors_are_each_parent_up_to_but_not_including_init()
    {
        Dictionary<int, int> parents = new() { [300] = 200, [200] = 100, [100] = 1 };

        TestRunner.AncestorsOf(300, pid => parents.TryGetValue(pid, out int parent) ? parent : null).ShouldBe([200, 100], ignoreOrder: true);
    }

    [Fact]
    public void A_parent_that_cannot_be_read_ends_the_ancestors()
    {
        Dictionary<int, int> parents = new() { [300] = 200 };

        TestRunner.AncestorsOf(300, pid => parents.TryGetValue(pid, out int parent) ? parent : null).ShouldBe([200]);
    }

    [Fact]
    public void The_listing_leaves_out_only_the_ancestors_folders()
    {
        foreach (string name in (string[])["1", "100", "200", "300", "400", "self"])
        {
            Directory.CreateDirectory(Path.Combine(_proc, name));
        }

        TestRunner.Without(new HashSet<int> { 100, 200 })(_proc).Select(Path.GetFileName).ShouldBe(["1", "300", "400", "self"], ignoreOrder: true);
    }

    /// <summary>
    /// Review of issue #31: a probe file that builds a sandbox against the host without <see cref="TestRunner.Sources"/>
    /// would bring the runner's pipes back, and stay green wherever <c>/tmp</c> is a tmpfs. Only the files that never read the
    /// host's processes (a dump that throws, fakes, reasons alone, or the golden test, which never starts a sandbox) may build one without it.
    /// It reads whole files: a second sandbox in a file that already uses it, or a target-typed <c>new</c> with another
    /// logger, is not caught.
    /// </summary>
    [Fact]
    public void Every_test_file_that_builds_a_sandbox_against_the_host_goes_through_the_runner_less_sources()
    {
        string[] neverReadProcesses = ["HostSocketTests.cs", "SandboxReasonTests.cs", "CommandGoldenTests.cs"];
        string folder = RepositoryRoot.Combine("tests", "Saffron.Sandbox.Tests");

        Directory.EnumerateFiles(folder, "*.cs")
            .Where(file => File.ReadAllText(file) is string text
                && (text.Contains("new LinuxCommandSandbox(", StringComparison.Ordinal) || text.Contains("NullLogger<LinuxCommandSandbox>", StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .Where(file => !neverReadProcesses.Contains(file) && !File.ReadAllText(Path.Combine(folder, file!)).Contains("TestRunner.Sources(", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    /// <summary>
    /// CI run 51191130585: a test took <see cref="TestRunner.Sources"/> and then gave a process table of its own, which brought
    /// the runner back. Such a table leaves out the ancestors too, in the same file.
    /// </summary>
    [Fact]
    public void Every_test_file_that_reads_the_hosts_processes_itself_leaves_the_runner_out()
    {
        Directory.EnumerateFiles(RepositoryRoot.Combine("tests", "Saffron.Sandbox.Tests"), "*.cs")
            .Where(file => File.ReadAllText(file) is string text
                && text.Contains("Processes = ", StringComparison.Ordinal) && text.Contains("new SystemProcessTable(", StringComparison.Ordinal)
                && !text.Contains("Without(", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ShouldBeEmpty();
    }

    [Fact]
    public void This_process_has_its_parent_among_its_ancestors()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Reads /proc.");
        string status = File.ReadAllText("/proc/self/status");
        int parent = int.Parse(status.Split('\n').Single(line => line.StartsWith("PPid:", StringComparison.Ordinal))[5..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.SkipWhen(parent <= 1, "This process's parent is init.");

        TestRunner.Ancestors.Value.ShouldContain(parent);
    }
}
