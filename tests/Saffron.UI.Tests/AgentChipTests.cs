using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0007, section 5: the new thread's agent chip, its list, and starting with the chosen agent.</summary>
public sealed class AgentChipTests : IDisposable
{
    private static readonly ScratchpadSource Source = new();

    private static readonly AgentChoice Assistant = new("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null);
    private static readonly AgentChoice Reviewer = new("reviewer", "Reviews a change", AgentOrigin.EveryProject, null, "opus");
    private static readonly AgentChoice Broken = new("broken", null, AgentOrigin.EveryProject, "agents/broken.md, line 3: tools: Fetch is not a tool Saffron knows");

    private readonly Harness _harness = new();

    public AgentChipTests()
    {
        _harness.World.Threads.Agents = [Assistant, Reviewer, Broken];
    }

    public void Dispose() => _harness.Dispose();

    private NewThreadViewModel Create()
    {
        NewThreadViewModel form = new(_harness.Services, _harness.World.Workspace, Source);
        _harness.Ui.Post(() => form.Apply(new NewThreadState(
            Source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), string.Empty,
            new ComposerState(SendBlock.None, [new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: true), new ComposerChip("model", "sonnet", IsLiteral: true, HasMenu: false)]), 0)));
        return form;
    }

    private async Task OpenAsync(NewThreadViewModel form)
    {
        await _harness.Ui.RunAsync(() => form.Composer.Chips[0].Command.ShouldNotBeNull().ShouldBeAssignableTo<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>()!.ExecuteAsync(null));
        await _harness.Ui.Until(() => form.OpenMenu == ChipMenu.Agent);
    }

    [Fact]
    public async Task The_chip_opens_a_list_of_the_built_in_then_the_files_with_a_problem_row_disabled()
    {
        using NewThreadViewModel form = Create();
        _harness.Ui.Run(() => form.Composer.Chips[0].AccessibleName).ShouldBe("Agent, assistant");

        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Run(() => form.Menu.Title).ShouldBe("Agents");
        _harness.Ui.Run(() => form.Menu.Shown.Select(item => (item.Kind, item.Label, item.IsCurrent, item.IsEnabled)).ToList()).ShouldBe(
        [
            (PopoverItemKind.Option, "assistant", true, true),
            (PopoverItemKind.Section, "Every project", false, true),
            (PopoverItemKind.Option, "reviewer", false, true),
            (PopoverItemKind.Option, "broken", false, false),
        ]);
        _harness.Ui.Run(() => form.Menu.Shown[2].Detail).ShouldBe("Reviews a change");
        _harness.Ui.Run(() => form.Menu.Shown[3].AccessibleName).ShouldBe("broken, unavailable. agents/broken.md, line 3: tools: Fetch is not a tool Saffron knows");
        _harness.Ui.Run(() => form.Menu.Shown[3].DetailIsWarning).ShouldBeTrue();
    }

    [Fact]
    public async Task Choosing_an_agent_names_it_on_the_chip_shows_its_model_and_starts_with_it()
    {
        using NewThreadViewModel form = Create();
        await _harness.Ui.RunAsync(() => OpenAsync(form));

        _harness.Ui.Post(() => form.Menu.Shown[2].Command!.Execute(null));

        _harness.Ui.Run(() => form.IsMenuOpen).ShouldBeFalse();
        _harness.Ui.Run(() => form.Composer.Chips.Select(chip => chip.Label).ToList()).ShouldBe(["reviewer", "opus"]);
        _harness.Ui.Post(() => form.Composer.Text = "Review the change");
        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);
        _harness.World.Threads.AgentStarts.ShouldBe(["reviewer"]);
    }

    [Fact]
    public async Task The_start_names_the_folder_the_agent_was_chosen_in()
    {
        // Review 0001, 3a m-2: a project agent of the same name that appears after the choice does not run instead.
        using NewThreadViewModel form = Create();
        await _harness.Ui.RunAsync(() => OpenAsync(form));
        _harness.Ui.Post(() => form.Menu.Shown[2].Command!.Execute(null));
        _harness.Ui.Post(() => form.Composer.Text = "Review the change");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);

        _harness.World.Threads.AgentOrigins.ShouldBe([AgentOrigin.EveryProject]);
    }

    [Fact]
    public void A_disabled_row_chooses_nothing()
    {
        using NewThreadViewModel form = Create();

        _harness.Ui.Post(() => form.ChooseAgent(Broken));

        _harness.Ui.Run(() => form.ChosenAgent).ShouldBeNull();
        _harness.Ui.Run(() => form.Composer.Chips[0].Label).ShouldBe("assistant");
    }

    [Fact]
    public async Task With_no_agent_chosen_the_thread_starts_as_before()
    {
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Composer.Text = "Hello");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);

        _harness.World.Threads.AgentStarts.ShouldBeEmpty();
        _harness.World.Threads.Starts.ShouldBe([new StartCall(Source, "Hello")]);
    }

    [Fact]
    public async Task A_refused_agent_keeps_the_text_and_says_why_under_the_chips()
    {
        _harness.World.Threads.RefuseAgentsWith = "agents/reviewer.md: The skill notes is not in either .saffron/skills/";
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.ChooseAgent(Reviewer));
        _harness.Ui.Post(() => form.Composer.Text = "keep me");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.AgentProblem is not null);

        _harness.Ui.Run(() => form.Composer.Text).ShouldBe("keep me");
        _harness.Ui.Run(() => form.StatusLine).ShouldBe("The agent could not be started: agents/reviewer.md: The skill notes is not in either .saffron/skills/");
        _harness.Ui.Run(() => form.StatusIsDanger).ShouldBeTrue();
        _harness.Ui.Post(() => form.ChooseAgent(Reviewer));
        _harness.Ui.Run(() => form.AgentProblem).ShouldBeNull();
    }

    [Fact]
    public void A_started_threads_chip_names_its_agent_and_the_assistants_reads_single_agent()
    {
        ChipWords.LabelOf(new ComposerChip("agent", "reviewer", IsLiteral: false, HasMenu: false)).ShouldBe("reviewer");
        ChipWords.LabelOf(new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: false)).ShouldBe("Single agent");
    }
}
