using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Agents;
using Saffron.UI.Controls;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Tests.Support;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0012 (slice 3e step 2): the skills manager on a skill's page, against the Skills fixture: Duplicate, Export, the
/// Add chip, From a file, From a Git address, where it came from with Import again, and Safety's switch.
/// </summary>
[Collection(nameof(EditorTextReplacementTests))]
public sealed class SkillsManagerDestinationTests : IDisposable
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.Skills)!);

    private readonly ShellViewModel _shell = new(new Chrome(), new TestKeyboard());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeThreadService Threads => _harness.World.Threads;

    private AgentsViewModel Agents => _shell.Agents!;

    private static readonly DefinitionRef Caveman = Fixtures.OpenSkill;

    private static readonly ProjectSource Place = new("saffron");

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

    [Fact]
    public async Task The_page_shows_where_it_came_from_Import_again_and_Safety_on_with_the_Add_chip_last()
    {
        await ShowAsync();

        _harness.Ui.Post(() => (Agents.HasOrigin, Agents.OriginText, Agents.CanImportAgain).ShouldBe((true, "[WHERE IT WAS IMPORTED FROM]", true)));
        _harness.Ui.Post(() => (Agents.AsksBeforeScripts, Agents.ScriptsSentence).ShouldBe((true, "An imported skill can carry code. This one has none.")));
        _harness.Ui.Post(() => Agents.CarrierChips.Select(chip => (chip.Name, chip.IsAdd)).ShouldBe([("developer", false), ("reviewer", false), ("Add", true)]));
    }

    [Fact]
    public async Task A_skill_no_import_wrote_says_so_and_offers_no_Import_again()
    {
        Threads.SkillFolders[Caveman] = Threads.SkillFolders[Caveman] with { Origin = null };
        await ShowAsync();

        _harness.Ui.Post(() => (Agents.HasOrigin, Agents.ShowsNotImported, Agents.CanImportAgain).ShouldBe((false, true, false)));
    }

    [Theory]
    [InlineData(SkillSourceKind.Git, "github.com/someone/skills", "skills/caveman", "0123456789abcdef", "github.com/someone/skills · skills/caveman @ 0123456")]
    [InlineData(SkillSourceKind.File, "~/Downloads/caveman.skill", null, null, "~/Downloads/caveman.skill")]
    public void The_origin_is_shown_as_the_user_knows_it(SkillSourceKind kind, string source, string? folder, string? commit, string shown) =>
        AgentsViewModel.ShownOrigin(new SkillOrigin(kind, source, folder, commit, CanImportAgain: true)).ShouldBe(shown);

    [Theory]
    [InlineData(new string[0], "An imported skill can carry code. This one has none.")]
    [InlineData(new[] { "scripts/count.py" }, "An imported skill can carry code. This one has one: scripts/count.py.")]
    [InlineData(new[] { "scripts/a.sh", "scripts/b.py", "bin/c" }, "An imported skill can carry code. This one has 3: scripts/a.sh and 2 more.")]
    public void Safetys_sentence_names_the_skills_code(string[] scripts, string sentence) =>
        AgentsViewModel.SentenceForScripts(scripts).ShouldBe(sentence);

    /// <summary>Review 0001, 3e step 2 m-3: a skill whose files could not all be read never says it has no code.</summary>
    [Fact]
    public async Task A_skill_whose_files_could_not_be_read_does_not_say_it_has_no_code()
    {
        Threads.SkillFolders[Caveman] = Threads.SkillFolders[Caveman] with { Scripts = null, ScriptsUnknown = true };
        await ShowAsync();

        _harness.Ui.Post(() => Agents.ScriptsSentence.ShouldBe("An imported skill can carry code. Saffron couldn't read all of this one's files, so it can't say whether this one has any."));
    }

    /// <summary>Review 0001, 3e step 2 m-4: a second click while Duplicate is on its way does not make a second copy.</summary>
    [Fact]
    public async Task Duplicate_clicked_twice_makes_one_copy()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Threads.DuplicateGate = gate.Task;
        await ShowAsync();

        // As ContentButton clicks: only while the command can run.
        for (int click = 0; click < 2; click++)
        {
            if (Agents.DuplicateCommand.CanExecute(null))
            {
                _harness.Ui.Post(() => Agents.DuplicateCommand.Execute(null));
            }
        }

        gate.SetResult();

        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        Threads.Duplicates.ShouldBe([Caveman]);
    }

    [Fact]
    public async Task The_switch_writes_the_skills_setting_and_shows_it()
    {
        await ShowAsync();

        await _harness.Ui.RunAsync(() => Agents.ToggleScriptsCommand.ExecuteAsync(null));

        Threads.ScriptsSettings.ShouldBe([(Caveman, false)]);
        await _harness.Ui.Until(() => !Agents.AsksBeforeScripts);
        _harness.Ui.Post(() => Agents.ScriptsSwitchState.ShouldBe("Off"));
    }

    [Fact]
    public async Task The_switch_waits_while_the_file_has_unsaved_changes()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "More.\n");

        await _harness.Ui.RunAsync(() => Agents.ToggleScriptsCommand.ExecuteAsync(null));

        Threads.ScriptsSettings.ShouldBeEmpty();
        _harness.Ui.Run(() => Agents.Status).ShouldBe(AgentsViewModel.TryWhileUnsaved);
    }

    [Fact]
    public async Task The_Add_chip_lists_the_agents_that_could_carry_it_and_adding_one_shows_its_chip()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.CarrierChips[^1].Command!.Execute(null));
        await _harness.Ui.Until(() => Agents.IsCarrierMenuOpen);
        PopoverItem architect = _harness.Ui.Run(() => Agents.CarrierMenu.Shown.Single());
        architect.Label.ShouldBe("architect");
        architect.Command!.Execute(null);

        await _harness.Ui.Until(() => Agents.CarriedBy.Contains("architect"));
        Threads.Carries.ShouldBe([(Caveman, "architect")]);
        _harness.Ui.Post(() => Agents.IsCarrierMenuOpen.ShouldBeFalse());
    }

    [Fact]
    public async Task With_every_agent_carrying_it_the_Add_chip_says_so()
    {
        Threads.SkillFolders[Caveman] = Threads.SkillFolders[Caveman] with { CanCarry = null };
        await ShowAsync();

        _harness.Ui.Post(() => Agents.CarrierChips[^1].Command!.Execute(null));
        await _harness.Ui.Until(() => Agents.IsCarrierMenuOpen);

        PopoverItem only = _harness.Ui.Run(() => Agents.CarrierMenu.Shown.Single());
        (only.Label, only.IsEnabled).ShouldBe((AgentsViewModel.EveryAgentCarries, false));
    }

    [Fact]
    public async Task Export_suggests_the_skills_name_and_says_what_it_wrote()
    {
        _harness.Folders.SaveAnswer = "/home/someone/caveman.zip";
        await ShowAsync();

        Task exporting = _harness.Ui.RunAsync(() => Agents.ExportCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        _harness.Folders.Suggested.ShouldBe(["caveman.zip"]);
        Threads.Exports.ShouldBe([(Place, Caveman, "/home/someone/caveman.zip")]);
        _harness.Dialogs.Current!.Title.ShouldBe(AgentsViewModel.ExportedTitle);
        _harness.Dialogs.Current.Body.ShouldBe([new DialogRun("Saffron wrote "), new DialogRun("~/caveman.zip", DialogRunStyle.Literal), new DialogRun(".")]);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await exporting;
    }

    [Fact]
    public async Task Export_cancelled_in_the_chooser_writes_nothing()
    {
        await ShowAsync();

        await _harness.Ui.RunAsync(() => Agents.ExportCommand.ExecuteAsync(null));

        Threads.Exports.ShouldBeEmpty();
    }

    /// <summary>Review of the 0001 fixes, item 4: as New skill (3d m2), a copy not made says why in a dialog, not on the open skill's line.</summary>
    [Fact]
    public async Task A_duplicate_not_made_says_why_in_a_dialog_and_leaves_the_open_skills_line_alone()
    {
        Threads.DuplicateResult = new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken);
        await ShowAsync();

        _harness.Ui.Post(() => Agents.DuplicateCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null || Agents.HasStatus);

        _harness.Ui.Run(() => Agents.Status).ShouldBeEmpty();
        DialogRequest dialog = _harness.Dialogs.Current.ShouldNotBeNull();
        dialog.Title.ShouldBe(AgentsViewModel.DuplicateNotMadeTitle);
        dialog.Body.ShouldBe([new DialogRun("Not saved: a skill of that name is already there.")]);
    }

    [Fact]
    public async Task Duplicate_opens_the_copy()
    {
        DefinitionRef copy = Caveman with { Name = "caveman-copy" };
        Threads.DuplicateResult = new DefinitionSaved(copy, "1");
        Threads.Definitions = Threads.Definitions with { Skills = [.. Threads.Definitions.Skills, new DefinitionRow(copy, null, null)] };
        Threads.DefinitionFiles[copy] = Threads.DefinitionFiles[Caveman] with { Ref = copy };
        Threads.SkillFolders[copy] = Threads.SkillFolders[Caveman] with { Ref = copy, Origin = null };
        await ShowAsync();

        _harness.Ui.Post(() => Agents.DuplicateCommand.Execute(null));

        await _harness.Ui.Until(() => Agents.Document?.Ref == copy);
        Threads.Duplicates.ShouldBe([Caveman]);
    }

    [Fact]
    public async Task From_a_file_previews_the_package_chosen()
    {
        _harness.Folders.FileAnswer = "/home/someone/caveman.skill";
        await ShowAsync();

        Task importing = _harness.Ui.RunAsync(() => Agents.ImportFromFileCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        Threads.PackagePreviews.ShouldBe([(Place, "/home/someone/caveman.skill")]);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await importing;
    }

    [Fact]
    public async Task A_refused_package_says_why_in_the_skills_dialog()
    {
        _harness.Folders.FileAnswer = "/home/someone/evil.zip";
        Threads.ImportPreview = new ImportRefused(ImportRefusal.FolderUnreadable, "The package has a link, a device or a pipe: x.");
        await ShowAsync();

        Task importing = _harness.Ui.RunAsync(() => Agents.ImportFromFileCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        _harness.Dialogs.Current!.Title.ShouldBe("Import a skill");
        _harness.Dialogs.Current.Body.ShouldBe([new DialogRun("The package has a link, a device or a pipe: x.")]);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await importing;
    }

    [Fact]
    public async Task From_a_Git_address_opens_the_boxes_and_Enter_previews_the_address_and_folder()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.ShowGitAddressCommand.Execute(null));
        _harness.Ui.Post(() => Agents.IsEnteringGitAddress.ShouldBeTrue());
        _harness.Ui.Post(() => Agents.ConfirmGitImportCommand.CanExecute(null).ShouldBeFalse());
        _harness.Ui.Post(() => Agents.GitAddress = " https://github.com/someone/skills ");
        _harness.Ui.Post(() => Agents.GitFolder = "skills/caveman");
        Task importing = _harness.Ui.RunAsync(() => Agents.ConfirmGitImportCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        Threads.GitPreviews.ShouldBe([(Place, "https://github.com/someone/skills", "skills/caveman")]);
        _harness.Ui.Post(() => Agents.IsEnteringGitAddress.ShouldBeFalse());
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await importing;
    }

    [Fact]
    public async Task Import_again_previews_from_the_skills_own_source()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.ImportAgainCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        Threads.ImportAgainPreviews.ShouldBe([(Place, Caveman)]);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
    }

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
