using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0024, AC-6 (CommandRows, DQ-231): a command row whose run had the network has a "network" pill before the status word, in Geist and in no colour of
/// a warning; the target gives way to it; assistive technology hears it.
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

        Border pill = (Border)label.Parent;
        (label.Text, pill.IsVisible, pill.WidthRequest, pill.Padding).ShouldBe(("network", true, 60d, new Thickness(0, 1)));
    }

    [Fact]
    public void A_row_that_did_not_hides_it()
    {
        ((Border)NetworkLabel(Bound(Row(network: false))).Parent).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void The_command_gives_way_to_the_pill_and_the_column_gap()
    {
        Row(network: true).NetworkWidth.ShouldBe(12 + 60);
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

        ((Border)NetworkLabel(view).Parent).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void The_row_takes_the_network_from_an_update()
    {
        ToolCallRow row = Row(network: false, ToolCallStatus.Running);
        View view = Bound(row);

        row.Update(new ToolCallItem(1, "run", ToolKind.Command, "npm ci", ToolCallStatus.Succeeded, null, ToolCallDecision.AllowedOnce, Network: true));

        ((Border)NetworkLabel(view).Parent).IsVisible.ShouldBeTrue();
    }
}
