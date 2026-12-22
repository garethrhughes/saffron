using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Workspace;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// Settings, General (SettingsGeneral; feature 0037, AC-16): how many threads run at once, and whether Saffron notifies. The
/// frame's other rows are not built and not drawn (DQ-267). A press shows at once; the engine is asked off the UI thread, one
/// request after the other, and its answer to the last of them is what stays.
/// </summary>
public sealed partial class GeneralSettingsViewModel(IRunSettings settings, IUiDispatcher ui) : ObservableObject
{
    // Provisional wording (DQ-267), as the Providers page's lists say it.
    private const string CouldNotRead = "Couldn't read these settings.";
    private const string CouldNotSave = "Couldn't save the change.";

    private int _latest;
    private Task _last = Task.CompletedTask;
    private RunSettings? _answered;

    public string Title { get; } = SettingsViewModel.GeneralSection;

    public string Subtitle { get; } = "How Saffron starts, runs and tells you things.";

    public string RunningLabel { get; } = "RUNNING";

    public string CapTitle { get; } = "Threads running at once";

    public string CapDetail { get; } = "Threads over the limit wait in Queued, oldest first.";

    public string NotifyLabel { get; } = "WHEN A THREAD NEEDS YOU";

    public string NotifyTitle { get; } = "Send a notification";

    public string NotifyDetail { get; } = "Only when Saffron's window isn't focused. It never includes what the agent said.";

    /// <summary>The settings as drawn; null until the engine has answered, when nothing can be pressed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CapText), nameof(CanDecrease), nameof(CanIncrease), nameof(CanToggle), nameof(Notifies), nameof(NotifyState))]
    [NotifyCanExecuteChangedFor(nameof(DecreaseCommand), nameof(IncreaseCommand), nameof(ToggleNotificationsCommand))]
    private partial RunSettings? Shown { get; set; }

    public string CapText => Shown?.RunningCap.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public bool CanDecrease => Shown is { RunningCap: > RunSettings.LeastCap };

    public bool CanIncrease => Shown is { RunningCap: < RunSettings.MostCap };

    public bool CanToggle => Shown is not null;

    public bool Notifies => Shown is { Notifications: true };

    /// <summary>What assistive technology hears after the switch's name.</summary>
    public string NotifyState => Notifies ? "On" : "Off";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    /// <summary>General was opened: the settings as they stand.</summary>
    public Task RefreshAsync() => AskAsync(() => settings.ReadAsync(CancellationToken.None), CouldNotRead);

    // Presses may come faster than the engine answers: each is counted from what is drawn.
    [RelayCommand(CanExecute = nameof(CanDecrease), AllowConcurrentExecutions = true)]
    private Task DecreaseAsync() => SetCapAsync(-1);

    [RelayCommand(CanExecute = nameof(CanIncrease), AllowConcurrentExecutions = true)]
    private Task IncreaseAsync() => SetCapAsync(1);

    [RelayCommand(CanExecute = nameof(CanToggle), AllowConcurrentExecutions = true)]
    private Task ToggleNotificationsAsync()
    {
        if (Shown is not { } shown)
        {
            return Task.CompletedTask;
        }

        bool enabled = !shown.Notifications;
        Shown = shown with { Notifications = enabled };
        return AskAsync(() => settings.SetNotificationsAsync(enabled, CancellationToken.None), CouldNotSave);
    }

    private Task SetCapAsync(int step)
    {
        if (Shown is not { } shown)
        {
            return Task.CompletedTask;
        }

        int cap = shown.RunningCap + step;
        Shown = shown with { RunningCap = cap };
        return AskAsync(() => settings.SetRunningCapAsync(cap, CancellationToken.None), CouldNotSave);
    }

    /// <summary>Asks the engine after everything asked before it. A failure draws its last answer again and says so.</summary>
    private Task AskAsync(Func<Task<RunSettings>> ask, string failed)
    {
        int request = ++_latest;
        Task before = _last;
        return _last = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            RunSettings? answer = null;
            try
            {
                answer = await ask().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Any failure of the store becomes the sentence on the page; nothing of it is shown.
            catch (Exception)
#pragma warning restore CA1031
            {
            }

            ui.Post(() =>
            {
                _answered = answer ?? _answered;
                if (request == _latest)
                {
                    Shown = _answered;
                    Problem = answer is null ? failed : string.Empty;
                }
            });
        });
    }
}
