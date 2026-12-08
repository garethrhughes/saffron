using Saffron.Contracts.Fakes;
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

/// <summary>Review 0001, section "Slice 3d", its minors and nits: the Agents and skills destination (feature 0010).</summary>
// Shares EditorTextReplacementTests' collection: those tests set the static switch the Agents view model reads.
[Collection(nameof(EditorTextReplacementTests))]
public sealed class AgentsDestinationReviewTests : IDisposable
{
    private static readonly DefinitionRef Developer = Fixtures.OpenDefinition;

    private static readonly DefinitionRef Architect = new(DefinitionKind.Agent, "architect", AgentOrigin.Project);

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.Agents)!);

    private readonly ShellViewModel _shell = new(new Chrome(), new TestKeyboard());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeThreadService Threads => _harness.World.Threads;

    private AgentsViewModel Agents => _shell.Agents!;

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

    /// <summary>m1: Discard in the leave dialog put the saved text back and left the refusal's line and its tinted line.</summary>
    [Fact]
    public async Task Discard_in_the_leave_dialog_clears_the_refusal_with_the_changes()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "tests lists a choice twice.", 7);
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => Agents.RefusedLine == 7);

        Rail(RailDestination.Workspace);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await _harness.Ui.Until(() => _shell.SelectedDestination == RailDestination.Workspace);

        _harness.Ui.Run(() => (Agents.IsDirty, Agents.Status, Agents.RefusedLine, Agents.Line)).ShouldBe((false, string.Empty, (int?)null, SaveLine.Saved));
    }

    /// <summary>m2: a new agent that was not made said why on the open file's line, where it stuck and kept Try off.</summary>
    [Fact]
    public async Task A_new_agent_not_made_says_why_in_a_dialog_and_leaves_the_open_files_line_alone()
    {
        await ShowAsync();
        Threads.NewAgentResult = new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);

        _harness.Ui.Post(() => Agents.NewAgentCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null || Agents.HasStatus);

        _harness.Ui.Run(() => (Agents.Status, Agents.CanTry)).ShouldBe((string.Empty, true));
        DialogRequest dialog = _harness.Dialogs.Current.ShouldNotBeNull();
        dialog.Title.ShouldBe(AgentsViewModel.NewAgentNotMadeTitle);
        dialog.Body.ShouldBe([new DialogRun(AgentsViewModel.Sentence(new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable)))]);
    }

    /// <summary>m2: as New agent, New skill.</summary>
    [Fact]
    public async Task A_new_skill_not_made_says_why_in_a_dialog()
    {
        await ShowAsync();
        Threads.NewSkillResult = new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);

        _harness.Ui.Post(() => Agents.NewSkillCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null || Agents.HasStatus);

        _harness.Ui.Run(() => Agents.Status).ShouldBeEmpty();
        _harness.Dialogs.Current.ShouldNotBeNull().Title.ShouldBe(AgentsViewModel.NewSkillNotMadeTitle);
    }

    /// <summary>Review of the 0001 fixes, item 4: a skill's name taken says "a skill", not "an agent".</summary>
    [Fact]
    public async Task A_new_skill_whose_name_is_taken_says_a_skill_of_that_name()
    {
        await ShowAsync();
        Threads.NewSkillResult = new DefinitionNotSaved(DefinitionSaveRefusal.NameTaken);

        _harness.Ui.Post(() => Agents.NewSkillCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        _harness.Dialogs.Current!.Body.ShouldBe([new DialogRun("Not saved: a skill of that name is already there.")]);
    }

    /// <summary>m3: a list read again kept showing the open file as first read, though it had changed on disk and had no changes here.</summary>
    [Fact]
    public async Task A_list_read_again_reads_the_open_file_again_when_it_has_no_changes()
    {
        await ShowAsync();
        Threads.DefinitionFiles[Developer] = Threads.DefinitionFiles[Developer] with { Text = "---\nname: developer\n---\nChanged on disk.\n", Version = "v2" };

        await _harness.Ui.RunAsync(() => Agents.RefreshAsync(Developer));
        await _harness.Ui.Until(() => Agents.Text.Contains("Changed on disk.", StringComparison.Ordinal));

        _harness.Ui.Run(() => (Agents.IsDirty, Agents.Line)).ShouldBe((false, SaveLine.Saved));
        _harness.Ui.Post(() => Agents.Text += "Typed.\n");
        await _harness.Ui.RunAsync(() => Agents.SaveCommand.ExecuteAsync(null));
        Threads.DefinitionSaves.ShouldHaveSingleItem().Version.ShouldBe("v2");
    }

    /// <summary>m3: a file with changes is not read again: what was typed stays.</summary>
    [Fact]
    public async Task A_list_read_again_leaves_a_file_with_changes_as_typed()
    {
        await ShowAsync();
        _harness.Ui.Post(() => Agents.Text += "Typed.\n");
        string typed = _harness.Ui.Run(() => Agents.Text);
        Threads.DefinitionFiles[Developer] = Threads.DefinitionFiles[Developer] with { Text = "---\nname: developer\n---\nChanged on disk.\n", Version = "v2" };

        await _harness.Ui.RunAsync(() => Agents.RefreshAsync(Developer));

        _harness.Ui.Run(() => (Agents.Text, Agents.IsDirty)).ShouldBe((typed, true));
    }

    /// <summary>m5: once a move held by unsaved changes is discarded, the destination follows the Workspace.</summary>
    [Fact]
    public async Task Discarding_the_changes_that_held_a_move_shows_the_Workspaces_place()
    {
        (AgentsViewModel agents, Func<ThreadSource, Task<bool>> _, List<ThreadSource> _) = await HeldMoveAsync();

        _harness.Ui.Post(() => agents.DiscardCommand.Execute(null));

        await _harness.Ui.Until(() => Equals(agents.Place, new ProjectSource("b")));
    }

    /// <summary>m5: New agent, chosen after the Discard that let a held move go, makes the agent where the Workspace is.</summary>
    [Fact]
    public async Task New_agent_after_the_leave_dialogs_Discard_makes_it_in_the_Workspaces_place()
    {
        (AgentsViewModel agents, Func<ThreadSource, Task<bool>> _, List<ThreadSource> _) = await HeldMoveAsync();
        Threads.NewAgentResult = new DefinitionSaved(new DefinitionRef(DefinitionKind.Agent, "new-agent", AgentOrigin.Project), "v1");

        _harness.Ui.Post(() => agents.NewAgentCommand.Execute(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await _harness.Ui.Until(() => Threads.NewDefinitionPlaces.Count > 0);

        Threads.NewDefinitionPlaces.ShouldBe([new ProjectSource("b")]);
    }

    /// <summary>m5: as New agent, the import from the side panel, once the changes holding the move are discarded.</summary>
    [Fact]
    public async Task Import_after_Discard_lets_a_held_move_go_imports_into_the_Workspaces_place()
    {
        (AgentsViewModel agents, _, List<ThreadSource> imported) = await HeldMoveAsync();
        _harness.Ui.Post(() => agents.DiscardCommand.Execute(null));

        await _harness.Ui.RunAsync(() => agents.ImportCommand.ExecuteAsync(null));

        imported.ShouldBe([new ProjectSource("b")]);
    }

    /// <summary>
    /// Review of the 0001 fixes, item 5: the leave dialog's Discard lets a held move go as the toolbar's does, and From a file
    /// and From a Git address import into the Workspace's place.
    /// </summary>
    [Fact]
    public async Task Import_from_a_file_or_Git_after_the_leave_dialogs_Discard_imports_into_the_Workspaces_place()
    {
        RecordingSources sources = new();
        (AgentsViewModel agents, _, _) = await HeldMoveAsync(sources);

        _harness.Ui.Post(() => agents.LeaveThen(() => { }));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await _harness.Ui.Until(() => !agents.IsDirty);
        await _harness.Ui.RunAsync(() => agents.ImportFromFileCommand.ExecuteAsync(null));
        _harness.Ui.Post(() => agents.ShowGitAddressCommand.Execute(null));
        _harness.Ui.Post(() => agents.GitAddress = "https://example.com/skills.git");
        await _harness.Ui.RunAsync(() => agents.ConfirmGitImportCommand.ExecuteAsync(null));

        sources.Places.ShouldBe([new ProjectSource("b"), new ProjectSource("b")]);
        await _harness.Ui.Until(() => Equals(agents.Place, new ProjectSource("b")));
    }

    /// <summary>The Workspace's skill flows, recording where each import was asked for.</summary>
    private sealed class RecordingSources : ISkillSources
    {
        public List<ThreadSource> Places { get; } = [];

        public Task<bool> ImportFromFileAsync(ThreadSource into)
        {
            Places.Add(into);
            return Task.FromResult(false);
        }

        public Task<bool> ImportFromGitAsync(ThreadSource into, string address, string? folder, Action previewed, CancellationToken cancellationToken)
        {
            Places.Add(into);
            return Task.FromResult(false);
        }

        public Task<bool> ImportAgainAsync(ThreadSource place, DefinitionRef skill) => Task.FromResult(false);

        public Task<string?> PickExportFileAsync(string suggestedName) => Task.FromResult<string?>(null);
    }

    /// <summary>A file of project a is open with changes when the Workspace moves to project b: the destination stays on a.</summary>
    private async Task<(AgentsViewModel Agents, Func<ThreadSource, Task<bool>> Import, List<ThreadSource> Imported)> HeldMoveAsync(ISkillSources? sources = null)
    {
        ThreadSource place = new ProjectSource("a");
        Threads.Definitions = new DefinitionCatalog("a", [new DefinitionRow(Developer, "sonnet", null)], []);
        Threads.DefinitionFiles[Developer] = new DefinitionDocument(Developer, ".saffron/agents/developer.md", "---\nname: developer\n---\n", "v1", null);
        List<ThreadSource> imported = [];
        Func<ThreadSource, Task<bool>> import = into =>
        {
            imported.Add(into);
            return Task.FromResult(false);
        };
        AgentsViewModel agents = new(_harness.Services, () => place, (_, _) => Task.CompletedTask, import, sources);
        await _harness.Ui.RunAsync(() => agents.ShowAsync());
        await _harness.Ui.Until(() => agents.Document is not null);
        _harness.Ui.Post(() => agents.Text += "Edited in a.\n");
        place = new ProjectSource("b");
        await _harness.Ui.RunAsync(() => agents.RefreshAsync());
        _harness.Ui.Run(() => agents.Place).ShouldBe(new ProjectSource("a"));
        return (agents, import, imported);
    }

    /// <summary>m6: the side panel's rows say which is chosen and which has unsaved changes, not only by colour and a dot.</summary>
    [Fact]
    public async Task A_row_says_whether_it_is_chosen_and_whether_it_has_unsaved_changes()
    {
        await ShowAsync();
        DefinitionRowViewModel developer = _harness.Ui.Run(() => Agents.Agents.Single(row => row.Ref == Developer));
        DefinitionRowViewModel architect = _harness.Ui.Run(() => Agents.Agents.Single(row => row.Ref == Architect));

        _harness.Ui.Run(() => (developer.Description, architect.Description)).ShouldBe(("developer, selected", "architect"));
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        _harness.Ui.Run(() => developer.Description).ShouldBe("developer, selected. Unsaved changes");
    }

    /// <summary>m6: the View switch says which view is pressed.</summary>
    [Fact]
    public void The_View_switch_says_Markdown_is_pressed_and_Form_is_not()
    {
        (AgentsViewModel.MarkdownViewName, AgentsViewModel.FormViewName).ShouldBe(("Markdown, selected", "Form"));
    }

    /// <summary>n1: the Workspace's place is read on the UI thread, also when a new agent's list is read again after the engine answers.</summary>
    [Fact]
    public async Task The_Workspaces_place_is_read_on_the_UI_thread_only()
    {
        List<bool> onUiThread = [];
        DefinitionRef made = new(DefinitionKind.Agent, "new-agent", AgentOrigin.Project);
        Threads.NewAgentResult = new DefinitionSaved(made, "v1");
        _harness.Ui.Post(() => Threads.Definitions = Threads.Definitions with { Agents = [.. Threads.Definitions.Agents, new DefinitionRow(made, null, null)] });
        Threads.DefinitionFiles[made] = new DefinitionDocument(made, ".saffron/agents/new-agent.md", "---\nname: new-agent\n---\n", "v1", null);
        AgentsViewModel agents = new(_harness.Services, () =>
        {
            lock (onUiThread)
            {
                onUiThread.Add(_harness.Ui.IsPosting);
            }

            return new ProjectSource("saffron");
        }, (_, _) => Task.CompletedTask, _ => Task.FromResult(false));
        Task shown = Task.CompletedTask;
        _harness.Ui.Post(() => shown = agents.ShowAsync());
        await shown;
        await _harness.Ui.Until(() => agents.Document is not null);

        _harness.Ui.Post(() => agents.NewAgentCommand.Execute(null));
        await _harness.Ui.Until(() => agents.Name == "new-agent");

        lock (onUiThread)
        {
            onUiThread.ShouldNotBeEmpty();
            onUiThread.ShouldAllBe(posted => posted);
        }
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
