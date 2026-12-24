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

    /// <summary>
    /// The row as a screen reader says it: its name, ", selected" when it is the one open, then "Unsaved changes" while it
    /// has them, which the fill and the dot show only by sight (review 0001, 3d m6; DQ-137, as built).
    /// </summary>
    public string Description => HasChanges
        ? $"{Changes.ChangesSentences.ScopeName(Name, IsSelected)}. {AgentsViewModel.UnsavedLine}"
        : Changes.ChangesSentences.ScopeName(Name, IsSelected);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    public partial bool IsSelected { get; set; }

    /// <summary>Its file is open with changes not saved: the row carries the accent dot (DQ-88).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    public partial bool HasChanges { get; set; }
}

/// <summary>
/// A file of the open skill (feature 0011): its path inside the skill's folder, subfolders included, in Geist Mono, cut in
/// the middle when long (DQ-110). A file that does not open is drawn in <c>text-secondary</c> after an 11 px warn triangle,
/// and its tooltip gives the one reason that applies (DQ-138).
/// </summary>
public sealed partial class SkillFileRowViewModel(SkillFileRow row, IRelayCommand<SkillFileRowViewModel> select) : ObservableObject
{
    private const string CannotOpen = "Saffron can't open this file: ";

    public SkillFileRow Row { get; } = row;

    public string Path => Row.Path;

    /// <summary>Only a text file opens in the editor.</summary>
    public bool CanOpen => Row.Kind == SkillFileKind.Text;

    /// <summary>The warn triangle before the path of a file that does not open (DQ-138).</summary>
    public bool ShowsWarning => !CanOpen;

    /// <summary>Why the file does not open, the one reason that applies (DQ-138); empty for text.</summary>
    public string Why => Row.Kind switch
    {
        SkillFileKind.Binary => CannotOpen + "it isn't text.",
        SkillFileKind.TooLarge => "Larger than 256 KiB: too large to open here.",
        SkillFileKind.Unreadable => Row.Reason switch
        {
            SkillFileUnreadableReason.Link => CannotOpen + "it's a link.",
            SkillFileUnreadableReason.NotRegularFile => CannotOpen + "it isn't a regular file.",
            SkillFileUnreadableReason.FolderUnreadable => CannotOpen + "it's in a folder Saffron can't read.",
            SkillFileUnreadableReason.Name => CannotOpen + "its name has a character Saffron doesn't open.",

            // Not drawn by the designer; the pattern's sentence until they answer (review of feature 0015, Minor 5).
            _ => CannotOpen + "it can't be read.",
        },
        _ => string.Empty,
    };

    /// <summary>The row's tooltip: the whole path of a file that opens, which a long row cuts in the middle (DQ-110); else why it does not.</summary>
    public string Tooltip => CanOpen ? Path : Why;

    /// <summary>The row as a screen reader says it: the path, and why it does not open when it does not.</summary>
    public string Description => CanOpen ? Path : $"{Path}. {Why}";

    public IRelayCommand<SkillFileRowViewModel> SelectCommand { get; } = select;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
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

    /// <summary>A section heading in sentence case, its count beside it (delta 2026-12-07, added after review).</summary>
    public const string AgentsLabel = "Agents";

    /// <summary>A section heading in sentence case, its count beside it (delta 2026-12-07, added after review).</summary>
    public const string SkillsLabel = "Skills";

    /// <summary>Ends the Agents list (delta 2026-12-07, added after review: each section owns its New button).</summary>
    public const string NewAgentItem = "New agent";

    /// <summary>Ends the Skills list.</summary>
    public const string NewSkillItem = "New skill";

    /// <summary>The side panel's import, below both sections after a divider: a folder can hold both (DQ-87).</summary>
    public const string ImportItem = ImportSentences.PanelChoice;

    public const string FormButton = "Form";

    public const string MarkdownButton = "Markdown";

    public const string FormTooltip = "The Form view comes in a later version.";

    /// <summary>The View switch's Markdown button as a screen reader says it: the pressed one (review 0001, 3d m6).</summary>
    public static string MarkdownViewName => Changes.ChangesSentences.ScopeName(MarkdownButton, selected: true);

    /// <summary>The View switch's Form button as a screen reader says it: not pressed (slice 8).</summary>
    public static string FormViewName => Changes.ChangesSentences.ScopeName(FormButton, selected: false);

    /// <summary>The dialog's title when New agent made nothing; its body says why (review 0001, 3d m2; DQ-135, as built).</summary>
    public const string NewAgentNotMadeTitle = "The agent wasn't made";

    /// <summary>The dialog's title when New skill made nothing; its body says why (review 0001, 3d m2; DQ-136, as built).</summary>
    public const string NewSkillNotMadeTitle = "The skill wasn't made";

    /// <summary>The dialog's title when Duplicate made no copy; its body says why (review of the 0001 fixes, item 4; DQ-143, as built).</summary>
    public const string DuplicateNotMadeTitle = "The skill wasn't copied";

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

    /// <summary>A chosen file that does not open, when its row gives no reason of its own.</summary>
    public const string FileCannotBeRead = "The file is gone, or cannot be read.";

    public const string DiscardTitle = "Discard changes?";

    public const string DiscardButton = "Discard";

    public const string CancelButton = "Cancel";

    /// <summary>The skill page's label over its chips (Skills frame).</summary>
    public const string CarriedByLabel = "Agents that carry it";

    public const string NotCarried = "No agent carries it yet.";

    /// <summary>Drawn in capitals, as the frame's text-transform does.</summary>
    public const string FilesLabel = "FILES";

    public const string AddFileItem = "Add a file";

    /// <summary>Add a file's box, in place of the item (DQ-109): its label, and the hint under it.</summary>
    public const string AddFileLabel = "New file";

    public const string AddFileHint = "Enter adds it, Esc cancels.";

    public const string AddFilePlaceholder = "references/notes.md";

    /// <summary>The line under the editor when the file changed on disk and there are unsaved changes here (DQ-128).</summary>
    public const string ChangedOnDiskWithChanges = "The file changed on disk, and you have unsaved changes here.";

    /// <summary>Saves the editor's text over the file as it now is on disk, through the usual save path (DQ-128).</summary>
    public const string KeepMineButton = "Save mine over it";

    /// <summary>Reload while there are unsaved changes: it asks first (DQ-128).</summary>
    public const string ReloadAskingButton = "Reload…";

    public const string ReloadTitle = "Reload and lose your changes?";

    public const string ReloadBody = " changed on disk. Reloading shows that version, and the changes you made here are gone.";

    /// <summary>Drawn in capitals, as the frame's text-transform does.</summary>
    public const string ImportSkillLabel = "IMPORT A SKILL";

    public const string FromFolderTitle = "From a folder";

    public const string FromFolderDetail = "Any folder with a SKILL.md in it";

    /// <summary>
    /// How long typing pauses before the changed lines are worked out (infosec L-2 of the 2026-12-07 answers): off the UI
    /// thread, once, for the text as it then is.
    /// </summary>
    public static readonly TimeSpan ChangedLinesDebounce = TimeSpan.FromMilliseconds(150);

    /// <summary>Save: Ctrl+S, or ⌘S on macOS (DQ-88).</summary>
    public static readonly KeyChord SaveChord = new(KeyModifiers.Primary, "S");

    /// <summary>Esc in Add a file's box cancels it (DQ-109).</summary>
    private static readonly KeyChord EscapeChord = new(KeyModifiers.None, KeyNames.Escape);

    private readonly ThreadServices _services;
    private readonly Func<ThreadSource> _place;
    private readonly Func<ThreadSource, DefinitionRef, Task> _tryInThread;
    private readonly Func<ThreadSource, Task<bool>> _import;
    private readonly RelayCommand<DefinitionRowViewModel> _select;
    private IDisposable? _saveKey;
    private IDisposable? _addFileEscape;
    private bool _addFileFocused;
    private string _savedText = string.Empty;
    private string _version = string.Empty;
    private int _loads;
    private ITimer? _changedLinesTimer;
    private int _changedLinesAsked;

    /// <param name="place">Where the Workspace is: the project of its open thread or form, or the Scratchpad.</param>
    /// <param name="tryInThread">Opens the Workspace on a new thread of the place with the agent named chosen.</param>
    /// <param name="import">3c's import flow into the place; true when something was imported.</param>
    /// <param name="sources">The skills manager's flows: From a file, From a Git address, Import again and Export's chooser (feature 0012).</param>
    public AgentsViewModel(
        ThreadServices services, Func<ThreadSource> place, Func<ThreadSource, DefinitionRef, Task> tryInThread, Func<ThreadSource, Task<bool>> import, ISkillSources? sources = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _place = place;
        _tryInThread = tryInThread;
        _import = import;
        _sources = sources;
        _select = new RelayCommand<DefinitionRowViewModel>(row => _ = SelectAsync(row!));
        _selectFile = new RelayCommand<SkillFileRowViewModel>(row => SelectFile(row!));
        SaveKeyCap = services.Keyboard.Describe(SaveChord);
    }

    public ObservableCollection<DefinitionRowViewModel> Agents { get; } = [];

    public ObservableCollection<DefinitionRowViewModel> Skills { get; } = [];

    /// <summary>
    /// Saffron's own shipped agents, read-only, under their own heading after the import (feature 0016, section 9;
    /// PLACEHOLDER, DQ-186): apart from the place's agents, so the Agents count stays the place's own.
    /// </summary>
    public ObservableCollection<DefinitionRowViewModel> SaffronAgents { get; } = [];

    /// <summary>Saffron's own shipped skills, read-only (feature 0019, AC-8), listed under the Saffron heading after its agents.</summary>
    public ObservableCollection<DefinitionRowViewModel> SaffronSkills { get; } = [];

    /// <summary>Whether Saffron ships an agent here.</summary>
    public bool HasSaffronAgents => SaffronAgents.Count > 0;

    /// <summary>Whether Saffron ships a skill here.</summary>
    public bool HasSaffronSkills => SaffronSkills.Count > 0;

    /// <summary>Whether the Saffron section shows: only when Saffron ships an agent or a skill.</summary>
    public bool HasSaffron => HasSaffronAgents || HasSaffronSkills;

    /// <summary>The count beside the Saffron heading, in Geist Mono: its agents and skills.</summary>
    public string SaffronCount => (SaffronAgents.Count + SaffronSkills.Count).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The Saffron heading as a screen reader says it: "Saffron, 2".</summary>
    public string SaffronHeading => Threads.AgentSentences.Saffron + ", " + SaffronCount;

    /// <summary>Whether the open file is one of Saffron's own: shown and tried, never edited or saved; a file of its name in the project or at home replaces it (feature 0016, section 9).</summary>
    public bool IsReadOnly => Document?.Ref.Origin == AgentOrigin.Saffron;

    /// <summary>The line under a shipped agent's editor. PLACEHOLDER, DQ-186.</summary>
    public const string ShippedOnDisk = "Saffron's own file, shipped with the app and read-only here. An agent of the same name in this project or in your home folder takes its place.";

    /// <summary>The line under a shipped skill's editor, as a shipped agent's (feature 0019, AC-8). PLACEHOLDER, DQ-186.</summary>
    public const string ShippedSkillOnDisk = "Saffron's own skill, shipped with the app and read-only here. Export it to change a copy. A skill of the same name in this project or in your home folder takes its place.";

    /// <summary>A skill of the place's own is open: Duplicate, Add a file, the Add chip and Safety's switch change it; a shipped one is viewed and exported only (feature 0019, AC-8).</summary>
    public bool CanChangeSkill => IsSkill && !IsReadOnly;

    /// <summary>The count beside the Agents heading, in Geist Mono.</summary>
    public string AgentCount => Agents.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The count beside the Skills heading, in Geist Mono.</summary>
    public string SkillCount => Skills.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The Agents heading as a screen reader says it: "Agents, 7".</summary>
    public string AgentsHeading => $"{AgentsLabel}, {AgentCount}";

    /// <summary>The Skills heading as a screen reader says it: "Skills, 2".</summary>
    public string SkillsHeading => $"{SkillsLabel}, {SkillCount}";

    /// <summary>The open skill's files, <c>SKILL.md</c> first, then by path with their subfolders (feature 0011).</summary>
    public ObservableCollection<SkillFileRowViewModel> SkillFiles { get; } = [];

    /// <summary>The agents of the place that carry the open skill.</summary>
    public ObservableCollection<string> CarriedBy { get; } = [];

    public bool ShowsNoCarrier => IsSkill && CarriedBy.Count == 0;

    /// <summary>The import's sentence on a skill's page: where a skill goes, and that the original is left alone (Skills frame).</summary>
    public string ImportSkillNote =>
        $"Importing copies it into {(Place is ProjectSource ? AppIdentity.ProjectFolderName : "~/" + AppIdentity.GlobalFolderName)}/skills/. The original is left alone and later changes to it don't follow.";

    /// <summary>Add a file's box is open in the item's place, focused (DQ-109).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmAddFileCommand))]
    [NotifyPropertyChangedFor(nameof(ShowsAddFileItem))]
    public partial bool IsAddingFile { get; private set; }

    /// <summary>"Add a file" shows while its path box does not.</summary>
    public bool ShowsAddFileItem => !IsAddingFile && !IsReadOnly;

    /// <summary>The path typed for Add a file, inside the skill's folder.</summary>
    [ObservableProperty]
    public partial string NewFilePath { get; set; } = string.Empty;

    /// <summary>Why the file typed was not added, in 11 px <c>danger</c> under the box, whose border turns <c>danger</c> (DQ-140); empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAddFileStatus), nameof(ShowsAddFileHint), nameof(AddFileFieldClass))]
    public partial string AddFileStatus { get; private set; } = string.Empty;

    public bool HasAddFileStatus => AddFileStatus.Length > 0;

    /// <summary>"Enter adds it, Esc cancels." under the box, unless a refusal says why there (DQ-109, DQ-140).</summary>
    public bool ShowsAddFileHint => !HasAddFileStatus;

    /// <summary>The box's look: its border in <c>danger</c> while a refusal stands (DQ-140).</summary>
    public string AddFileFieldClass => HasAddFileStatus ? ControlClasses.SmallFieldRefused : ControlClasses.SmallField;

    private readonly RelayCommand<SkillFileRowViewModel> _selectFile;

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
    [NotifyPropertyChangedFor(nameof(HasDocument), nameof(ShowsNothingOpen), nameof(IsAgent), nameof(IsSkill), nameof(EditorLabel), nameof(OnDiskText), nameof(CanTry), nameof(ShowsNoCarrier), nameof(IsReadOnly), nameof(CanChangeSkill), nameof(ShowsAddFileItem))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(DuplicateCommand), nameof(ToggleScriptsCommand))]
    public partial DefinitionDocument? Document { get; private set; }

    public bool HasDocument => Document is not null;

    /// <summary>"Choose an agent or a skill.": nothing is open, and no row was chosen whose file does not open.</summary>
    public bool ShowsNothingOpen => Document is null && !ShowsUnreadable;

    /// <summary>
    /// Why the chosen row's file does not open (over 256 KiB, not UTF-8, a link, gone): its row's own problem, else the
    /// destination's sentence for a file that cannot be read; shown in place of a document. Empty otherwise (review 0001, 3d M2).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsUnreadable), nameof(ShowsNothingOpen))]
    public partial string Unreadable { get; private set; } = string.Empty;

    public bool ShowsUnreadable => Unreadable.Length > 0;

    public bool IsAgent => Document?.Ref.Kind == DefinitionKind.Agent;

    /// <summary>A skill is open: its page shows its files, the agents that carry it and the import (feature 0011).</summary>
    public bool IsSkill => Document?.Ref.Kind == DefinitionKind.Skill;

    public string Name => Document?.Ref.Name ?? string.Empty;

    /// <summary>The agent's file; for a skill, its folder (<c>.saffron/skills/caveman/</c>), as the Skills frame's header.</summary>
    public string ShownPath => Document is not { } document ? string.Empty
        : !IsSkill ? document.ShownPath
        : _skillShownPath ?? (document.ShownPath.EndsWith(OpenFile, StringComparison.Ordinal) ? document.ShownPath[..^OpenFile.Length] : document.ShownPath);

    private string? _skillShownPath;

    /// <summary>The open skill's file, its path inside the skill's folder; <c>SKILL.md</c> when none is named.</summary>
    private string OpenFile => Document?.File ?? SkillMainFile;

    private const string SkillMainFile = "SKILL.md";

    public string EditorLabel => IsAgent ? "Agent file" : OpenFile;

    public string OnDiskText => Document?.Ref.Origin == AgentOrigin.Saffron ? (IsSkill ? ShippedSkillOnDisk : ShippedOnDisk)
        : Document?.Ref.Origin == AgentOrigin.EveryProject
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

    /// <summary>
    /// The file changed on disk since it was opened: the line offers Reload; with unsaved changes, Save mine over it and
    /// Reload…, which asks first (DQ-128).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(ShowsDiscard), nameof(ShowsSave), nameof(ShowsKeepMine), nameof(ChangedOnDiskSentence), nameof(ReloadLabel), nameof(ShowsPlainReload))]
    public partial bool ShowsReload { get; private set; }

    /// <summary>Save mine over it, beside Reload…, while the file changed on disk and there are unsaved changes (DQ-128).</summary>
    public bool ShowsKeepMine => ShowsReload && IsDirty;

    /// <summary>The line's change on disk with nothing unsaved: AgentsSheet's warn line with Reload beside it.</summary>
    public bool ShowsChangedOnDiskOnly => ShowsChangedOnDisk && !IsDirty;

    /// <summary>Reload beside AgentsSheet's line; with unsaved changes it is in SkillsDetails' strip instead (DQ-128).</summary>
    public bool ShowsPlainReload => ShowsReload && !IsDirty;

    /// <summary>The line's words for a change on disk: with unsaved changes, it says both (DQ-128).</summary>
    public string ChangedOnDiskSentence => IsDirty ? ChangedOnDiskWithChanges : ChangedOnDisk;

    /// <summary>Reload's words: "Reload…" when it asks first, with unsaved changes (DQ-128).</summary>
    public string ReloadLabel => IsDirty ? ReloadAskingButton : ReloadButton;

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
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsChangedOnDiskOnly)));
        }
        else if (e.PropertyName == nameof(IsDirty))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(SaveClass)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsKeepMine)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsChangedOnDiskOnly)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowsPlainReload)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ChangedOnDiskSentence)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ReloadLabel)));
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
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(DiscardCommand))]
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
        if (IsAddingFile)
        {
            ListenForAddFileEscape();
        }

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

        // Nothing of the destination keeps the window's Esc once it is left (review of feature 0015, Major 1), and a Git
        // fetch on its way stops (infosec of feature 0015, I-2).
        _addFileEscape?.Dispose();
        _addFileEscape = null;
        _addFileFocused = false;
        _gitFetch?.Cancel();
    }

    /// <summary>
    /// Runs <paramref name="leave"/> now when nothing is unsaved; otherwise asks first and runs it on Discard (AC-5).
    /// Call on the UI thread.
    /// </summary>
    public void LeaveThen(Action leave)
    {
        ArgumentNullException.ThrowIfNull(leave);
        if (!IsDirty || IsSaving)
        {
            // While a save is on its way there is nothing to discard: the destination is left, the file stays open, and
            // the save lands on it (review 0001, 3d M3).
            leave();
            return;
        }

        Leaving = AskThenAsync(leave);
    }

    /// <summary>
    /// Opens another file (or makes one) in place of the open one: as <see cref="LeaveThen"/>, but nothing while a save
    /// is on its way, so the save's result has its own file to land on and Discard cannot undo what it writes (review 0001,
    /// 3d M3). Call on the UI thread.
    /// </summary>
    private void SwitchThen(Action open)
    {
        if (IsSaving)
        {
            return;
        }

        LeaveThen(open);
    }

    public void Dispose()
    {
        Hide();
        _addFileEscape?.Dispose();
        _addFileEscape = null;
        _changedLinesTimer?.Dispose();
        _changedLinesTimer = null;
        _exportedTimer?.Dispose();
        _exportedTimer = null;
        _gitFetch?.Cancel();
    }

    /// <summary>Reads the place's list again; opens <paramref name="keep"/> when it is still listed, else the first agent.</summary>
    public async Task RefreshAsync(DefinitionRef? keep = null)
    {
        // The Workspace's place is read on the UI thread, whichever thread asks (review 0001, 3d n1).
        ThreadSource place = await OnUiThreadAsync(_place).ConfigureAwait(false);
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
            OnPropertyChanged(nameof(ImportSkillNote));
            Fill(Agents, [.. catalog.Agents.Where(row => row.Ref.Origin != AgentOrigin.Saffron)]);
            Fill(SaffronAgents, [.. catalog.Agents.Where(row => row.Ref.Origin == AgentOrigin.Saffron)]);
            Fill(Skills, [.. catalog.Skills.Where(row => row.Ref.Origin != AgentOrigin.Saffron)]);
            Fill(SaffronSkills, [.. catalog.Skills.Where(row => row.Ref.Origin == AgentOrigin.Saffron)]);
            OnPropertyChanged(nameof(HasSaffronAgents));
            OnPropertyChanged(nameof(HasSaffronSkills));
            OnPropertyChanged(nameof(HasSaffron));
            OnPropertyChanged(nameof(SaffronCount));
            OnPropertyChanged(nameof(SaffronHeading));
            OnPropertyChanged(nameof(AgentCount));
            OnPropertyChanged(nameof(SkillCount));
            OnPropertyChanged(nameof(AgentsHeading));
            OnPropertyChanged(nameof(SkillsHeading));
            if (!moved && !IsDirty && Document is { } shownDocument && All().FirstOrDefault(row => Equals(row.Ref, shownDocument.Ref)) is { } shownRow)
            {
                // The row's problem as listed now (a rename onto a name the project has, say), so Try stays off (infosec 3d, L-2).
                _rowProblem = shownRow.Row.Problem;
                _rowHidden = shownRow.Row.Hidden;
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
            else if (open is not null && !moved && !IsDirty && !IsSaving && _opening is null && Document is { } current
                && Equals(open.Ref, current.Ref) && _documentPlace is { } documentPlace)
            {
                // The open file, with nothing unsaved, is read again: it may have changed on disk (review 0001, 3d m3).
                _ = OpenAsync(current.Ref, _rowProblem, documentPlace, current.File, _rowHidden, again: true);
            }

            Mark();
            shown.SetResult();
        });
        await shown.Task.ConfigureAwait(false);
    }

    private IEnumerable<DefinitionRowViewModel> All() => Agents.Concat(SaffronAgents).Concat(Skills).Concat(SaffronSkills);

    private Task<T> OnUiThreadAsync<T>(Func<T> read)
    {
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            try
            {
                done.SetResult(read());
            }
            catch (Exception failure)
            {
                done.SetException(failure);
            }
        });
        return done.Task;
    }

    /// <summary>The open skill's page: its files and the agents that carry it; nothing for an agent. Call on the UI thread.</summary>
    private void FillSkill(SkillFolder? folder)
    {
        SkillFiles.Clear();
        CarriedBy.Clear();
        _skillShownPath = folder?.ShownPath;
        if (folder is not null)
        {
            foreach (SkillFileRow file in folder.Files)
            {
                SkillFiles.Add(new SkillFileRowViewModel(file, _selectFile));
            }

            foreach (string agent in folder.CarriedBy)
            {
                CarriedBy.Add(agent);
            }
        }

        OnPropertyChanged(nameof(ShownPath));
        OnPropertyChanged(nameof(ShowsNoCarrier));
        FillManager(folder);
        MarkFiles();
    }

    private void MarkFiles()
    {
        foreach (SkillFileRowViewModel row in SkillFiles)
        {
            row.IsSelected = IsSkill && row.Path == OpenFile;
        }
    }

    /// <summary>Opens another file of the open skill; a file that is not text does not open (feature 0011).</summary>
    private void SelectFile(SkillFileRowViewModel row)
    {
        if (!row.CanOpen || !IsSkill || row.Path == OpenFile || Document is not { } document || _documentPlace is not { } place)
        {
            return;
        }

        SwitchThen(() => _ = OpenAsync(document.Ref, _rowProblem, place, row.Path, _rowHidden));
    }

    /// <summary>Add a file: the box takes the item's place, and Esc cancels it while it is open (DQ-109).</summary>
    [RelayCommand]
    private void AddFile()
    {
        if (IsReadOnly)
        {
            return;
        }

        NewFilePath = string.Empty;
        AddFileStatus = string.Empty;
        IsAddingFile = true;
        ListenForAddFileEscape();
    }

    /// <summary>
    /// Esc cancels the box only while the destination is shown, the box is open and it has the focus: Esc anywhere else is
    /// left to its owner (review of feature 0015, Major 1).
    /// </summary>
    private void ListenForAddFileEscape() =>
        _addFileEscape ??= _services.Keyboard.Register(EscapeChord, () =>
        {
            if (!IsShown || !IsAddingFile || !_addFileFocused)
            {
                return false;
            }

            CancelAddFile();
            return true;
        });

    [RelayCommand]
    private void CancelAddFile()
    {
        _addFileEscape?.Dispose();
        _addFileEscape = null;
        _addFileFocused = false;
        IsAddingFile = false;
        NewFilePath = string.Empty;
        AddFileStatus = string.Empty;
    }

    [RelayCommand]
    private void AddFileFocusGained() => _addFileFocused = IsAddingFile;

    /// <summary>Focus left the box: an empty one cancels; one with a path stays, so a click elsewhere loses nothing typed (DQ-109).</summary>
    [RelayCommand]
    private void AddFileFocusLost()
    {
        _addFileFocused = false;
        if (IsAddingFile && string.IsNullOrWhiteSpace(NewFilePath))
        {
            CancelAddFile();
        }
    }

    private bool CanConfirmAddFile() => IsAddingFile;

    /// <summary>Makes the file typed inside the open skill's folder, then opens it (asking first when the open file has changes).</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmAddFile))]
    private async Task ConfirmAddFileAsync()
    {
        string path = NewFilePath.Trim();
        if (Document is not { Ref.Kind: DefinitionKind.Skill } document || _documentPlace is not { } place)
        {
            return;
        }

        if (path.Length == 0)
        {
            AddFileStatus = $"Name the file, with its folders: {AddFilePlaceholder}.";
            return;
        }

        DefinitionSaveResult result = await Task.Run(() => _services.Threads.AddSkillFileAsync(place, document.Ref, path, CancellationToken.None)).ConfigureAwait(false);
        SkillFolder? folder = result is DefinitionSaved ? await Task.Run(() => _services.Threads.ReadSkillAsync(place, document.Ref, CancellationToken.None)).ConfigureAwait(false) : null;
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            if (result is DefinitionNotSaved refused)
            {
                AddFileStatus = AddFileSentence(refused);
            }
            else if (Equals(Document?.Ref, document.Ref))
            {
                CancelAddFile();
                FillSkill(folder);
                SwitchThen(() => _ = OpenAsync(document.Ref, _rowProblem, place, path, _rowHidden));
            }

            done.SetResult();
        });
        await done.Task.ConfigureAwait(false);
    }

    /// <summary>Why a file was not added, as the line under its path says it.</summary>
    public static string AddFileSentence(DefinitionNotSaved refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason switch
        {
            DefinitionSaveRefusal.NameTaken => "A file of that name is already there.",
            DefinitionSaveRefusal.Problem => refused.Detail ?? "That file can't be added.",
            DefinitionSaveRefusal.Gone => "The skill is no longer there.",
            _ => "The skill's folder, or a folder on the way, is a link or can't be written.",
        };
    }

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
            row.IsSelected = Equals(row.Ref, Document?.Ref ?? _unreadableRef);
        }

        MarkChanges();
        MarkFiles();
    }

    private Task SelectAsync(DefinitionRowViewModel row)
    {
        if (Equals(row.Ref, Document?.Ref))
        {
            return Task.CompletedTask;
        }

        SwitchThen(() => _ = OpenAsync(row));
        return Task.CompletedTask;
    }

    private Task OpenAsync(DefinitionRowViewModel row) => OpenAsync(row.Ref, row.Row.Problem, Place, hidden: row.Row.Hidden);

    /// <summary>The definition open, or being opened: what a refresh keeps.</summary>
    public DefinitionRef? Opened => _opening ?? Document?.Ref ?? _unreadableRef;

    private DefinitionRef? _opening;

    /// <summary>The row chosen whose file does not open: it stays selected, and <see cref="Unreadable"/> says why (review 0001, 3d M2).</summary>
    private DefinitionRef? _unreadableRef;

    /// <summary>The place the open document was read from: Save, Reload and Try act there, whatever the list shows (infosec 3d, M-1).</summary>
    private ThreadSource? _documentPlace;

    /// <summary>The open row's own problem as listed: the hiding, or a load problem (infosec 3d, L-2).</summary>
    private string? _rowProblem;

    /// <summary>The open row is hidden by the project's of the same name: a save keeps its problem; it clears a load problem (review 0001, 3d M1).</summary>
    private bool _rowHidden;

    /// <param name="file">For a skill, the file to open inside its folder; null for its SKILL.md (feature 0011).</param>
    /// <param name="again">
    /// The open file read again by a list read again: what is read replaces it only when it changed on disk and nothing
    /// was typed or saved meanwhile (review 0001, 3d m3).
    /// </param>
    private async Task OpenAsync(DefinitionRef definition, string? rowProblem, ThreadSource place, string? file = null, bool hidden = false, bool again = false)
    {
        int load = Interlocked.Increment(ref _loads);
        if (!again)
        {
            _opening = definition;
        }

        bool skill = definition.Kind == DefinitionKind.Skill;
        DefinitionDocument? document = await Task.Run(() => skill && file is not null && file != SkillMainFile
            ? _services.Threads.ReadSkillFileAsync(place, definition, file, CancellationToken.None)
            : _services.Threads.ReadDefinitionAsync(place, definition, CancellationToken.None)).ConfigureAwait(false);
        if (skill && document is not null)
        {
            document = document with { File = document.File ?? SkillMainFile };
        }

        SkillFolder? folder = skill ? await Task.Run(() => _services.Threads.ReadSkillAsync(place, definition, CancellationToken.None)).ConfigureAwait(false) : null;
        _services.Ui.Post(() =>
        {
            if (load != Volatile.Read(ref _loads))
            {
                return;
            }

            if (again && (IsDirty || IsSaving || document?.Version == _version))
            {
                return;
            }

            _opening = null;

            if (document is null)
            {
                // The row stays chosen and says why, without a document (review 0001, 3d M2).
                Close();
                _unreadableRef = definition;
                // A hiding, or the problem of a skill whose other file this is, does not say why this file does not open.
                Unreadable = hidden || file is not null ? FileCannotBeRead : rowProblem ?? FileCannotBeRead;
                Mark();
                return;
            }

            _documentPlace = place;
            _rowHidden = hidden;
            Load(document, rowProblem);
            FillSkill(folder);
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
        _unreadableRef = null;
        Unreadable = string.Empty;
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
        _unreadableRef = null;
        Unreadable = string.Empty;
        _rowProblem = null;
        _rowHidden = false;
        _savedText = string.Empty;
        _version = string.Empty;
        Document = null;
        Text = string.Empty;
        Status = string.Empty;
        ShowsReload = false;
        RefusedLine = null;
        ClearChangedLines();
        CancelAddFile();
        FillSkill(null);
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ShownPath));
        Mark();
    }

    private bool CanSave() => IsDirty && !IsSaving && !IsReadOnly;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (Document is not { } document || _documentPlace is not { } place)
        {
            return;
        }

        IsSaving = true;
        // The file this save is for: its result is applied to it only (review 0001, 3d M3).
        int load = Volatile.Read(ref _loads);
        string text = Text;
        string version = _version;
        // A skill's other files save into their own file inside the skill's folder; SKILL.md is the skill's definition (feature 0011).
        string? file = document.Ref.Kind == DefinitionKind.Skill && document.File is { } named && named != SkillMainFile ? named : null;
        DefinitionSaveResult result = await Task.Run(() => file is not null
            ? _services.Threads.SaveSkillFileAsync(place, document.Ref, file, text, version, CancellationToken.None)
            : _services.Threads.SaveDefinitionAsync(place, document.Ref, text, version, CancellationToken.None)).ConfigureAwait(false);
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            IsSaving = false;
            if (load != Volatile.Read(ref _loads))
            {
                // Another file was opened while the save waited (the text was typed back to the saved one, and a list
                // read again opened another): the save is done on disk and is nothing to the file now open.
                done.SetResult();
                return;
            }

            if (result is DefinitionSaved saved)
            {
                _savedText = text;
                _version = saved.Version;

                // Saved text loads (the engine refuses text that does not), so the problem it was opened with is gone,
                // from the document and from its row; only a hiding stays (review 0001, 3d M1).
                _documentProblem = null;
                _documentProblemLine = null;
                _rowProblem = _rowHidden ? _rowProblem : null;
                Status = _rowProblem ?? string.Empty;
                ShowsReload = false;
                RefusedLine = null;
                MarkChangedLinesLater();
                bool renamed = !Equals(saved.Ref, document.Ref);
                Document = document with
                {
                    Ref = saved.Ref,
                    ShownPath = renamed ? ShownPathOf(document.ShownPath, document.Ref.Name, saved.Ref.Name) : document.ShownPath,
                    Problem = null,
                    ProblemLine = null,
                };
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(ShownPath));

                if (renamed)
                {
                    // A rename lists the new name with its own problem.
                    _rowProblem = null;
                    _rowHidden = false;
                }

                // The list is read again: the row's problem as it now is (a skill the agent names still missing, a rename
                // onto a name the project has), and a move held while the text was unsaved now shows.
                _ = RefreshAsync(keep: saved.Ref);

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

    private bool CanDiscard() => IsDirty && !IsSaving;

    /// <summary>Puts the text as saved back, without asking: the user chose it beside Save (DQ-88).</summary>
    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void Discard()
    {
        if (!IsDirty)
        {
            return;
        }

        PutSavedTextBack();

        // Nothing unsaved holds the destination on its place now: a move of the Workspace held back shows (review 0001, 3d m5).
        if (!Equals(_place(), Place))
        {
            _ = RefreshAsync(Opened);
        }
    }

    /// <summary>
    /// The text as saved, with the line the file was opened with: its problem and the line it names, not a refusal of the
    /// changes discarded (review 0001, 3d m1). A file changed on disk keeps saying so until it is reloaded.
    /// </summary>
    private void PutSavedTextBack()
    {
        EditorTextReplacement.Replace(Text, _savedText, value => Text = value);
        if (!ShowsReload)
        {
            Status = _documentProblem ?? _rowProblem ?? string.Empty;
            RefusedLine = _documentProblemLine;
        }

        NotifyDirty();
    }

    /// <summary>
    /// Where New agent, New skill and the imports (from a folder, a file, a Git address) act: the place the list shows
    /// while a file has unsaved changes there, else where the Workspace is, so a move held back until a Discard is not
    /// acted on in the old place (review 0001, 3d m5; review of the 0001 fixes, item 5).
    /// </summary>
    private ThreadSource ActingPlace => IsDirty ? Place : _place();

    /// <summary>Reload: at once with nothing unsaved; with unsaved changes it asks first, Cancel focused (DQ-128).</summary>
    [RelayCommand]
    private async Task ReloadAsync()
    {
        if (IsSaving || Document is not { } document || _documentPlace is not { } place)
        {
            return;
        }

        if (IsDirty && !await AskReloadAsync(document).ConfigureAwait(false))
        {
            return;
        }

        await OpenAsync(document.Ref, _rowProblem, place, document.File, _rowHidden).ConfigureAwait(false);
    }

    /// <summary>"Reload and lose your changes?": true for Reload, false for Cancel (DQ-128).</summary>
    private async Task<bool> AskReloadAsync(DefinitionDocument document)
    {
        string file = IsSkill ? OpenFile : System.IO.Path.GetFileName(document.ShownPath);
        DialogRequest dialog = new(
            ReloadTitle,
            [new DialogRun(file, DialogRunStyle.Literal), new DialogRun(ReloadBody)],
            [],
            [new DialogButton(CancelButton, DialogButtonKind.Ghost), new DialogButton(ReloadButton, DialogButtonKind.Danger)],
            FocusedButton: 0,
            CancelButton: 0);
        return await _services.Dialogs.ShowFromAnyThreadAsync(_services.Ui, dialog).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Save mine over it (DQ-128): the file is read again for the version now on disk, and the editor's text saved over that
    /// version through the usual save path, with its parser and checks; a change made since that read is refused as ever.
    /// </summary>
    [RelayCommand]
    private async Task KeepMineAsync()
    {
        if (!ShowsKeepMine || IsSaving || Document is not { } document || _documentPlace is not { } place)
        {
            return;
        }

        bool other = document.Ref.Kind == DefinitionKind.Skill && document.File is { } named && named != SkillMainFile;
        DefinitionDocument? onDisk = await Task.Run(() => other
            ? _services.Threads.ReadSkillFileAsync(place, document.Ref, document.File!, CancellationToken.None)
            : _services.Threads.ReadDefinitionAsync(place, document.Ref, CancellationToken.None)).ConfigureAwait(false);
        TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ui.Post(() =>
        {
            bool same = Equals(Document?.Ref, document.Ref) && Document?.File == document.File;
            if (same && onDisk is not null)
            {
                _version = onDisk.Version;
            }

            ready.SetResult(same);
        });
        if (await ready.Task.ConfigureAwait(false))
        {
            await OnUiThreadAsync(() => SaveCommand.ExecuteAsync(null)).Unwrap().ConfigureAwait(false);
        }
    }

    /// <summary>"New agent", at the end of the Agents list: makes one from its template and opens it (feature 0011).</summary>
    [RelayCommand]
    private void NewAgent() => SwitchThen(() => _ = NewCoreAsync(skill: false));

    /// <summary>"New skill", at the end of the Skills list.</summary>
    [RelayCommand]
    private void NewSkill() => SwitchThen(() => _ = NewCoreAsync(skill: true));

    private async Task NewCoreAsync(bool skill)
    {
        ThreadSource place = ActingPlace;
        DefinitionSaveResult result = await Task.Run(() => skill
            ? _services.Threads.NewSkillAsync(place, CancellationToken.None)
            : _services.Threads.NewAgentAsync(place, CancellationToken.None)).ConfigureAwait(false);
        if (result is DefinitionSaved saved)
        {
            _services.Ui.Post(() => Close());
            await RefreshAsync(keep: saved.Ref).ConfigureAwait(false);
            return;
        }

        // Said in a dialog, not on the open file's line, which is about that file (review 0001, 3d m2).
        await ShowNotMadeAsync(skill ? NewSkillNotMadeTitle : NewAgentNotMadeTitle, (DefinitionNotSaved)result, skill).ConfigureAwait(false);
    }

    /// <summary>Why a new agent or skill, or a skill's copy, was not made: a dialog with Close.</summary>
    private async Task ShowNotMadeAsync(string title, DefinitionNotSaved refused, bool skill)
    {
        DialogRequest dialog = new(
            title,
            [new DialogRun(skill ? SkillSentence(refused) : Sentence(refused))],
            [],
            [new DialogButton(ImportSentences.Close, DialogButtonKind.Ghost)],
            FocusedButton: 0,
            CancelButton: 0);
        await _services.Dialogs.ShowFromAnyThreadAsync(_services.Ui, dialog).ConfigureAwait(false);
    }

    /// <summary>From a folder. Only one import item is open at a time, so the Git item closes (DQ-116).</summary>
    [RelayCommand]
    private async Task ImportAsync()
    {
        await CloseGitItemAsync().ConfigureAwait(false);
        if (await _import(ActingPlace).ConfigureAwait(false))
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
        return _tryInThread(place, document.Ref);
    }

    /// <summary>Raised when Try in a thread sends the user to the Workspace: the shell switches destination.</summary>
    public event EventHandler? OpensWorkspace;

    /// <summary>The last question about what isn't saved, done once its answer has been acted on. For the tests to wait on.</summary>
    internal Task Leaving { get; private set; } = Task.CompletedTask;

    private async Task AskThenAsync(Action leave)
    {
        DialogRequest dialog = new(
            DiscardTitle,
            [new DialogRun(IsSkill ? OpenFile : Name, DialogRunStyle.Strong), new DialogRun(" has changes that aren't saved.")],
            [],
            [new DialogButton(CancelButton, DialogButtonKind.Ghost), new DialogButton(DiscardButton, DialogButtonKind.Danger)],
            FocusedButton: 0,
            CancelButton: 0);
        if (await _services.Dialogs.ShowFromAnyThreadAsync(_services.Ui, dialog).ConfigureAwait(false) == 1)
        {
            _services.Ui.Post(() =>
            {
                if (IsSaving)
                {
                    // Review 0001 fixes, minor 2: Ctrl+S started a save while the dialog was open. Discard then does
                    // nothing, as it does while a save waits (3d M3): the save lands on its own file.
                    return;
                }

                PutSavedTextBack();

                // As the toolbar's Discard: nothing unsaved holds the destination on its place now, so a move of the
                // Workspace held back shows (review of the 0001 fixes, item 5).
                if (!Equals(_place(), Place))
                {
                    _ = RefreshAsync(Opened);
                }

                leave();
            });
        }
    }

    private static string ShownPathOf(string shown, string before, string after) =>
        shown.EndsWith("/" + before + ".md", StringComparison.Ordinal) ? shown[..^(before.Length + 3)] + after + ".md" : shown;

    /// <summary>Why a new skill or a skill's copy wrote nothing: as <see cref="Sentence"/>, a name taken by a skill (review of the 0001 fixes, item 4).</summary>
    public static string SkillSentence(DefinitionNotSaved refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return refused.Reason == DefinitionSaveRefusal.NameTaken
            ? "Not saved: a skill of that name is already there." // DQ-144, as built.
            : Sentence(refused);
    }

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
