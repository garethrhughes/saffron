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

/// <summary>Feature 0047, round B (DQ-218): the rule's rows as the Commit panel draws them, where the rule stands above the switches and where it stands under them.</summary>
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
        _panel.Dispose();
        _harness.Dispose();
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
        FormScroll body = _harness.Ui.Run(() => All<FormScroll>().Single());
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

    private IEnumerable<T> All<T>() => ((IVisualTreeElement)_view).GetVisualTreeDescendants().OfType<T>();
}
