using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0024, AC-6 (DQ-231, PLACEHOLDER look): a command row whose run had the network shows a small "network" label beside
/// the command, in the status word's Geist Mono style; the target gives way to it; assistive technology hears it.
/// </summary>
public sealed class NetworkRowTests
{
    private static ToolCallRow Row(bool network, ToolCallStatus status = ToolCallStatus.Succeeded) =>
        new(new ToolCallItem(1, "run", ToolKind.Command, "npm ci", status, null, ToolCallDecision.AllowedOnce, network), GroupPosition.Only);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static Label NetworkLabel(View view) =>
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.ToolNetworkId);

    [Fact]
    public void A_row_that_had_the_network_shows_the_label()
    {
        Label label = NetworkLabel(Bound(Row(network: true)));

        (label.Text, label.IsVisible).ShouldBe(("network", true));
    }

    [Fact]
    public void A_row_that_did_not_hides_it()
    {
        NetworkLabel(Bound(Row(network: false))).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void The_label_takes_its_width_from_its_characters_in_geist_mono_and_the_column_gap()
    {
        Row(network: true).NetworkWidth.ShouldBe(Metrics.ToolBox.ColumnGap + Math.Ceiling("network".Length * Metrics.ToolBox.StatusFontSize * Metrics.ToolBox.MonoAdvanceEm) + 1);
    }

    [Fact]
    public void A_row_without_the_network_gives_the_label_no_width()
    {
        Row(network: false).NetworkWidth.ShouldBe(0);
    }

    [Fact]
    public void The_rows_name_says_it_had_the_network()
    {
        Row(network: true).AccessibleName.ShouldBe("run npm ci, allowed once · done, with the network");
    }

    [Fact]
    public void A_rebound_view_hides_the_label_for_a_row_without_the_network()
    {
        View view = Bound(Row(network: true));

        view.BindingContext = Row(network: false);

        NetworkLabel(view).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void The_row_takes_the_network_from_an_update()
    {
        ToolCallRow row = Row(network: false, ToolCallStatus.Running);
        View view = Bound(row);

        row.Update(new ToolCallItem(1, "run", ToolKind.Command, "npm ci", ToolCallStatus.Succeeded, null, ToolCallDecision.AllowedOnce, Network: true));

        NetworkLabel(view).IsVisible.ShouldBeTrue();
    }
}
