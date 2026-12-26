using Saffron.UI.Design;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0044, AC-2 (DQ-9): how high the drawer is, and when that is kept.</summary>
public sealed class TerminalSizeTests : IDisposable
{
    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private TerminalSize Create() => new(_harness.World.WindowSizes, _harness.Ui, _harness.Time);

    [Theory]
    [InlineData(null, 900, 600, 232)]
    [InlineData(300d, 900, 600, 300)]
    [InlineData(5000d, 900, 900, 540)]
    [InlineData(10d, 900, 600, 140)]
    [InlineData(null, 640, 180, 180)]
    [InlineData(null, 640, 90, 140)]
    [InlineData(300.4, 900, 600, 300)]
    public void The_height_drawn_is_in_range_and_leaves_the_composer_its_room(double? chosen, double window, double room, double drawn) =>
        TerminalSize.Drawn(chosen, window, room).ShouldBe(drawn);

    [Fact]
    public void The_default_is_232() => Metrics.Terminal.DefaultHeight.ShouldBe(232);

    [Fact]
    public async Task What_the_last_launch_left_is_read()
    {
        _harness.World.WindowSizes.TerminalHeight = 310;
        TerminalSize size = Create();

        await size.LoadAsync(Token);
        await _harness.Ui.Until(() => size.Chosen == 310);
    }

    [Fact]
    public async Task A_height_moved_before_the_read_came_back_stands()
    {
        _harness.World.WindowSizes.TerminalHeight = 310;
        TerminalSize size = Create();
        size.Move(200);

        await size.LoadAsync(Token);

        size.Chosen.ShouldBe(200);
    }

    [Fact]
    public async Task A_drag_is_kept_once_when_it_ends()
    {
        TerminalSize size = Create();
        size.Move(240);
        size.Move(250);
        size.Move(260);
        _harness.World.WindowSizes.Written.ShouldBeEmpty();

        size.Keep();
        size.Keep();
        await size.Writing;

        _harness.World.WindowSizes.Written.ShouldBe([260]);
    }

    [Fact]
    public async Task A_run_of_keys_is_kept_once_when_it_rests()
    {
        TerminalSize size = Create();
        size.MoveByKey(248);
        _harness.Time.Advance(TerminalSize.Rest / 2);
        size.MoveByKey(264);
        _harness.Time.Advance(TerminalSize.Rest / 2);
        _harness.Ui.Run(() => _harness.World.WindowSizes.Written.Count).ShouldBe(0);

        _harness.Time.Advance(TerminalSize.Rest);
        await _harness.Ui.Run(() => size.Writing);

        _harness.World.WindowSizes.Written.ShouldBe([264]);
    }

    [Theory]
    [InlineData(50, 140)]
    [InlineData(300.4, 300)]
    [InlineData(5000, 540)]
    public void The_splitter_goes_no_further_than_the_window_can_show(double to, double height) => TerminalSize.Reach(to, 900).ShouldBe(height);

    [Fact]
    public async Task A_double_click_goes_back_to_the_default()
    {
        TerminalSize size = Create();
        size.Move(260);
        size.Keep();

        size.Reset();
        await size.Writing;

        size.Chosen.ShouldBeNull();
        _harness.World.WindowSizes.Written.ShouldBe([260, null]);
    }

    [Fact]
    public async Task A_store_that_fails_leaves_the_height_in_memory()
    {
        _harness.World.WindowSizes.Failure = new InvalidOperationException("no store");
        TerminalSize size = Create();
        await size.LoadAsync(Token);

        size.Move(260);
        size.Keep();
        await size.Writing;

        size.Chosen.ShouldBe(260);
    }
}
