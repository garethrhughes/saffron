using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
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

/// <summary>Feature 0047, round B (DQ-218): the rule's rows as the Commit panel draws them, where the rule stands above the switches and where it stands under them.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ReviewRuleInPanelTests : IDisposable
{
    private const string Project = "project-1";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;
    private readonly CommitView _view;

    static ReviewRuleInPanelTests() => PopoverHeightTests.Prepare();

    public ReviewRuleInPanelTests()
    {
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard))
        {
            Rules = _harness.World.ReviewRules,
            Agents = (_, _) => Task.FromResult<IReadOnlyList<AgentChoice>>([new("infosec", null, AgentOrigin.EveryProject, null)]),
        };
        _view = _harness.Ui.Run(() => new CommitView { BindingContext = _panel });
    }

    public void Dispose()
    {
        KeyboardState.Reset();
        _panel.Dispose();
        _harness.Dispose();
    }

    private async Task ShowAsync(ReviewCheck check)
    {
        _harness.World.Commits.Set(new CommitState(Thread, CommitUnavailable.None, "tree-1", [new("1", ChangeKind.Modified, "a.txt")], MoreFiles: 0, check, LastCommit: null) { ProjectId = Project });
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);
    }

    /// <summary>Infosec of round B, L-3: what the button does is never answered by a key that was down before it was there, nor by one or a click that came too soon.</summary>
    [Fact]
    public async Task A_held_key_never_presses_Commit_without_hooks_and_a_click_does_though_a_key_repeats()
    {
        await ShowAsync(new ReviewCheck(Met: true, [new ReviewerCheck("reviewer", "ok == true", ReviewerStatus.Passed, null)]));
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.ShowsRefusal && !_panel.IsBusy);
        ContentButton button = _harness.Ui.Run(() => All<RefusalView>().Single(view => DesignId.GetId(view) == "div:commit refusal").ActionButton);

        _harness.Ui.Run(() => (button.AcceptsPointerPress!(), button.AcceptsKeyPress!())).ShouldBe((false, false));
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.Keyboard.IsRepeat = true;
        _harness.Ui.Post(button.BeginKeyboardPress);
        _harness.Ui.Post(button.ActivateFromKeyboard);
        _harness.Ui.Run(() => (button.AcceptsPointerPress!(), button.AcceptsKeyPress!(), _harness.World.Commits.Requests.Count)).ShouldBe((true, false, 1));
        _harness.Keyboard.IsRepeat = false;
        _harness.Ui.Run(() => button.AcceptsKeyPress!()).ShouldBeTrue();

        _harness.Ui.Post(() => button.SetKeyboardFocus(true, byUser: false));

        _harness.Ui.Run(() => (button.AcceptsPointerPress!(), button.AcceptsKeyPress!())).ShouldBe((false, false));
    }

    /// <summary>Code review, minor: as every command of the panel, for a tool that presses no key and no pointer button.</summary>
    [Theory]
    [InlineData("Why")]
    [InlineData("Add")]
    [InlineData("Remove")]
    [InlineData("Choose")]
    public async Task Why_and_each_press_on_the_rules_rows_start_a_held_draft(string press)
    {
        await ShowAsync(new ReviewCheck(Met: true, [new ReviewerCheck("reviewer", "ok == true", ReviewerStatus.Passed, null)]));
        await _harness.Ui.RunAsync(() => _panel.EditRuleCommand.ExecuteAsync(null));
        ReviewRuleEditor editor = _harness.Ui.Run(() => _panel.RuleEditor).ShouldNotBeNull();
        int allowed = 0;
        _panel.DraftsAllowed += () => allowed++;

        _harness.Ui.Post(() =>
        {
            switch (press)
            {
                case "Why":
                    All<RefusalView>().ToList().ForEach(view => view.WhyButton.Activate());
                    break;
                case "Add":
                    editor.AddCommand.Execute(null);
                    break;
                case "Remove":
                    editor.Rows[0].RemoveCommand.Execute(null);
                    break;
                default:
                    editor.Rows[0].ChooseCommand.Execute(null);
                    break;
            }
        });

        _harness.Ui.Run(() => allowed).ShouldBe(press == "Why" ? 3 : 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Change_brings_the_rows_into_view_and_the_list_of_agents_opens_beside_its_button(bool met)
    {
        _harness.World.Commits.Set(new CommitState(Thread, CommitUnavailable.None, "tree-1", [new("1", ChangeKind.Modified, "a.txt")], MoreFiles: 0,
            new ReviewCheck(met, [new ReviewerCheck("reviewer", "ok == true", met ? ReviewerStatus.Passed : ReviewerStatus.NotReviewed, null)]), LastCommit: null)
        {
            ProjectId = Project,
        });
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);
        FormScroll body = _harness.Ui.Run(() => All<FormScroll>().Single(scroll => DesignId.GetId(scroll) == "div:commit body"));
        _harness.Ui.Run(() => body.IsAwaitingPlace).ShouldBeFalse();

        await _harness.Ui.RunAsync(() => _panel.EditRuleCommand.ExecuteAsync(null));

        _harness.Ui.Run(() => body.IsAwaitingPlace).ShouldBeTrue();
        ContentButton choose = _harness.Ui.Run(() => All<ReviewRuleSection>().Single(section => section.IsVisible).GetVisualTreeDescendants().OfType<ContentButton>()
            .Single(button => SemanticProperties.GetDescription(button) == "Reviewer reviewer"));
        _harness.Ui.Post(choose.Activate);
        Popover menu = _harness.Ui.Run(() => All<Popover>().Single());
        await _harness.Ui.Until(() => menu.IsOpen);
        _harness.Ui.Run(() => menu.Anchor).ShouldBeSameAs(choose);

        _harness.Ui.Post(() => _panel.RuleEditor!.CancelCommand.Execute(null));
        _harness.Ui.Run(() => menu.IsOpen).ShouldBeFalse("a closed editor takes its list with it");
    }

    /// <summary>Code review of round B, Major 3: where the strips scroll, a refusal that comes is not left under the warnings.</summary>
    [Fact]
    public async Task A_refusal_is_brought_into_view_among_the_strips()
    {
        await ShowAsync(new ReviewCheck(Met: true, [new ReviewerCheck("reviewer", "ok == true", ReviewerStatus.Passed, null)]));
        StripBox strips = _harness.Ui.Run(() => All<StripBox>().Single());
        _harness.Ui.Run(() => (strips.IsVisible, strips.Pane.IsAwaitingPlace)).ShouldBe((false, false));
        _harness.World.Commits.NextRefusal = new CommitRefused(CommitRefusal.Failed, "a hook said no");

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));

        await _harness.Ui.Until(() => strips.IsVisible);
        _harness.Ui.Run(() => strips.Pane.IsAwaitingPlace).ShouldBeTrue();
    }

    /// <summary>At 960 by 640 a strip that came pushed the box out, and what was typed in it went where nobody saw it.</summary>
    [Fact]
    public async Task The_message_box_comes_into_view_whole_when_it_is_typed_in()
    {
        await ShowAsync(new ReviewCheck(Met: true, [new ReviewerCheck("reviewer", "ok == true", ReviewerStatus.Passed, null)]));
        List<double> asked = _harness.Ui.Run(() =>
        {
            FormScroll body = All<FormScroll>().Single(scroll => DesignId.GetId(scroll) == "div:commit body");
            Border box = All<Border>().Single(border => DesignId.GetId(border) == "textarea:#cm-msg");
            for (Element part = box; !ReferenceEquals(part, body); part = part.Parent)
            {
                ((VisualElement)part).Frame = new Rect(0, 0, 400, 1000);
            }

            body.Frame = new Rect(0, 0, 400, 134);
            box.Frame = new Rect(0, 300, 400, 122);
            List<double> to = [];
            body.ScrollToRequested += (_, args) => to.Add(args.ScrollY);
            Editor editor = (Editor)box.Content!;
            editor.Text = "drafted, typed";
            return to;
        });

        asked.ShouldBe([294]);
    }

    private IEnumerable<T> All<T>() => ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<T>();
}
