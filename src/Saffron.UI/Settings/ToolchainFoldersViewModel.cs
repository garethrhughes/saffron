using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Sandbox;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>One listed toolchain folder: its short path, the sandbox's refusal if any, and Remove.</summary>
public sealed partial class ToolchainFolderItem(ToolchainFolderRow row, Func<string, Task> remove) : ObservableObject
{
    public string Path { get; } = row.Path;

    public string Shown { get; } = row.Shown;

    public string Refusal { get; } = row.Refusal ?? string.Empty;

    public bool HasRefusal => Refusal.Length > 0;

    [RelayCommand]
    private Task RemoveAsync() => remove(Path);
}

/// <summary>
/// The folders agent commands may read (ADR 0059): a placeholder card under Tools Saffron runs, built from existing
/// controls until the designer answers DQ-182. Each folder by its short path, with the reason the sandbox refuses it when
/// it does, and Remove; a field and Add for another. The engine is asked off the UI thread; its answer is applied on it.
/// </summary>
public sealed partial class ToolchainFoldersViewModel(IToolchainSettings settings, IUiDispatcher ui) : ObservableObject
{
    public string Title { get; } = "FOLDERS COMMANDS CAN READ";

    public string Sentence { get; } =
        "Agent commands and workflow checks can read these folders in your home folder, but never change them. A folder that holds keys or Saffron's own files is refused.";

    public string EmptyText { get; } = "No folders: commands find only the system's own tools.";

    public string DetectedText { get; } = "Found on this computer. Remove any you don't want commands to read.";

    public string FieldHint { get; } = "~/path/to/toolchain";

    public ObservableCollection<ToolchainFolderItem> Folders { get; } = [];

    [ObservableProperty]
    public partial string NewPath { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    [ObservableProperty]
    public partial bool IsDetected { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Settings was opened: the list as it stands.</summary>
    public Task RefreshAsync() => ApplyAsync(() => settings.ReadAsync(CancellationToken.None), added: null);

    /// <summary>Add: the typed path, kept in the field when it is not added, with the reason under it.</summary>
    [RelayCommand]
    private Task AddAsync()
    {
        string path = NewPath.Trim();
        return path.Length == 0 ? Task.CompletedTask : ApplyAsync(() => settings.AddAsync(path, CancellationToken.None), added: path);
    }

    private Task RemoveAsync(string path) => ApplyAsync(() => settings.RemoveAsync(path, CancellationToken.None), added: null);

    private async Task ApplyAsync(Func<Task<ToolchainList>> ask, string? added)
    {
        ToolchainList list = await Task.Run(ask).ConfigureAwait(false);
        ui.Post(() =>
        {
            Folders.Clear();
            foreach (ToolchainFolderRow row in list.Folders)
            {
                Folders.Add(new ToolchainFolderItem(row, RemoveAsync));
            }

            IsDetected = list.Detected && list.Folders.Count > 0;
            IsEmpty = list.Folders.Count == 0;
            Problem = list.Problem ?? string.Empty;
            if (added is not null && list.Problem is null && NewPath.Trim() == added)
            {
                NewPath = string.Empty;
            }
        });
    }
}
