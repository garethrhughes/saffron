using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.UI.Shell;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class ShellViewModelTests
{
    private readonly FakeWindowChrome _chrome = new();

    private ShellViewModel Create() => new(_chrome, new FakeKeyboard());

    [Fact]
    public void Starts_on_the_workspace_with_the_side_panel_open_and_nothing_waiting()
    {
        ShellViewModel shell = Create();

        shell.SelectedDestination.ShouldBe(RailDestination.Workspace);
        shell.Destinations.Single(item => item.IsSelected).Label.ShouldBe("Workspace");
        shell.IsSidePanelVisible.ShouldBeTrue();
        shell.HasThreadsNeedingYou.ShouldBeFalse();
        shell.HasAvatar.ShouldBeFalse();
    }

    [Fact]
    public void Lists_the_rail_destinations_in_the_frames_order_with_settings_at_the_bottom()
    {
        ShellViewModel shell = Create();

        shell.Destinations.Select(item => item.Label).ShouldBe(["Workspace", "Workflows", "Agents and skills", "Run history"]);
        shell.BottomDestinations.Select(item => item.Label).ShouldBe(["Settings"]);
        shell.Destinations[1].DesignId.ShouldBe("button:Workflows");
    }

    [Fact]
    public void Selecting_a_destination_moves_the_selection_to_it_alone()
    {
        ShellViewModel shell = Create();
        RailItem settings = shell.BottomDestinations[0];

        settings.SelectCommand.Execute(settings);

        shell.SelectedDestination.ShouldBe(RailDestination.Settings);
        shell.Destinations.Concat(shell.BottomDestinations).Where(item => item.IsSelected).ShouldBe([settings]);
    }

    [Fact]
    public void A_window_showing_a_fixture_says_so_and_the_real_app_does_not()
    {
        ShellViewModel shell = Create();

        shell.IsFixture.ShouldBeFalse();
        shell.FixtureName = "engine";

        shell.IsFixture.ShouldBeTrue();
        shell.FixtureBanner.ShouldBe("FIXTURE engine: not your real data");
    }

    [Fact]
    public void The_toggle_hides_and_shows_the_side_panel()
    {
        ShellViewModel shell = Create();

        shell.ToggleSidePanelCommand.Execute(null);
        shell.IsSidePanelVisible.ShouldBeFalse();
        shell.ToggleSidePanelCommand.Execute(null);
        shell.IsSidePanelVisible.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1, "1 needs you")]
    [InlineData(2, "2 need you")]
    [InlineData(12, "12 need you")]
    public void The_pill_says_how_many_threads_are_waiting(int count, string text)
    {
        ShellViewModel shell = Create();
        List<string?> changed = [];
        shell.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        shell.ThreadsNeedingYou = count;

        shell.NeedsYouText.ShouldBe(text);
        shell.HasThreadsNeedingYou.ShouldBeTrue();
        changed.ShouldContain(nameof(ShellViewModel.NeedsYouText));
        changed.ShouldContain(nameof(ShellViewModel.HasThreadsNeedingYou));
    }

    [Fact]
    public void The_avatar_shows_only_when_there_are_initials()
    {
        ShellViewModel shell = Create();

        shell.AvatarInitials = "GH";

        shell.HasAvatar.ShouldBeTrue();
    }

    [Fact]
    public void The_window_buttons_call_the_platform_and_show_only_where_the_app_draws_them()
    {
        ShellViewModel shell = Create();

        shell.MinimiseWindowCommand.Execute(null);
        shell.ToggleMaximiseWindowCommand.Execute(null);
        shell.CloseWindowCommand.Execute(null);

        _chrome.Calls.ShouldBe(["minimise", "toggle-maximise", "close"]);
        shell.ShowsWindowControls.ShouldBeTrue();
        new ShellViewModel(new FakeWindowChrome { DrawsWindowControls = false }, new FakeKeyboard()).ShowsWindowControls.ShouldBeFalse();
    }

    [Fact]
    public void The_command_field_shows_the_shortcut_as_the_platform_writes_it()
    {
        Create().CommandBarShortcut.ShouldBe("described:Primary+K");
    }

    private sealed class FakeWindowChrome : IWindowChrome
    {
        public List<string> Calls { get; } = [];

        public bool DrawsWindowControls { get; init; } = true;

        public void Minimise() => Calls.Add("minimise");

        public void ToggleMaximise() => Calls.Add("toggle-maximise");

        public void Close() => Calls.Add("close");
    }

    private sealed class FakeKeyboard : IKeyboardService
    {
        public IDisposable Register(KeyChord chord, Func<bool> handler) => throw new NotSupportedException();

        public string Describe(KeyChord chord) => $"described:{chord.Modifiers}+{chord.Key}";
    }
}
