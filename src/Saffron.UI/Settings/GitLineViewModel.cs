using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Providers;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// The Git row inside the provider card (feature 0004, section 9.6, D-34; DQ-53, docs/design/ProvidersCard.dc.html):
/// "Git" and its version in Geist Mono, where it was found, Ready or why not, and, when it is not ready, the
/// sentence and Check again.
/// </summary>
public sealed partial class GitLineViewModel(IProviderSettings settings, IUiDispatcher ui) : ObservableObject
{
    /// <summary>
    /// The oldest git Saffron runs, for the Not found sentence. It is Saffron's own floor (GitRuntime.Floor in
    /// Saffron.Git, which the UI cannot reference), not a vendor's.
    /// </summary>
    public const string MinimumVersion = "2.35.2";

    private const string LookedInPath = "Looked in your PATH";

    public string Name { get; } = "Git";

    // Every property here is derived from the status, so one change refreshes every binding.
    [ObservableProperty]
    public partial GitCard? Status { get; private set; }

    public bool IsReady => Status?.State == GitState.Ready;

    public bool HasVersion => Status?.Version is not null;

    public string VersionText => Status?.Version ?? string.Empty;

    /// <summary>Line 2, in Geist Mono: where git was found, or where Saffron looked (frame ProvidersCard, "Git not found").</summary>
    public string PathText => Status switch
    {
        null => string.Empty,
        { State: GitState.NotFound } => LookedInPath,
        { Path: { Length: > 0 } path } => path,
        _ => string.Empty,
    };

    public bool HasPath => PathText.Length > 0;

    /// <summary>The word at the row's right, in the program row's words.</summary>
    public string StatusText => Status?.State switch
    {
        GitState.Ready => "Ready",
        GitState.NotFound => "Not found",
        GitState.NotSafe => "Not safe to run",
        GitState.Changed => "Changed",
        _ => "Not checked",
    };

    /// <summary>A tick when ready; a cross when Saffron refuses the git it found; a neutral ring when there is none to run (the frame's Git not found).</summary>
    public StatusMarkKind Mark => Status?.State switch
    {
        GitState.Ready => StatusMarkKind.Done,
        GitState.NotSafe or GitState.Changed => StatusMarkKind.Stopped,
        _ => StatusMarkKind.Waiting,
    };

    public bool IsDanger => Mark == StatusMarkKind.Stopped;

    public bool IsNeutral => !IsReady && !IsDanger;

    /// <summary>The frame's sentence under a row that is not ready (DQ-53).</summary>
    public string Sentence => Status?.State switch
    {
        GitState.Ready => string.Empty,
        GitState.NotFound => $"Scratchpad threads don't need git. For worktrees in a project, install git {MinimumVersion} or later, then Check again.",
        GitState.NotSafe => "Another account can change this git, so Saffron won't run it. Projects work in the folder directly until it's fixed.",
        GitState.Changed => "The git file changed after Saffron checked it. Check again to look at it afresh.",
        _ => "Saffron hasn't checked git yet.",
    };

    public bool HasSentence => Sentence.Length > 0;

    /// <summary>The frame draws Check again only under a row that is not ready.</summary>
    public bool ShowsCheckAgain => Status is not null && !IsReady;

    /// <summary>Providers was opened: what was found of git, without searching again (section 3.1). Applied on the UI thread.</summary>
    public Task RefreshAsync() => AskAsync(findAgain: false);

    /// <summary>"Check again": git is found and checked afresh, off the UI thread; the answer is applied on it.</summary>
    [RelayCommand]
    public Task CheckAgainAsync() => AskAsync(findAgain: true);

    partial void OnStatusChanged(GitCard? value) => OnPropertyChanged(string.Empty);

    private async Task AskAsync(bool findAgain)
    {
        GitCard card = await Task.Run(() => settings.CheckGitAsync(findAgain, CancellationToken.None)).ConfigureAwait(false);
        ui.Post(() => Status = card);
    }
}
