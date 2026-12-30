using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0054, AC-3: what a command gets from its platform (the folders its programs are in, the temporary folders, what puts its signals
/// back) is the sandbox's to say. Core's command code names none of them, Linux's or a Mac's, not even in a comment. Bash itself is
/// Core's (D-5): both have it at <c>/bin/bash</c>.
/// </summary>
public sealed partial class CommandPlatformPlacementTests
{
    private const string PlatformsFile = "src/Saffron.Sandbox/CommandPlatforms.cs";

    [GeneratedRegex(@"/usr/|/opt/|/s?bin\b(?!/bash)|/tmp\b|/run\b|/private/|/var/|--(default|ignore)-signal|\bperl -")]
    private static partial Regex PlatformWord();

    private static IEnumerable<string> CommandCode =>
        Directory.EnumerateFiles(RepositoryRoot.Combine("src", "Saffron.Core", "Commands"), "*.cs", SearchOption.AllDirectories)
            .Append(RepositoryRoot.Combine("src", "Saffron.Core", "Permissions", "SystemPrograms.cs"));

    [Fact]
    public void Cores_command_code_names_no_platforms_folders_or_signal_options()
    {
        CommandCode.SelectMany(file => File.ReadAllLines(file)
                .Select((line, index) => (Line: line, Place: $"{Path.GetFileName(file)}:{index + 1}: {line.Trim()}")))
            .Where(read => PlatformWord().IsMatch(read.Line)).Select(read => read.Place).ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the search finds each of them, and they are where they belong.</summary>
    [Fact]
    public void The_search_finds_them_in_the_sandboxs_own_values()
    {
        string platforms = File.ReadAllText(RepositoryRoot.Combine(PlatformsFile.Split('/')));

        foreach (string written in (string[])["\"/usr/local/bin\"", "\"/bin\"", "\"/sbin\"", "\"/opt/homebrew/bin\"", "\"--default-signal\"", "\"/bin/true\"", "\"/usr/bin/perl\""])
        {
            PlatformWord().IsMatch(written).ShouldBeTrue(written);
            platforms.ShouldContain(written, Case.Sensitive);
        }

        foreach (string folder in (string[])["\"/tmp\"", "\"/run/saffron-git-excludes\"", "\"/run/saffron/registry.sock\"", "\"/private/tmp\""])
        {
            PlatformWord().IsMatch(folder).ShouldBeTrue(folder);
        }

        PlatformWord().IsMatch("\"/bin/bash\"").ShouldBeFalse();
    }

    /// <summary>AC-7: the Windows and macOS head gives the engine no command sandbox, so every command is refused there, until part 4 of proposal 0005.</summary>
    [Fact]
    public void The_windows_and_mac_head_has_no_command_sandbox()
    {
        ProjectFile.Named("Saffron.App").ProjectReferences.ShouldNotContain("Saffron.Sandbox");
        string head = RepositoryRoot.Combine("src", "Saffron.App");
        Directory.EnumerateFiles(head, "*.cs", SearchOption.AllDirectories)
            .Where(file => Path.GetRelativePath(head, file).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"))
            .Where(file => File.ReadAllText(file).Contains("CommandSandbox", StringComparison.Ordinal)).ShouldBeEmpty();
        File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App.Linux", "Composition", "EngineServices.cs")).ShouldContain("CommandSandbox = ");
    }
}
