using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Sandbox;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Settings;

/// <summary>One listed toolchain folder: its short path, the sandbox's refusal if any, and Remove.</summary>
public sealed partial class ToolchainFolderItem(ToolchainFolderRow row, bool hasRule, Func<string, Task> remove) : ObservableObject
{
    /// <summary>A rule stands over every row but the card's first.</summary>
    public bool HasRule { get; } = hasRule;

    public string RemoveName => $"Remove {Shown}";

    public string Path { get; } = row.Path;

    public string Shown { get; } = row.Shown;

    public string Refusal { get; } = row.Refusal ?? string.Empty;

    public bool HasRefusal => Refusal.Length > 0;

    [RelayCommand]
    private Task RemoveAsync() => remove(Path);
}

/// <summary>
/// The folders agent commands may read (ADR 0059), on Settings, Sandbox (feature 0047, round D; SettingsSandbox). Each folder by its
/// short path, with the reason the sandbox refuses it when it does, and Remove; a field and Add for another. The engine is asked off the UI thread; its answer is applied on it.
/// </summary>
public sealed partial class ToolchainFoldersViewModel(IToolchainSettings settings, IUiDispatcher ui) : ObservableObject
{
    public string Title { get; } = "FOLDERS COMMANDS CAN READ";

    public string Sentence { get; } =
        "Agent commands and workflow checks can read these folders in your home folder, but never change them. Keys and credentials Saffron knows inside a listed folder stay hidden, and a folder that holds keys, Saffron's own files or a project is refused.";

    /// <summary>The request whose answer may be shown: an earlier one answering late is stale.</summary>
    private int _latest;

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
    public Task RefreshAsync() => ApplyAsync(() => settings.ReadAsync(CancellationToken.None), added: null, CouldNotRead);

    /// <summary>Add: the typed path, kept in the field when it is not added, with the reason under it.</summary>
    [RelayCommand]
    private Task AddAsync()
    {
        string path = NewPath.Trim();
        return path.Length == 0 ? Task.CompletedTask : ApplyAsync(() => settings.AddAsync(path, CancellationToken.None), added: path, CouldNotSave);
    }

    private Task RemoveAsync(string path) => ApplyAsync(() => settings.RemoveAsync(path, CancellationToken.None), added: null, CouldNotSave);

    private const string CouldNotRead = "Couldn't read the list.";

    private const string CouldNotSave = "Couldn't save the list.";

    /// <summary>
    /// Asks the engine off the UI thread and shows its answer, unless a later request was made meanwhile. A failure keeps the
    /// list as shown and says so in <see cref="Problem"/>.
    /// </summary>
    private async Task ApplyAsync(Func<Task<ToolchainList>> ask, string? added, string failed)
    {
        int request = Interlocked.Increment(ref _latest);
        ToolchainList list;
        try
        {
            list = await Task.Run(ask).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // The engine's own failure (a store that could not be written or read): nothing of it is shown but the sentence.
            ui.Post(() =>
            {
                if (request == Volatile.Read(ref _latest))
                {
                    Problem = failed;
                }
            });
            return;
        }

        ui.Post(() =>
        {
            if (request != Volatile.Read(ref _latest))
            {
                return;
            }

            IsDetected = list.Detected && list.Folders.Count > 0;
            Folders.Clear();
            foreach (ToolchainFolderRow row in list.Folders)
            {
                Folders.Add(new ToolchainFolderItem(row, hasRule: IsDetected || Folders.Count > 0, RemoveAsync));
            }

            IsEmpty = list.Folders.Count == 0;
            Problem = list.Problem ?? string.Empty;
            if (added is not null && list.Problem is null && NewPath.Trim() == added)
            {
                NewPath = string.Empty;
            }
        });
    }
}
