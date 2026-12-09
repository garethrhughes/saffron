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

/// <summary>
/// Feature 0016, section 9 (AC-10): Saffron's own root under its own heading "Saffron" (DQ-165, placeholder), in the agent
/// chip's menu and on the Agents screen, where a shipped agent opens read-only.
/// </summary>
[Collection(nameof(EditorTextReplacementTests))]
public sealed class SaffronRootViewTests : IDisposable
{
    private static readonly DefinitionRef Shipped = new(DefinitionKind.Agent, "reviewer", AgentOrigin.Saffron);

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.Agents)!);

    private readonly ShellViewModel _shell = new(new Chrome(), new TestKeyboard());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeThreadService Threads => _harness.World.Threads;

    private AgentsViewModel Agents => _shell.Agents!;

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task The_chip_lists_shipped_agents_and_workflows_under_a_Saffron_heading_after_every_projects()
    {
        Threads.Agents =
        [
            new AgentChoice("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
            new AgentChoice("mine", "Mine", AgentOrigin.EveryProject, null),
            new AgentChoice("developer", "Saffron's basic developer", AgentOrigin.Saffron, null),
            new AgentChoice("own", null, AgentOrigin.EveryProject, null) { Kind = AgentChoiceKind.Workflow, Key = "workflow:own", Title = "Own", StepAgents = ["mine"] },
            new AgentChoice("build-with-review", null, AgentOrigin.Saffron, null)
            {
                Kind = AgentChoiceKind.Workflow, Key = "workflow:build-with-review", Title = "Build with review", StepAgents = ["developer", "reviewer"],
            },
        ];
        using NewThreadViewModel form = Form();
        await OpenMenuAsync(form);

        _harness.Ui.Run(() => form.Menu.Shown.Select(item => (item.Kind, item.Label)).ToList()).ShouldBe(
        [
            (PopoverItemKind.Option, "assistant"),
            (PopoverItemKind.Section, "Every project"),
            (PopoverItemKind.Option, "mine"),
            (PopoverItemKind.Section, "Saffron"),
            (PopoverItemKind.Option, "developer"),
            (PopoverItemKind.Separator, string.Empty),
            (PopoverItemKind.Section, "Workflows"),
            (PopoverItemKind.Option, "Own"),
            (PopoverItemKind.Section, "Saffron"),
            (PopoverItemKind.Option, "Build with review"),
        ]);
    }

    [Fact]
    public async Task Choosing_a_shipped_agent_starts_it_from_Saffrons_root()
    {
        Threads.Agents = [new AgentChoice("assistant", null, AgentOrigin.BuiltIn, null), new AgentChoice("developer", null, AgentOrigin.Saffron, null)];
        using NewThreadViewModel form = Form();
        await OpenMenuAsync(form);

        _harness.Ui.Post(() => form.Menu.Shown.Single(item => item.Label == "developer").Command!.Execute(null));
        _harness.Ui.Post(() => form.Composer.Text = "Build it");
        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);

        Threads.AgentOrigins.ShouldBe([AgentOrigin.Saffron]);
    }

    [Fact]
    public async Task The_Agents_screen_lists_shipped_agents_under_their_own_heading_apart_from_the_places()
    {
        await ShowAsync();

        _harness.Ui.Run(() => Agents.Agents.Any(row => row.Ref.Origin == AgentOrigin.Saffron)).ShouldBeFalse();
        _harness.Ui.Run(() => Agents.SaffronAgents.Select(row => row.Name).ToList()).ShouldBe(["reviewer"]);
        _harness.Ui.Run(() => (Agents.HasSaffronAgents, Agents.SaffronHeading)).ShouldBe((true, "Saffron, 1"));
    }

    [Fact]
    public async Task A_shipped_agent_opens_read_only_with_no_save_and_says_where_it_comes_from()
    {
        await ShowAsync();

        _harness.Ui.Post(() => Agents.SaffronAgents.Single().SelectCommand.Execute(Agents.SaffronAgents.Single()));
        await _harness.Ui.Until(() => Agents.Document?.Ref == Shipped);
        _harness.Ui.Run(() => (Agents.IsReadOnly, Agents.CanTry)).ShouldBe((true, true));
        _harness.Ui.Run(() => Agents.OnDiskText).ShouldBe(AgentsViewModel.ShippedOnDisk);

        // Changed text, as a paste the read-only editor let through would make it, still cannot be saved.
        _harness.Ui.Post(() => Agents.Text += "\nMore.\n");
        _harness.Ui.Run(() => (Agents.IsDirty, Agents.SaveCommand.CanExecute(null))).ShouldBe((true, false));
    }

    [Fact]
    public async Task A_places_own_agent_still_opens_writable()
    {
        await ShowAsync();

        _harness.Ui.Run(() => Agents.IsReadOnly).ShouldBeFalse();
    }

    private NewThreadViewModel Form()
    {
        ScratchpadSource source = new();
        NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, source);
        _harness.Ui.Post(() => form.Apply(new NewThreadState(
            source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty,
            new ComposerState(SendBlock.None, [new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: true), new ComposerChip("model", "sonnet", IsLiteral: true, HasMenu: false)]), 0)));
        return form;
    }

    private async Task OpenMenuAsync(NewThreadViewModel form)
    {
        await _harness.Ui.RunAsync(() => form.Composer.Chips[0].Command.ShouldNotBeNull().ShouldBeAssignableTo<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>()!.ExecuteAsync(null));
        await _harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
    }

    /// <summary>The Agents fixture with a shipped reviewer added to its list, shown with the project's developer open.</summary>
    private async Task ShowAsync()
    {
        Threads.Definitions = Threads.Definitions with { Agents = [.. Threads.Definitions.Agents, new DefinitionRow(Shipped, null, null)] };
        Threads.DefinitionFiles[Shipped] = new DefinitionDocument(Shipped, "Saffron/agents/reviewer.md", "---\nname: reviewer\ndescription: Reviews.\n---\n\nReview.\n", "v1", null);
        AppSession session = new(_harness.World.Host, _harness.Ui, _shell, () =>
            new SessionViewModels(_harness.Providers, new WorkspaceViewModel(_harness.World.Workspace, _harness.Services, _harness.Folders), new SettingsViewModel(_harness.Providers)));
        await session.StartAsync(Token);
        await _harness.Ui.Until(() => _shell.Workspace?.CurrentPlace is ProjectSource);
        _harness.Ui.Post(() => Agents.OpenWhenShown(Fixtures.OpenDefinition));
        RailItem item = _harness.Ui.Run(() => _shell.Destinations.Single(entry => entry.Destination == RailDestination.AgentsAndSkills));
        _harness.Ui.Post(() => item.SelectCommand.Execute(item));
        await _harness.Ui.Until(() => Agents.Document is not null);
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
