using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0030, AC-4: the new thread's agent chip, opened through its command and the read it waits for, shows a list
/// as tall as its wrapping rows, not a strip. The popover is bound to the form as the new-thread view binds it.
/// </summary>
public sealed class AgentChipHeightTests : IDisposable
{
    private const double HostWidth = 900;
    private const double HostHeight = 700;
    private const double Strip = 55;
    private const string Wrapping = "Reads, edits and runs every tool the project allows, and asks before anything it was not given leave to do.";

    private static readonly ScratchpadSource Source = new();

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task The_agent_list_opened_after_its_read_is_as_tall_as_its_rows()
    {
        ManualDispatch.Begin();
        PopoverHeightTests.Prepare();
        _harness.World.Threads.Agents =
        [
            new AgentChoice("assistant", Wrapping, AgentOrigin.BuiltIn, null),
            new AgentChoice("reviewer", Wrapping, AgentOrigin.EveryProject, null, "opus"),
            new AgentChoice("planner", Wrapping, AgentOrigin.EveryProject, null),
        ];
        using NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, Source);
        _harness.Ui.Post(() => form.Apply(new NewThreadState(
            Source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty,
            new ComposerState(SendBlock.None, [new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: true)]), 0)));
        Popover popover = new() { BindingContext = form };
        popover.SetBinding(Popover.ListProperty, nameof(NewThreadViewModel.Menu));
        popover.SetBinding(Popover.IsOpenProperty, nameof(NewThreadViewModel.IsMenuOpen));
        Grid host = new();
        Themes.Apply(host.Resources, SaffronPalette.Dark);
        TextStyles.AddTo(host.Resources, TextRendering.Standard);
        host.Children.Add(popover);

        await _harness.Ui.RunAsync(() => form.Composer.Chips[0].Command.ShouldNotBeNull().ShouldBeAssignableTo<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>()!.ExecuteAsync(null));
        await _harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
        for (int pass = 0; pass < 2; pass++)
        {
            LaidOut.Attach(host);
            ((IView)host).Measure(HostWidth, HostHeight);
            ((IView)host).Arrange(new Rect(0, 0, HostWidth, HostHeight));
            ManualDispatch.Pump();
        }

        ScrollView scroll = (ScrollView)popover.FindByName("Scroll");
        VerticalStackLayout rows = (VerticalStackLayout)popover.FindByName("Rows");
        double rowsHeight = ((IView)rows).Measure(rows.Width, double.PositiveInfinity).Height;
        scroll.HeightRequest.ShouldBeGreaterThan(Strip);
        scroll.HeightRequest.ShouldBe(Math.Min(rowsHeight, Metrics.Popover.ListMaxHeight));
    }
}
