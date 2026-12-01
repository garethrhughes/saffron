using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Providers;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>
/// The Git line under the program line on the Providers page (feature 0004, section 9.6, D-34; no frame, DQ-3): "Git",
/// its version in Geist Mono, Ready or why not, and Check again. PLACEHOLDER until the designer draws it.
/// </summary>
public sealed partial class GitLineViewModel(IProviderSettings settings, IUiDispatcher ui) : ObservableObject
{
    public string Name { get; } = "Git";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsReady), nameof(HasVersion), nameof(VersionText), nameof(Sentence), nameof(HasSentence))]
    public partial GitCard? Status { get; private set; }

    public bool IsReady => Status?.State == GitState.Ready;

    public bool HasVersion => Status?.Version is not null;

    public string VersionText => Status?.Version ?? string.Empty;

    /// <summary>The word at the line's right, in the program line's words.</summary>
    public string StatusText => Status?.State switch
    {
        GitState.Ready => "Ready",
        GitState.NotFound => "Not found",
        GitState.NotSafe => "Not safe to run",
        GitState.Changed => "Changed",
        _ => "Not checked",
    };

    /// <summary>PLACEHOLDER (DQ-53): the sentence under a line that is not ready.</summary>
    public string Sentence => Status?.State switch
    {
        GitState.Ready => string.Empty,
        GitState.NotFound => "Saffron can't find git, so projects run in My checkout only.",
        GitState.NotSafe => "Saffron won't run the git it found: it, or a folder it is in, can be changed by someone other than you.",
        GitState.Changed => "git has changed since Saffron checked it. Check it again.",
        _ => "Saffron hasn't checked git yet.",
    };

    public bool HasSentence => Sentence.Length > 0;

    /// <summary>Providers was opened: what was found of git, without searching again (section 3.1). Applied on the UI thread.</summary>
    public Task RefreshAsync() => AskAsync(findAgain: false);

    /// <summary>"Check again": git is found and checked afresh, off the UI thread; the answer is applied on it.</summary>
    [RelayCommand]
    public Task CheckAgainAsync() => AskAsync(findAgain: true);

    private async Task AskAsync(bool findAgain)
    {
        GitCard card = await Task.Run(() => settings.CheckGitAsync(findAgain, CancellationToken.None)).ConfigureAwait(false);
        ui.Post(() => Status = card);
    }
}
