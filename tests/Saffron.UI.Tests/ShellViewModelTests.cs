using Saffron.Contracts.Hosting;
using Saffron.Contracts.Input;
using Saffron.Contracts.Windowing;
using Saffron.UI.Design;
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
    [InlineData(9, "9 need you")]
    [InlineData(10, "9+ need you")]
    [InlineData(12, "9+ need you")]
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
    public void The_top_bar_keeps_the_systems_leading_window_buttons_clear()
    {
        // Linux and Windows: 12px in. macOS: the traffic lights' 60px and a 12px gap, so the toggle starts at 84 (delta, section 4).
        Create().TopBarPadding.Left.ShouldBe(12);
        ShellViewModel mac = new(new FakeWindowChrome { LeadingInset = Metrics.TopBar.MacWindowControlsClearance }, new FakeKeyboard());
        mac.TopBarPadding.Left.ShouldBe(84);
        mac.TopBarPadding.Right.ShouldBe(12);
    }

    [Fact]
    public void The_top_bar_takes_the_room_back_when_the_systems_buttons_leave_it()
    {
        FakeWindowChrome chrome = new() { LeadingInset = Metrics.TopBar.MacWindowControlsClearance };
        ShellViewModel mac = new(chrome, new FakeKeyboard());
        List<string?> changed = [];
        mac.PropertyChanged += (_, change) => changed.Add(change.PropertyName);

        chrome.ChangeLeadingInset(0);

        mac.TopBarPadding.Left.ShouldBe(12);
        changed.ShouldContain(nameof(ShellViewModel.TopBarPadding));
    }

    [Fact]
    public void The_command_field_shows_the_shortcut_as_the_platform_writes_it()
    {
        Create().CommandBarShortcut.ShouldBe("described:Primary+K");
    }

    [Fact]
    public void The_fixture_banner_comes_after_the_pill_and_keeps_its_words()
    {
        ShellViewModel shell = Create();

        shell.FixtureName = "waiting-approval";

        shell.FixtureBanner.ShouldBe("FIXTURE waiting-approval: not your real data");
    }

    [Fact]
    public void The_window_is_titled_saffron_before_the_engine_is_ready()
    {
        Create().WindowTitle.ShouldBe(ShellViewModel.AppName);
    }

    [Fact]
    public void A_destination_that_is_not_built_says_not_in_this_version_yet_under_its_rail_icon()
    {
        ShellViewModel shell = Create();

        shell.SelectedDestination = RailDestination.RunHistory;

        shell.NotBuiltText.ShouldBe("Not in this version yet.");
        shell.NotBuiltIcon.ShouldBe(shell.Destinations.Single(item => item.Destination == RailDestination.RunHistory).IconData);
    }

    public static TheoryData<EngineStartOutcome, string, string, bool> StartupPages => new()
    {
        { EngineStartOutcome.MigrationFailedAndRestored, "Saffron couldn't update its data", "Your data hasn't been changed. Quit, and report the details.", true },
        { EngineStartOutcome.DatabaseNewerThanApp, "This data is from a newer Saffron", "Install a newer Saffron to open it.", false },
        { EngineStartOutcome.AlreadyRunning, "Saffron is already open", "Switch to the window that's open, or close it and try again.", false },
        { EngineStartOutcome.StorageUnavailable, "Saffron couldn't open its data", "Your data hasn't been changed. Quit, and report the details.", true },
    };

    [Theory]
    [MemberData(nameof(StartupPages))]
    public void A_start_up_page_has_a_title_a_sentence_and_its_buttons(EngineStartOutcome outcome, string title, string sentence, bool copiesDetails)
    {
        ShellViewModel shell = new(_chrome, new FakeKeyboard(), new FakeClipboard());

        shell.ShowStartupError(new EngineStart(outcome, "/logs"));

        (shell.StartupTitle, shell.StartupErrorText, shell.ShowsCopyDetails).ShouldBe((title, sentence, copiesDetails));
        shell.ShowsDestinations.ShouldBeFalse();
        shell.WindowTitle.ShouldBe(ShellViewModel.AppName);
    }

    [Fact]
    public void Quit_on_a_start_up_page_closes_the_window()
    {
        ShellViewModel shell = Create();
        shell.ShowStartupError(new EngineStart(EngineStartOutcome.AlreadyRunning, "/logs"));

        shell.QuitCommand.Execute(null);

        _chrome.Calls.ShouldBe(["close"]);
    }

    [Fact]
    public void Copy_details_puts_the_error_the_version_and_the_log_folder_on_the_clipboard()
    {
        FakeClipboard clipboard = new();
        ShellViewModel shell = new(_chrome, new FakeKeyboard(), clipboard) { AppVersion = "0.4.0" };
        shell.ShowStartupError(new EngineStart(EngineStartOutcome.MigrationFailedAndRestored, "/logs"));

        shell.CopyDetailsCommand.Execute(null);

        clipboard.Text.ShouldBe(ShellViewModel.AppName + " 0.4.0\nStart-up: MigrationFailedAndRestored\nLog folder: /logs");
    }

    [Fact]
    public void Without_a_clipboard_there_is_no_copy_details()
    {
        ShellViewModel shell = Create();

        shell.ShowStartupError(new EngineStart(EngineStartOutcome.MigrationFailedAndRestored, "/logs"));

        shell.ShowsCopyDetails.ShouldBeFalse();
    }

    private sealed class FakeClipboard : IClipboardWriter
    {
        public string? Text { get; private set; }

        public void SetText(string text) => Text = text;
    }

    private sealed class FakeWindowChrome : IWindowChrome
    {
        public List<string> Calls { get; } = [];

        public bool DrawsWindowControls { get; init; } = true;

        public double LeadingInset { get; set; }

        public event EventHandler? LeadingInsetChanged;

        public void ChangeLeadingInset(double inset)
        {
            LeadingInset = inset;
            LeadingInsetChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Minimise() => Calls.Add("minimise");

        public void ToggleMaximise() => Calls.Add("toggle-maximise");

        public void Close() => Calls.Add("close");
    }

    private sealed class FakeKeyboard : IKeyboardService
    {
        public IDisposable Register(KeyChord chord, Func<bool> handler) => throw new NotSupportedException();

        public bool IsRepeat => false;

        public TimeSpan PressAge => TimeSpan.Zero;

        public void AfterPaint(Action painted) => painted();

        public string Describe(KeyChord chord) => $"described:{chord.Modifiers}+{chord.Key}";
    }
}
