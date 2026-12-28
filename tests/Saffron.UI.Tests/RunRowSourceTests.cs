using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0034, AC-9 (CommandCards, DQ-238): a workflow's run of a project command says under its row where the
/// command came from, in the tail's style, before any registry line; the row grows by it and assistive technology hears it; a
/// row with no source (an agent's call, or one written before the feature) is as before.
/// </summary>
public sealed class RunRowSourceTests
{
    private static ToolCallRow Row(ProjectCommandOrigin? origin, RegistryUse? use = null) =>
        new(new ToolCallItem(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null, ToolCallDecision.AllowedOnce, Registries: use) { CommandOrigin = origin, CommandName = "test" }, GroupPosition.Only);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static Label SourceLabel(View view) =>
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Single(label => DesignId.GetId(label) is TranscriptRowTemplate.ToolSourceId);

    [Theory]
    [InlineData(ProjectCommandOrigin.Detected, "test · Detected by Saffron")]
    [InlineData(ProjectCommandOrigin.Agent, "test · Named by an agent")]
    [InlineData(ProjectCommandOrigin.Repository, "test · From this project's .saffron/commands.yml")]
    [InlineData(ProjectCommandOrigin.User, "test · Yours, from Settings")]
    public void The_row_says_where_its_command_came_from(ProjectCommandOrigin origin, string sentence)
    {
        Row(origin).SourceLine.ShouldBe(sentence);
    }

    [Fact]
    public void A_row_with_no_source_has_no_line_and_no_height_for_it()
    {
        (Row(null).SourceLine, Row(null).UnderHeight).ShouldBe((string.Empty, 0d));
    }

    [Fact]
    public void The_rows_height_grows_by_a_tail_line_and_the_gap()
    {
        (Row(ProjectCommandOrigin.Detected).Height - Row(null).Height).ShouldBe(Metrics.ToolBox.Gap + Metrics.ToolBox.TailLineHeight);
    }

    [Fact]
    public void With_registry_lines_the_source_adds_one_tail_line_and_no_second_gap()
    {
        RegistryUse use = new(["registry.npmjs.org"], 0, [], 0);

        (Row(ProjectCommandOrigin.Detected, use).Height - Row(null, use).Height).ShouldBe(Metrics.ToolBox.TailLineHeight);
    }

    [Fact]
    public void Assistive_technology_hears_the_source()
    {
        Row(ProjectCommandOrigin.Agent).AccessibleName.ShouldEndWith(", test · Named by an agent");
    }

    [Fact]
    public void The_view_shows_the_line_only_for_a_row_with_a_source()
    {
        Label shown = SourceLabel(Bound(Row(ProjectCommandOrigin.User)));
        Label hidden = SourceLabel(Bound(Row(null)));

        (shown.IsVisible, shown.Text, hidden.IsVisible).ShouldBe((true, "test · Yours, from Settings", false));
    }
}
