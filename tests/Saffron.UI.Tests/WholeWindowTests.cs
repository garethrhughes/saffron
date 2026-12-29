using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0050, AC-6, AC-6a and AC-6b (DQ-541): the changes fill the window beside the rail, come back as they were, and a request that waits is a bar there.</summary>
public sealed class WholeWindowTests
{
    private static readonly KeyChord Whole = new(KeyModifiers.Primary | KeyModifiers.Shift, "F");
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ApprovalCard Card(long requestSeq = 5, string input = "npm install --save-dev msw") =>
        new(requestSeq, CallSeq: 4, "run", ToolKind.Command, input, null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0);

    private static async Task<(Harness Harness, ThreadViewModel Thread, List<string> Told)> ShownAsync(ChangesPanelState? panel = null)
    {
        Harness harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
        ThreadViewModel thread = new(harness.Services, Fixtures.MainThread, panel);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Title.Length > 0);
        List<string> told = [];
        harness.Ui.Post(() => thread.Announced += told.Add);
        return (harness, thread, told);
    }

    [Fact]
    public async Task The_button_fills_the_window_and_the_same_again_brings_it_back_with_its_file()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        await harness.Ui.Until(() => thread.Changes.HasFiles);
        harness.Ui.Post(() => thread.Changes.MoveSelection(FileMove.Down));
        object? file = harness.Ui.Run(() => thread.Changes.Files.Rows.Single(row => row.IsSelected));

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsChangesList, thread.ShowsHeader, thread.ShowsThread, thread.WholeWindowName)).ShouldBe((true, true, false, false, "Back to the thread"));
        harness.Ui.Run(() => thread.Changes.Files.Rows.Single(row => row.IsSelected)).ShouldBe(file);

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsChangesList, thread.ShowsHeader, thread.ShowsThread, thread.WholeWindowName)).ShouldBe((false, true, true, true, "Whole window"));
        harness.Ui.Run(() => thread.Changes.Files.Rows.Single(row => row.IsSelected)).ShouldBe(file);
    }

    [Fact]
    public async Task Its_key_opens_it_from_a_closed_panel_and_held_is_one_press()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;

        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeTrue();

        harness.Keyboard.IsRepeat = true;
        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeTrue();

        harness.Keyboard.IsRepeat = false;
        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsChangesOpen)).ShouldBe((false, true));

        harness.Ui.Post(() => thread.Dispose());
        (harness.Keyboard.Listening(Whole), harness.Keyboard.Listening(Escape)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task Escape_brings_it_back_and_is_nobodys_afterwards()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        int before = harness.Keyboard.Listening(Escape);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsChangesOpen)).ShouldBe((false, true));
        harness.Keyboard.Listening(Escape).ShouldBe(before);
    }

    [Fact]
    public async Task Escape_goes_to_a_menu_first()
    {
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleMoreMenuCommand.Execute(null));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsMoreMenuOpen, thread.IsWholeWindow)).ShouldBe((false, true));

        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(() => thread.IsWholeWindow).ShouldBeFalse();
    }

    [Fact]
    public async Task Another_view_of_the_panel_a_closed_panel_and_another_thread_end_it()
    {
        ChangesPanelState panel = new();
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync(panel);
        using Harness open = harness;
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleEventsCommand.Execute(null));
        harness.Ui.Run(() => (panel.IsWhole, thread.IsEventsOpen, thread.ShowsThread)).ShouldBe((false, true, true));

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ToggleChangesCommand.Execute(null));
        harness.Ui.Run(() => (panel.IsWhole, thread.IsPanelOpen, thread.ShowsThread)).ShouldBe((false, false, true));

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.Dispose());
        (panel.IsWhole, panel.IsOpen).ShouldBe((false, true));
    }

    [Fact]
    public async Task A_request_does_not_close_it_not_even_in_a_narrow_window_and_the_bar_follows_the_requests()
    {
        // AC-6b: over the thread, the panel would have closed.
        (Harness harness, ThreadViewModel thread, List<string> told) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.PanelOverlays = true);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));

        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsPanelClose, thread.WaitingRequest?.Line)).ShouldBe((true, false, "npm install --save-dev msw"));

        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card(5) with { MoreWaiting = 1 }))));
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card(7, "rm -rf dist")))));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.WaitingRequest?.Line)).ShouldBe((true, "rm -rf dist"));

        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(null))));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.HasWaitingRequest)).ShouldBe((true, false));

        // The title and the line, once for each request, and nothing else.
        harness.Ui.Run(() => told.ToList()).ShouldBe(["The agent wants to run a command: npm install --save-dev msw", "The agent wants to run a command: rm -rf dist"]);
    }

    [Fact]
    public async Task A_request_that_waited_already_is_said_as_the_window_is_filled_and_once()
    {
        (Harness harness, ThreadViewModel thread, List<string> told) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        harness.Ui.Post(told.Clear);

        for (int press = 0; press < 3; press++)
        {
            harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        }

        harness.Ui.Run(() => told.ToList()).ShouldBe(["The agent wants to run a command: npm install --save-dev msw"]);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Show_it_goes_to_the_thread_asks_for_the_card_and_answers_nothing(bool overlays, bool panelStays)
    {
        (Harness harness, ThreadViewModel thread, List<string> told) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.PanelOverlays = overlays);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        List<bool> asked = [];
        harness.Ui.Post(() => thread.Terminal.WaitingAsked += asked.Add);

        harness.Ui.Post(() => thread.ShowRequest(byKey: true));

        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsThread, thread.IsPanelOpen, thread.HasWaitingRequest)).ShouldBe((false, true, panelStays, true));
        harness.Ui.Run(() => asked.ToList()).ShouldBe([true]);
        harness.World.Threads.Answers.ShouldBeEmpty();
        harness.Ui.Run(() => told.Any(said => said.Contains("closed", StringComparison.Ordinal))).ShouldBeFalse();
    }

    [Fact]
    public async Task What_was_pressed_in_the_whole_window_is_no_press_on_the_card()
    {
        // The card was drawn, and its guard over, before the window was filled.
        (Harness harness, ThreadViewModel thread, List<string> _) = await ShownAsync();
        using Harness open = harness;
        using ThreadViewModel shown = thread;
        harness.Ui.Post(() => thread.Apply(Batch(new ApprovalChanged(Card()))));
        ApprovalCardRow card = harness.Ui.Run(() => thread.Rows.Rows.OfType<ApprovalCardRow>().Single());
        harness.Ui.Post(card.Arm);
        harness.Time.Advance(CardPointerGuard.Length);
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();

        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Post(() => thread.ShowRequest());
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();

        harness.Time.Advance(CardPointerGuard.Length);
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => harness.Keyboard.Press(Escape)).ShouldBeTrue();
        harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();
    }

    [Fact]
    public async Task Stages_takes_its_place_and_the_key_takes_it_back()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WorkflowStrip)!);
        ChangesPanelState panel = new();
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread, panel);
        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Strip.IsShown);
        harness.Ui.Post(() => thread.ToggleWholeWindowCommand.Execute(null));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.ShowsStrip)).ShouldBe((true, false));

        harness.Ui.Post(() => thread.OpenStages(null));
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsStagesOpen, panel.IsWhole, thread.ShowsStrip)).ShouldBe((false, true, false, true));

        harness.Ui.Run(() => harness.Keyboard.Press(Whole)).ShouldBeTrue();
        harness.Ui.Run(() => (thread.IsWholeWindow, thread.IsStagesOpen)).ShouldBe((true, false));
    }
}
