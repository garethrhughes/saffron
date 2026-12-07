using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The owner's test of 2026-12-07: a selection in the Markdown view left stale bands behind. GTK 4.22 loses the last
/// fractional pixel row of what it repaints under an offset whose x is whole and whose y is not (gsk_transform_node_diff;
/// fixed on GTK's main), so every container above the editor sits on a whole pixel. Its top is the top bar, the header,
/// the body's padding, the label's row and the gap.
/// </summary>
public sealed class AgentsEditorPlacementTests
{
    [Fact]
    public void The_editor_box_and_every_row_above_it_start_on_a_whole_pixel()
    {
        double[] offsets =
        [
            Metrics.TopBar.Height,
            Metrics.Agents.HeaderHeight,
            Metrics.Agents.BodyPadding,
            Metrics.Agents.FieldLabelHeight + Metrics.Agents.FieldGap,
            Metrics.Agents.EditorBorder,
        ];

        offsets.ShouldAllBe(offset => offset == Math.Floor(offset));
    }

    [Fact]
    public void The_header_keeps_the_frames_height()
    {
        Metrics.Agents.HeaderHeight.ShouldBe(66);
    }
}
