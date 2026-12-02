using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// <c>Saffron.Sandbox</c> is the only place the command sandbox's own arguments and syscall rules appear (feature 0006,
/// section 3.2; ADR 0038), as <c>Saffron.Git</c> is for git's: bwrap's options, the path it is run from, libseccomp's
/// library and calls. Core holds the policy and the runner; it names no sandbox. Plain words such as "bubblewrap" in a
/// sentence for the user are not searched.
/// </summary>
public sealed partial class SandboxPlacementTests
{
    private const string SandboxProject = "Saffron.Sandbox";

    private static readonly string[] SourcePatterns = ["*.cs", "*.xaml", "*.csproj", "*.json"];

    [GeneratedRegex(@"""--(unshare-[a-z]+|die-with-parent|new-session|ro-bind|bind|tmpfs|seccomp|clearenv|setenv|chdir|proc|dev)""|/usr/bin/bwrap|libseccomp\.so|(?<![a-z])seccomp_[a-z_]+|memfd_create|SCMP_")]
    private static partial Regex SandboxWord();

    [Fact]
    public void No_sandbox_argument_or_syscall_rule_is_written_outside_Saffron_Sandbox()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != SandboxProject))
        {
            foreach (string file in SourceFiles(project))
            {
                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (SandboxWord().IsMatch(lines[index]))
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
    public void The_search_finds_them_in_Saffron_Sandbox_itself()
    {
        string sandbox = string.Concat(SourceFiles(RepositoryRoot.Combine("src", SandboxProject)).Select(File.ReadAllText));

        foreach (string written in (string[])["\"--unshare-all\"", "\"--seccomp\"", "\"--ro-bind\"", "\"--tmpfs\"", "/usr/bin/bwrap", "libseccomp.so", "seccomp_export_bpf", "memfd_create"])
        {
            SandboxWord().IsMatch(written).ShouldBeTrue(written);
            sandbox.ShouldContain(written, Case.Sensitive);
        }
    }

    private static IEnumerable<string> SourceFiles(string project) =>
        SourcePatterns.SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
