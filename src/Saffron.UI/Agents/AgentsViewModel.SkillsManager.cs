using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Agents;

/// <summary>
/// The skills manager on a skill's page (feature 0012; Skills.dc.html, SkillsDetails.dc.html): Duplicate and Export in the
/// header, the Add chip after the agents that carry it, From a file and From a Git address, where it came from with Import
/// again, and Safety's switch with the sentence about its code.
/// </summary>
public sealed partial class AgentsViewModel
{
    public const string DuplicateButton = "Duplicate";

    public const string ExportButton = "Export";

    public const string AddCarrierButton = "Add";

    /// <summary>The Add chip's list: its accessible name and heading.</summary>
    public const string AddCarrierTitle = "Add to an agent";

    /// <summary>The Add chip's list when every agent of the place carries the skill (DQ-118).</summary>
    public const string EveryAgentCarries = "Every agent here carries it.";

    public const string FromFileTitle = "From a file";

    public const string FromFileDetail = "A .zip or .skill package";

    public const string FromGitTitle = "From a Git address";

    public const string FromGitDetail = "A repository, or a folder inside one";

    /// <summary>The Git item's first box (DQ-116, SkillsDetails).</summary>
    public const string GitAddressLabel = "Address";

    public const string GitAddressPlaceholder = "https://github.com/owner/repo";

    /// <summary>The Git item's second box, with <see cref="GitFolderOptional"/> after it in <c>text-secondary</c>.</summary>
    public const string GitFolderLabel = "Folder in the repository";

    public const string GitFolderOptional = "(optional)";

    public const string GitFolderPlaceholder = "skills/caveman";

    /// <summary>Under the Git item's boxes: what is fetched, and how.</summary>
    public const string GitNote = "Public https addresses only. Saffron fetches it with no password or token.";

    public const string GitImportButton = "Import";

    /// <summary>Import's words while the address is fetched, after the spinner.</summary>
    public const string GitFetchingButton = "Fetching…";

    public const string OriginLabel = "WHERE THIS ONE CAME FROM";

    public const string ImportAgainButton = "Import again to update";

    /// <summary>A skill no import wrote (DQ-119).</summary>
    public const string NotImported = "Not imported: made here.";

    public const string SafetyLabel = "SAFETY";

    public const string AskScriptsLabel = "Ask before running its scripts";

    /// <summary>Export's button for <see cref="ExportedFor"/> after an export that worked, with the <c>ok</c> check (DQ-117).</summary>
    public const string ExportedButton = "Exported";

    /// <summary>The dialog's title when Export wrote nothing; its body says why (DQ-117).</summary>
    public const string NotExportedTitle = "The skill wasn't exported";

    /// <summary>Safety's sentence ends so while the switch is off (DQ-121).</summary>
    public const string ScriptsRunWithoutAsking = " Its scripts run without asking.";

    /// <summary>How long Export reads "Exported" (DQ-117).</summary>
    public static readonly TimeSpan ExportedFor = TimeSpan.FromSeconds(3);

    private const string CodeSentence = "An imported skill can carry code.";
    private const int ShortCommit = 7;

    private readonly ISkillSources? _sources;
    private IReadOnlyList<string> _canCarry = [];
    private IReadOnlyList<string> _noRead = [];
    private ITimer? _exportedTimer;
    private CancellationTokenSource? _gitFetch;
    private Task? _gitFlow;

    /// <summary>A sentence for a screen reader to say, raised on the UI thread: Export's path (DQ-117).</summary>
    public event Action<string>? Announced;

    /// <summary>The Add chip's list of the place's agents that could carry the skill (section 7).</summary>
    public PopoverList CarrierMenu { get; } = new();

    [ObservableProperty]
    public partial bool IsCarrierMenuOpen { get; private set; }

    /// <summary>Where an import brought the skill from, as the user knows it; <see cref="NotImported"/> otherwise.</summary>
    [ObservableProperty]
    public partial string OriginText { get; private set; } = NotImported;

    /// <summary>The origin is a source, in Geist Mono; false for <see cref="NotImported"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNotImported))]
    public partial bool HasOrigin { get; private set; }

    public bool ShowsNotImported => !HasOrigin;

    [ObservableProperty]
    public partial bool CanImportAgain { get; private set; }

    /// <summary>Safety's switch: on, every command that runs a file of the skill asks (section 8).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScriptsSwitchState))]
    public partial bool AsksBeforeScripts { get; private set; } = true;

    /// <summary>The switch's state for a screen reader.</summary>
    public string ScriptsSwitchState => AsksBeforeScripts ? "On" : "Off";

    /// <summary>Safety's sentence about the skill's code, whole: the sentence's accessible text (DQ-120).</summary>
    [ObservableProperty]
    public partial string ScriptsSentence { get; private set; } = CodeSentence + " This one has none.";

    /// <summary>The sentence up to the code file's path, drawn in Geist 12 <c>text-secondary</c> (DQ-120).</summary>
    [ObservableProperty]
    public partial string ScriptsLead { get; private set; } = CodeSentence + " This one has none.";

    /// <summary>The first code file's path, in Geist Mono <c>title-ink</c>; empty when the sentence names none (DQ-120).</summary>
    [ObservableProperty]
    public partial string ScriptsPath { get; private set; } = string.Empty;

    /// <summary>The sentence after the path.</summary>
    [ObservableProperty]
    public partial string ScriptsTail { get; private set; } = string.Empty;

    /// <summary>Export reads "Exported" with the check, for <see cref="ExportedFor"/> after it worked (DQ-117).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportLabel))]
    public partial bool ShowsExported { get; private set; }

    public string ExportLabel => ShowsExported ? ExportedButton : ExportButton;

    /// <summary>The Git item is open: its boxes under its heading, in the accent border (DQ-116).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmGitImportCommand))]
    [NotifyPropertyChangedFor(nameof(ShowsGitItemClosed))]
    public partial bool IsEnteringGitAddress { get; private set; }

    /// <summary>The Git item drawn as the other two items: closed, a button.</summary>
    public bool ShowsGitItemClosed => !IsEnteringGitAddress;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmGitImportCommand))]
    public partial string GitAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GitFolder { get; set; } = string.Empty;

    /// <summary>The address is being fetched: the boxes are read-only and Import reads "Fetching…" after the spinner (DQ-116).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmGitImportCommand))]
    [NotifyPropertyChangedFor(nameof(GitBoxesReadOnly), nameof(GitImportLabel), nameof(ShowsGitImport))]
    public partial bool IsFetchingGit { get; private set; }

    public bool GitBoxesReadOnly => IsFetchingGit;

    /// <summary>Import as a button; while the address is fetched the drawn "Fetching…" takes its place.</summary>
    public bool ShowsGitImport => !IsFetchingGit;

    public string GitImportLabel => IsFetchingGit ? GitFetchingButton : GitImportButton;

    /// <summary>The page's actions are there: the file chooser and the import flows were given.</summary>
    public bool HasSources => _sources is not null;

    /// <summary>
    /// Safety's sentence for a skill's files of code: none, one by its path, or the first and how many more; or, when its
    /// files could not all be read (<paramref name="unknown"/>), that it cannot say (DQ-139). Switched off
    /// (<paramref name="asks"/> false), it adds that its scripts run without asking (DQ-121).
    /// </summary>
    public static string SentenceForScripts(IReadOnlyList<string>? scripts, bool unknown = false, bool asks = true)
    {
        (string lead, string path, string tail) = ScriptsParts(scripts, unknown, asks);
        return lead + path + tail;
    }

    /// <summary>Safety's sentence in three parts: before the code file's path, the path (Geist Mono), and after it.</summary>
    private static (string Lead, string Path, string Tail) ScriptsParts(IReadOnlyList<string>? scripts, bool unknown, bool asks)
    {
        string off = asks ? string.Empty : ScriptsRunWithoutAsking;
        return scripts switch
        {
            _ when unknown => (CodeSentence + " Saffron couldn't read all of this one's files, so it can't say whether it has any." + off, string.Empty, string.Empty),
            null or { Count: 0 } => (CodeSentence + " This one has none." + off, string.Empty, string.Empty),
            { Count: 1 } => (CodeSentence + " This one has one: ", scripts[0], "." + off),
            _ => (string.Create(CultureInfo.InvariantCulture, $"{CodeSentence} This one has {scripts.Count}: "), scripts[0],
                string.Create(CultureInfo.InvariantCulture, $" and {scripts.Count - 1} more.{off}")),
        };
    }

    /// <summary>
    /// The Add chip's last line, for the agents left out for having no Read (DQ-118): "release can't carry skills: it has
    /// no Read in its tools.", or for several "release and triage can't carry skills: they have no Read in their tools.".
    /// </summary>
    public static string NoReadSentence(IReadOnlyList<string> agents)
    {
        ArgumentNullException.ThrowIfNull(agents);
        string names = agents.Count == 1 ? agents[0] : string.Join(", ", agents.Take(agents.Count - 1)) + " and " + agents[^1];
        return agents.Count == 1
            ? $"{names} can't carry skills: it has no Read in its tools."
            : $"{names} can't carry skills: they have no Read in their tools.";
    }

    /// <summary>The origin as the page shows it: a folder or file with <c>~</c>, an address with its folder and short commit.</summary>
    public static string ShownOrigin(SkillOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (origin.Kind != SkillSourceKind.Git)
        {
            return origin.Source;
        }

        string folder = origin.Folder is null ? string.Empty : " · " + origin.Folder;
        string commit = origin.Commit is { Length: >= ShortCommit } full ? " @ " + full[..ShortCommit] : string.Empty;
        return origin.Source + folder + commit;
    }

    /// <summary>The agents that carry the skill, then the Add chip: what the chips' row draws.</summary>
    public System.Collections.ObjectModel.ObservableCollection<CarrierChip> CarrierChips { get; } = [];

    private void FillManager(SkillFolder? folder)
    {
        _canCarry = folder?.CanCarry ?? [];
        _noRead = [.. (folder?.NoRead ?? []).Select(name => ImportSentences.Clean(name))];
        CarrierChips.Clear();
        if (folder is not null)
        {
            foreach (string agent in folder.CarriedBy)
            {
                CarrierChips.Add(new CarrierChip(agent, null));
            }

            if (folder.Ref.Origin != AgentOrigin.Saffron)
            {
                // A shipped skill is added to an agent in the agent's own file (feature 0019, AC-8).
                CarrierChips.Add(new CarrierChip(AddCarrierButton, ToggleCarrierMenuCommand));
            }
        }

        CloseCarrierMenu();
        HasOrigin = folder?.Origin is not null;
        OriginText = folder?.Origin is { } origin ? ImportSentences.Clean(ShownOrigin(origin), MaxOriginShown) : NotImported;
        CanImportAgain = folder?.Origin?.CanImportAgain == true && HasSources;
        AsksBeforeScripts = folder?.AsksBeforeScripts ?? true;
        (ScriptsLead, ScriptsPath, ScriptsTail) = ScriptsParts(folder?.Scripts?.Select(path => ImportSentences.Clean(path)).ToList(), folder?.ScriptsUnknown == true, AsksBeforeScripts);
        ScriptsSentence = ScriptsLead + ScriptsPath + ScriptsTail;
    }

    /// <summary>The longest origin the page shows, in code points; the line ends in an ellipsis past its width anyway.</summary>
    private const int MaxOriginShown = 200;

    /// <summary>An agent's own model, as the side panel lists it; empty for the default model (the Add chip's rows, DQ-118).</summary>
    private string ModelOf(string agent) =>
        Agents.FirstOrDefault(row => row.Name == agent && !row.Row.Hidden)?.Model ?? string.Empty;

    [RelayCommand]
    private void ToggleCarrierMenu()
    {
        if (IsCarrierMenuOpen)
        {
            CloseCarrierMenu();
            return;
        }

        IRelayCommand nothing = new RelayCommand(() => { });
        List<PopoverItem> items = _canCarry.Count == 0
            ? [PopoverItem.Empty(EveryAgentCarries)]
            : [PopoverItem.Section(AddCarrierTitle), .. _canCarry.Select(agent => PopoverItem.Option(
                agent, new RelayCommand(() => _ = AddCarrierAsync(agent)), trailing: ModelOf(agent), trailingIsLiteral: true))];
        if (_noRead.Count > 0)
        {
            // Under a rule, so an agent left out for having no Read is named rather than silently missing (DQ-118).
            items.Add(PopoverItem.Separator());
            items.Add(PopoverItem.Note(NoReadSentence(_noRead)));
        }

        CarrierMenu.Show(AddCarrierTitle, items);
        IsCarrierMenuOpen = true;
    }

    [RelayCommand]
    private void CloseCarrierMenu()
    {
        IsCarrierMenuOpen = false;
        CarrierMenu.Clear();
    }

    /// <summary>Adds the skill to <paramref name="agent"/>'s <c>skills:</c> through the agent's save path, then reads the page again.</summary>
    public async Task AddCarrierAsync(string agent)
    {
        _services.Ui.Post(CloseCarrierMenu);
        if (Document is not { } document || _documentPlace is not { } place || !CanChangeSkill)
        {
            return;
        }

        DefinitionSaveResult result = await Task.Run(() => _services.Threads.AddSkillToAgentAsync(place, document.Ref, agent, CancellationToken.None)).ConfigureAwait(false);
        await AfterSkillChangeAsync(result, place, document.Ref).ConfigureAwait(false);
    }

    /// <summary>
    /// Duplicate, as an async command: a second click while one is on its way does nothing (review 0001, 3e step 2 m-4).
    /// With changes in the open file it asks first, and runs the command again once they are discarded.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanChangeSkill))]
    private Task DuplicateAsync()
    {
        if (IsSaving)
        {
            return Task.CompletedTask;
        }

        if (IsDirty)
        {
            LeaveThen(() => DuplicateCommand.Execute(null));
            return Task.CompletedTask;
        }

        return DuplicateCoreAsync();
    }

    private async Task DuplicateCoreAsync()
    {
        if (Document is not { } document || _documentPlace is not { } place || !CanChangeSkill)
        {
            return;
        }

        DefinitionSaveResult result = await Task.Run(() => _services.Threads.DuplicateSkillAsync(place, document.Ref, CancellationToken.None)).ConfigureAwait(false);
        if (result is DefinitionSaved saved)
        {
            _services.Ui.Post(() => Close());
            await RefreshAsync(keep: saved.Ref).ConfigureAwait(false);
            return;
        }

        // Said in a dialog, not on the open skill's line, which is about that file (as New, review 0001, 3d m2).
        await ShowNotMadeAsync(DuplicateNotMadeTitle, (DefinitionNotSaved)result, skill: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Export: the save chooser starting from <c>&lt;name&gt;.zip</c>. Written, no dialog: the button reads "Exported" with
    /// the check for <see cref="ExportedFor"/> and a screen reader hears the path; refused, a dialog says why (DQ-117).
    /// </summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (_sources is null || Document is not { } document || _documentPlace is not { } place || !IsSkill)
        {
            return;
        }

        if (await _sources.PickExportFileAsync(document.Ref.Name + ".zip").ConfigureAwait(false) is not string file)
        {
            return;
        }

        SkillExportResult result = await Task.Run(() => _services.Threads.ExportSkillAsync(place, document.Ref, file, CancellationToken.None)).ConfigureAwait(false);
        if (result.Exported)
        {
            string written = ImportSentences.Clean(result.Shown ?? string.Empty, MaxOriginShown);
            _services.Ui.Post(() => ShowExported(written));
            return;
        }

        DialogRequest dialog = new(
            NotExportedTitle,
            [new DialogRun(ImportSentences.Clean(result.Problem ?? "The file could not be written.", MaxOriginShown))],
            [],
            [new DialogButton(ImportSentences.Close, DialogButtonKind.Ghost)],
            FocusedButton: 0,
            CancelButton: 0);
        await _services.Dialogs.ShowFromAnyThreadAsync(_services.Ui, dialog).ConfigureAwait(false);
    }

    /// <summary>"Exported" for <see cref="ExportedFor"/>, and the path said to a screen reader. Call on the UI thread.</summary>
    private void ShowExported(string written)
    {
        ShowsExported = true;
        Announced?.Invoke($"Exported to {written}.");
        _exportedTimer?.Dispose();
        _exportedTimer = _services.Time.CreateTimer(
            _ => _services.Ui.Post(() => ShowsExported = false),
            null,
            ExportedFor,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>From a file. Only one import item is open at a time, so the Git item closes (DQ-116).</summary>
    [RelayCommand]
    private async Task ImportFromFileAsync()
    {
        await CloseGitItemAsync().ConfigureAwait(false);
        if (_sources is not null && await _sources.ImportFromFileAsync(ActingPlace).ConfigureAwait(false))
        {
            await RefreshAsync(keep: Opened).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void ShowGitAddress()
    {
        GitAddress = string.Empty;
        GitFolder = string.Empty;
        IsEnteringGitAddress = true;
    }

    /// <summary>Cancel: while the address is fetched, stops the fetch and keeps what was typed; otherwise closes the item (DQ-116).</summary>
    [RelayCommand]
    private void CancelGitAddress()
    {
        if (_gitFetch is { } fetch)
        {
            fetch.Cancel();
            return;
        }

        IsEnteringGitAddress = false;
    }

    /// <summary>
    /// Closes the Git item, stopping a fetch on its way, and waits for that flow to end, so the import chosen next is not
    /// refused as one already running (review of feature 0015, Minor 4). Call on the UI thread.
    /// </summary>
    private async Task CloseGitItemAsync()
    {
        _gitFetch?.Cancel();
        IsEnteringGitAddress = false;
        if (_gitFlow is { } running)
        {
            await running.ConfigureAwait(false);
        }
    }

    private bool CanConfirmGitImport() => IsEnteringGitAddress && !IsFetchingGit && !string.IsNullOrWhiteSpace(GitAddress);

    /// <summary>
    /// Import from the address typed (Enter in either box): the boxes stay, read-only, while it is fetched; they close when
    /// the import's preview opens; a refused address or a failed fetch says why in the import's dialog and keeps them (DQ-116).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanConfirmGitImport))]
    private async Task ConfirmGitImportAsync()
    {
        if (_sources is null || !CanConfirmGitImport())
        {
            return;
        }

        string address = GitAddress.Trim();
        string? folder = string.IsNullOrWhiteSpace(GitFolder) ? null : GitFolder.Trim();
        CancellationTokenSource fetch = new();
        _gitFetch = fetch;
        IsFetchingGit = true;
        bool imported;
        Task<bool> flow = _sources.ImportFromGitAsync(
            ActingPlace, address, folder, () => _services.Ui.Post(() => IsEnteringGitAddress = false), fetch.Token);
        _gitFlow = flow;
        try
        {
            imported = await flow.ConfigureAwait(false);
        }
        finally
        {
            // Let go of the fetch on the UI thread, where Cancel reads it, so Cancel never finds it disposed.
            _services.Ui.Post(() =>
            {
                _gitFetch = null;
                _gitFlow = null;
                fetch.Dispose();
                IsFetchingGit = false;
            });
        }

        if (imported)
        {
            await RefreshAsync(keep: Opened).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void ImportAgain() => SwitchThen(() => _ = ImportAgainCoreAsync());

    private async Task ImportAgainCoreAsync()
    {
        if (_sources is null || Document is not { } document || _documentPlace is not { } place || !IsSkill)
        {
            return;
        }

        if (await _sources.ImportAgainAsync(place, document.Ref).ConfigureAwait(false))
        {
            await OpenAsync(document.Ref, _rowProblem, place, document.File).ConfigureAwait(false);
        }
    }

    /// <summary>Safety's switch: writes <c>scripts:</c> into <c>SKILL.md</c>; with unsaved changes in the editor it waits for them.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeSkill))]
    private async Task ToggleScriptsAsync()
    {
        if (Document is not { } document || _documentPlace is not { } place || !CanChangeSkill)
        {
            return;
        }

        if (IsDirty)
        {
            Status = TryWhileUnsaved;
            return;
        }

        bool ask = !AsksBeforeScripts;
        DefinitionSaveResult result = await Task.Run(() => _services.Threads.SetSkillScriptsAskAsync(place, document.Ref, ask, CancellationToken.None)).ConfigureAwait(false);
        if (result is DefinitionSaved)
        {
            // SKILL.md changed: the open file is read again, so a later save names its new version.
            await OpenAsync(document.Ref, _rowProblem, place, document.File).ConfigureAwait(false);
            return;
        }

        // Said in a dialog, not on the open skill's line, which is about that file (as New, review 0001, 3d m2).
        await ShowNotMadeAsync(DuplicateNotMadeTitle, (DefinitionNotSaved)result, skill: true).ConfigureAwait(false);
    }

    /// <summary>After an action that changed the skill's page: read it again, or say why nothing was written.</summary>
    private async Task AfterSkillChangeAsync(DefinitionSaveResult result, ThreadSource place, DefinitionRef skill)
    {
        if (result is DefinitionNotSaved refused)
        {
            _services.Ui.Post(() => Status = Sentence(refused));
            return;
        }

        SkillFolder? folder = await Task.Run(() => _services.Threads.ReadSkillAsync(place, skill, CancellationToken.None)).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            if (Document is { } shown && Equals(shown.Ref, skill))
            {
                FillSkill(folder);
            }
        });
    }
}
