using CommunityToolkit.Mvvm.Input;

namespace Saffron.UI.Threads;

/// <summary>
/// A path a step returned, drawn as a link (feature 0018, AC-7; WorkflowCards, DQ-193): in the returned block, on the
/// sign-off card and in Stages' Result. Activating it opens the path read-only in Saffron's file view.
/// </summary>
/// <param name="reason">Why it is opened: whoever shows the link knows (feature 0050, AC-11).</param>
public sealed class PathLink(string path, FileViewReason reason, Action<string, FileViewReason> open)
{
    public string Path { get; } = path;

    /// <summary>A screen reader says the path: the link is named for it.</summary>
    public string AccessibleName => Path;

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(path, reason));
}
