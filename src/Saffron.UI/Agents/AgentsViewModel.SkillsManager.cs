using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Agents;

/// <summary>
/// The skills manager on a skill's page (feature 0012; Skills.dc.html): Duplicate and Export in the header, the Add chip
/// after the agents that carry it, From a file and From a Git address, where it came from with Import again, and Safety's
/// switch with the sentence about its code.
/// </summary>
public sealed partial class AgentsViewModel
{
    public const string DuplicateButton = "Duplicate";

    public const string ExportButton = "Export";

    public const string AddCarrierButton = "Add";

    /// <summary>The Add chip's list: its accessible name.</summary>
    public const string AddCarrierTitle = "Add to an agent";

    /// <summary>The Add chip's list when every agent of the place carries the skill (DQ-118).</summary>
    public const string EveryAgentCarries = "Every agent here carries it.";

    public const string FromFileTitle = "From a file";

    public const string FromFileDetail = "A .zip or .skill package";

    public const string FromGitTitle = "From a Git address";

    public const string FromGitDetail = "A repository, or a folder inside one";

    /// <summary>The Git address box (DQ-116).</summary>
    public const string GitAddressLabel = "Git address";

    public const string GitAddressPlaceholder = "https://github.com/owner/repo";

    public const string GitFolderLabel = "Folder inside it, if the skill isn't at the top";

    public const string GitFolderPlaceholder = "skills/caveman";

    public const string GitImportButton = "Import";

    public const string OriginLabel = "WHERE THIS ONE CAME FROM";

    public const string ImportAgainButton = "Import again to update";

    /// <summary>A skill no import wrote (DQ-119).</summary>
    public const string NotImported = "Not imported: made here.";

    public const string SafetyLabel = "SAFETY";

    public const string AskScriptsLabel = "Ask before running its scripts";

    /// <summary>Export's result (DQ-117).</summary>
    public const string ExportedTitle = "Exported";

    public const string NotExportedTitle = "Not exported";

    private const string CodeSentence = "An imported skill can carry code.";
    private const int ShortCommit = 7;

    private readonly ISkillSources? _sources;
    private IReadOnlyList<string> _canCarry = [];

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

    /// <summary>Safety's sentence about the skill's code (DQ-120).</summary>
    [ObservableProperty]
    public partial string ScriptsSentence { get; private set; } = CodeSentence + " This one has none.";

    /// <summary>The Git address boxes are open under From a Git address (DQ-116).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmGitImportCommand))]
    public partial bool IsEnteringGitAddress { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmGitImportCommand))]
    public partial string GitAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GitFolder { get; set; } = string.Empty;

    /// <summary>The page's actions are there: the file chooser and the import flows were given.</summary>
    public bool HasSources => _sources is not null;

    /// <summary>
    /// Safety's sentence for a skill's files of code: none, one by its path, or the first and how many more; or, when its
    /// files could not all be read (<paramref name="unknown"/>), that it cannot say (review 0001, 3e step 2 m-3).
    /// </summary>
    public static string SentenceForScripts(IReadOnlyList<string>? scripts, bool unknown = false) => scripts switch
    {
        // DQ-139: placeholder wording, for the designer.
        _ when unknown => CodeSentence + " Saffron couldn't read all of this one's files, so it can't say whether this one has any.",
        null or { Count: 0 } => CodeSentence + " This one has none.",
        { Count: 1 } => $"{CodeSentence} This one has one: {scripts[0]}.",
        _ => string.Create(CultureInfo.InvariantCulture, $"{CodeSentence} This one has {scripts.Count}: {scripts[0]} and {scripts.Count - 1} more."),
    };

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
        CarrierChips.Clear();
        if (folder is not null)
        {
            foreach (string agent in folder.CarriedBy)
            {
                CarrierChips.Add(new CarrierChip(agent, null));
            }

            CarrierChips.Add(new CarrierChip(AddCarrierButton, ToggleCarrierMenuCommand));
        }

        CloseCarrierMenu();
        HasOrigin = folder?.Origin is not null;
        OriginText = folder?.Origin is { } origin ? ImportSentences.Clean(ShownOrigin(origin), MaxOriginShown) : NotImported;
        CanImportAgain = folder?.Origin?.CanImportAgain == true && HasSources;
        AsksBeforeScripts = folder?.AsksBeforeScripts ?? true;
        ScriptsSentence = SentenceForScripts(folder?.Scripts?.Select(path => ImportSentences.Clean(path)).ToList(), folder?.ScriptsUnknown == true);
    }

    /// <summary>The longest origin the page shows, in code points; the line ends in an ellipsis past its width anyway.</summary>
    private const int MaxOriginShown = 200;

    [RelayCommand]
    private void ToggleCarrierMenu()
    {
        if (IsCarrierMenuOpen)
        {
            CloseCarrierMenu();
            return;
        }

        IRelayCommand nothing = new RelayCommand(() => { });
        IEnumerable<PopoverItem> items = _canCarry.Count == 0
            ? [PopoverItem.Option(EveryAgentCarries, nothing, isEnabled: false)]
            : _canCarry.Select(agent => PopoverItem.Option(agent, new RelayCommand(() => _ = AddCarrierAsync(agent))));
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
        if (Document is not { } document || _documentPlace is not { } place || !IsSkill)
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
    [RelayCommand]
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
        if (Document is not { } document || _documentPlace is not { } place || !IsSkill)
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

    /// <summary>Export: the save chooser starting from <c>&lt;name&gt;.zip</c>, then what was written, in a dialog (DQ-117).</summary>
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
        DialogRequest dialog = result.Exported
            ? new DialogRequest(
                ExportedTitle,
                [new DialogRun("Saffron wrote "), new DialogRun(ImportSentences.Clean(result.Shown ?? string.Empty, MaxOriginShown), DialogRunStyle.Literal), new DialogRun(".")],
                [],
                [new DialogButton(ImportSentences.Close, DialogButtonKind.Filled)],
                FocusedButton: 0,
                CancelButton: 0)
            : new DialogRequest(
                NotExportedTitle,
                [new DialogRun(ImportSentences.Clean(result.Problem ?? "The file could not be written.", MaxOriginShown))],
                [],
                [new DialogButton(ImportSentences.Close, DialogButtonKind.Ghost)],
                FocusedButton: 0,
                CancelButton: 0);
        await _services.Dialogs.ShowFromAnyThreadAsync(_services.Ui, dialog).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ImportFromFileAsync()
    {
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

    [RelayCommand]
    private void CancelGitAddress() => IsEnteringGitAddress = false;

    private bool CanConfirmGitImport() => IsEnteringGitAddress && !string.IsNullOrWhiteSpace(GitAddress);

    /// <summary>Import from the address typed (Enter in either box): the boxes close and the import's preview opens.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmGitImport))]
    private async Task ConfirmGitImportAsync()
    {
        if (_sources is null || !CanConfirmGitImport())
        {
            return;
        }

        string address = GitAddress.Trim();
        string? folder = string.IsNullOrWhiteSpace(GitFolder) ? null : GitFolder.Trim();
        IsEnteringGitAddress = false;
        if (await _sources.ImportFromGitAsync(ActingPlace, address, folder).ConfigureAwait(false))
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
    [RelayCommand]
    private async Task ToggleScriptsAsync()
    {
        if (Document is not { } document || _documentPlace is not { } place || !IsSkill)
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
