using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>What Saffron found of git (feature 0004, sections 3.1 and 9.6; DQ-53).</summary>
public enum GitLineState { Ready, NotFound, NotSafe, Changed }

/// <param name="Version">git's version as it reports it; null when it was not found.</param>
public sealed record GitLineStatus(GitLineState State, string? Version);

/// <summary>
/// INTERIM (X2c-C1): where the Providers page's Git line comes from until Saffron.Contracts carries git's state. The
/// heads supply a fake on the fixtures and none on the engine, where the line is not drawn. At integration it is
/// replaced by the Contracts member named in feature 0004, section 9.8.
/// </summary>
public interface IGitLineSource
{
    /// <summary>Finds and checks git again, then answers what was found.</summary>
    Task<GitLineStatus> CheckAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The Git line under the program line on the Providers page (feature 0004, section 9.6, D-34; no frame, DQ-3): "Git",
/// its version in Geist Mono, Ready or why not, and Check again. PLACEHOLDER until the designer draws it.
/// </summary>
public sealed partial class GitLineViewModel(IGitLineSource source, IUiDispatcher ui) : ObservableObject
{
    public string Name { get; } = "Git";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsReady), nameof(HasVersion), nameof(VersionText), nameof(Sentence), nameof(HasSentence))]
    public partial GitLineStatus? Status { get; private set; }

    public bool IsReady => Status?.State == GitLineState.Ready;

    public bool HasVersion => Status?.Version is not null;

    public string VersionText => Status?.Version ?? string.Empty;

    /// <summary>The word at the line's right, in the program line's words.</summary>
    public string StatusText => Status?.State switch
    {
        GitLineState.Ready => "Ready",
        GitLineState.NotFound => "Not found",
        GitLineState.NotSafe => "Not safe to run",
        GitLineState.Changed => "Changed",
        _ => "Not checked",
    };

    /// <summary>PLACEHOLDER (DQ-53): the sentence under a line that is not ready.</summary>
    public string Sentence => Status?.State switch
    {
        GitLineState.Ready => string.Empty,
        GitLineState.NotFound => "Saffron can't find git, so projects run in My checkout only.",
        GitLineState.NotSafe => "Saffron won't run the git it found: it, or a folder it is in, can be changed by someone other than you.",
        GitLineState.Changed => "git has changed since Saffron checked it. Check it again.",
        _ => "Saffron hasn't checked git yet.",
    };

    public bool HasSentence => Sentence.Length > 0;

    /// <summary>Asks again, off the UI thread; the answer is applied on it.</summary>
    [RelayCommand]
    public async Task CheckAgainAsync()
    {
        GitLineStatus status = await Task.Run(() => source.CheckAsync(CancellationToken.None)).ConfigureAwait(false);
        ui.Post(() => Status = status);
    }
}
