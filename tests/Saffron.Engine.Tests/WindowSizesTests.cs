using Saffron.Contracts.Windowing;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0044, AC-2 (DQ-9): the terminal drawer's height in Saffron's own settings, against a real SQLite file; and feature 0050, AC-5: the right-hand panel's width beside it.
/// </summary>
public sealed class WindowSizesTests : IAsyncDisposable
{
    private const string Key = "window.terminal_height";

    private readonly EngineFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IWindowSizes Sizes => _fixture.Engine.WindowSizes;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Unset_the_terminal_has_no_height_of_its_own()
    {
        await _fixture.StartAsync();

        (await Sizes.ReadTerminalHeightAsync(Token)).ShouldBeNull();
    }

    [Theory]
    [InlineData(310)]
    [InlineData(310.5)]
    [InlineData(5000)]
    public async Task A_height_the_user_chose_is_kept_as_it_is_across_a_restart(double height)
    {
        await _fixture.StartAsync();

        await Sizes.SetTerminalHeightAsync(height, Token);
        await _fixture.RestartAsync();

        (await Sizes.ReadTerminalHeightAsync(Token)).ShouldBe(height);
    }

    [Fact]
    public async Task A_height_put_back_to_the_default_is_none_after_a_restart()
    {
        await _fixture.StartAsync();
        await Sizes.SetTerminalHeightAsync(310, Token);

        await Sizes.SetTerminalHeightAsync(null, Token);
        await _fixture.RestartAsync();

        (await Sizes.ReadTerminalHeightAsync(Token)).ShouldBeNull();
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_height_no_drawer_can_have_is_refused_and_nothing_changes(double height)
    {
        await _fixture.StartAsync();
        await Sizes.SetTerminalHeightAsync(310, Token);

        await Sizes.SetTerminalHeightAsync(height, Token);

        (await Sizes.ReadTerminalHeightAsync(Token)).ShouldBe(310);
    }

    [Theory]
    [InlineData("")]
    [InlineData("tall")]
    [InlineData("\"310\"")]
    [InlineData("0")]
    [InlineData("-310")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e999")]
    [InlineData("{}")]
    public async Task A_damaged_height_reads_as_none(string stored)
    {
        await _fixture.StartAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetSetting(Key, stored, _fixture.Time.GetUtcNow())], Flush: true), Token);
        await _fixture.RestartAsync();

        (await Sizes.ReadTerminalHeightAsync(Token)).ShouldBeNull();
    }

    [Fact]
    public async Task The_panels_width_and_the_drawers_height_are_each_kept_across_a_restart()
    {
        await _fixture.StartAsync();
        (await Sizes.ReadPanelWidthAsync(Token)).ShouldBeNull();

        await Sizes.SetPanelWidthAsync(512, Token);
        await Sizes.SetTerminalHeightAsync(310, Token);
        await _fixture.RestartAsync();

        (await Sizes.ReadPanelWidthAsync(Token), await Sizes.ReadTerminalHeightAsync(Token)).ShouldBe((512d, 310d));
    }

    [Fact]
    public async Task A_panels_width_put_back_to_the_default_is_none_after_a_restart_and_one_no_panel_can_have_is_refused()
    {
        await _fixture.StartAsync();
        await Sizes.SetPanelWidthAsync(512, Token);
        await Sizes.SetPanelWidthAsync(double.NaN, Token);
        await Sizes.SetPanelWidthAsync(-1, Token);
        (await Sizes.ReadPanelWidthAsync(Token)).ShouldBe(512);

        await Sizes.SetPanelWidthAsync(null, Token);
        await _fixture.RestartAsync();

        (await Sizes.ReadPanelWidthAsync(Token)).ShouldBeNull();
    }

    [Theory]
    [InlineData("wide")]
    [InlineData("-512")]
    [InlineData("1e999")]
    public async Task A_damaged_width_reads_as_none(string stored)
    {
        await _fixture.StartAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetSetting("window.panel_width", stored, _fixture.Time.GetUtcNow())], Flush: true), Token);
        await _fixture.RestartAsync();

        (await Sizes.ReadPanelWidthAsync(Token)).ShouldBeNull();
    }
}
