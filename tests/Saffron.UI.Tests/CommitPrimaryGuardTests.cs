using Microsoft.Maui.Controls;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Infosec M-2 over the links: Commit, Push and Open a pull request take turns in one place, so a second click meant for one of them would press the next, and send the
/// branch off the computer. Whenever the button there becomes another, pointer presses wait as they do for a card.
/// </summary>
public sealed class CommitPrimaryGuardTests : IDisposable
{
    private const string Branch = "saffron/provider-interface";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private static readonly PushFacts ToOrigin = new(PushUnavailable.None, "origin", Branch, Branch, "0123456789abcdef0123456789abcdef01234567", SomethingToPush: true, UpstreamSet: false);

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;
    private readonly CommitView _view;

    static CommitPrimaryGuardTests() => PopoverHeightTests.Prepare();

    public CommitPrimaryGuardTests()
    {
        _harness.Keyboard.HoldsFrames = true;
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard))
        {
            PullRequests = _harness.World.PullRequests,
        };
        _view = _harness.Ui.Run(() => new CommitView { BindingContext = _panel });
    }

    public void Dispose()
    {
        _panel.Dispose();
        _harness.Dispose();
    }

    private static CommitState WithChanges(PushFacts? push = null, bool pushOn = false) =>
        new(Thread, CommitUnavailable.None, "tree-1", [new("1", ChangeKind.Modified, "src/core/session.ts")], MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: null)
        {
            Push = push ?? ToOrigin,
            PushOn = pushOn,
        };

    private static CommitState NothingToCommit() => WithChanges() with { Files = [] };

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);
    }

    /// <summary>The panel is painted, and then waited for as long as a card is.</summary>
    private void Seen()
    {
        _harness.Ui.Post(_harness.Keyboard.Paint);
        _harness.Time.Advance(CardPointerGuard.Length);
    }

    private ContentButton Button(string id) => _harness.Ui.Run(() => ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<ContentButton>().Single(button => DesignId.GetId(button) == id));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_held_draft_has_a_link_under_the_box_that_starts_it(bool key)
    {
        // Feature 0047, DQ-268.
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(WithChanges());
        ContentButton link = Button("button:Draft a message");
        View line = (View)link.Parent;
        Layout form = (Layout)line.Parent;
        Label drafted = form[form.IndexOf(line) - 1].ShouldBeOfType<Label>();
        _harness.Ui.Run(() => (drafted.IsVisible, drafted.Text)).ShouldBe((false, string.Empty));
        _harness.Ui.Run(() => (link.Variant, SemanticProperties.GetDescription(link), line.IsVisible)).ShouldBe((ButtonVariant.Link, "Draft a message", true));
        ((IVisualTreeElement)line).GetVisualTreeDescendants().OfType<Label>().Select(label => label.Text).ShouldBe(["Not drafted yet.", "Draft a message"]);

        _harness.Ui.Post(key ? link.ActivateFromKeyboard : link.Activate);

        await _harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.DraftLine == CommitSentences.Drafted);
        _harness.Ui.Run(() => (line.IsVisible, drafted.IsVisible, drafted.Text)).ShouldBe((false, true, CommitSentences.Drafted));
    }

    private void Click(string id)
    {
        ContentButton button = Button(id);
        _harness.Ui.Post(() =>
        {
            button.BeginPointerPress();
            button.Activate();
        });
    }

    [Fact]
    public async Task A_second_click_meant_for_Commit_does_not_push()
    {
        await ShowAsync(WithChanges());
        Seen();
        _harness.World.Commits.Set(NothingToCommit());
        Click("button:Commit primary");
        await _harness.Ui.Until(() => _panel.ShowsPushOffer && !_panel.IsBusy);
        _harness.World.Commits.Requests.Count.ShouldBe(1);

        Click("button:Push primary");
        Presses().ShouldBeFalse();
        Seen();
        _harness.Keyboard.PressAge = TimeSpan.FromMilliseconds(1);
        Click("button:Push primary");
        Presses().ShouldBeFalse("made before it was painted for long enough");
        _harness.Keyboard.PressAge = TimeSpan.Zero;

        Click("button:Push primary");
        await _harness.Ui.Until(() => _harness.World.Commits.Pushes.Count == 1);

        bool Presses() => _harness.Ui.Run(() => _panel.IsBusy || _harness.World.Commits.Pushes.Count > 0);
    }

    /// <summary>It says something else now, and does more: the switch was read again as the user pressed.</summary>
    [Fact]
    public async Task Commit_that_becomes_Commit_and_push_waits_again()
    {
        await ShowAsync(WithChanges());
        Seen();
        _harness.Ui.Run(_panel.AcceptsPrimaryPress).ShouldBeTrue();

        await ShowAsync(WithChanges(pushOn: true));
        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.AcceptsPrimaryPress())).ShouldBe(("Commit and push", false));

        Seen();
        _harness.Ui.Run(_panel.AcceptsPrimaryPress).ShouldBeTrue();
    }

    [Fact]
    public async Task What_changes_around_the_button_does_not_hold_it_back()
    {
        await ShowAsync(WithChanges());
        Seen();

        await ShowAsync(WithChanges() with { Files = [new("1", ChangeKind.Modified, "a.txt"), new("2", ChangeKind.Added, "b.txt")] });

        _harness.Ui.Run(_panel.AcceptsPrimaryPress).ShouldBeTrue();
    }

    [Fact]
    public async Task A_panel_that_opens_under_the_pointer_waits()
    {
        await ShowAsync(WithChanges());
        Seen();
        _harness.Ui.Post(() => _panel.SetShown(false, open: false));

        _harness.Ui.Post(() => _panel.SetShown(true, open: true));

        _harness.Ui.Run(_panel.AcceptsPrimaryPress).ShouldBeFalse();
    }

    [Theory]
    [InlineData("button:Commit primary")]
    [InlineData("button:Push primary")]
    [InlineData("button:Open PR primary")]
    public void Each_of_the_three_asks(string id)
    {
        ContentButton button = Button(id);

        _harness.Ui.Run(() => button.AcceptsPointerPress.ShouldNotBeNull()()).ShouldBeFalse();
    }

    /// <summary>A key that only the button with the focus gets, and an assistive technology's action, are never held back (D-19).</summary>
    [Fact]
    public async Task By_the_keyboard_it_commits_at_once()
    {
        await ShowAsync(WithChanges());

        ContentButton button = Button("button:Commit primary");
        _harness.Ui.Post(button.ActivateFromKeyboard);

        await _harness.Ui.Until(() => _harness.World.Commits.Requests.Count == 1);
    }
}
