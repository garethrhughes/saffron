using Saffron.Contracts.Changes;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>What each key does in the Changes panel's three stops (feature 0005, section 10.4).</summary>
public sealed class ChangesKeysTests
{
    private static KeyChord Key(string name, KeyModifiers modifiers = KeyModifiers.None) => new(modifiers, name);

    private static async Task<(Harness Harness, ChangesViewModel Panel)> OpenedAsync(string fixture = Fixtures.ThreadWithChanges)
    {
        Harness harness = new(Fixtures.Create(fixture)!);
        ChangesViewModel panel = new(harness.World.Changes, harness.Ui, harness.Time, Fixtures.MainThread);
        harness.Ui.Post(() => panel.Open());
        await harness.Ui.Until(() => panel.IsLoaded && !panel.IsFileLoading);
        return (harness, panel);
    }

    [Fact]
    public async Task In_the_scope_group_right_and_left_choose_and_space_or_enter_presses_the_other()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync();
        using Harness _ = harness;

        harness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(KeyboardStop.Right))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Scope).ShouldBe(ChangesScope.WholeThread);
        harness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(KeyboardStop.Right))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Scope).ShouldBe(ChangesScope.WholeThread);
        harness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(KeyboardStop.Left))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Scope).ShouldBe(ChangesScope.ThisRound);
        harness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(KeyboardStop.Space))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Scope).ShouldBe(ChangesScope.WholeThread);
        harness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(KeyNames.Enter))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Scope).ShouldBe(ChangesScope.ThisRound);
    }

    [Theory]
    [InlineData(KeyboardStop.Up)]
    [InlineData(KeyboardStop.Down)]
    [InlineData(KeyboardStop.Home)]
    [InlineData(KeyNames.Tab)]
    [InlineData("D")]
    public async Task The_scope_group_leaves_every_other_key_alone(string key)
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync();
        using Harness _ = harness;

        harness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(key))).ShouldBeFalse();
        harness.Ui.Run(() => panel.Scope).ShouldBe(ChangesScope.ThisRound);
    }

    [Fact]
    public async Task A_key_with_a_modifier_is_never_a_stops()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync();
        using Harness _ = harness;

        harness.Ui.Run(() => ChangesKeys.ForScope(panel, Key(KeyboardStop.Right, KeyModifiers.Primary))).ShouldBeFalse();
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.Down, KeyModifiers.Shift))).ShouldBeFalse();
        ChangesKeys.ForDiff(Key(KeyboardStop.End, KeyModifiers.Alt)).ShouldBeNull();
        harness.Ui.Run(() => (panel.Scope, panel.Selected)).ShouldBe((ChangesScope.ThisRound, panel.Files[0]));
    }

    [Fact]
    public async Task In_the_file_list_the_arrows_home_and_end_move_the_selection()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync();
        using Harness _ = harness;

        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.Down))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[1]);
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.End))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[2]);
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.Up))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[1]);
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.Home))).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[0]);

        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.Left))).ShouldBeFalse();
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.Space))).ShouldBeFalse();
    }

    /// <summary>Feature 0050, AC-1: after a press on a file the keys go on from it. The view gives the list the keyboard; <c>check-scrolling.sh</c> presses one.</summary>
    [Fact]
    public async Task A_press_on_a_file_asks_for_the_keyboard_and_a_key_does_not()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync();
        using Harness _ = harness;
        int asked = 0;
        panel.FilePressed += () => asked++;

        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.Down))).ShouldBeTrue();
        asked.ShouldBe(0);
        harness.Ui.Run(() =>
        {
            panel.Files[0].SelectCommand.Execute(null);
            return asked;
        }).ShouldBe(1);
    }

    [Fact]
    public async Task In_the_file_list_page_up_and_page_down_move_by_what_is_seen()
    {
        (Harness harness, ChangesViewModel panel) = await OpenedAsync(Fixtures.MoreThanFits);
        using Harness _ = harness;
        const int seen = 8;

        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.PageDown), seen)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[7], "the last row that was seen is the first of the next page");
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.PageDown), seen)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[14]);
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.PageUp), seen)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[7]);
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.PageDown), 100)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[Fixtures.FilesOfTheRound - 1]);
        harness.Ui.Run(() => ChangesKeys.ForFiles(panel, Key(KeyboardStop.PageUp), 100)).ShouldBeTrue();
        harness.Ui.Run(() => panel.Selected).ShouldBe(panel.Files[0]);
    }

    [Theory]
    [InlineData(KeyboardStop.Up, ListKey.LineUp)]
    [InlineData(KeyboardStop.Down, ListKey.LineDown)]
    [InlineData(KeyboardStop.PageUp, ListKey.PageUp)]
    [InlineData(KeyboardStop.PageDown, ListKey.PageDown)]
    [InlineData(KeyboardStop.Home, ListKey.Home)]
    [InlineData(KeyboardStop.End, ListKey.End)]
    public void In_the_diff_the_arrows_move_a_line_and_the_paging_keys_a_page_or_to_an_end(string key, ListKey move)
    {
        ChangesKeys.ForDiff(Key(key)).ShouldBe(move);
    }

    [Theory]
    [InlineData(KeyboardStop.Left)]
    [InlineData(KeyboardStop.Space)]
    [InlineData(KeyNames.Enter)]
    public void The_diff_leaves_every_other_key_alone(string key)
    {
        ChangesKeys.ForDiff(Key(key)).ShouldBeNull();
    }

    [Fact]
    public void Escape_asks_to_leave_the_panel_from_any_stop()
    {
        ChangesKeys.IsLeave(Key(KeyNames.Escape)).ShouldBeTrue();
        ChangesKeys.IsLeave(Key(KeyNames.Escape, KeyModifiers.Shift)).ShouldBeFalse();
        ChangesKeys.IsLeave(Key(KeyNames.Enter)).ShouldBeFalse();
    }
}
