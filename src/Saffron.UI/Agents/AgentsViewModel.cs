using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Agents;

/// <summary>A row of the destination's side panel: an agent with its model, or a skill (feature 0010, section 2).</summary>
public sealed partial class DefinitionRowViewModel(DefinitionRow row, IRelayCommand<DefinitionRowViewModel> select) : ObservableObject
{
    public DefinitionRow Row { get; } = row;

    public DefinitionRef Ref => Row.Ref;

    public string Name => Row.Ref.Name;

    /// <summary>The agent's model in Geist Mono at the right; empty for a skill, the default model, or a file with a problem.</summary>
    public string Model => Row.Model ?? string.Empty;

    public bool HasModel => Row.Model is not null;

    public IRelayCommand<DefinitionRowViewModel> SelectCommand { get; } = select;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Its file is open with changes not saved: the row carries the accent dot (DQ-88).</summary>
    [ObservableProperty]
    public partial bool HasChanges { get; set; }
}

/// <summary>What the line under the editor says (AgentsSheet, DQ-88).</summary>
public enum SaveLine
{
    /// <summary>"Saved", and Save not available.</summary>
    Saved,

    /// <summary>The accent dot and "Unsaved changes", with Discard and a filled Save.</summary>
    Unsaved,

    /// <summary>The danger cross and why the text was not saved, or does not load; the line it names is marked.</summary>
    Refused,

    /// <summary>The warn triangle, "The file changed on disk since you opened it.", and Reload; nothing overwrites it.</summary>
    ChangedOnDisk,
}

/// <summary>
/// The Agents and skills destination (feature 0010): the side panel's list for the place the Workspace is on, and one
/// definition file open in the Markdown view. Save is Saffron's parser first, never over a change made on disk since the
/// file was opened; leaving a file with changes asks first. The Form view is slice 8 (its button is drawn, not available).
/// </summary>
public sealed partial class AgentsViewModel : ObservableObject, IDisposable
{
    /// <summary>Drawn in capitals, as the frame's text-transform does.</summary>
    public const string PanelTitle = "AGENTS AND SKILLS";

    /// <summary>Drawn in capitals, as the frame's text-transform does.</summary>
    public const string AgentsLabel = "AGENTS";

    /// <summary>Drawn in capitals, as the frame's text-transform does.</summary>
    public const string SkillsLabel = "SKILLS";

    public const string NewItem = "New agent or skill";

    /// <summary>The side panel's import, in place of "Import a skill": a folder can hold both (DQ-87).</summary>
    public const string ImportItem = ImportSentences.PanelChoice;

    public const string FormButton = "Form";

    public const string MarkdownButton = "Markdown";

    public const string FormTooltip = "The Form view comes in a later version.";

    public const string SaveButton = "Save";

    public const string TryButton = "Try in a thread";

    public const string ReloadButton = "Reload";

    public const string SavedLine = "Saved";

    public const string UnsavedLine = "Unsaved changes";

    public const string ChangedOnDisk = "The file changed on disk since you opened it.";

    /// <summary>Try in a thread's tooltip while there are changes (DQ-88).</summary>
    public const string TryWhileUnsaved = "Save or discard your changes first.";

    /// <summary>Drawn in capitals, as the frame's text-transform does.</summary>
    public const string UsedInLabel = "USED IN WORKFLOWS";

    public const string NotInAWorkflow = "Not in a workflow yet.";

    /// <summary>Drawn in capitals, as the frame's text-transform does.</summary>
    public const string OnDiskLabel = "ON DISK";

    public const string ImportCopyButton = "Import a copy";

    public const string NothingOpen = "Choose an agent or a skill.";

    public const string DiscardTitle = "Discard changes?";

    public const string DiscardButton = "Discard";

    public const string CancelButton = "Cancel";

    /// <summary>
    /// How long typing pauses before the changed lines are worked out (infosec L-2 of the 2026-12-07 answers): off the UI
    /// thread, once, for the text as it then is.
    /// </summary>
    public static readonly TimeSpan ChangedLinesDebounce = TimeSpan.FromMilliseconds(150);

    /// <summary>Save: Ctrl+S, or ⌘S on macOS (DQ-88).</summary>
    public static readonly KeyChord SaveChord = new(KeyModifiers.Primary, "S");

    private readonly ThreadServices _services;
    private readonly Func<ThreadSource> _place;
    private readonly Func<ThreadSource, string, Task> _tryInThread;
    private readonly Func<ThreadSource, Task<bool>> _import;
    private readonly RelayCommand<DefinitionRowViewModel> _select;
    private IDisposable? _saveKey;
    private string _savedText = string.Empty;
    private string _version = string.Empty;
    private int _loads;
    private ITimer? _changedLinesTimer;
    private int _changedLinesAsked;

    /// <param name="place">Where the Workspace is: the project of its open thread or form, or the Scratchpad.</param>
    /// <param name="tryInThread">Opens the Workspace on a new thread of the place with the agent named chosen.</param>
    /// <param name="import">3c's import flow into the place; true when something was imported.</param>
    public AgentsViewModel(ThreadServices services, Func<ThreadSource> place, Func<ThreadSource, string, Task> tryInThread, Func<ThreadSource, Task<bool>> import)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _place = place;
        _tryInThread = tryInThread;
        _import = import;
        _select = new RelayCommand<DefinitionRowViewModel>(row => _ = SelectAsync(row!));
        SaveKeyCap = services.Keyboard.Describe(SaveChord);
    }

    public ObservableCollection<DefinitionRowViewModel> Agents { get; } = [];

    public ObservableCollection<DefinitionRowViewModel> Skills { get; } = [];

    /// <summary>The key cap shown in Save's tooltip.</summary>
    public string SaveKeyCap { get; }

    /// <summary>Where the list was read from; the destination reads again when the Workspace moves.</summary>
    [ObservableProperty]
    public partial ThreadSource Place { get; private set; } = new ScratchpadSource();

    /// <summary>The panel's footer: the frame's line for a project; the home folder's for the Scratchpad.</summary>
    public string Footer => Place is ProjectSource
        ? $"Saved under {AppIdentity.ProjectFolderName}/ in the project, so they can be checked in."
        : $"Saved under ~/{AppIdentity.GlobalFolderName}/, offered in every project.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocument), nameof(ShowsNothingOpen), nameof(IsAgent), nameof(EditorLabel), nameof(OnDiskText), nameof(CanTry))]
    public partial DefinitionDocument? Document { get; private set; }

    public bool HasDocument => Document is not null;

    public bool ShowsNothingOpen => Document is null;

    public bool IsAgent => Document?.Ref.Kind == DefinitionKind.Agent;

    public string Name => Document?.Ref.Name ?? string.Empty;

    public string ShownPath => Document?.ShownPath ?? string.Empty;

    public string EditorLabel => IsAgent ? "Agent file" : "SKILL.md";

    public string OnDiskText => Document?.Ref.Origin == AgentOrigin.EveryProject
        ? $"A file in your home {AppIdentity.GlobalFolderName} folder, offered in every project."
        : $"A file in the project's {AppIdentity.ProjectFolderName} folder, so it can be checked in. Saffron's own format: it still doesn't read other tools' agent files.";

    /// <summary>The Markdown view's text: the whole file, front matter and instructions.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty), nameof(CanTry), nameof(TryTooltip), nameof(Line), nameof(ShowsDiscard))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(DiscardCommand))]
    public partial string Text { get; set; } = string.Empty;

    public bool IsDirty => HasDocument && Text != _savedText;

    /// <summary>The 1-based lines that differ from the file as saved: the gutter's accent bars (DQ-88).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<int> ChangedLines { get; private set; } = [];

    /// <summary>The line a refusal names, tinted in the editor (DQ-88); null when there is none.</summary>
    [ObservableProperty]
    public partial int? RefusedLine { get; private set; }

    /// <summary>The line under the editor: why the text does not load, or why it was not saved; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus), nameof(CanTry), nameof(TryTooltip), nameof(Line))]
    public partial string Status { get; private set; } = string.Empty;

    public bool HasStatus => Status.Length > 0;

    /// <summary>The file changed on disk since it was opened: the line offers Reload, and only Reload.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(ShowsDiscard), nameof(ShowsSave))]
    public partial bool ShowsReload { get; private set; }

    /// <summary>What the line under the editor says.</summary>
    public SaveLine Line => ShowsReload ? SaveLine.ChangedOnDisk : HasStatus ? SaveLine.Refused : IsDirty ? SaveLine.Unsaved : SaveLine.Saved;

    public bool ShowsSaved => Line == SaveLine.Saved;

    public bool ShowsUnsaved => Line == SaveLine.Unsaved;

    public bool ShowsRefused => Line == SaveLine.Refused;

    public bool ShowsChangedOnDisk => Line == SaveLine.ChangedOnDisk;

    /// <summary>Save's look: filled while there are changes, the raised button (disabled) when clean (DQ-88).</summary>
    public string SaveClass => IsDirty ? ControlClasses.TextFilled : ControlClasses.TextRaised;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Line))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsSaved)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsUnsaved)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsRefused)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsChangedOnDisk)));
        }
        else if (e.PropertyName == nameof(IsDirty))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(SaveClass)));
        }
    }

    /// <summary>Discard, bare, beside Save while there are changes.</summary>
    public bool ShowsDiscard => IsDirty && !ShowsReload;

    /// <summary>Save, filled while there are changes, disabled when clean; not shown beside Reload.</summary>
    public bool ShowsSave => !ShowsReload;

    /// <summary>Try in a thread: an agent, saved, whose file loads.</summary>
    public bool CanTry => IsAgent && !IsDirty && Status.Length == 0;

    /// <summary>Why Try in a thread is not available while there are changes; empty otherwise.</summary>
    public string TryTooltip => IsAgent && IsDirty ? TryWhileUnsaved : string.Empty;

    partial void OnTextChanged(string value)
    {
        MarkChangedLinesLater();
        MarkChanges();
    }

    /// <summary>
    /// The gutter's changed lines for the text as it is once typing pauses (infosec L-2): worked out on the timer's thread,
    /// and only the result posted, if no later edit asked again. No document, or the text as saved, clears them at once.
    /// Call on the UI thread.
    /// </summary>
    private void MarkChangedLinesLater()
    {
        if (!HasDocument || string.Equals(Text, _savedText, StringComparison.Ordinal))
        {
            ClearChangedLines();
            return;
        }

        int asked = Interlocked.Increment(ref _changedLinesAsked);
        string saved = _savedText;
        string text = Text;
        _changedLinesTimer?.Dispose();
        _changedLinesTimer = _services.Time.CreateTimer(
            _ =>
            {
                IReadOnlyList<int> changed = global::Saffron.UI.Agents.ChangedLines.Of(saved, text);
                _services.Ui.Post(() =>
                {
                    if (Volatile.Read(ref _changedLinesAsked) == asked)
                    {
                        ChangedLines = changed;
                    }
                });
            },
            null,
            ChangedLinesDebounce,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>No changed line, and none still on its way. Call on the UI thread.</summary>
    private void ClearChangedLines()
    {
        Interlocked.Increment(ref _changedLinesAsked);
        _changedLinesTimer?.Dispose();
        _changedLinesTimer = null;
        ChangedLines = [];
    }

    private void MarkChanges()
    {
        foreach (DefinitionRowViewModel row in All())
        {
            row.HasChanges = IsDirty && Equals(row.Ref, Document?.Ref);
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsSaving { get; private set; }

    /// <summary>The destination is shown: read the place's list again and take Ctrl+S. Call on the UI thread.</summary>
    public Task ShowAsync()
    {
        _saveKey ??= _services.Keyboard.Register(SaveChord, () =>
        {
            if (!SaveCommand.CanExecute(null))
            {
                return false;
            }

            SaveCommand.Execute(null);
            return true;
        });
        return RefreshAsync(Opened);
    }

    /// <summary>
    /// The definition the next showing opens, when the place lists it (a fixture's, or a later deep link); a fixture may
    /// also give the text typed into it once it is open, to draw unsaved changes.
    /// </summary>
    public void OpenWhenShown(DefinitionRef wanted, string? typed = null)
    {
        _wanted = wanted;
        _typed = typed is null ? null : (wanted, typed);
    }

    private DefinitionRef? _wanted;

    private (DefinitionRef Ref, string Text)? _typed;

    /// <summary>True while the destination is shown.</summary>
    public bool IsShown => _saveKey is not null;

    /// <summary>The destination is left. Call on the UI thread.</summary>
    public void Hide()
    {
        _saveKey?.Dispose();
        _saveKey = null;
    }

    /// <summary>
    /// Runs <paramref name="leave"/> now when nothing is unsaved; otherwise asks first and runs it on Discard (AC-5).
    /// Call on the UI thread.
    /// </summary>
    public void LeaveThen(Action leave)
    {
        ArgumentNullException.ThrowIfNull(leave);
        if (!IsDirty)
        {
            leave();
            return;
        }

        _ = AskThenAsync(leave);
    }

    public void Dispose()
    {
        Hide();
        _changedLinesTimer?.Dispose();
        _changedLinesTimer = null;
    }

    /// <summary>Reads the place's list again; opens <paramref name="keep"/> when it is still listed, else the first agent.</summary>
    public async Task RefreshAsync(DefinitionRef? keep = null)
    {
        ThreadSource place = _place();
        DefinitionCatalog catalog = await Task.Run(() => _services.Threads.ListDefinitionsAsync(place, CancellationToken.None)).ConfigureAwait(false);
        TaskCompletionSource shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            if (!Equals(_place(), place))
            {
                // The Workspace moved while the list was read: the refresh that follows the move shows the new place.
                shown.SetResult();
                return;
            }

            bool moved = !Equals(Place, place);
            if (moved && IsDirty)
            {
                // A file with unsaved changes keeps the destination on its own place: its list, Save and Try all stay
                // there; the move is shown once it is saved (infosec 3d, M-1).
                shown.SetResult();
                return;
            }

            Place = place;
            OnPropertyChanged(nameof(Footer));
            Fill(Agents, catalog.Agents);
            Fill(Skills, catalog.Skills);
            if (!moved && !IsDirty && Document is { } shownDocument && All().FirstOrDefault(row => Equals(row.Ref, shownDocument.Ref)) is { } shownRow)
            {
                // The row's problem as listed now (a rename onto a name the project has, say), so Try stays off (infosec 3d, L-2).
                _rowProblem = shownRow.Row.Problem;
                Status = shownDocument.Problem ?? _rowProblem ?? string.Empty;
            }

            // A wanted definition is kept until a list that has it is shown (a refresh may be dropped for a newer one).
            DefinitionRowViewModel? wanted = _wanted is null ? null : All().FirstOrDefault(row => Equals(row.Ref, _wanted));
            if (wanted is not null)
            {
                _wanted = null;
            }

            DefinitionRowViewModel? open = wanted ?? All().FirstOrDefault(row => Equals(row.Ref, keep))
                ?? (moved || Document is null ? Agents.FirstOrDefault() : null);
            if (open is not null && (moved || !Equals(open.Ref, Opened)) && !IsDirty)
            {
                _ = OpenAsync(open);
            }
            else if (open is null && moved && !IsDirty)
            {
                Close();
            }

            Mark();
            shown.SetResult();
        });
        await shown.Task.ConfigureAwait(false);
    }

    private IEnumerable<DefinitionRowViewModel> All() => Agents.Concat(Skills);

    private void Fill(ObservableCollection<DefinitionRowViewModel> rows, IReadOnlyList<DefinitionRow> listed)
    {
        rows.Clear();
        foreach (DefinitionRow row in listed)
        {
            rows.Add(new DefinitionRowViewModel(row, _select));
        }
    }

    private void Mark()
    {
        foreach (DefinitionRowViewModel row in All())
        {
            row.IsSelected = Equals(row.Ref, Document?.Ref);
        }

        MarkChanges();
    }

    private Task SelectAsync(DefinitionRowViewModel row)
    {
        if (Equals(row.Ref, Document?.Ref))
        {
            return Task.CompletedTask;
        }

        LeaveThen(() => _ = OpenAsync(row));
        return Task.CompletedTask;
    }

    private Task OpenAsync(DefinitionRowViewModel row) => OpenAsync(row.Ref, row.Row.Problem, Place);

    /// <summary>The definition open, or being opened: what a refresh keeps.</summary>
    public DefinitionRef? Opened => _opening ?? Document?.Ref;

    private DefinitionRef? _opening;

    /// <summary>The place the open document was read from: Save, Reload and Try act there, whatever the list shows (infosec 3d, M-1).</summary>
    private ThreadSource? _documentPlace;

    /// <summary>The open row's own problem (hidden by the project's, say), which a save does not clear (infosec 3d, L-2).</summary>
    private string? _rowProblem;

    private async Task OpenAsync(DefinitionRef definition, string? rowProblem, ThreadSource place)
    {
        int load = Interlocked.Increment(ref _loads);
        _opening = definition;
        DefinitionDocument? document = await Task.Run(() => _services.Threads.ReadDefinitionAsync(place, definition, CancellationToken.None)).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            if (load != Volatile.Read(ref _loads))
            {
                return;
            }

            _opening = null;

            if (document is null)
            {
                Close();
                Status = "The file is gone, or cannot be read.";
                return;
            }

            _documentPlace = place;
            Load(document, rowProblem);
            if (_typed is { } typed && Equals(typed.Ref, document.Ref))
            {
                _typed = null;
                EditorTextReplacement.Replace(Text, typed.Text, value => Text = value);
            }
        });
    }

    /// <summary>Why the file as opened does not load, which Discard shows again.</summary>
    private string? _documentProblem;

    /// <summary>The line <see cref="_documentProblem"/> names, which the editor marks while it is shown.</summary>
    private int? _documentProblemLine;

    private void Load(DefinitionDocument document, string? rowProblem)
    {
        _documentProblem = document.Problem;
        _documentProblemLine = document.Problem is null ? null : document.ProblemLine;
        _savedText = document.Text;
        _version = document.Version;
        _rowProblem = rowProblem;
        Document = document;
        EditorTextReplacement.Replace(Text, document.Text, value => Text = value);
        Status = document.Problem ?? rowProblem ?? string.Empty;
        ShowsReload = false;
        RefusedLine = _documentProblemLine;
        ClearChangedLines();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ShownPath));
        NotifyDirty();
        Mark();
    }

    private void NotifyDirty()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanTry));
        OnPropertyChanged(nameof(TryTooltip));
        OnPropertyChanged(nameof(Line));
        OnPropertyChanged(nameof(ShowsDiscard));
        SaveCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }

    private void Close()
    {
        // A read still on its way for the file closed is dropped (infosec 3d, M-1).
        Interlocked.Increment(ref _loads);
        _opening = null;
        _documentPlace = null;
        _rowProblem = null;
        _savedText = string.Empty;
        _version = string.Empty;
        Document = null;
        Text = string.Empty;
        Status = string.Empty;
        ShowsReload = false;
        RefusedLine = null;
        ClearChangedLines();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ShownPath));
        Mark();
    }

    private bool CanSave() => IsDirty && !IsSaving;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (Document is not { } document || _documentPlace is not { } place)
        {
            return;
        }

        IsSaving = true;
        string text = Text;
        string version = _version;
        DefinitionSaveResult result = await Task.Run(() => _services.Threads.SaveDefinitionAsync(place, document.Ref, text, version, CancellationToken.None)).ConfigureAwait(false);
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            IsSaving = false;
            if (result is DefinitionSaved saved)
            {
                _savedText = text;
                _version = saved.Version;

                // Saved text loads (the engine refuses text that does not), so the problem it was opened with is gone.
                _documentProblem = null;
                _documentProblemLine = null;
                Status = _rowProblem ?? string.Empty;
                ShowsReload = false;
                RefusedLine = null;
                MarkChangedLinesLater();
                bool renamed = !Equals(saved.Ref, document.Ref);
                if (renamed)
                {
                    Document = document with { Ref = saved.Ref, ShownPath = ShownPathOf(document.ShownPath, document.Ref.Name, saved.Ref.Name) };
                    OnPropertyChanged(nameof(Name));
                    OnPropertyChanged(nameof(ShownPath));
                }

                if (renamed || !Equals(_place(), Place))
                {
                    // A rename lists the new name with its own problem; a move held while the text was unsaved now shows.
                    _rowProblem = null;
                    _ = RefreshAsync(keep: saved.Ref);
                }

                NotifyDirty();
                MarkChanges();
            }
            else if (result is DefinitionNotSaved refused)
            {
                Status = Sentence(refused);
                ShowsReload = refused.Reason == DefinitionSaveRefusal.ChangedOnDisk;
                RefusedLine = refused.Reason == DefinitionSaveRefusal.Problem ? refused.Line : null;
            }

            done.SetResult();
        });
        await done.Task.ConfigureAwait(false);
    }

    private bool CanDiscard() => IsDirty;

    /// <summary>Puts the text as saved back, without asking: the user chose it beside Save (DQ-88).</summary>
    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void Discard()
    {
        if (!IsDirty)
        {
            return;
        }

        EditorTextReplacement.Replace(Text, _savedText, value => Text = value);
        Status = _documentProblem ?? _rowProblem ?? string.Empty;
        RefusedLine = _documentProblemLine;
        NotifyDirty();
    }

    [RelayCommand]
    private Task ReloadAsync()
    {
        return Document is { } document && _documentPlace is { } place
            ? OpenAsync(document.Ref, _rowProblem, place)
            : Task.CompletedTask;
    }

    [RelayCommand]
    private void NewAgent() => LeaveThen(() => _ = NewAgentCoreAsync());

    private async Task NewAgentCoreAsync()
    {
        ThreadSource place = Place;
        DefinitionSaveResult result = await Task.Run(() => _services.Threads.NewAgentAsync(place, CancellationToken.None)).ConfigureAwait(false);
        if (result is DefinitionSaved saved)
        {
            _services.Ui.Post(() => Close());
            await RefreshAsync(keep: saved.Ref).ConfigureAwait(false);
            return;
        }

        _services.Ui.Post(() => Status = Sentence((DefinitionNotSaved)result));
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (await _import(Place).ConfigureAwait(false))
        {
            await RefreshAsync(keep: Opened).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private Task TryInThreadAsync()
    {
        if (!CanTry || Document is not { } document || _documentPlace is not { } place)
        {
            return Task.CompletedTask;
        }

        OpensWorkspace?.Invoke(this, EventArgs.Empty);
        return _tryInThread(place, document.Ref.Name);
    }

    /// <summary>Raised when Try in a thread sends the user to the Workspace: the shell switches destination.</summary>
    public event EventHandler? OpensWorkspace;

    private async Task AskThenAsync(Action leave)
    {
        DialogRequest dialog = new(
            DiscardTitle,
            [new DialogRun(Name, DialogRunStyle.Strong), new DialogRun(" has changes that aren't saved.")],
            [],
            [new DialogButton(CancelButton, DialogButtonKind.Ghost), new DialogButton(DiscardButton, DialogButtonKind.Danger)],
            FocusedButton: 0,
            CancelButton: 0);
        if (await _services.Dialogs.ShowFromAnyThreadAsync(_services.Ui, dialog).ConfigureAwait(false) == 1)
        {
            _services.Ui.Post(() =>
            {
                EditorTextReplacement.Replace(Text, _savedText, value => Text = value);
                leave();
            });
        }
    }

    private static string ShownPathOf(string shown, string before, string after) =>
        shown.EndsWith("/" + before + ".md", StringComparison.Ordinal) ? shown[..^(before.Length + 3)] + after + ".md" : shown;

    /// <summary>Why a save or a new agent wrote nothing, as the line under the editor says it.</summary>
    public static string Sentence(DefinitionNotSaved refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            DefinitionSaveRefusal.Problem when refused.Line is int line => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Not saved. Line {line}: {refused.Detail}"),
            DefinitionSaveRefusal.Problem => $"Not saved. {refused.Detail}",
            DefinitionSaveRefusal.ChangedOnDisk => ChangedOnDisk,
            DefinitionSaveRefusal.NameTaken => "Not saved: an agent of that name is already there.",
            DefinitionSaveRefusal.Gone => "Not saved: the file is no longer there.",
            _ => "Not saved: the folder, or the file, is a link or cannot be written.",
        };
    }
}
