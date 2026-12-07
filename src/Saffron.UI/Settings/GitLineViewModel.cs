using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Providers;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// The Git row, in the Tools Saffron runs card under the providers (feature 0004, section 9.6, D-34; DQ-53; delta
/// 2026-12-07, item 8; docs/design/ProvidersCard.dc.html and, for DQ-105, Details.dc.html). Every state is one row laid
/// out as Ready: "Git" and its version in Geist Mono, where it was found, the status at the right, then the sentence and
/// its buttons. A check that takes longer than 300 ms says Checking with a spinner and nothing to press. An older or
/// unreadable git (R-051, ADR 0045) is the warn triangle with Check again and "Use this git anyway"; once chosen, it is
/// Ready with "Older than 2.35.2, chosen by you." and a ghost "Stop using it" that withdraws the say-so.
/// </summary>
public sealed partial class GitLineViewModel(IProviderSettings settings, IUiDispatcher ui, TimeProvider time) : ObservableObject
{
    /// <summary>A check that answers sooner than this never says Checking (DQ-105, as the Changes panel's Reading waits).</summary>
    public const int CheckingDelayMilliseconds = 300;

    /// <summary>
    /// The oldest git Saffron runs, for the older-git words. It is Saffron's own floor (GitRuntime.Floor in Saffron.Git,
    /// which the UI cannot reference), not a vendor's.
    /// </summary>
    public const string MinimumVersion = "2.35.2";

    private const string NotOnPath = "Not on your PATH";

    /// <summary>ProvidersCard, "Git older than 2.35.2": one sentence for an older git and one whose version can't be read.</summary>
    private const string OlderGit =
        "Older git can be made to run another account's commands from a repository it owns. Some systems patch this (Ubuntu 22.04's 2.34.1 is patched). Use it only if yours is.";

    private ITimer? _checking;
    private bool _pressing;

    public string Name { get; } = "Git";

    // Every property here is derived from the status and whether a check is slow, so one change refreshes every binding.
    [ObservableProperty]
    public partial GitCard? Status { get; private set; }

    /// <summary>A check has taken longer than <see cref="CheckingDelayMilliseconds"/>: the spinner and "Checking", nothing else.</summary>
    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    public bool IsReady => !IsChecking && Status?.State == GitState.Ready;

    /// <summary>A script and a git with no version show none (DQ-105); nor does a check under way.</summary>
    public bool HasVersion => !IsChecking
        && Status is { Version: not null, State: not (GitState.Script or GitState.NoVersion) };

    public string VersionText => HasVersion ? Status!.Version! : string.Empty;

    /// <summary>Line 2, in Geist Mono: where git was found, or that it isn't on PATH (frame Details, "Not found").</summary>
    public string PathText => Status switch
    {
        null => string.Empty,
        { State: GitState.NotFound } => NotOnPath,
        { Path: { Length: > 0 } path } => path,
        _ => string.Empty,
    };

    public bool HasPath => PathText.Length > 0;

    /// <summary>The word at the row's right, in the program row's words.</summary>
    public string StatusText => IsChecking ? "Checking" : Status?.State switch
    {
        GitState.Ready => "Ready",
        GitState.NotFound => "Not found",
        GitState.NotSafe or GitState.Script or GitState.NoVersion => "Not safe to run",
        GitState.Changed => "Changed",
        GitState.Unconfirmed => Status.Version is null ? "Version not known" : $"Older than {MinimumVersion}",
        _ => "Not checked",
    };

    /// <summary>
    /// A tick when ready; a cross when git was not found or Saffron refuses the one it found (DQ-105); the warn triangle
    /// for one that runs only if the user says so; while checking, no mark (the spinner takes its place).
    /// </summary>
    public StatusMarkKind Mark => IsChecking ? StatusMarkKind.None : Status?.State switch
    {
        GitState.Ready => StatusMarkKind.Done,
        GitState.Unconfirmed => StatusMarkKind.Caution,
        GitState.NotFound or GitState.NotSafe or GitState.Changed or GitState.Script or GitState.NoVersion => StatusMarkKind.Stopped,
        _ => StatusMarkKind.Waiting,
    };

    public bool HasMark => Mark != StatusMarkKind.None;

    public bool IsDanger => Mark == StatusMarkKind.Stopped;

    /// <summary>The status is drawn in warn (ProvidersCard, "Git older than 2.35.2").</summary>
    public bool IsWarn => Mark == StatusMarkKind.Caution;

    /// <summary>The sentence under the row (DQ-53, DQ-105). A check under way has none.</summary>
    public string Sentence => IsChecking ? string.Empty : Status switch
    {
        { State: GitState.Ready, ChosenAnyway: true, Version: null } => "Version not known, chosen by you.",
        { State: GitState.Ready, ChosenAnyway: true } => $"Older than {MinimumVersion}, chosen by you.",
        { State: GitState.Ready } => string.Empty,
        { State: GitState.NotFound } => "Saffron can't find git, so projects work in the folder directly and changes aren't recorded. Install git, then Check again.",
        { State: GitState.NotSafe } => "Another account can change this git, so Saffron won't run it. Projects work in the folder directly until it's fixed.",
        { State: GitState.Changed } => "The git file changed after Saffron checked it. Check again to look at it afresh.",
        { State: GitState.Script } => "This git is a script, not a program, so Saffron won't run it.",
        { State: GitState.NoVersion } => "This git didn't answer with its version, so Saffron won't run it.",
        { State: GitState.Unconfirmed } => OlderGit,
        _ => "Saffron hasn't checked git yet.",
    };

    public bool HasSentence => Sentence.Length > 0;

    /// <summary>Check again: under a row that is not ready, and not while a check is under way.</summary>
    public bool ShowsCheckAgain => !IsChecking && Status is not null && Status.State != GitState.Ready;

    /// <summary>"Use this git anyway" (R-051): only for a git that is older than the floor or whose version cannot be read.</summary>
    public bool ShowsUseAnyway => !IsChecking && Status?.State == GitState.Unconfirmed;

    /// <summary>"Stop using it" (DQ-105): only for a git that runs because the user chose it.</summary>
    public bool ShowsStopUsing => IsReady && Status!.ChosenAnyway;

    public bool HasButtons => ShowsCheckAgain || ShowsStopUsing;

    /// <summary>Providers was opened: what was found of git, without searching again (section 3.1). Applied on the UI thread.</summary>
    public Task RefreshAsync() => AskAsync(() => settings.CheckGitAsync(findAgain: false, CancellationToken.None));

    /// <summary>"Check again": git is found and checked afresh, off the UI thread; the answer is applied on it.</summary>
    [RelayCommand]
    public Task CheckAgainAsync() => PressAsync(() => settings.CheckGitAsync(findAgain: true, CancellationToken.None));

    /// <summary>"Use this git anyway": the say-so is kept for this git, off the UI thread; the engine's answer is applied on it.</summary>
    [RelayCommand]
    public Task UseAnywayAsync() => PressAsync(() => settings.AllowGitAsync(CancellationToken.None));

    /// <summary>"Stop using it" (DQ-105): the say-so is withdrawn, off the UI thread; the row returns to the warning.</summary>
    [RelayCommand]
    public Task StopUsingAsync() => PressAsync(() => settings.WithdrawGitAsync(CancellationToken.None));

    partial void OnStatusChanged(GitCard? value) => OnPropertyChanged(string.Empty);

    partial void OnIsCheckingChanged(bool value) => OnPropertyChanged(string.Empty);

    /// <summary>
    /// A press of Check again, Use this git anyway or Stop using it. A second press while one runs is ignored: a double
    /// click asks the engine once (infosec review of the third round, L-1). Called on the UI thread.
    /// </summary>
    private async Task PressAsync(Func<Task<GitCard>> ask)
    {
        if (_pressing)
        {
            return;
        }

        _pressing = true;
        try
        {
            await AskAsync(ask).ConfigureAwait(false);
        }
        finally
        {
            ui.Post(() => _pressing = false);
        }
    }

    private async Task AskAsync(Func<Task<GitCard>> ask)
    {
        ITimer slow = time.CreateTimer(_ => ui.Post(SayChecking), null, TimeSpan.FromMilliseconds(CheckingDelayMilliseconds), Timeout.InfiniteTimeSpan);
        _checking?.Dispose();
        _checking = slow;
        GitCard card = await Task.Run(ask).ConfigureAwait(false);
        ui.Post(() =>
        {
            slow.Dispose();
            if (ReferenceEquals(_checking, slow))
            {
                _checking = null;
                IsChecking = false;
            }

            Status = card;
        });
    }

    private void SayChecking()
    {
        if (_checking is not null)
        {
            IsChecking = true;
        }
    }
}
