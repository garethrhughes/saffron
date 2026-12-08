using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Agents;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0015, stream A: the designer's 2026-12-08 answers on the Skills screen and manager (SkillsDetails.dc.html),
/// against the Skills fixture: Add a file's box (DQ-109), the files' tooltips (DQ-110), Export's result (DQ-117), the Add
/// chip's no-Read line and models (DQ-118), Safety's sentence (DQ-120, DQ-121, DQ-139), the Git item (DQ-116) and a change
/// on disk while there are unsaved changes (DQ-128).
/// </summary>
[Collection(nameof(EditorTextReplacementTests))]
public sealed class SkillsAnswersTests : IDisposable
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private static readonly DefinitionRef Caveman = Fixtures.OpenSkill;

    private static readonly ProjectSource Place = new("saffron");

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.Skills)!);

    private readonly ShellViewModel _shell = new(new Chrome(), new TestKeyboard());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeThreadService Threads => _harness.World.Threads;

    private AgentsViewModel Agents => _shell.Agents!;

    public void Dispose() => _harness.Dispose();

    private async Task ShowAsync()
    {
        AppSession session = new(_harness.World.Host, _harness.Ui, _shell, () =>
            new SessionViewModels(_harness.Providers, new WorkspaceViewModel(_harness.World.Workspace, _harness.Services, _harness.Folders), new SettingsViewModel(_harness.Providers)));
        await session.StartAsync(Token);
        await _harness.Ui.Until(() => _shell.Workspace?.CurrentPlace is ProjectSource);
        _harness.Ui.Post(() => Agents.OpenWhenShown(Caveman));
        RailItem item = _harness.Ui.Run(() => _shell.Destinations.Single(entry => entry.Destination == RailDestination.AgentsAndSkills));
        _harness.Ui.Post(() => item.SelectCommand.Execute(item));
        await _harness.Ui.Until(() => Agents.Document is not null && Agents.SkillFiles.Count > 0);
    }

    private void ListFile(string path, SkillFileKind kind, SkillFileUnreadableReason? reason = null)
    {
        SkillFolder folder = Threads.SkillFolders[Caveman];
        Threads.SkillFolders[Caveman] = folder with { Files = [.. folder.Files, new SkillFileRow(path, kind, reason)] };
    }

    // DQ-138 and DQ-110: the files column.

    [Theory]
    [InlineData(SkillFileKind.Binary, null, "Saffron can't open this file: it isn't text.")]
    [InlineData(SkillFileKind.Unreadable, SkillFileUnreadableReason.Link, "Saffron can't open this file: it's a link.")]
    [InlineData(SkillFileKind.Unreadable, SkillFileUnreadableReason.NotRegularFile, "Saffron can't open this file: it isn't a regular file.")]
    [InlineData(SkillFileKind.Unreadable, SkillFileUnreadableReason.FolderUnreadable, "Saffron can't open this file: it's in a folder Saffron can't read.")]
    [InlineData(SkillFileKind.Unreadable, SkillFileUnreadableReason.Name, "Saffron can't open this file: its name has a character Saffron doesn't open.")]
    [InlineData(SkillFileKind.Unreadable, SkillFileUnreadableReason.CannotRead, "Saffron can't open this file: it can't be read.")]
    [InlineData(SkillFileKind.TooLarge, null, "Larger than 256 KiB: too large to open here.")]
    public async Task A_file_that_does_not_open_gives_the_one_reason_that_applies(SkillFileKind kind, SkillFileUnreadableReason? reason, string sentence)
    {
        ListFile("assets/logo.png", kind, reason);
        await ShowAsync();

        SkillFileRowViewModel logo = _harness.Ui.Run(() => Agents.SkillFiles.Single(row => row.Path == "assets/logo.png"));

        _harness.Ui.Run(() => (logo.CanOpen, logo.ShowsWarning, logo.Tooltip)).ShouldBe((false, true, sentence));
    }

    [Fact]
    public async Task A_file_that_opens_has_its_whole_path_as_its_tooltip_and_no_warning()
    {
        ListFile("references/errors/http-status-codes-and-what-they-mean.md", SkillFileKind.Text);
        await ShowAsync();

        SkillFileRowViewModel row = _harness.Ui.Run(() => Agents.SkillFiles.Single(file => file.Path.StartsWith("references/", StringComparison.Ordinal)));

        _harness.Ui.Run(() => (row.ShowsWarning, row.Tooltip)).ShouldBe((false, "references/errors/http-status-codes-and-what-they-mean.md"));
    }

    // DQ-109: Add a file's box.

    [Fact]
    public async Task Escape_in_Add_a_files_box_cancels_it()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.AddFileFocusGainedCommand.Execute(null));
        _harness.Ui.Post(() => Agents.NewFilePath = "references/notes.md");

        _harness.Ui.Run(() => _harness.Keyboard.Press(Escape)).ShouldBeTrue();

        _harness.Ui.Run(() => (Agents.IsAddingFile, Agents.NewFilePath)).ShouldBe((false, string.Empty));
    }

    [Fact]
    public async Task Escape_is_left_alone_once_Add_a_files_box_is_closed()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.CancelAddFileCommand.Execute(null));

        _harness.Keyboard.Listening(Escape).ShouldBe(0);
    }

    /// <summary>Review of feature 0015, Major 1: the window-wide Esc does not outlive the destination.</summary>
    [Fact]
    public async Task Esc_is_left_alone_after_leaving_the_destination_with_Add_a_file_open()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.AddFileFocusGainedCommand.Execute(null));

        _harness.Ui.Post(() => Agents.Hide());

        _harness.Ui.Run(() => _harness.Keyboard.Press(Escape)).ShouldBeFalse();
        _harness.Keyboard.Listening(Escape).ShouldBe(0);
    }

    /// <summary>Re-review of feature 0015, Minor 2: a box left open takes Esc again when the destination is shown again.</summary>
    [Fact]
    public async Task Esc_cancels_Add_a_files_box_again_after_coming_back_to_the_destination()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.NewFilePath = "references/notes.md");
        GoTo(RailDestination.Workspace);
        await _harness.Ui.Until(() => !Agents.IsShown);

        GoTo(RailDestination.AgentsAndSkills);
        await _harness.Ui.Until(() => Agents.IsShown);
        _harness.Ui.Post(() => Agents.AddFileFocusGainedCommand.Execute(null));

        _harness.Ui.Run(() => _harness.Keyboard.Press(Escape)).ShouldBeTrue();
        _harness.Ui.Run(() => Agents.IsAddingFile).ShouldBeFalse();
    }

    private void GoTo(RailDestination destination)
    {
        RailItem item = _harness.Ui.Run(() => _shell.Destinations.Single(entry => entry.Destination == destination));
        _harness.Ui.Post(() => item.SelectCommand.Execute(item));
    }

    [Fact]
    public async Task Esc_in_the_editor_does_not_cancel_Add_a_files_box()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.AddFileFocusGainedCommand.Execute(null));
        _harness.Ui.Post(() => Agents.NewFilePath = "references/notes.md");
        _harness.Ui.Post(() => Agents.AddFileFocusLostCommand.Execute(null));

        _harness.Ui.Run(() => _harness.Keyboard.Press(Escape)).ShouldBeFalse();

        _harness.Ui.Run(() => (Agents.IsAddingFile, Agents.NewFilePath)).ShouldBe((true, "references/notes.md"));
    }

    [Fact]
    public async Task Focus_leaving_an_empty_Add_a_file_box_cancels_it()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.NewFilePath = "  ");

        _harness.Ui.Post(() => Agents.AddFileFocusLostCommand.Execute(null));

        _harness.Ui.Run(() => Agents.IsAddingFile).ShouldBeFalse();
    }

    [Fact]
    public async Task Focus_leaving_an_Add_a_file_box_with_a_path_keeps_it()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.NewFilePath = "references/notes.md");

        _harness.Ui.Post(() => Agents.AddFileFocusLostCommand.Execute(null));

        _harness.Ui.Run(() => Agents.IsAddingFile).ShouldBeTrue();
    }

    [Fact]
    public async Task A_refused_path_keeps_the_box_and_its_text_and_says_why_in_place_of_the_hint()
    {
        await ShowAsync();
        Threads.AddSkillFileResult = new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "SOURCE.md is a file, not a folder.");
        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.NewFilePath = "SOURCE.md/notes.md");

        await _harness.Ui.RunAsync(() => Agents.ConfirmAddFileCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => (Agents.IsAddingFile, Agents.NewFilePath, Agents.AddFileStatus, Agents.ShowsAddFileHint))
            .ShouldBe((true, "SOURCE.md/notes.md", "SOURCE.md is a file, not a folder.", false));
    }

    // DQ-117: Export's result.

    [Fact]
    public async Task Export_that_works_opens_no_dialog_reads_Exported_and_announces_the_path()
    {
        _harness.Folders.SaveAnswer = "/home/someone/caveman.zip";
        Threads.ExportResult = new SkillExportResult(true, "~/caveman.zip", null);
        await ShowAsync();
        List<string> announced = [];
        _harness.Ui.Post(() => Agents.Announced += announced.Add);

        Task exporting = _harness.Ui.RunAsync(() => Agents.ExportCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.ShowsExported || _harness.Dialogs.Current is not null);

        _harness.Dialogs.Current.ShouldBeNull();
        announced.ShouldBe(["Exported to ~/caveman.zip."]);
        await exporting;
    }

    [Fact]
    public async Task Export_reads_Export_again_after_three_seconds()
    {
        _harness.Folders.SaveAnswer = "/home/someone/caveman.zip";
        await ShowAsync();
        _harness.Ui.Post(() => Agents.ExportCommand.Execute(null));
        await _harness.Ui.Until(() => Agents.ShowsExported);

        _harness.Time.Advance(AgentsViewModel.ExportedFor - TimeSpan.FromTicks(1));
        _harness.Ui.Run(() => Agents.ExportLabel).ShouldBe(AgentsViewModel.ExportedButton);

        _harness.Time.Advance(TimeSpan.FromTicks(1));

        await _harness.Ui.Until(() => !Agents.ShowsExported);
        _harness.Ui.Run(() => Agents.ExportLabel).ShouldBe(AgentsViewModel.ExportButton);
    }

    [Fact]
    public async Task Export_refused_says_why_in_a_dialog()
    {
        _harness.Folders.SaveAnswer = "/home/someone/caveman.zip";
        Threads.ExportResult = new SkillExportResult(false, null, "The file could not be written.");
        await ShowAsync();

        Task exporting = _harness.Ui.RunAsync(() => Agents.ExportCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        DialogRequest dialog = _harness.Dialogs.Current!;
        (dialog.Title, dialog.Body.Single().Text, dialog.Buttons.Single().Text).ShouldBe(("The skill wasn't exported", "The file could not be written.", "Close"));
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await exporting;
    }

    // DQ-118: the Add chip's list.

    [Theory]
    [InlineData(new[] { "release" }, "release can't carry skills: it has no Read in its tools.")]
    [InlineData(new[] { "release", "triage" }, "release and triage can't carry skills: they have no Read in their tools.")]
    [InlineData(new[] { "release", "triage", "docs" }, "release, triage and docs can't carry skills: they have no Read in their tools.")]
    public void The_no_Read_line_names_the_agents_left_out(string[] agents, string sentence) =>
        AgentsViewModel.NoReadSentence(agents).ShouldBe(sentence);

    [Fact]
    public async Task The_Add_chips_list_ends_with_the_agents_left_out_for_having_no_Read_under_a_rule()
    {
        Threads.SkillFolders[Caveman] = Threads.SkillFolders[Caveman] with { NoRead = ["release"] };
        await ShowAsync();

        _harness.Ui.Post(() => Agents.CarrierChips[^1].Command!.Execute(null));
        await _harness.Ui.Until(() => Agents.IsCarrierMenuOpen);

        _harness.Ui.Run(() => Agents.CarrierMenu.Shown.Select(item => (item.Kind, item.Label)).ToList()).ShouldBe([
            (PopoverItemKind.Section, AgentsViewModel.AddCarrierTitle),
            (PopoverItemKind.Option, "architect"),
            (PopoverItemKind.Separator, string.Empty),
            (PopoverItemKind.Note, "release can't carry skills: it has no Read in its tools.")]);
    }

    [Fact]
    public async Task With_nothing_to_add_the_list_still_names_the_agents_with_no_Read()
    {
        Threads.SkillFolders[Caveman] = Threads.SkillFolders[Caveman] with { CanCarry = null, NoRead = ["release"] };
        await ShowAsync();

        _harness.Ui.Post(() => Agents.CarrierChips[^1].Command!.Execute(null));
        await _harness.Ui.Until(() => Agents.IsCarrierMenuOpen);

        _harness.Ui.Run(() => Agents.CarrierMenu.Shown.Select(item => item.Label).ToList())
            .ShouldBe([AgentsViewModel.EveryAgentCarries, string.Empty, "release can't carry skills: it has no Read in its tools."]);
        _harness.Ui.Run(() => Agents.CarrierMenu.Shown[0].Kind).ShouldBe(PopoverItemKind.Empty);
    }

    [Fact]
    public async Task An_agent_in_the_Add_chips_list_shows_its_model()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.CarrierChips[^1].Command!.Execute(null));
        await _harness.Ui.Until(() => Agents.IsCarrierMenuOpen);

        _harness.Ui.Run(() => (Agents.CarrierMenu.Shown.Single(item => item.IsOption).Trailing, Agents.CarrierMenu.Shown.Single(item => item.IsOption).TrailingIsLiteral))
            .ShouldBe(("opus", true));
    }

    // DQ-120, DQ-121, DQ-139: Safety's sentence.

    [Fact]
    public void Safety_with_unreadable_files_says_it_cannot_say() =>
        AgentsViewModel.SentenceForScripts(null, unknown: true)
            .ShouldBe("An imported skill can carry code. Saffron couldn't read all of this one's files, so it can't say whether it has any.");

    [Fact]
    public void Safety_switched_off_adds_that_its_scripts_run_without_asking() =>
        AgentsViewModel.SentenceForScripts(["scripts/a.sh", "scripts/b.py", "bin/c"], asks: false)
            .ShouldBe("An imported skill can carry code. This one has 3: scripts/a.sh and 2 more. Its scripts run without asking.");

    [Fact]
    public async Task Safetys_sentence_draws_the_code_files_path_on_its_own()
    {
        Threads.SkillFolders[Caveman] = Threads.SkillFolders[Caveman] with { Scripts = ["scripts/count.py"] };
        await ShowAsync();

        _harness.Ui.Run(() => (Agents.ScriptsLead, Agents.ScriptsPath, Agents.ScriptsTail))
            .ShouldBe(("An imported skill can carry code. This one has one: ", "scripts/count.py", "."));
    }

    // DQ-116: From a Git address.

    [Fact]
    public async Task While_the_address_is_fetched_the_boxes_are_read_only_and_Import_reads_Fetching()
    {
        Threads.GitPreviewGate = new TaskCompletionSource();
        await ShowAsync();
        _harness.Ui.Post(() => Agents.ShowGitAddressCommand.Execute(null));
        _harness.Ui.Post(() => Agents.GitAddress = "https://github.com/acme/skills");

        _harness.Ui.Post(() => Agents.ConfirmGitImportCommand.Execute(null));
        await _harness.Ui.Until(() => Agents.IsFetchingGit);

        _harness.Ui.Run(() => (Agents.IsEnteringGitAddress, Agents.GitBoxesReadOnly, Agents.GitImportLabel)).ShouldBe((true, true, "Fetching…"));
        Threads.GitPreviewGate.SetResult();
    }

    [Fact]
    public async Task Cancel_while_fetching_stops_the_fetch_and_keeps_what_was_typed()
    {
        Threads.GitPreviewGate = new TaskCompletionSource();
        await ShowAsync();
        _harness.Ui.Post(() => Agents.ShowGitAddressCommand.Execute(null));
        _harness.Ui.Post(() => Agents.GitAddress = "https://github.com/acme/skills");
        _harness.Ui.Post(() => Agents.ConfirmGitImportCommand.Execute(null));
        await _harness.Ui.Until(() => Agents.IsFetchingGit);

        _harness.Ui.Post(() => Agents.CancelGitAddressCommand.Execute(null));
        await _harness.Ui.Until(() => !Agents.IsFetchingGit);

        (Threads.GitPreviewCancelled, _harness.Dialogs.Current).ShouldBe((true, null));
        _harness.Ui.Run(() => (Agents.IsEnteringGitAddress, Agents.GitAddress)).ShouldBe((true, "https://github.com/acme/skills"));
    }

    [Fact]
    public async Task A_refused_address_keeps_the_boxes_and_what_was_typed()
    {
        Threads.ImportPreview = new ImportRefused(ImportRefusal.FolderUnreadable, "Only public https addresses can be imported.");
        await ShowAsync();
        _harness.Ui.Post(() => Agents.ShowGitAddressCommand.Execute(null));
        _harness.Ui.Post(() => Agents.GitAddress = "git@github.com:acme/skills");

        Task importing = _harness.Ui.RunAsync(() => Agents.ConfirmGitImportCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await importing;

        _harness.Ui.Run(() => (Agents.IsEnteringGitAddress, Agents.IsFetchingGit, Agents.GitAddress)).ShouldBe((true, false, "git@github.com:acme/skills"));
    }

    [Fact]
    public async Task Choosing_From_a_file_closes_the_Git_item()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.ShowGitAddressCommand.Execute(null));

        await _harness.Ui.RunAsync(() => Agents.ImportFromFileCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => Agents.IsEnteringGitAddress).ShouldBeFalse();
    }

    private async Task FetchingAsync()
    {
        Threads.ImportPreview = new ImportPreview("p1", "skills", ImportTarget.Project, "saffron", [], ["caveman"], [], 0);
        Threads.GitPreviewGate = new TaskCompletionSource();
        await ShowAsync();
        _harness.Ui.Post(() => Agents.ShowGitAddressCommand.Execute(null));
        _harness.Ui.Post(() => Agents.GitAddress = "https://github.com/acme/skills");
        _harness.Ui.Post(() => Agents.ConfirmGitImportCommand.Execute(null));
        await _harness.Ui.Until(() => Agents.IsFetchingGit);
    }

    /// <summary>Review of feature 0015, Minor 4: the fetch ends first, so the chooser opens.</summary>
    [Fact]
    public async Task From_a_file_during_a_fetch_waits_for_it_to_end_then_opens_the_chooser()
    {
        // The fetch ends only when the gate opens, after From a file was chosen: the order a slow fetch gives.
        Threads.GitPreviewIgnoresCancel = true;
        await FetchingAsync();
        Task fromFile = _harness.Ui.RunAsync(() => Agents.ImportFromFileCommand.ExecuteAsync(null));
        _harness.Ui.Run(() => Agents.IsEnteringGitAddress).ShouldBeFalse();

        Threads.GitPreviewGate!.SetResult();
        await fromFile;

        _harness.Folders.Opened.ShouldBe(1);
        _harness.Dialogs.Current.ShouldBeNull();
    }

    /// <summary>Infosec of feature 0015, I-2: leaving the destination stops a fetch on its way.</summary>
    [Fact]
    public async Task Leaving_the_destination_stops_a_fetch()
    {
        await FetchingAsync();

        _harness.Ui.Post(() => Agents.Hide());

        await _harness.Ui.Until(() => !Agents.IsFetchingGit);
        Threads.GitPreviewCancelled.ShouldBeTrue();
    }

    /// <summary>Infosec of feature 0015, I-1: a preview made after Cancel is let go, never shown.</summary>
    [Fact]
    public async Task A_preview_made_after_Cancel_is_discarded_and_not_shown()
    {
        Threads.GitPreviewIgnoresCancel = true;
        await FetchingAsync();
        _harness.Ui.Post(() => Agents.CancelGitAddressCommand.Execute(null));

        Threads.GitPreviewGate!.SetResult();
        await _harness.Ui.Until(() => !Agents.IsFetchingGit);

        _harness.Dialogs.Current.ShouldBeNull();
        Threads.DiscardedImports.ShouldBe(["p1"]);
        _harness.Ui.Run(() => Agents.IsEnteringGitAddress).ShouldBeTrue();
    }

    // DQ-128: a change on disk while there are unsaved changes.

    private async Task ChangedOnDiskWithChangesAsync()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "Mine.\n");
        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk);
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.Line == SaveLine.ChangedOnDisk);
        Threads.SaveResult = null;
    }

    [Fact]
    public async Task A_change_on_disk_with_unsaved_changes_offers_Save_mine_over_it_and_Reload()
    {
        await ChangedOnDiskWithChangesAsync();

        _harness.Ui.Run(() => (Agents.ChangedOnDiskSentence, Agents.ShowsKeepMine, Agents.ReloadLabel, Agents.ShowsSave, Agents.ShowsDiscard))
            .ShouldBe(("The file changed on disk, and you have unsaved changes here.", true, "Reload…", false, false));
    }

    [Fact]
    public async Task Save_mine_over_it_saves_the_text_over_the_version_now_on_disk()
    {
        await ChangedOnDiskWithChangesAsync();
        string mine = _harness.Ui.Run(() => Agents.Text);
        Threads.DefinitionFiles[Caveman] = Threads.DefinitionFiles[Caveman] with { Text = "Theirs.\n", Version = "on-disk" };

        await _harness.Ui.RunAsync(() => Agents.KeepMineCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.Line == SaveLine.Saved);

        Threads.DefinitionSaves[^1].ShouldBe((Place, Caveman, mine, "on-disk"));
    }

    /// <summary>Review of feature 0015, suggestion: the save path does not make a file, so a deleted one says it is gone.</summary>
    [Fact]
    public async Task Save_mine_over_a_file_deleted_on_disk_says_it_is_gone()
    {
        await ChangedOnDiskWithChangesAsync();
        Threads.DefinitionFiles.Remove(Caveman);
        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.Gone);

        await _harness.Ui.RunAsync(() => Agents.KeepMineCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => (Agents.Line, Agents.Status)).ShouldBe((SaveLine.Refused, "Not saved: the file is no longer there."));
    }

    [Fact]
    public async Task Reload_with_unsaved_changes_asks_first_with_Cancel_focused()
    {
        await ChangedOnDiskWithChangesAsync();

        _harness.Ui.Post(() => Agents.ReloadCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        DialogRequest dialog = _harness.Dialogs.Current!;
        (dialog.Title, dialog.FocusedButton, dialog.CancelButton).ShouldBe(("Reload and lose your changes?", 0, 0));
        dialog.Body.ShouldBe([new DialogRun("SKILL.md", DialogRunStyle.Literal), new DialogRun(" changed on disk. Reloading shows that version, and the changes you made here are gone.")]);
        dialog.Buttons.Select(button => (button.Text, button.Kind)).ShouldBe([("Cancel", DialogButtonKind.Ghost), ("Reload", DialogButtonKind.Danger)]);
    }

    [Fact]
    public async Task Reload_answered_shows_the_version_on_disk()
    {
        await ChangedOnDiskWithChangesAsync();
        Threads.DefinitionFiles[Caveman] = Threads.DefinitionFiles[Caveman] with { Text = "Theirs.\n", Version = "on-disk" };

        _harness.Ui.Post(() => Agents.ReloadCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));

        await _harness.Ui.Until(() => Agents.Text == "Theirs.\n");
        _harness.Ui.Run(() => Agents.Line).ShouldBe(SaveLine.Saved);
    }

    [Fact]
    public async Task Reload_cancelled_keeps_the_changes()
    {
        await ChangedOnDiskWithChangesAsync();
        string mine = _harness.Ui.Run(() => Agents.Text);

        Task reloading = _harness.Ui.RunAsync(() => Agents.ReloadCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await reloading;

        _harness.Ui.Run(() => (Agents.Text, Agents.Line)).ShouldBe((mine, SaveLine.ChangedOnDisk));
    }

    [Fact]
    public async Task Without_unsaved_changes_Reload_acts_at_once()
    {
        await ChangedOnDiskWithChangesAsync();
        _harness.Ui.Post(() => Agents.DiscardCommand.Execute(null));
        await _harness.Ui.Until(() => !Agents.IsDirty);
        Threads.DefinitionFiles[Caveman] = Threads.DefinitionFiles[Caveman] with { Text = "Theirs.\n", Version = "on-disk" };

        _harness.Ui.Run(() => (Agents.ChangedOnDiskSentence, Agents.ReloadLabel)).ShouldBe((AgentsViewModel.ChangedOnDisk, "Reload"));
        _harness.Ui.Post(() => Agents.ReloadCommand.Execute(null));

        await _harness.Ui.Until(() => Agents.Text == "Theirs.\n");
        _harness.Dialogs.Current.ShouldBeNull();
    }

    // DQ-133: an import that stopped part way.

    [Fact]
    public void An_import_that_stopped_part_way_is_titled_so() =>
        ImportSentences.PartialDialog(new ImportPartial(["a"], []), ImportTarget.Project).Title.ShouldBe("The import stopped part way");

    private sealed class Chrome : Saffron.Contracts.Windowing.IWindowChrome
    {
        public bool DrawsWindowControls => true;

        public void Minimise()
        {
        }

        public void ToggleMaximise()
        {
        }

        public void Close()
        {
        }
    }
}
