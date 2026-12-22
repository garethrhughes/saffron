using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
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

/// <summary>Feature 0010 (slice 3d): the Agents and skills destination, against the Agents fixture (AC-1 to AC-8).</summary>
// Shares EditorTextReplacementTests' collection: those tests set the static switch the Agents view model reads.
[Collection(nameof(EditorTextReplacementTests))]
public sealed class AgentsDestinationTests : IDisposable
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.Agents)!);

    private readonly ShellViewModel _shell = new(new Chrome(), new TestKeyboard());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeThreadService Threads => _harness.World.Threads;

    private AgentsViewModel Agents => _shell.Agents!;

    private static readonly DefinitionRef Developer = Fixtures.OpenDefinition;

    public void Dispose() => _harness.Dispose();

    private void Rail(RailDestination destination)
    {
        RailItem item = _harness.Ui.Run(() => _shell.Destinations.Single(entry => entry.Destination == destination));
        _harness.Ui.Post(() => item.SelectCommand.Execute(item));
    }

    private async Task ShowAsync()
    {
        AppSession session = new(_harness.World.Host, _harness.Ui, _shell, () =>
            new SessionViewModels(_harness.Providers, new WorkspaceViewModel(_harness.World.Workspace, _harness.Services, _harness.Folders), new SettingsViewModel(_harness.Providers)));
        await session.StartAsync(Token);
        await _harness.Ui.Until(() => _shell.Workspace?.CurrentPlace is ProjectSource);
        _harness.Ui.Post(() => Agents.OpenWhenShown(Developer));
        Rail(RailDestination.AgentsAndSkills);
        await _harness.Ui.Until(() => Agents.Document is not null);
    }

    [Fact]
    public async Task The_destination_lists_the_places_agents_and_skills_and_opens_the_file()
    {
        await ShowAsync();

        _harness.Ui.Run(() => _shell.ShowsAgents).ShouldBeTrue();
        _harness.Ui.Run(() => _shell.ShowsNotBuilt).ShouldBeFalse();
        _harness.Ui.Run(() => _shell.WindowTitle).ShouldBe("Agents and skills — " + ShellViewModel.AppName);
        Threads.DefinitionLists.ShouldContain(new ProjectSource("saffron"));
        _harness.Ui.Run(() => Agents.Agents.Select(row => (row.Name, row.Model)).Take(2).ToList()).ShouldBe([("architect", "opus"), ("developer", "sonnet")]);
        _harness.Ui.Run(() => Agents.Skills.Select(row => row.Name).ToList()).ShouldBe(["caveman", "ci-local"]);
        _harness.Ui.Run(() => Agents.Footer).ShouldBe("Saved under .saffron/ in the project, so they can be checked in.");
        _harness.Ui.Run(() => Agents.Name).ShouldBe("developer");
        _harness.Ui.Run(() => Agents.ShownPath).ShouldBe(".saffron/agents/developer.md");
        _harness.Ui.Run(() => Agents.Text).ShouldContain("[YOUR DEVELOPER AGENT'S INSTRUCTIONS]");
        _harness.Ui.Run(() => Agents.Agents.Single(row => row.IsSelected).Name).ShouldBe("developer");
        _harness.Ui.Run(() => (Agents.IsDirty, Agents.CanTry, Agents.SaveCommand.CanExecute(null))).ShouldBe((false, true, false));
    }

    [Fact]
    public async Task Save_sends_the_text_with_the_version_opened_and_a_refusal_is_said_under_the_editor()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        _harness.Ui.Run(() => (Agents.IsDirty, Agents.CanTry)).ShouldBe((true, false));
        _harness.Ui.Run(() => _harness.Keyboard.Press(AgentsViewModel.SaveChord)).ShouldBeTrue();
        await _harness.Ui.Until(() => !Agents.IsDirty);
        Threads.DefinitionSaves.ShouldHaveSingleItem().Version.ShouldBe("fixture");

        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk);

        // The save read the list again, and that read's post may still be on its way: the typing is done on the UI thread,
        // through the dispatcher, as the editor does it, so it is never at the same time as that post (feature 0014).
        _harness.Ui.Post(() => Agents.Text += "Again.\n");
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.HasStatus);
        _harness.Ui.Run(() => Agents.Status).ShouldBe(AgentsViewModel.ChangedOnDisk);
        _harness.Ui.Run(() => Agents.ShowsReload).ShouldBeTrue();
        _harness.Ui.Run(() => Agents.IsDirty).ShouldBeTrue();

        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "The name is missing.", 2);
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.Status.Contains("Line 2", StringComparison.Ordinal));
        _harness.Ui.Run(() => Agents.Status).ShouldBe("Not saved. Line 2: The name is missing.");
        _harness.Ui.Run(() => Agents.ShowsReload).ShouldBeFalse();
    }

    [Fact]
    public async Task The_AgentsMarkdown_fixture_opens_developer_with_its_third_line_edited_as_the_frame_draws()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.AgentsMarkdown)!);
        ThreadSource place = new ProjectSource("saffron");
        AgentsViewModel agents = new(harness.Services, () => place, (_, _) => Task.CompletedTask, _ => Task.FromResult(false));
        harness.Ui.Post(() => agents.OpenWhenShown(Developer, Fixtures.EditedDefinition(Fixtures.AgentsMarkdown)));

        await harness.Ui.RunAsync(() => agents.ShowAsync());
        await harness.Ui.Until(() => agents.IsDirty);
        harness.Time.Advance(AgentsViewModel.ChangedLinesDebounce);
        await harness.Ui.Until(() => agents.ChangedLines.Count > 0);

        harness.Ui.Run(() => agents.ChangedLines).ShouldBe([3]);
        harness.Ui.Run(() => agents.Line).ShouldBe(SaveLine.Unsaved);
        harness.Ui.Run(() => agents.Text.Split('\n').Length).ShouldBe(20);
        harness.Ui.Run(() => agents.Agents.Single(row => row.HasChanges).Name).ShouldBe("developer");
    }

    [Fact]
    public async Task A_clean_file_says_Saved_and_Save_is_not_available()
    {
        await ShowAsync();

        _harness.Ui.Run(() => (Agents.Line, Agents.ShowsDiscard, Agents.SaveCommand.CanExecute(null))).ShouldBe((SaveLine.Saved, false, false));
    }

    [Fact]
    public async Task Changes_show_Unsaved_changes_with_Discard_and_Save_and_the_rows_accent_dot()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");

        _harness.Ui.Run(() => (Agents.Line, Agents.ShowsDiscard, Agents.SaveCommand.CanExecute(null))).ShouldBe((SaveLine.Unsaved, true, true));
        _harness.Ui.Run(() => Agents.Agents.Single(row => row.Name == "developer").HasChanges).ShouldBeTrue();
        _harness.Ui.Run(() => Agents.Agents.Where(row => row.Name != "developer").ToList()).ShouldAllBe(row => !row.HasChanges);
    }

    [Fact]
    public async Task Try_in_a_thread_says_why_it_is_not_available_while_there_are_changes()
    {
        await ShowAsync();
        _harness.Ui.Run(() => Agents.TryTooltip).ShouldBeEmpty();

        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");

        _harness.Ui.Run(() => (Agents.CanTry, Agents.TryTooltip)).ShouldBe((false, "Save or discard your changes first."));
    }

    [Fact]
    public async Task Discard_puts_the_saved_text_back_without_asking()
    {
        await ShowAsync();
        string saved = _harness.Ui.Run(() => Agents.Text);
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");

        _harness.Ui.Post(() => Agents.DiscardCommand.Execute(null));

        _harness.Ui.Run(() => (Agents.Text, Agents.IsDirty, Agents.Line)).ShouldBe((saved, false, SaveLine.Saved));
        _harness.Dialogs.Current.ShouldBeNull();
        _harness.Ui.Run(() => Agents.Agents.ToList()).ShouldAllBe(row => !row.HasChanges);
    }

    [Fact]
    public async Task The_lines_changed_since_the_save_are_marked_for_the_gutter()
    {
        await ShowAsync();
        string[] lines = _harness.Ui.Run(() => Agents.Text.Split('\n'));
        lines[2] = lines[2] + " Edited.";

        _harness.Ui.Post(() => Agents.Text = string.Join('\n', lines));
        _harness.Time.Advance(AgentsViewModel.ChangedLinesDebounce);
        await _harness.Ui.Until(() => Agents.ChangedLines.Count > 0);

        _harness.Ui.Run(() => Agents.ChangedLines).ShouldBe([3]);
    }

    /// <summary>
    /// Infosec L-2 (2026-12-07 answers): the changed lines are not worked out on the UI thread at each keystroke. They are
    /// worked out once typing pauses, off it, and only the result is posted; an edit typed meanwhile replaces the one before.
    /// </summary>
    [Fact]
    public async Task The_changed_lines_are_worked_out_after_typing_pauses_and_only_applied_on_the_UI_thread()
    {
        await ShowAsync();
        string[] lines = _harness.Ui.Run(() => Agents.Text.Split('\n'));
        List<(IReadOnlyList<int> Lines, bool Posted)> applied = [];
        Agents.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AgentsViewModel.ChangedLines))
            {
                applied.Add((Agents.ChangedLines, _harness.Ui.IsPosting));
            }
        };

        lines[2] += " Edited.";
        _harness.Ui.Post(() => Agents.Text = string.Join('\n', lines));
        applied.ShouldBeEmpty();
        _harness.Time.Advance(AgentsViewModel.ChangedLinesDebounce / 2);
        lines[4] += " Edited too.";
        _harness.Ui.Post(() => Agents.Text = string.Join('\n', lines));
        _harness.Time.Advance(AgentsViewModel.ChangedLinesDebounce / 2);
        applied.ShouldBeEmpty();
        _harness.Time.Advance(AgentsViewModel.ChangedLinesDebounce);
        await _harness.Ui.Until(() => applied.Count > 0);

        (IReadOnlyList<int> marked, bool posted) = applied.ShouldHaveSingleItem();
        marked.ShouldBe([3, 5]);
        posted.ShouldBeTrue();
    }

    [Fact]
    public async Task A_refusal_names_its_line_and_marks_it_in_the_editor()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "tests lists a choice twice.", 7);

        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.Line == SaveLine.Refused);

        _harness.Ui.Run(() => (Agents.Status, Agents.RefusedLine, Agents.ShowsDiscard)).ShouldBe(("Not saved. Line 7: tests lists a choice twice.", 7, true));
    }

    /// <summary>The owner's test of 2026-12-07: a file that does not load said its line under the editor and left it untinted.</summary>
    [Fact]
    public async Task A_file_that_does_not_load_marks_the_line_its_problem_names()
    {
        Threads.DefinitionFiles[Developer] = Threads.DefinitionFiles[Developer] with
        {
            Problem = "developer.md, line 3: description is longer than 1,024 characters.",
            ProblemLine = 3,
        };

        await ShowAsync();

        _harness.Ui.Run(() => (Agents.Status, Agents.RefusedLine)).ShouldBe(("developer.md, line 3: description is longer than 1,024 characters.", 3));
    }

    /// <summary>The live check of the editor (2026-12-07): a long file whose third line wraps and does not load, as the owner's did.</summary>
    [Fact]
    public void The_long_file_fixture_opens_a_file_longer_than_the_box_with_its_wrapped_third_line_marked()
    {
        FakeWorld world = Fixtures.Create(Fixtures.AgentsLongFile)!;

        DefinitionDocument document = world.Threads.DefinitionFiles[Developer];

        Fixtures.Names.ShouldContain(Fixtures.AgentsLongFile);
        (document.Text.Split('\n').Length > 80, document.Text.Split('\n')[2].Length > 1024, document.ProblemLine).ShouldBe((true, true, 3));
    }

    [Fact]
    public async Task Discard_marks_the_line_of_the_problem_the_file_was_opened_with_again()
    {
        Threads.DefinitionFiles[Developer] = Threads.DefinitionFiles[Developer] with { Problem = "developer.md, line 3: too long.", ProblemLine = 3 };
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "tests lists a choice twice.", 7);
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.RefusedLine == 7);

        _harness.Ui.Post(() => Agents.DiscardCommand.Execute(null));

        _harness.Ui.Run(() => Agents.RefusedLine).ShouldBe(3);
    }

    [Fact]
    public async Task A_file_changed_on_disk_offers_only_Reload()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk);

        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.Line == SaveLine.ChangedOnDisk);

        _harness.Ui.Run(() => (Agents.Status, Agents.ShowsReload, Agents.ShowsDiscard, Agents.ShowsSave)).ShouldBe(("The file changed on disk since you opened it.", true, false, false));
    }

    [Fact]
    public async Task A_skill_opens_its_SKILL_md_in_the_same_editor_and_cannot_be_tried()
    {
        DefinitionRef skill = new(DefinitionKind.Skill, "ci-local", AgentOrigin.Project);
        Threads.DefinitionFiles[skill] = new DefinitionDocument(skill, ".saffron/skills/ci-local/SKILL.md", "---\nname: ci-local\ndescription: Runs CI.\n---\n", "v1", null);
        await ShowAsync();

        _harness.Ui.Post(() => Agents.Skills.Single(row => row.Name == "ci-local").SelectCommand.Execute(Agents.Skills.Single(row => row.Name == "ci-local")));
        await _harness.Ui.Until(() => Agents.Name == "ci-local");

        // The header names the skill's folder, as the Skills frame does (feature 0011).
        _harness.Ui.Run(() => (Agents.EditorLabel, Agents.ShownPath, Agents.CanTry)).ShouldBe(("SKILL.md", ".saffron/skills/ci-local/", false));
    }

    [Fact]
    public async Task Leaving_a_file_with_changes_asks_and_Cancel_stays()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "\nUnsaved.\n");

        Rail(RailDestination.Workspace);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Title.ShouldBe(AgentsViewModel.DiscardTitle);
        _harness.Dialogs.Current.Body.ShouldBe([new DialogRun("developer", DialogRunStyle.Strong), new DialogRun(" has changes that aren't saved.")]);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        _harness.Ui.Run(() => _shell.SelectedDestination).ShouldBe(RailDestination.AgentsAndSkills);
        _harness.Ui.Run(() => Agents.IsDirty).ShouldBeTrue();

        _harness.Ui.Post(() => Agents.Agents[0].SelectCommand.Execute(Agents.Agents[0]));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await _harness.Ui.Until(() => !Agents.IsDirty);
        Threads.DefinitionSaves.ShouldBeEmpty();
    }

    /// <summary>Feature 0037, AC-15: the unsaved-changes question comes before the thread a notification's click opens, and an unlisted thread does not raise it.</summary>
    [Fact]
    public async Task A_notifications_click_asks_about_unsaved_changes_first_and_Cancel_stays()
    {
        await ShowAsync();
        ThreadId listed = _harness.Ui.Run(() => _shell.Workspace!.Entries.First(entry => entry.Thread is not null).Thread!.Value);
        _harness.Ui.Post(() => Agents.Text += "\nUnsaved.\n");

        await _harness.Ui.RunAsync(() => _shell.OpenThreadAsync(new ThreadId("01a29c2dca937ab583fc17921c284204")));
        _harness.Dialogs.Current.ShouldBeNull();

        await _harness.Ui.RunAsync(() => _shell.OpenThreadAsync(listed));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Title.ShouldBe(AgentsViewModel.DiscardTitle);
        _harness.World.Workspace.Selections.ShouldNotContain(new ThreadSelected(listed));

        // Another click while it asks neither answers it nor asks twice.
        await _harness.Ui.RunAsync(() => _shell.OpenThreadAsync(listed));
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        _harness.Ui.Run(() => (_shell.SelectedDestination, Agents.IsDirty)).ShouldBe((RailDestination.AgentsAndSkills, true));
        _harness.Dialogs.Current.ShouldBeNull();
        _harness.World.Workspace.Selections.ShouldNotContain(new ThreadSelected(listed));

        await _harness.Ui.RunAsync(() => _shell.OpenThreadAsync(listed));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await _harness.Ui.Until(() => _shell.SelectedDestination == RailDestination.Workspace);
        await _harness.Ui.Until(() => _harness.World.Workspace.Selections.Contains(new ThreadSelected(listed)));
    }

    [Fact]
    public async Task Open_the_agent_moves_to_agents_and_skills_and_opens_that_agent()
    {
        // DQ-86: the second miss's card opens the thread's agent so its declaration can be fixed.
        AppSession session = new(_harness.World.Host, _harness.Ui, _shell, () =>
            new SessionViewModels(_harness.Providers, new WorkspaceViewModel(_harness.World.Workspace, _harness.Services, _harness.Folders), new SettingsViewModel(_harness.Providers)));
        await session.StartAsync(Token);
        await _harness.Ui.Until(() => _shell.Workspace?.CurrentPlace is ProjectSource);

        _harness.Ui.Post(() => _shell.Workspace!.OpenAgent(Developer));

        _harness.Ui.Run(() => _shell.SelectedDestination).ShouldBe(RailDestination.AgentsAndSkills);
        await _harness.Ui.Until(() => Agents.Document is not null);
        _harness.Ui.Run(() => Agents.Name).ShouldBe("developer");
    }

    [Fact]
    public async Task Try_in_a_thread_opens_the_workspace_on_a_new_thread_with_the_agent_chosen()
    {
        Threads.Agents = [new AgentChoice("developer", "Builds.", AgentOrigin.Project, null, "sonnet")];
        await ShowAsync();

        await _harness.Ui.RunAsync(() => Agents.TryInThreadCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => _shell.SelectedDestination).ShouldBe(RailDestination.Workspace);
        await _harness.Ui.Until(() => _shell.Workspace!.Current is NewThreadViewModel { ChosenAgent: not null });
        NewThreadViewModel form = _harness.Ui.Run(() => (NewThreadViewModel)_shell.Workspace!.Current!);
        _harness.Ui.Run(() => form.Source).ShouldBe(new ProjectSource("saffron"));
        _harness.Ui.Run(() => form.ChosenAgent!.Name).ShouldBe("developer");
    }

    [Fact]
    public async Task Try_in_a_thread_chooses_the_agent_from_the_root_its_file_is_in()
    {
        // Review of the 0001 fixes, item 9 (the twin of 3a m-2): an agent of the same name elsewhere in the list is not taken.
        Threads.Agents =
        [
            new AgentChoice("developer", "From home.", AgentOrigin.EveryProject, null, "sonnet"),
            new AgentChoice("developer", "From the project.", AgentOrigin.Project, null, "sonnet"),
        ];
        await ShowAsync();

        await _harness.Ui.RunAsync(() => Agents.TryInThreadCommand.ExecuteAsync(null));

        await _harness.Ui.Until(() => _shell.Workspace!.Current is NewThreadViewModel { ChosenAgent: not null });
        _harness.Ui.Run(() => ((NewThreadViewModel)_shell.Workspace!.Current!).ChosenAgent!.Origin).ShouldBe(AgentOrigin.Project);
    }

    [Fact]
    public async Task New_agent_opens_the_file_made_and_a_failure_is_said()
    {
        await ShowAsync();
        DefinitionRef made = new(DefinitionKind.Agent, "new-agent", AgentOrigin.Project);
        Threads.NewAgentResult = new DefinitionSaved(made, "v1");
        _harness.Ui.Post(() => Threads.Definitions = Threads.Definitions with { Agents = [.. Threads.Definitions.Agents, new DefinitionRow(made, null, null)] });
        Threads.DefinitionFiles[made] = new DefinitionDocument(made, ".saffron/agents/new-agent.md", "---\nname: new-agent\n---\n", "v1", null);

        // Each section owns its New button: New agent asks nothing (delta 2026-12-07, added after review).
        _harness.Ui.Post(() => Agents.NewAgentCommand.Execute(null));
        await _harness.Ui.Until(() => Agents.Name == "new-agent");
        _harness.Dialogs.Current.ShouldBeNull();

        // Review 0001, 3d m2: why nothing was made is said in a dialog, not on the open file's line.
        Threads.NewAgentResult = new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        _harness.Ui.Post(() => Agents.NewAgentCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Body.ShouldHaveSingleItem().Text.ShouldContain("link or cannot be written");
    }

    [Fact]
    public async Task Import_from_a_folder_runs_the_import_into_the_place_and_reads_the_list_again()
    {
        await ShowAsync();
        AgentsViewModel.ImportItem.ShouldBe("Import from a folder…");
        int lists = Threads.DefinitionLists.Count;
        _harness.Folders.Answer = "/home/someone/code/skills";
        Threads.ImportPreview = new ImportPreview("p1", "skills", ImportTarget.Project, "saffron", [], ["ci-local"], [], 0);

        Task import = _harness.Ui.RunAsync(() => Agents.ImportCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await import;

        Threads.ImportPreviews.ShouldBe([(new ProjectSource("saffron"), "/home/someone/code/skills")]);
        Threads.Imports.ShouldBe([("p1", false)]);
        Threads.DefinitionLists.Count.ShouldBeGreaterThan(lists);
    }

    [Fact]
    public async Task A_file_with_changes_stays_on_its_place_when_the_Workspace_moves_and_saves_there_infosec_3d_M1()
    {
        ThreadSource place = new ProjectSource("a");
        Threads.Definitions = new DefinitionCatalog("a", [new DefinitionRow(Developer, "sonnet", null)], []);
        Threads.DefinitionFiles[Developer] = new DefinitionDocument(Developer, ".saffron/agents/developer.md", "---\nname: developer\n---\n", "v1", null);
        List<ThreadSource> tried = [];
        AgentsViewModel agents = new(_harness.Services, () => place, (at, _) => { tried.Add(at); return Task.CompletedTask; }, _ => Task.FromResult(false));
        await _harness.Ui.RunAsync(() => agents.ShowAsync());
        await _harness.Ui.Until(() => agents.Document is not null);

        _harness.Ui.Post(() => agents.Text += "Edited in a.\n");
        place = new ProjectSource("b");
        await _harness.Ui.RunAsync(() => agents.RefreshAsync());
        _harness.Ui.Run(() => agents.Place).ShouldBe(new ProjectSource("a"));

        // The fake serves one file for every place; its path marks the copy read after the move.
        Threads.DefinitionFiles[Developer] = Threads.DefinitionFiles[Developer] with { ShownPath = "read-in-b" };
        await _harness.Ui.RunAsync(() => agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => !agents.IsDirty);
        Threads.DefinitionSaves.ShouldHaveSingleItem().Place.ShouldBe(new ProjectSource("a"));

        // Saved, the move held back now shows; Try acts on the place the file it shows was read from.
        await _harness.Ui.Until(() => Equals(agents.Place, new ProjectSource("b")) && agents.ShownPath == "read-in-b");
        await _harness.Ui.RunAsync(() => agents.TryInThreadCommand.ExecuteAsync(null));
        tried.ShouldBe([new ProjectSource("b")]);
    }

    [Fact]
    public async Task A_hidden_agent_keeps_Try_off_after_a_save_infosec_3d_L2()
    {
        ThreadSource place = new ScratchpadSource();
        const string hidden = "A project agent named developer is used instead.";
        Threads.Definitions = new DefinitionCatalog(null, [new DefinitionRow(Developer, "sonnet", hidden, Hidden: true)], []);
        Threads.DefinitionFiles[Developer] = new DefinitionDocument(Developer, "~/.saffron/agents/developer.md", "---\nname: developer\n---\n", "v1", null);
        AgentsViewModel agents = new(_harness.Services, () => place, (_, _) => Task.CompletedTask, _ => Task.FromResult(false));
        await _harness.Ui.RunAsync(() => agents.ShowAsync());
        await _harness.Ui.Until(() => agents.Document is not null);
        _harness.Ui.Run(() => agents.CanTry).ShouldBeFalse();

        _harness.Ui.Post(() => agents.Text += "More.\n");
        await _harness.Ui.RunAsync(() => agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => !agents.IsDirty);

        _harness.Ui.Run(() => agents.CanTry).ShouldBeFalse();
        _harness.Ui.Run(() => agents.Status).ShouldBe(hidden);
    }

    /// <summary>Review 0001, 3d M1: fixing a broken agent and saving it took its problem away, and Try in a thread came back.</summary>
    [Fact]
    public async Task Saving_a_broken_agent_that_now_loads_clears_its_problem_and_Try_comes_back()
    {
        ThreadSource place = new ScratchpadSource();
        const string problem = "developer.md, line 3: description is longer than 1,024 characters.";
        Threads.Definitions = new DefinitionCatalog(null, [new DefinitionRow(Developer, null, problem)], []);
        Threads.DefinitionFiles[Developer] = new DefinitionDocument(Developer, "~/.saffron/agents/developer.md", "---\nname: developer\n---\n", "v1", problem, ProblemLine: 3);
        AgentsViewModel agents = new(_harness.Services, () => place, (_, _) => Task.CompletedTask, _ => Task.FromResult(false));
        await _harness.Ui.RunAsync(() => agents.ShowAsync());
        await _harness.Ui.Until(() => agents.Document is not null);
        _harness.Ui.Run(() => (agents.Status, agents.CanTry)).ShouldBe((problem, false));

        // As the engine does once the saved text loads, the list no longer gives the row a problem.
        Threads.Definitions = new DefinitionCatalog(null, [new DefinitionRow(Developer, "sonnet", null)], []);
        _harness.Ui.Post(() => agents.Text += "Fixed.\n");
        await _harness.Ui.RunAsync(() => agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => !agents.IsDirty);

        _harness.Ui.Run(() => (agents.Status, agents.RefusedLine, agents.CanTry, agents.Line)).ShouldBe((string.Empty, (int?)null, true, SaveLine.Saved));
    }

    /// <summary>Review 0001, 3d M1: a later read of the list showed the problem the file was opened with again.</summary>
    [Fact]
    public async Task A_broken_agent_saved_so_it_loads_keeps_no_problem_when_the_list_is_read_again()
    {
        ThreadSource place = new ScratchpadSource();
        const string problem = "developer.md, line 3: description is longer than 1,024 characters.";
        Threads.Definitions = new DefinitionCatalog(null, [new DefinitionRow(Developer, null, problem)], []);
        Threads.DefinitionFiles[Developer] = new DefinitionDocument(Developer, "~/.saffron/agents/developer.md", "---\nname: developer\n---\n", "v1", problem, ProblemLine: 3);
        AgentsViewModel agents = new(_harness.Services, () => place, (_, _) => Task.CompletedTask, _ => Task.FromResult(false));
        await _harness.Ui.RunAsync(() => agents.ShowAsync());
        await _harness.Ui.Until(() => agents.Document is not null);
        Threads.Definitions = new DefinitionCatalog(null, [new DefinitionRow(Developer, "sonnet", null)], []);
        _harness.Ui.Post(() => agents.Text += "Fixed.\n");
        await _harness.Ui.RunAsync(() => agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => !agents.IsDirty);

        await _harness.Ui.RunAsync(() => agents.RefreshAsync(agents.Opened));

        _harness.Ui.Run(() => (agents.Status, agents.CanTry)).ShouldBe((string.Empty, true));
    }

    /// <summary>Review 0001, 3d M2: an agent listed but not readable (over 256 KiB, not UTF-8, a link) opened to nothing.</summary>
    [Fact]
    public async Task A_listed_agent_that_cannot_be_read_stays_chosen_and_says_why_without_a_file()
    {
        DefinitionRef big = new(DefinitionKind.Agent, "big", AgentOrigin.Project);
        const string why = "big.md: The file could not be read.";
        _harness.Ui.Post(() => Threads.Definitions = Threads.Definitions with { Agents = [.. Threads.Definitions.Agents, new DefinitionRow(big, null, why)] });
        await ShowAsync();
        DefinitionRowViewModel row = _harness.Ui.Run(() => Agents.Agents.Single(entry => entry.Ref == big));

        _harness.Ui.Post(() => row.SelectCommand.Execute(row));
        await _harness.Ui.Until(() => Agents.Document is null);

        _harness.Ui.Run(() => (row.IsSelected, Agents.ShowsNothingOpen, Agents.ShowsUnreadable, Agents.Unreadable)).ShouldBe((true, false, true, why));
    }

    /// <summary>Review 0001, 3d M2: a file gone since the list was read says the destination's own sentence for it.</summary>
    [Fact]
    public async Task A_listed_agent_gone_since_the_list_was_read_says_so()
    {
        DefinitionRef gone = new(DefinitionKind.Agent, "gone", AgentOrigin.Project);
        _harness.Ui.Post(() => Threads.Definitions = Threads.Definitions with { Agents = [.. Threads.Definitions.Agents, new DefinitionRow(gone, null, null)] });
        await ShowAsync();
        DefinitionRowViewModel row = _harness.Ui.Run(() => Agents.Agents.Single(entry => entry.Ref == gone));

        _harness.Ui.Post(() => row.SelectCommand.Execute(row));
        await _harness.Ui.Until(() => Agents.Document is null);

        _harness.Ui.Run(() => (row.IsSelected, Agents.ShowsUnreadable, Agents.Unreadable)).ShouldBe((true, true, "The file is gone, or cannot be read."));
    }

    /// <summary>Review 0001, 3d M2: a hiding is not why a file does not open, so it is not said as the reason.</summary>
    [Fact]
    public async Task A_hidden_agent_whose_file_cannot_be_read_says_the_file_cannot_be_read()
    {
        DefinitionRef hidden = new(DefinitionKind.Agent, "developer", AgentOrigin.EveryProject);
        _harness.Ui.Post(() => Threads.Definitions = Threads.Definitions with { Agents = [.. Threads.Definitions.Agents, new DefinitionRow(hidden, null, "Hidden by this project's agent of the same name.", Hidden: true)] });
        await ShowAsync();
        DefinitionRowViewModel row = _harness.Ui.Run(() => Agents.Agents.Single(entry => entry.Ref == hidden));

        _harness.Ui.Post(() => row.SelectCommand.Execute(row));
        await _harness.Ui.Until(() => Agents.Document is null);

        _harness.Ui.Run(() => Agents.Unreadable).ShouldBe(AgentsViewModel.FileCannotBeRead);
    }

    private static readonly DefinitionRef Architect = new(DefinitionKind.Agent, "architect", AgentOrigin.Project);

    private const string ArchitectText = "---\nname: architect\ndescription: Plans.\n---\n";

    /// <summary>Review 0001, 3d M3: a save waiting on the command lease is applied to the file it was for, whatever is open when it lands.</summary>
    [Fact]
    public async Task A_save_that_lands_after_another_file_opened_leaves_that_file_alone()
    {
        Threads.DefinitionFiles[Architect] = new DefinitionDocument(Architect, ".saffron/agents/architect.md", ArchitectText, "architect-v1", null);
        await ShowAsync();
        string saved = _harness.Ui.Run(() => Agents.Text);
        Threads.SaveHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        Task save = _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));

        // Typed back to the text as saved, nothing is unsaved, so a list read again may open another file.
        _harness.Ui.Post(() => Agents.Text = saved);
        await _harness.Ui.RunAsync(() => Agents.RefreshAsync(Architect));
        await _harness.Ui.Until(() => Agents.Name == "architect");
        Threads.SaveHold.SetResult();
        await save;

        _harness.Ui.Run(() => (Agents.Name, Agents.Text, Agents.IsDirty, Agents.Line)).ShouldBe(("architect", ArchitectText, false, SaveLine.Saved));
        _harness.Ui.Post(() => Agents.Text += "Plans more.\n");
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        Threads.DefinitionSaves[^1].ShouldBe((new ProjectSource("saffron"), Architect, ArchitectText + "Plans more.\n", "architect-v1"));
    }

    /// <summary>Review 0001, 3d M3: choosing another file while a save waits does nothing; the save lands on its own file.</summary>
    [Fact]
    public async Task Choosing_another_file_while_a_save_waits_does_nothing_and_the_save_lands_on_its_own_file()
    {
        Threads.DefinitionFiles[Architect] = new DefinitionDocument(Architect, ".saffron/agents/architect.md", ArchitectText, "architect-v1", null);
        await ShowAsync();
        Threads.SaveHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        string edited = _harness.Ui.Run(() => Agents.Text);
        Task save = _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));

        DefinitionRowViewModel architect = _harness.Ui.Run(() => Agents.Agents.Single(row => row.Ref == Architect));
        _harness.Ui.Post(() => architect.SelectCommand.Execute(architect));
        bool asked = _harness.Dialogs.Current is not null;
        Threads.SaveHold.SetResult();
        await save;

        _harness.Ui.Run(() => (asked, Agents.Name, Agents.Text, Agents.IsDirty, Agents.Line, architect.IsSelected)).ShouldBe((false, "developer", edited, false, SaveLine.Saved, false));
    }

    /// <summary>Review 0001, 3d M3: Discard while a save waits put the old text back, and the save then wrote the new text anyway.</summary>
    [Fact]
    public async Task Discard_is_not_available_while_a_save_waits()
    {
        await ShowAsync();
        Threads.SaveHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        Task save = _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));

        bool canDiscard = _harness.Ui.Run(() => Agents.DiscardCommand.CanExecute(null));
        Threads.SaveHold.SetResult();
        await save;

        canDiscard.ShouldBeFalse();
    }

    /// <summary>
    /// Feature 0014: typing while a list read's post is on its way. The post is held, then let go at the worst moment, as
    /// the edit marks the rows with changes. Typed from the test's own thread the post ran in the middle of that and the
    /// app ended ("Collection was modified"); typed through the dispatcher, as the editor does, the two run one after the
    /// other.
    /// </summary>
    [Fact]
    public async Task Typing_while_a_list_read_is_posted_runs_after_the_post_and_never_during_it()
    {
        await ShowAsync();
        IDisposable? hold = null;
        Threads.OnListDefinitions = () => hold = _harness.Ui.Hold();
        Task queued = _harness.Ui.QueuedAsync();
        Task refreshing = Agents.RefreshAsync();
        try
        {
            await queued;
            Threads.OnListDefinitions = null;

            // Read while the dispatcher is held: no post runs until it is let go.
            DefinitionRowViewModel developer = Agents.Agents.Single(row => row.Ref == Developer);
            developer.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(DefinitionRowViewModel.HasChanges))
                {
                    hold?.Dispose();
                }
            };

            _harness.Ui.Post(() => Agents.Text += "Typed.\n");
        }
        finally
        {
            hold?.Dispose();
        }

        await refreshing;
        _harness.Ui.Run(() => (Agents.IsDirty, Agents.Agents.Single(row => row.Ref == Developer).HasChanges)).ShouldBe((true, true));
    }

    /// <summary>
    /// Review 0001 fixes, minor 2: Ctrl+S while the Discard dialog is open starts a save; choosing Discard then must neither
    /// put the old text back nor open the other file, so the save lands on its own file with the text it wrote.
    /// </summary>
    [Fact]
    public async Task Choosing_Discard_after_a_save_started_under_the_dialog_does_nothing()
    {
        Threads.DefinitionFiles[Architect] = new DefinitionDocument(Architect, ".saffron/agents/architect.md", ArchitectText, "architect-v1", null);
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        string edited = _harness.Ui.Run(() => Agents.Text);
        DefinitionRowViewModel architect = _harness.Ui.Run(() => Agents.Agents.Single(row => row.Ref == Architect));
        _harness.Ui.Post(() => architect.SelectCommand.Execute(architect));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        Threads.SaveHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task save = _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));

        // The count is read inside the post that chooses, under the dispatcher's lock, so no other post can be counted
        // between the choice and the read. Posts counts a post once it has run, so this one makes it posts + 1. The answer
        // continues asynchronously and reaches the view model as a post of its own, which cannot run until this one has:
        // the wait ends at the first post after the choice. The save is held until then, so its post is not that one
        // (feature 0014).
        string textAfterDiscard;
        try
        {
            int posts = 0;
            _harness.Ui.Post(() =>
            {
                _harness.Dialogs.Choose(1);
                posts = _harness.Ui.Posts;
            });
            await _harness.Ui.Until(() => _harness.Ui.Posts > posts + 1);
            textAfterDiscard = _harness.Ui.Run(() => Agents.Text);
        }
        finally
        {
            Threads.SaveHold.TrySetResult();
        }

        await save;

        _harness.Ui.Run(() => (textAfterDiscard, Agents.Name, Agents.Text, Agents.Line, architect.IsSelected)).ShouldBe((edited, "developer", edited, SaveLine.Saved, false));
    }

    /// <summary>Review 0001, 3d M3: leaving the destination while a save waits does not ask; the save lands on its file.</summary>
    [Fact]
    public async Task Leaving_the_destination_while_a_save_waits_goes_without_asking_and_the_save_still_lands()
    {
        await ShowAsync();
        Threads.SaveHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        Task save = _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));

        Rail(RailDestination.Workspace);
        (bool asked, RailDestination at) = _harness.Ui.Run(() => (_harness.Dialogs.Current is not null, _shell.SelectedDestination));
        Threads.SaveHold.SetResult();
        await save;

        _harness.Ui.Run(() => (asked, at, Agents.IsDirty)).ShouldBe((false, RailDestination.Workspace, false));
    }

    [Theory]
    [InlineData(DefinitionSaveRefusal.NameTaken, "already there")]
    [InlineData(DefinitionSaveRefusal.Gone, "no longer there")]
    [InlineData(DefinitionSaveRefusal.Unwritable, "cannot be written")]
    public void Each_refusal_is_one_sentence(DefinitionSaveRefusal reason, string words) =>
        AgentsViewModel.Sentence(new DefinitionNotSaved(reason)).ShouldContain(words);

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
