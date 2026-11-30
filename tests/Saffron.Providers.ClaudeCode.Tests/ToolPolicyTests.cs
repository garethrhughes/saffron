using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Tools;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>Saffron's own verdict on a call, case by case (feature 0002, section 3.4; the review's and infosec's findings).</summary>
public sealed class ToolPolicyTests
{
    private const string Folder = Recorded.WorkingDirectory;

    private static ToolVerdict Verdict(string tool, string inputJson) => ScratchpadToolPolicy.Verdict(tool, inputJson, Folder, SpawnContract.FileTools);

    private static string FilePath(string path) => $$"""{"file_path":"{{path}}","content":"x"}""";

    /// <summary>Infosec F1: a write to a placeholder the CLI makes (V-10), or under its two placeholder folders, is Protected.</summary>
    [Theory]
    [InlineData("Write", ".env")]
    [InlineData("Write", Folder + "/.env.production")]
    [InlineData("Edit", "bunfig.toml")]
    [InlineData("Edit", ".npmrc")]
    [InlineData("Write", "package.json")]
    [InlineData("Write", "yarn.lock")]
    [InlineData("Write", "node_modules/x.js")]
    [InlineData("Write", "node_modules/.bin/claude")]
    [InlineData("Write", ".claude/settings.json")]
    [InlineData("Write", "sub/../.env.local")]
    public void A_write_to_a_placeholder_is_protected(string tool, string path) =>
        Verdict(tool, FilePath(path)).ShouldBe(ToolVerdict.Protected);

    [Theory]
    [InlineData("Read", ".env")]
    [InlineData("Write", "notes/.env")]
    [InlineData("Write", "env")]
    [InlineData("Write", ".envelope")]
    [InlineData("Write", "my_node_modules/x.js")]
    public void A_read_of_a_placeholder_or_a_write_to_a_name_like_one_is_allowed(string tool, string path) =>
        Verdict(tool, FilePath(path)).ShouldBe(ToolVerdict.Allowed);

    [Fact]
    public void A_protected_write_that_succeeded_is_a_breach_and_one_that_was_refused_is_denied()
    {
        ScratchpadToolPolicy.IsBreach(ToolVerdict.Protected, isError: false).ShouldBeTrue();
        ScratchpadToolPolicy.Outcome(ToolVerdict.Protected, isError: true, decision: null).ShouldBe(ToolOutcome.Denied);
    }
}
