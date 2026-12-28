using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Issue #31: a refusal that says more than two lines (which program, which socket), in a record from before feature 0047, which has no lines of Saffron's own. The row
/// draws the last two, who and what to do; opened, it shows them all, as its kept output is only what the agent was told.
/// </summary>
public sealed class RefusalRowTests
{
    private const string Refusal = "why\nThe socket's name: '/opt/s'\nwho is in the way\nwhat to do";

    private static ToolCallRow Row(ToolCallStatus status, string? tail, ToolOutputReader? read = null) =>
        new(new ToolCallItem(1, "run", ToolKind.Command, "dotnet test", status, tail), GroupPosition.Only, read);

    [Theory]
    [InlineData(ToolCallStatus.Failed)]
    [InlineData(ToolCallStatus.Refused)]
    [InlineData(ToolCallStatus.Denied)]
    public void A_refusal_of_more_than_two_lines_draws_the_last_two_and_opens_to_all_of_them(ToolCallStatus status)
    {
        bool read = false;
        ToolCallRow row = Row(status, Refusal, (_, _) => read = true);
        row.TailLines.ShouldBe(["who is in the way", "what to do"]);
        row.ToggleCommand.CanExecute(null).ShouldBeTrue();

        row.ToggleCommand.Execute(null);

        (row.OpenReason, row.OutputRows.Count, row.IsMeasured).ShouldBe((Refusal, 0, true));
        read.ShouldBeFalse("the kept output is the agent's words, which name nothing");
    }

    [Theory]
    [InlineData(ToolCallStatus.Refused, Refusal, "reason shown", "Why dotnet test was not run")]
    [InlineData(ToolCallStatus.Denied, Refusal, "reason shown", "Why dotnet test was not run")]
    [InlineData(ToolCallStatus.Failed, "one\ntwo", "output shown", "Output of dotnet test")]
    public void An_opened_row_says_whether_it_shows_the_reason_or_the_output(ToolCallStatus status, string tail, string shown, string described)
    {
        ToolCallRow row = Row(status, tail);
        row.AccessibleName.ShouldNotContain("shown");

        row.ToggleCommand.Execute(null);

        row.AccessibleName.ShouldEndWith(", " + shown);
        row.OutputDescription.ShouldBe(described);
    }

    [Theory]
    [InlineData(ToolCallStatus.Refused)]
    [InlineData(ToolCallStatus.Denied)]
    public void A_refusal_its_row_draws_whole_does_not_open(ToolCallStatus status)
    {
        Row(status, "who\nwhat to do").ToggleCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void A_command_that_ran_opens_to_its_output_as_before()
    {
        bool read = false;

        Row(ToolCallStatus.Failed, "one\ntwo", (_, _) => read = true).ToggleCommand.Execute(null);

        read.ShouldBeTrue();
    }

    [Fact]
    public void A_tail_line_holds_74_characters_at_the_minimum_window()
    {
        // Core's words for a refusal are held to this in SandboxMessagesTests.
        double width = Metrics.MinimumWindow.Width - Metrics.Rail.Width - Metrics.SidePanel.Width - (2 * Metrics.Transcript.PaddingHorizontal)
            - (2 * Metrics.ToolBox.SideInset) - Metrics.ToolBox.TailIndent - Metrics.ToolBox.TailRule - Metrics.ToolBox.TailRuleGap;

        ToolTargets.CharactersThatFit(width, Metrics.ToolBox.StatusFontSize).ShouldBe(74);
    }
}
