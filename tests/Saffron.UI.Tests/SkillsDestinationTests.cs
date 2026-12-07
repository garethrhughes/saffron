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
/// their subfolders, each opening in the same editor and saving into its own file; Add a file; New agent and New skill.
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
        _harness.Ui.Post(() => Agents.OpenWhenShown(open ?? Caveman));
        RailItem item = _harness.Ui.Run(() => _shell.Destinations.Single(entry => entry.Destination == RailDestination.AgentsAndSkills));
        _harness.Ui.Post(() => item.SelectCommand.Execute(item));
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

        _harness.Ui.Run(() => (Agents.IsSkill, Agents.Name, Agents.ShownPath)).ShouldBe((true, "caveman", ".saffron/skills/caveman/"));
        _harness.Ui.Run(() => Agents.SkillFiles.Select(row => row.Path).ToList()).ShouldBe(["SKILL.md", "SOURCE.md"]);
        _harness.Ui.Run(() => Agents.SkillFiles.Single(row => row.IsSelected).Path).ShouldBe("SKILL.md");
        _harness.Ui.Run(() => Agents.CarriedBy.ToList()).ShouldBe(["developer", "reviewer"]);
        _harness.Ui.Run(() => Agents.Text).ShouldContain("Each file in the skill opens here as text and saves into that folder.");
        _harness.Ui.Run(() => Agents.CanTry).ShouldBeFalse();
    }

    [Fact]
    public async Task A_file_in_a_subfolder_opens_in_the_same_editor_and_saves_into_its_own_file()
    {
        AddFile("references/levels.md", SkillFileKind.Text, "Lite, full, ultra.\n");
        await ShowAsync();
        SkillFileRowViewModel levels = _harness.Ui.Run(() => Agents.SkillFiles.Single(row => row.Path == "references/levels.md"));

        _harness.Ui.Post(() => levels.SelectCommand.Execute(levels));
        await _harness.Ui.Until(() => Agents.Text == "Lite, full, ultra.\n");
        _harness.Ui.Run(() => (Agents.EditorLabel, levels.IsSelected, Agents.Name, Agents.ShownPath)).ShouldBe(("references/levels.md", true, "caveman", ".saffron/skills/caveman/"));

        _harness.Ui.Post(() => Agents.Text = "Lite and full.\n");
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => Threads.SkillFileSaves.ToList()).ShouldBe([(new ProjectSource("saffron"), Caveman, "references/levels.md", "Lite and full.\n", "v-references/levels.md")]);
        Threads.DefinitionSaves.ShouldBeEmpty();
        _harness.Ui.Run(() => Agents.IsDirty).ShouldBeFalse();
    }

    [Fact]
    public async Task SKILL_md_saves_as_the_skills_definition()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.Text += "More.\n");
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));

        Threads.DefinitionSaves.ShouldHaveSingleItem().Ref.ShouldBe(Caveman);
        Threads.SkillFileSaves.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SkillFileKind.Binary, "Not text: Saffron opens text files only.")]
    [InlineData(SkillFileKind.TooLarge, "Larger than 256 KiB: too large to open here.")]
    [InlineData(SkillFileKind.Unreadable, "Saffron can't open this file: it's a link, a folder it can't read, not a regular file, or its name has a hidden character or a colon, or ends in a dot or a space.")]
    public async Task A_file_that_is_not_text_says_so_and_does_not_open(SkillFileKind kind, string sentence)
    {
        AddFile("scripts/logo.png", kind);
        await ShowAsync();
        SkillFileRowViewModel logo = _harness.Ui.Run(() => Agents.SkillFiles.Single(row => row.Path == "scripts/logo.png"));

        _harness.Ui.Run(() => (logo.CanOpen, logo.Why)).ShouldBe((false, sentence));
        _harness.Ui.Run(() => logo.Note).ShouldNotBeEmpty();
        _harness.Ui.Post(() => logo.SelectCommand.Execute(logo));

        _harness.Ui.Run(() => Agents.SkillFiles.Single(row => row.IsSelected).Path).ShouldBe("SKILL.md");
        _harness.Ui.Run(() => Agents.EditorLabel).ShouldBe("SKILL.md");
    }

    [Fact]
    public async Task Moving_to_another_file_with_changes_asks_first()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "Unsaved.\n");
        SkillFileRowViewModel source = _harness.Ui.Run(() => Agents.SkillFiles.Single(row => row.Path == "SOURCE.md"));

        _harness.Ui.Post(() => source.SelectCommand.Execute(source));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Body[0].ShouldBe(new DialogRun("SKILL.md", DialogRunStyle.Strong));
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));

        await _harness.Ui.Until(() => Agents.EditorLabel == "SOURCE.md");
        _harness.Ui.Run(() => Agents.Text).ShouldBe("Imported from a folder.\n");
    }

    [Fact]
    public async Task Add_a_file_takes_a_path_makes_it_in_the_skill_and_opens_it()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Run(() => Agents.IsAddingFile).ShouldBeTrue();
        _harness.Ui.Post(() => Agents.NewFilePath = "references/notes.md");
        await _harness.Ui.RunAsync(() => Agents.ConfirmAddFileCommand.ExecuteAsync(null));

        Threads.SkillFileAdds.ShouldBe([(new ProjectSource("saffron"), Caveman, "references/notes.md")]);
        await _harness.Ui.Until(() => Agents.EditorLabel == "references/notes.md");
        _harness.Ui.Run(() => Agents.IsAddingFile).ShouldBeFalse();
        _harness.Ui.Run(() => Agents.SkillFiles.Select(row => row.Path).ToList()).ShouldContain("references/notes.md");
    }

    [Fact]
    public async Task A_file_that_cannot_be_added_says_why_under_the_path()
    {
        await ShowAsync();
        Threads.AddSkillFileResult = new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken);

        _harness.Ui.Post(() => Agents.AddFileCommand.Execute(null));
        _harness.Ui.Post(() => Agents.NewFilePath = "SOURCE.md");
        await _harness.Ui.RunAsync(() => Agents.ConfirmAddFileCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => (Agents.IsAddingFile, Agents.AddFileStatus)).ShouldBe((true, "A file of that name is already there."));
        _harness.Ui.Post(() => Agents.CancelAddFileCommand.Execute(null));
        _harness.Ui.Run(() => (Agents.IsAddingFile, Agents.AddFileStatus)).ShouldBe((false, string.Empty));
    }

    [Fact]
    public async Task New_skill_makes_a_skill_and_opens_it_without_asking()
    {
        await ShowAsync();
        DefinitionRef made = new(DefinitionKind.Skill, "new-skill", AgentOrigin.Project);
        Threads.NewSkillResult = new DefinitionSaved(made, "v1");
        Threads.Definitions = Threads.Definitions with { Skills = [.. Threads.Definitions.Skills, new DefinitionRow(made, null, null)] };
        Threads.DefinitionFiles[made] = new DefinitionDocument(made, ".saffron/skills/new-skill/SKILL.md", "---\nname: new-skill\n---\n", "v1", null, "SKILL.md");
        Threads.SkillFolders[made] = new SkillFolder(made, ".saffron/skills/new-skill/", [new SkillFileRow("SKILL.md", SkillFileKind.Text)], []);

        // Each section owns its New button (delta 2026-12-07, added after review): New skill ends the Skills list.
        _harness.Ui.Post(() => Agents.NewSkillCommand.Execute(null));

        await _harness.Ui.Until(() => Agents.Name == "new-skill");
        _harness.Dialogs.Current.ShouldBeNull();
        Threads.NewDefinitions.ShouldBe(["skill"]);
        _harness.Ui.Run(() => Agents.IsSkill).ShouldBeTrue();
        _harness.Ui.Run(() => Agents.CarriedBy.ToList()).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_section_headings_count_their_rows()
    {
        await ShowAsync();

        (string shownAgents, int agentRows) = _harness.Ui.Run(() => (Agents.AgentCount, Agents.Agents.Count));
        shownAgents.ShouldBe(agentRows.ToString(System.Globalization.CultureInfo.InvariantCulture));
        (string shownSkills, int skillRows) = _harness.Ui.Run(() => (Agents.SkillCount, Agents.Skills.Count));
        shownSkills.ShouldBe(skillRows.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _harness.Ui.Run(() => Agents.SkillsHeading).ShouldBe($"Skills, {Agents.Skills.Count}");
    }

    [Fact]
    public async Task From_a_folder_on_the_skills_page_runs_the_import()
    {
        await ShowAsync();
        _harness.Folders.Answer = "/home/someone/downloads/caveman-main";
        Threads.ImportPreview = new ImportPreview("p1", "caveman-main", ImportTarget.Project, "saffron", [], ["caveman"], [], 0);

        Task import = _harness.Ui.RunAsync(() => Agents.ImportCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Title.ShouldBe("Import a skill");
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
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
