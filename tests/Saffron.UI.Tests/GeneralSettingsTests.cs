using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-16: Settings, General: how many threads run at once, and the notification switch.</summary>
public sealed class GeneralSettingsTests
{
    private readonly TestDispatcher _ui = new();
    private readonly FakeRunSettings _settings = new();

    private async Task<GeneralSettingsViewModel> ReadAsync(IRunSettings? settings = null)
    {
        GeneralSettingsViewModel general = new(settings ?? _settings, _ui);
        await _ui.RunAsync(general.RefreshAsync);
        return general;
    }

    private Task Press(CommunityToolkit.Mvvm.Input.IAsyncRelayCommand command) => _ui.RunAsync(() => command.ExecuteAsync(null));

    [Fact]
    public void Before_the_engine_has_answered_nothing_can_be_pressed()
    {
        GeneralSettingsViewModel general = new(_settings, _ui);

        (general.CapText, general.CanDecrease, general.CanIncrease, general.CanToggle).ShouldBe((string.Empty, false, false, false));
    }

    [Fact]
    public async Task It_shows_the_settings_as_the_engine_has_them()
    {
        await _settings.SetNotificationsAsync(false, TestContext.Current.CancellationToken);

        GeneralSettingsViewModel general = await ReadAsync();

        _ui.Run(() => (general.CapText, general.CanDecrease, general.CanIncrease, general.CanToggle)).ShouldBe(("2", true, true, true));
        _ui.Run(() => (general.Notifies, general.NotifyState)).ShouldBe((false, "Off"));
    }

    [Fact]
    public async Task More_and_fewer_change_the_engines_cap_by_one()
    {
        GeneralSettingsViewModel general = await ReadAsync();

        await Press(general.IncreaseCommand);
        await Press(general.IncreaseCommand);
        await Press(general.DecreaseCommand);

        (await _settings.ReadAsync(TestContext.Current.CancellationToken)).RunningCap.ShouldBe(3);
        _ui.Run(() => general.CapText).ShouldBe("3");
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(10, true, false)]
    public async Task The_buttons_stop_at_one_and_at_ten(int cap, bool canDecrease, bool canIncrease)
    {
        await _settings.SetRunningCapAsync(cap, TestContext.Current.CancellationToken);

        GeneralSettingsViewModel general = await ReadAsync();

        _ui.Run(() => (general.CanDecrease, general.CanIncrease)).ShouldBe((canDecrease, canIncrease));
        _ui.Run(() => (general.DecreaseCommand.CanExecute(null), general.IncreaseCommand.CanExecute(null))).ShouldBe((canDecrease, canIncrease));
    }

    [Fact]
    public async Task Presses_made_before_the_engine_answers_all_count_and_arrive_in_order()
    {
        HeldSettings held = new();
        GeneralSettingsViewModel general = await ReadAsync(held);
        held.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task first = _ui.RunAsync(() => general.IncreaseCommand.ExecuteAsync(null));
        Task second = _ui.RunAsync(() => general.IncreaseCommand.ExecuteAsync(null));
        _ui.Run(() => general.CapText).ShouldBe("4");
        held.Hold.SetResult();
        await Task.WhenAll(first, second);

        held.Caps.ShouldBe([3, 4]);
        _ui.Run(() => general.CapText).ShouldBe("4");
    }

    [Fact]
    public async Task An_answer_to_an_earlier_press_does_not_take_back_a_later_one()
    {
        TaskCompletionSource later = new(TaskCreationOptions.RunContinuationsAsynchronously);
        HeldSettings held = new() { HoldFour = later };
        GeneralSettingsViewModel general = await ReadAsync(held);

        Task first = _ui.RunAsync(() => general.IncreaseCommand.ExecuteAsync(null));
        Task second = _ui.RunAsync(() => general.IncreaseCommand.ExecuteAsync(null));
        await first;

        _ui.Run(() => general.CapText).ShouldBe("4");
        later.SetResult();
        await second;
        _ui.Run(() => general.CapText).ShouldBe("4");
    }

    [Fact]
    public async Task The_switch_turns_notifications_off_and_on_and_says_which()
    {
        GeneralSettingsViewModel general = await ReadAsync();
        _ui.Run(() => (general.Notifies, general.NotifyState)).ShouldBe((true, "On"));

        await Press(general.ToggleNotificationsCommand);

        (await _settings.ReadAsync(TestContext.Current.CancellationToken)).Notifications.ShouldBeFalse();
        _ui.Run(() => (general.Notifies, general.NotifyState)).ShouldBe((false, "Off"));
    }

    [Fact]
    public async Task A_change_that_was_not_saved_goes_back_and_says_so()
    {
        HeldSettings held = new();
        GeneralSettingsViewModel general = await ReadAsync(held);
        held.Fails = true;

        await Press(general.IncreaseCommand);

        _ui.Run(() => (general.CapText, general.Problem, general.HasProblem)).ShouldBe(("2", "Couldn't save the change.", true));

        held.Fails = false;
        await Press(general.IncreaseCommand);
        _ui.Run(() => (general.CapText, general.HasProblem)).ShouldBe(("3", false));
    }

    [Fact]
    public async Task Settings_that_cannot_be_read_say_so_and_stay_unpressable()
    {
        GeneralSettingsViewModel general = await ReadAsync(new HeldSettings { Fails = true });

        _ui.Run(() => (general.Problem, general.CanIncrease, general.CanToggle)).ShouldBe(("Couldn't read these settings.", false, false));
    }

    [Fact]
    public async Task Settings_opens_general_and_reads_it_each_time_it_is_shown()
    {
        using Harness harness = new();
        GeneralSettingsViewModel general = new(_settings, harness.Ui);
        SettingsViewModel settings = new(harness.Providers, general: general);
        harness.Ui.Run(() => (settings.HasGeneral, settings.IsGeneral, settings.IsBuilt)).ShouldBe((true, false, true));

        harness.Ui.Post(() => settings.Select(SettingsViewModel.GeneralSection));
        await harness.Ui.Until(() => general.CapText == "2");
        harness.Ui.Run(() => (settings.IsGeneral, settings.IsProviders, settings.IsBuilt)).ShouldBe((true, false, true));

        harness.Ui.Post(() => settings.Select("Keyboard"));
        harness.Ui.Run(() => (settings.IsGeneral, settings.IsBuilt)).ShouldBe((false, false));

        await _settings.SetRunningCapAsync(6, TestContext.Current.CancellationToken);
        harness.Ui.Post(() => settings.Select(SettingsViewModel.GeneralSection));
        await harness.Ui.Until(() => general.CapText == "6");
    }

    [Fact]
    public void A_head_that_gives_no_run_settings_has_no_general_page()
    {
        using Harness harness = new();
        SettingsViewModel settings = new(harness.Providers);

        harness.Ui.Post(() => settings.Select(SettingsViewModel.GeneralSection));

        harness.Ui.Run(() => (settings.HasGeneral, settings.IsGeneral, settings.IsBuilt)).ShouldBe((false, false, false));
    }

    [Fact]
    public async Task Settings_reads_general_again_when_it_is_opened_on_it()
    {
        SettingsViewModel settings = await OpenedOnGeneralAsync();
        await _settings.SetRunningCapAsync(7, TestContext.Current.CancellationToken);

        await _ui.RunAsync(settings.RefreshShownAsync);

        _ui.Run(() => settings.General!.CapText).ShouldBe("7");
    }

    private async Task<SettingsViewModel> OpenedOnGeneralAsync()
    {
        using Harness harness = new();
        GeneralSettingsViewModel general = new(_settings, _ui);
        SettingsViewModel settings = new(harness.Providers, general: general);
        _ui.Post(() => settings.Select(SettingsViewModel.GeneralSection));
        await _ui.Until(() => general.CapText.Length > 0);
        return settings;
    }

    [Fact]
    public async Task The_switch_stands_under_notifications_and_its_line_says_all_three_cases()
    {
        // Feature 0047, DQ-267. What a notification never holds is said as before (PIA 0006).
        GeneralSettingsViewModel general = await ReadAsync();

        (general.NotifyLabel, general.NotifyTitle, general.NotifyDetail).ShouldBe(
            ("NOTIFICATIONS", "Send a notification", "When a thread needs you, finishes or fails, while Saffron's window isn't focused. It never includes what the agent said."));
    }

    [Fact]
    public async Task The_page_names_its_buttons_and_says_what_they_stand_at()
    {
        ContentButton[] buttons = await ButtonsAsync();

        buttons.Select(button => (SemanticProperties.GetDescription(button), SemanticProperties.GetHint(button))).ShouldBe(
        [
            ("Fewer threads running at once", "2"),
            ("More threads running at once", "2"),
            ("Send a notification", "On"),
        ]);
    }

    [Fact]
    public async Task The_pages_buttons_work_from_the_keyboard()
    {
        ContentButton[] buttons = await ButtonsAsync();

        _ui.Post(buttons[1].ActivateFromKeyboard);
        _ui.Run(() => SemanticProperties.GetHint(buttons[1])).ShouldBe("3");
        _ui.Post(buttons[0].ActivateFromKeyboard);
        _ui.Post(buttons[0].ActivateFromKeyboard);
        _ui.Post(buttons[2].ActivateFromKeyboard);

        _ui.Run(() => (SemanticProperties.GetHint(buttons[0]), SemanticProperties.GetHint(buttons[2]))).ShouldBe(("1", "Off"));
        _ui.Run(() => (buttons[0].IsEnabled, buttons[1].IsEnabled)).ShouldBe((false, true));
    }

    private async Task<ContentButton[]> ButtonsAsync()
    {
        PopoverHeightTests.Prepare();
        GeneralSettingsViewModel general = await ReadAsync();
        return _ui.Run(() =>
        {
            GeneralView view = new() { BindingContext = general };
            return ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().ToArray();
        });
    }

    /// <summary>Settings whose writes can be held or made to fail.</summary>
    private sealed class HeldSettings : IRunSettings
    {
        private readonly FakeRunSettings _inner = new();

        public TaskCompletionSource? Hold { get; set; }

        /// <summary>Holds the change to four threads only, so an earlier one is answered first.</summary>
        public TaskCompletionSource? HoldFour { get; init; }

        public bool Fails { get; set; }

        public List<int> Caps { get; } = [];

        public Task<RunSettings> ReadAsync(CancellationToken cancellationToken) =>
            Fails ? throw new IOException("not shown") : _inner.ReadAsync(cancellationToken);

        public async Task<RunSettings> SetRunningCapAsync(int cap, CancellationToken cancellationToken)
        {
            if ((cap == 4 ? HoldFour ?? Hold : Hold) is { } hold)
            {
                await hold.Task.ConfigureAwait(false);
            }

            if (Fails)
            {
                throw new IOException("not shown");
            }

            Caps.Add(cap);
            return await _inner.SetRunningCapAsync(cap, cancellationToken).ConfigureAwait(false);
        }

        public Task<RunSettings> SetNotificationsAsync(bool enabled, CancellationToken cancellationToken) =>
            Fails ? throw new IOException("not shown") : _inner.SetNotificationsAsync(enabled, cancellationToken);
    }
}
