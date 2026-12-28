using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0025, AC-10 (CommandRows, DQ-233): a command row whose run reached or was refused package registries shows
/// "Reached: …" and "Refused: …" under it, each with "and N more" past the names it was given, in the tail's style; the row's
/// height grows by them; assistive technology hears them; a row without them is as before.
/// </summary>
public sealed class RegistryRowTests
{
    private static ToolCallRow Row(RegistryUse? use) =>
        new(new ToolCallItem(1, "run", ToolKind.Command, "npm ci", ToolCallStatus.Succeeded, null, ToolCallDecision.AllowedOnce, Registries: use), GroupPosition.Only);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static List<Label> Lines(View view) =>
        [.. ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>()
            .Where(label => DesignId.GetId(label) is TranscriptRowTemplate.ToolReachedId or TranscriptRowTemplate.ToolRefusedId)];

    private static readonly RegistryUse Both = new(["registry.npmjs.org", "pypi.org"], 3, ["example.com"], 0);

    [Fact]
    public void The_lines_name_the_hosts_and_how_many_more()
    {
        Row(Both).RegistryLines.ShouldBe(["Reached: registry.npmjs.org, pypi.org and 3 more", "Refused: example.com"]);
    }

    [Fact]
    public void Only_a_list_with_names_has_a_line()
    {
        Row(new RegistryUse([], 0, ["example.com"], 0)).RegistryLines.ShouldBe(["Refused: example.com"]);
    }

    [Fact]
    public void A_row_without_registries_has_no_lines_and_no_height_for_them()
    {
        (Row(null).RegistryLines.Count, Row(null).UnderHeight, Row(null).Height).ShouldBe((0, 0d, Row(null).Height));
    }

    [Fact]
    public void The_rows_height_grows_by_a_tail_line_for_each_and_the_gap()
    {
        (Row(Both).Height - Row(null).Height).ShouldBe(Metrics.ToolBox.Gap + (2 * Metrics.ToolBox.TailLineHeight));
    }

    [Fact]
    public void The_view_shows_each_line()
    {
        Lines(Bound(Row(Both))).Where(label => label.IsVisible).Select(label => label.FormattedText?.ToString() ?? label.Text).ShouldBe(["Reached: registry.npmjs.org, pypi.org and 3 more", "Refused: example.com"]);
    }

    [Fact]
    public void A_rebound_view_hides_them_for_a_row_without()
    {
        View view = Bound(Row(Both));

        view.BindingContext = Row(null);

        Lines(view).ShouldAllBe(label => !label.IsVisible);
    }

    [Fact]
    public void The_rows_name_says_them()
    {
        Row(Both).AccessibleName.ShouldBe("run npm ci, allowed once · done, Reached: registry.npmjs.org, pypi.org and 3 more, Refused: example.com");
    }

    [Fact]
    public void The_row_takes_them_from_an_update()
    {
        ToolCallRow row = Row(null);

        row.Update(new ToolCallItem(1, "run", ToolKind.Command, "npm ci", ToolCallStatus.Succeeded, null, ToolCallDecision.AllowedOnce, Registries: Both)).ShouldBeTrue();

        row.RegistryLines.Count.ShouldBe(2);
    }
}
