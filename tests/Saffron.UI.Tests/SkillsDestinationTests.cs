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
/// Feature 0011 (slice 3e): a skill's page on the Agents and skills destination, against the Skills fixture: its files with
/// their subfolders, each opening in the same editor and saving into its own file; Add a file; New agent or skill.
/// </summary>
// Shares EditorTextReplacementTests' collection: those tests set the static switch the Agents view model reads.
[Collection(nameof(EditorTextReplacementTests))]
public sealed class SkillsDestinationTests : IDisposable
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.Skills)!);

    private readonly ShellViewModel _shell = new(new Chrome(), new TestKeyboard());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeThreadService Threads => _harness.World.Threads;

    private AgentsViewModel Agents => _shell.Agents!;

    private static readonly DefinitionRef Caveman = Fixtures.OpenSkill;

    public void Dispose() => _harness.Dispose();

    private async Task ShowAsync(DefinitionRef? open = null)
    {
        AppSession session = new(_harness.World.Host, _harness.Ui, _shell, () =>
            new SessionViewModels(_harness.Providers, new WorkspaceViewModel(_harness.World.Workspace, _harness.Services, _harness.Folders), new SettingsViewModel(_harness.Providers)));
        await session.StartAsync(Token);
        await _harness.Ui.Until(() => _shell.Workspace?.CurrentPlace is ProjectSource);
        Agents.OpenWhenShown(open ?? Caveman);
        RailItem item = _shell.Destinations.Single(entry => entry.Destination == RailDestination.AgentsAndSkills);
        item.SelectCommand.Execute(item);
        await _harness.Ui.Until(() => Agents.Document is not null && (!Agents.IsSkill || Agents.SkillFiles.Count > 0));
    }

    private void AddFile(string path, SkillFileKind kind, string text = "")
    {
        SkillFolder folder = Threads.SkillFolders[Caveman];
        Threads.SkillFolders[Caveman] = folder with { Files = [.. folder.Files, new SkillFileRow(path, kind)] };
        if (kind == SkillFileKind.Text)
        {
            Threads.SkillFiles[(Caveman, path)] = new DefinitionDocument(Caveman, folder.ShownPath + path, text, "v-" + path, null, path);
        }
    }

    [Fact]
    public async Task A_skill_shows_its_folder_its_files_and_the_agents_that_carry_it_with_SKILL_md_open()
    {
        await ShowAsync();

        (Agents.IsSkill, Agents.Name, Agents.ShownPath).ShouldBe((true, "caveman", ".saffron/skills/caveman/"));
        Agents.SkillFiles.Select(row => row.Path).ShouldBe(["SKILL.md", "SOURCE.md"]);
        Agents.SkillFiles.Single(row => row.IsSelected).Path.ShouldBe("SKILL.md");
        Agents.CarriedBy.ShouldBe(["developer", "reviewer"]);
        Agents.Text.ShouldContain("Each file in the skill opens here as text and saves into that folder.");
        Agents.CanTry.ShouldBeFalse();
    }

    [Fact]
    public async Task A_file_in_a_subfolder_opens_in_the_same_editor_and_saves_into_its_own_file()
    {
        AddFile("references/levels.md", SkillFileKind.Text, "Lite, full, ultra.\n");
        await ShowAsync();
        SkillFileRowViewModel levels = Agents.SkillFiles.Single(row => row.Path == "references/levels.md");

        levels.SelectCommand.Execute(levels);
        await _harness.Ui.Until(() => Agents.Text == "Lite, full, ultra.\n");
        (Agents.EditorLabel, levels.IsSelected, Agents.Name, Agents.ShownPath).ShouldBe(("references/levels.md", true, "caveman", ".saffron/skills/caveman/"));

        Agents.Text = "Lite and full.\n";
        await Agents.SaveCommand.ExecuteAsync(null);

        Threads.SkillFileSaves.ShouldBe([(new ProjectSource("saffron"), Caveman, "references/levels.md", "Lite and full.\n", "v-references/levels.md")]);
        Threads.DefinitionSaves.ShouldBeEmpty();
        Agents.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task SKILL_md_saves_as_the_skills_definition()
    {
        await ShowAsync();

        Agents.Text += "More.\n";
        await Agents.SaveCommand.ExecuteAsync(null);

        Threads.DefinitionSaves.ShouldHaveSingleItem().Ref.ShouldBe(Caveman);
        Threads.SkillFileSaves.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SkillFileKind.Binary, "Not text: Saffron opens text files only.")]
    [InlineData(SkillFileKind.TooLarge, "Larger than 256 KiB: too large to open here.")]
    [InlineData(SkillFileKind.Unreadable, "Saffron can't open this file: it's a link, not a regular file, or its name has a hidden character.")]
    public async Task A_file_that_is_not_text_says_so_and_does_not_open(SkillFileKind kind, string sentence)
    {
        AddFile("scripts/logo.png", kind);
        await ShowAsync();
        SkillFileRowViewModel logo = Agents.SkillFiles.Single(row => row.Path == "scripts/logo.png");

        (logo.CanOpen, logo.Why).ShouldBe((false, sentence));
        logo.Note.ShouldNotBeEmpty();
        logo.SelectCommand.Execute(logo);

        Agents.SkillFiles.Single(row => row.IsSelected).Path.ShouldBe("SKILL.md");
        Agents.EditorLabel.ShouldBe("SKILL.md");
    }

    [Fact]
    public async Task Moving_to_another_file_with_changes_asks_first()
    {
        await ShowAsync();
        Agents.Text += "Unsaved.\n";
        SkillFileRowViewModel source = Agents.SkillFiles.Single(row => row.Path == "SOURCE.md");

        source.SelectCommand.Execute(source);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Body[0].ShouldBe(new DialogRun("SKILL.md", DialogRunStyle.Strong));
        _harness.Dialogs.Choose(1);

        await _harness.Ui.Until(() => Agents.EditorLabel == "SOURCE.md");
        Agents.Text.ShouldBe("Imported from a folder.\n");
    }

    [Fact]
    public async Task Add_a_file_takes_a_path_makes_it_in_the_skill_and_opens_it()
    {
        await ShowAsync();

        Agents.AddFileCommand.Execute(null);
        Agents.IsAddingFile.ShouldBeTrue();
        Agents.NewFilePath = "references/notes.md";
        await Agents.ConfirmAddFileCommand.ExecuteAsync(null);

        Threads.SkillFileAdds.ShouldBe([(new ProjectSource("saffron"), Caveman, "references/notes.md")]);
        await _harness.Ui.Until(() => Agents.EditorLabel == "references/notes.md");
        Agents.IsAddingFile.ShouldBeFalse();
        Agents.SkillFiles.Select(row => row.Path).ShouldContain("references/notes.md");
    }

    [Fact]
    public async Task A_file_that_cannot_be_added_says_why_under_the_path()
    {
        await ShowAsync();
        Threads.AddSkillFileResult = new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken);

        Agents.AddFileCommand.Execute(null);
        Agents.NewFilePath = "SOURCE.md";
        await Agents.ConfirmAddFileCommand.ExecuteAsync(null);

        (Agents.IsAddingFile, Agents.AddFileStatus).ShouldBe((true, "A file of that name is already there."));
        Agents.CancelAddFileCommand.Execute(null);
        (Agents.IsAddingFile, Agents.AddFileStatus).ShouldBe((false, string.Empty));
    }

    [Fact]
    public async Task New_agent_or_skill_offers_the_choice_and_Skill_makes_a_skill_and_opens_it()
    {
        await ShowAsync();
        DefinitionRef made = new(DefinitionKind.Skill, "new-skill", AgentOrigin.Project);
        Threads.NewSkillResult = new DefinitionSaved(made, "v1");
        Threads.Definitions = Threads.Definitions with { Skills = [.. Threads.Definitions.Skills, new DefinitionRow(made, null, null)] };
        Threads.DefinitionFiles[made] = new DefinitionDocument(made, ".saffron/skills/new-skill/SKILL.md", "---\nname: new-skill\n---\n", "v1", null, "SKILL.md");
        Threads.SkillFolders[made] = new SkillFolder(made, ".saffron/skills/new-skill/", [new SkillFileRow("SKILL.md", SkillFileKind.Text)], []);

        Agents.NewDefinitionCommand.Execute(null);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        DialogRequest dialog = _harness.Dialogs.Current!;
        dialog.Title.ShouldBe("New agent or skill");
        dialog.Buttons.Select(button => button.Text).ShouldBe(["Cancel", "Skill", "Agent"]);
        _harness.Dialogs.Choose(1);

        await _harness.Ui.Until(() => Agents.Name == "new-skill");
        Threads.NewDefinitions.ShouldBe(["skill"]);
        Agents.IsSkill.ShouldBeTrue();
        Agents.CarriedBy.ShouldBeEmpty();
    }

    [Fact]
    public async Task New_agent_or_skill_Cancel_makes_nothing()
    {
        await ShowAsync();

        Agents.NewDefinitionCommand.Execute(null);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Choose(0);

        await _harness.Ui.Until(() => _harness.Dialogs.Current is null);
        Threads.NewDefinitions.ShouldBeEmpty();
    }

    [Fact]
    public async Task From_a_folder_on_the_skills_page_runs_the_import()
    {
        await ShowAsync();
        _harness.Folders.Answer = "/home/someone/downloads/caveman-main";
        Threads.ImportPreview = new ImportPreview("p1", "caveman-main", ImportTarget.Project, "saffron", [], ["caveman"], [], 0);

        Task import = Agents.ImportCommand.ExecuteAsync(null);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Title.ShouldBe("Import a skill");
        _harness.Dialogs.Choose(1);
        await import;

        Threads.Imports.ShouldBe([("p1", false)]);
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
