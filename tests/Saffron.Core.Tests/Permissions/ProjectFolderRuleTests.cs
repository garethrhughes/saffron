using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>Feature 0051, AC-13 and AC-25: a rule holds for one folder and line, and how a folder is shown.</summary>
public sealed class ProjectFolderRuleTests
{
    private static readonly string Tool = CommandRules.ProjectCommandTool("test");

    [Theory]
    [InlineData("backend", "backend", true)]
    [InlineData("backend", "", false)]
    [InlineData("", "backend", false)]
    [InlineData("backend", "Backend", false)]
    [InlineData("backend", "backend/", false)]
    [InlineData("", "", true)]
    public void A_rule_is_for_the_folder_it_was_made_in(string rule, string starts, bool matches) =>
        CommandRules.Matches(CommandRule.Exact("r", Tool, "npm test") with { Folder = rule }, Tool, "npm test", starts).ShouldBe(matches);

    [Theory]
    [InlineData("web", "web")]
    [InlineData("a b/\u00FC", "a b/\u00FC")]
    [InlineData("a\nb\tc", "a\\u{000A}b\\u{0009}c")]
    [InlineData("a\u202Eb\u200B", "a\\u{202E}b\\u{200B}")]
    [InlineData("a\u00A0b", "a\\u{00A0}b")]
    [InlineData("a\u3000\u2009", "a\\u{3000}\\u{2009}")]
    [InlineData(" web", "\\u{0020}web")]
    [InlineData("web  ", "web\\u{0020}\\u{0020}")]
    [InlineData("web /api", "web\\u{0020}/api")]
    [InlineData(" ", "\\u{0020}")]
    [InlineData("a\\u{200B}", "a\\u{005C}u{200B}")]
    public void A_folder_is_shown_on_one_line_with_a_code_for_whatever_would_not_be_seen(string folder, string shown)
    {
        CommandRules.FolderForDisplay(folder).ShouldBe(shown);
        CommandRules.ShowsWhole(folder).ShouldBe(folder == shown);
    }

    [Theory]
    [InlineData("/p", "")]
    [InlineData("/p/web", "web")]
    [InlineData("/p/..web", "..web")]
    [InlineData("/", null)]
    [InlineData("/q", null)]
    public void A_start_folder_is_known_below_the_working_folder_only(string start, string? below) => new CommandFolders("/p", start).Below.ShouldBe(below);
}
