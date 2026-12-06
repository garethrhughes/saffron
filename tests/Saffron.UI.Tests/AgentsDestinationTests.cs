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

/// <summary>Feature 0010 (slice 3d): the Agents and skills destination, against the Agents fixture (AC-1 to AC-8).</summary>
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
        RailItem item = _shell.Destinations.Single(entry => entry.Destination == destination);
        item.SelectCommand.Execute(item);
    }

    private async Task ShowAsync()
    {
        AppSession session = new(_harness.World.Host, _harness.Ui, _shell, () =>
            new SessionViewModels(_harness.Providers, new WorkspaceViewModel(_harness.World.Workspace, _harness.Services, _harness.Folders), new SettingsViewModel(_harness.Providers)));
        await session.StartAsync(Token);
        await _harness.Ui.Until(() => _shell.Workspace?.CurrentPlace is ProjectSource);
        Agents.OpenWhenShown(Developer);
        Rail(RailDestination.AgentsAndSkills);
        await _harness.Ui.Until(() => Agents.Document is not null);
    }

    [Fact]
    public async Task The_destination_lists_the_places_agents_and_skills_and_opens_the_file()
    {
        await ShowAsync();

        _shell.ShowsAgents.ShouldBeTrue();
        _shell.ShowsNotBuilt.ShouldBeFalse();
        _shell.WindowTitle.ShouldBe("Agents and skills — " + ShellViewModel.AppName);
        Threads.DefinitionLists.ShouldContain(new ProjectSource("saffron"));
        Agents.Agents.Select(row => (row.Name, row.Model)).Take(2).ShouldBe([("architect", "opus"), ("developer", "sonnet")]);
        Agents.Skills.Select(row => row.Name).ShouldBe(["caveman", "ci-local"]);
        Agents.Footer.ShouldBe("Saved under .saffron/ in the project, so they can be checked in.");
        Agents.Name.ShouldBe("developer");
        Agents.ShownPath.ShouldBe(".saffron/agents/developer.md");
        Agents.Text.ShouldContain("[YOUR DEVELOPER AGENT'S INSTRUCTIONS]");
        Agents.Agents.Single(row => row.IsSelected).Name.ShouldBe("developer");
        (Agents.IsDirty, Agents.CanTry, Agents.SaveCommand.CanExecute(null)).ShouldBe((false, true, false));
    }

    [Fact]
    public async Task Save_sends_the_text_with_the_version_opened_and_a_refusal_is_said_under_the_editor()
    {
        await ShowAsync();

        Agents.Text += "\nMore.\n";
        (Agents.IsDirty, Agents.CanTry).ShouldBe((true, false));
        _harness.Keyboard.Press(AgentsViewModel.SaveChord).ShouldBeTrue();
        await _harness.Ui.Until(() => !Agents.IsDirty);
        Threads.DefinitionSaves.ShouldHaveSingleItem().Version.ShouldBe("fixture");

        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.ChangedOnDisk);
        Agents.Text += "Again.\n";
        await Agents.SaveCommand.ExecuteAsync(null);
        await _harness.Ui.Until(() => Agents.HasStatus);
        Agents.Status.ShouldBe("Not saved: the file changed on disk since it was opened.");
        Agents.ShowsReload.ShouldBeTrue();
        Agents.IsDirty.ShouldBeTrue();

        Threads.SaveResult = new DefinitionNotSaved(DefinitionSaveRefusal.Problem, "developer.md, line 2: The name is missing.");
        await Agents.SaveCommand.ExecuteAsync(null);
        await _harness.Ui.Until(() => Agents.Status.Contains("line 2", StringComparison.Ordinal));
        Agents.Status.ShouldBe("Not saved. developer.md, line 2: The name is missing.");
        Agents.ShowsReload.ShouldBeFalse();
    }

    [Fact]
    public async Task Leaving_a_file_with_changes_asks_and_Cancel_stays()
    {
        await ShowAsync();
        Agents.Text += "\nUnsaved.\n";

        Rail(RailDestination.Workspace);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Current!.Title.ShouldBe(AgentsViewModel.DiscardTitle);
        _harness.Dialogs.Current.Body[0].ShouldBe(new DialogRun("developer", DialogRunStyle.Strong));
        _harness.Dialogs.Choose(0);
        _shell.SelectedDestination.ShouldBe(RailDestination.AgentsAndSkills);
        Agents.IsDirty.ShouldBeTrue();

        Agents.Agents[0].SelectCommand.Execute(Agents.Agents[0]);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Choose(1);
        await _harness.Ui.Until(() => !Agents.IsDirty);
        Threads.DefinitionSaves.ShouldBeEmpty();
    }

    [Fact]
    public async Task Try_in_a_thread_opens_the_workspace_on_a_new_thread_with_the_agent_chosen()
    {
        Threads.Agents = [new AgentChoice("developer", "Builds.", AgentOrigin.Project, null, "sonnet")];
        await ShowAsync();

        await Agents.TryInThreadCommand.ExecuteAsync(null);

        _shell.SelectedDestination.ShouldBe(RailDestination.Workspace);
        await _harness.Ui.Until(() => _shell.Workspace!.Current is NewThreadViewModel { ChosenAgent: not null });
        NewThreadViewModel form = (NewThreadViewModel)_shell.Workspace!.Current!;
        form.Source.ShouldBe(new ProjectSource("saffron"));
        form.ChosenAgent!.Name.ShouldBe("developer");
    }

    [Fact]
    public async Task New_agent_opens_the_file_made_and_a_failure_is_said()
    {
        await ShowAsync();
        DefinitionRef made = new(DefinitionKind.Agent, "new-agent", AgentOrigin.Project);
        Threads.NewAgentResult = new DefinitionSaved(made, "v1");
        Threads.Definitions = Threads.Definitions with { Agents = [.. Threads.Definitions.Agents, new DefinitionRow(made, null, null)] };
        Threads.DefinitionFiles[made] = new DefinitionDocument(made, ".saffron/agents/new-agent.md", "---\nname: new-agent\n---\n", "v1", null);

        Agents.NewAgentCommand.Execute(null);
        await _harness.Ui.Until(() => Agents.Name == "new-agent");

        Threads.NewAgentResult = new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);
        Agents.NewAgentCommand.Execute(null);
        await _harness.Ui.Until(() => Agents.HasStatus);
        Agents.Status.ShouldContain("link or cannot be written");
    }

    [Fact]
    public async Task Import_a_skill_runs_the_import_into_the_place_and_reads_the_list_again()
    {
        await ShowAsync();
        int lists = Threads.DefinitionLists.Count;
        _harness.Folders.Answer = "/home/someone/code/skills";
        Threads.ImportPreview = new ImportPreview("p1", "skills", ImportTarget.Project, "saffron", [], ["ci-local"], [], 0);

        Task import = Agents.ImportCommand.ExecuteAsync(null);
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Dialogs.Choose(1);
        await import;

        Threads.ImportPreviews.ShouldBe([(new ProjectSource("saffron"), "/home/someone/code/skills")]);
        Threads.Imports.ShouldBe([("p1", false)]);
        Threads.DefinitionLists.Count.ShouldBeGreaterThan(lists);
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
