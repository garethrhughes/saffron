using Saffron.UI.Changes;
using Saffron.UI.Tests.Support;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0050, AC-5: how wide the panel at the thread's right is, and that it is kept for the app. How a size is kept is <see cref="TerminalSizeTests"/>'.</summary>
public sealed class PanelSizeTests : IDisposable
{
    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Theory]
    [InlineData(500.4, 1136, 500)]
    [InlineData(100, 1136, 360)]
    [InlineData(5000, 1136, 640)]
    [InlineData(5000, 876, 420)]
    [InlineData(500, 700, 360)]
    public void The_edge_goes_from_360_to_640_and_leaves_the_thread_its_least_width(double to, double area, double width) => PanelSize.Reach(to, area).ShouldBe(width);

    [Fact]
    public async Task The_width_is_the_panels_own_and_not_the_drawers()
    {
        _harness.World.WindowSizes.TerminalHeight = 310;
        _harness.World.WindowSizes.PanelWidth = 512;
        PanelSize size = new(_harness.World.WindowSizes, _harness.Ui, _harness.Time);
        await size.LoadAsync(TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => size.Chosen == 512);

        size.Move(600);
        size.Keep();
        await size.Writing;

        _harness.World.WindowSizes.WidthsWritten.ShouldBe([600]);
        _harness.World.WindowSizes.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_width_that_was_kept_is_there_as_the_app_starts()
    {
        _harness.World.WindowSizes.PanelWidth = 512;
        using WorkspaceViewModel workspace = new(_harness.World.Workspace, _harness.Services, _harness.Folders);

        _harness.Ui.Post(() => workspace.Activate());

        await _harness.Ui.Until(() => workspace.PanelSize.Chosen == 512);
    }
}
