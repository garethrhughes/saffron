using Saffron.UI.Commits;
using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Review of stream C, minor 9: the strip of warnings over the footer may grow only until the body keeps
/// <see cref="Metrics.CommitPanel.BodyFloor"/>, so the message box never scrolls out of sight; past that the strip scrolls itself.
/// </summary>
public sealed class CommitStatusCapTests
{
    [Fact]
    public void The_strip_takes_what_is_left_once_the_body_keeps_its_floor() =>
        CommitLayout.StatusMaximum(panel: 495, above: 178, footer: 131).ShouldBe(495 - 178 - 131 - Metrics.CommitPanel.Rule - Metrics.CommitPanel.BodyFloor);

    [Fact]
    public void On_a_panel_too_short_for_both_the_strip_keeps_its_own_floor() =>
        CommitLayout.StatusMaximum(panel: 300, above: 178, footer: 131).ShouldBe(Metrics.CommitPanel.StatusFloor);

    [Fact]
    public void The_body_keeps_the_messages_label_and_part_of_its_box() =>
        Metrics.CommitPanel.BodyFloor.ShouldBeGreaterThan(Metrics.CommitPanel.BodyPadding.Top + Metrics.CommitPanel.Rule + 20 + Metrics.CommitPanel.MessageGap + 40);
}
