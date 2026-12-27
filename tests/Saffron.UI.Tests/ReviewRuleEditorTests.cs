using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0047, round B (DQ-218; CommitMessages, "The review rule"): the rule in rows, which stands alone, so a project's settings can hold it too.</summary>
public sealed class ReviewRuleEditorTests : IDisposable
{
    private static readonly AgentChoice[] Agents =
    [
        new("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null),
        new("triage", "Sorts findings", AgentOrigin.Project, null),
        new("broken", null, AgentOrigin.Project, "Its file can't be read."),
        new("infosec", "Audits", AgentOrigin.EveryProject, null),
        new("reviewer", "Reviews", AgentOrigin.Saffron, null),
        new("feature", "A cycle", AgentOrigin.EveryProject, null) { Kind = AgentChoiceKind.Workflow },
    ];

    private readonly Harness _harness = new();
    private readonly List<IReadOnlyList<ReviewRequirement>> _saved = [];
    private int _cancelled;

    public void Dispose() => _harness.Dispose();

    private FakeReviewRules Rules => _harness.World.ReviewRules;

    private async Task<ReviewRuleEditor> OpenAsync(params ReviewRequirement[] reviewers)
    {
        ReviewRuleEditor editor = _harness.Ui.Run(() => new ReviewRuleEditor(
            Rules, _harness.Ui, reviewers, _ => Task.FromResult<IReadOnlyList<AgentChoice>>(Agents),
            rule =>
            {
                _saved.Add(rule);
                return Task.CompletedTask;
            },
            () => _cancelled++));
        await CheckedAsync(editor);
        return editor;
    }

    private Task CheckedAsync(ReviewRuleEditor editor) => _harness.Ui.RunAsync(() => editor.Checking);

    private async Task OpenListAsync(ReviewRuleEditor editor, int row) => await _harness.Ui.RunAsync(() => editor.Rows[row].ChooseCommand.ExecuteAsync(null));

    private void Choose(ReviewRuleEditor editor, string agent) =>
        _harness.Ui.Post(() => editor.Menu.Shown.Single(item => item.Kind == PopoverItemKind.Option && item.Label == agent).Command!.Execute(null));

    [Fact]
    public async Task The_list_has_the_chips_headings_and_no_assistant_or_workflow()
    {
        ReviewRuleEditor editor = await OpenAsync(new ReviewRequirement("reviewer", "ok == true"));

        await OpenListAsync(editor, 0);

        _harness.Ui.Run(() => (editor.IsMenuOpen, string.Join(" | ", editor.Menu.Shown.Select(item => item.Label))))
            .ShouldBe((true, "This project | triage | broken | Every project | infosec | Saffron | reviewer"));
    }

    [Theory]
    [InlineData("triage", true)]
    [InlineData("infosec", false)]
    public async Task Only_an_agent_chosen_under_this_project_is_the_projects_own(string agent, bool fromProject)
    {
        ReviewRuleEditor editor = await OpenAsync(new ReviewRequirement("reviewer", "ok == true"));
        await OpenListAsync(editor, 0);

        Choose(editor, agent);
        await CheckedAsync(editor);
        await _harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null));

        _saved.ShouldHaveSingleItem().ShouldBe([new ReviewRequirement(agent, "ok == true", fromProject)]);
        _harness.Ui.Run(() => editor.IsMenuOpen).ShouldBeFalse();
    }

    [Fact]
    public async Task A_reviewer_that_is_the_projects_own_agent_says_that_the_rule_trusts_it()
    {
        ReviewRuleEditor editor = await OpenAsync(new("reviewer", "ok == true"), new("triage", "findings == 0", FromProject: true));

        _harness.Ui.Run(() => editor.ProjectNote).ShouldBe("This rule trusts this project's own agent, triage.");
        CommitSentences.ProjectsOwn("triage", framesWords: true)
            .ShouldBe("triage is this project's own agent: whoever can change the project can change what it lets through.");
    }

    [Fact]
    public async Task A_new_row_waits_for_an_agent_and_a_condition_before_the_rule_can_be_saved()
    {
        ReviewRuleEditor editor = await OpenAsync(new ReviewRequirement("reviewer", "ok == true"));
        _harness.Ui.Run(() => editor.CanSave).ShouldBeTrue();
        Rules.ProblemOf = reviewer => reviewer.Agent.Length == 0 || reviewer.Condition.Length == 0 ? "Not filled in." : null;

        _harness.Ui.Post(() => editor.AddCommand.Execute(null));
        await CheckedAsync(editor);

        _harness.Ui.Run(() => (editor.CanSave, editor.Rows[1].AgentText, editor.Rows[1].Problem)).ShouldBe((false, "Choose an agent", string.Empty));

        await OpenListAsync(editor, 1);
        Choose(editor, "infosec");
        _harness.Ui.Run(() => editor.Rows[1].Condition = "verdict == \"approved\"");
        await CheckedAsync(editor);

        _harness.Ui.Run(() => editor.CanSave).ShouldBeTrue();
    }

    [Fact]
    public async Task The_shipped_reviewer_brings_its_own_condition_to_an_empty_row_only()
    {
        ReviewRuleEditor editor = await OpenAsync(new("infosec", "ok == true"), new(string.Empty, string.Empty));
        await OpenListAsync(editor, 0);
        Choose(editor, "reviewer");
        await OpenListAsync(editor, 1);
        Choose(editor, "reviewer");

        _harness.Ui.Run(() => editor.Rows.Select(row => row.Condition).ToArray()).ShouldBe(["ok == true", ReviewRuleView.DefaultCondition]);
    }

    [Fact]
    public async Task What_is_wrong_with_a_condition_stands_under_its_own_row_and_the_rule_cannot_be_saved()
    {
        ReviewRuleEditor editor = await OpenAsync(new("reviewer", "ok == true"), new("infosec", "ok == true"));
        Rules.ProblemOf = reviewer => reviewer.Condition == "ok =" ? "A comparison needs a value." : null;

        _harness.Ui.Run(() => editor.Rows[1].Condition = "ok =");
        await CheckedAsync(editor);

        _harness.Ui.Run(() => (editor.Rows[0].Problem, editor.Rows[1].Problem, editor.CanSave)).ShouldBe((string.Empty, "A comparison needs a value.", false));
    }

    [Fact]
    public async Task An_answer_about_an_earlier_condition_does_not_let_a_later_one_be_saved()
    {
        ReviewRuleEditor editor = await OpenAsync(new ReviewRequirement("reviewer", "ok == true"));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Rules.CheckHold = hold;
        Task first = _harness.Ui.Run(() =>
        {
            editor.Rows[0].Condition = "ok == false";
            return editor.Checking;
        });
        await _harness.Ui.RunAsync(() => Rules.CheckHeld.Task);
        Rules.ProblemOf = _ => "A comparison needs a value.";
        _harness.Ui.Run(() => editor.Rows[0].Condition = "ok =");
        await CheckedAsync(editor);

        hold.SetResult();
        await _harness.Ui.RunAsync(() => first);

        _harness.Ui.Run(() => (editor.CanSave, editor.Rows[0].Problem)).ShouldBe((false, "A comparison needs a value."));
    }

    [Fact]
    public async Task A_rule_with_no_reviewer_left_says_so_and_cannot_be_saved()
    {
        ReviewRuleEditor editor = await OpenAsync(new ReviewRequirement("reviewer", "ok == true"));

        _harness.Ui.Post(() => editor.Rows[0].RemoveCommand.Execute(null));
        await CheckedAsync(editor);

        _harness.Ui.Run(() => (editor.Problem, editor.CanSave)).ShouldBe(("A rule names one reviewer at least.", false));
    }

    [Fact]
    public async Task No_reviewer_is_added_past_the_most_a_rule_can_have()
    {
        ReviewRuleEditor editor = await OpenAsync([.. Enumerable.Range(0, ReviewRuleView.MostReviewers).Select(index => new ReviewRequirement($"agent-{index}", "ok == true"))]);

        _harness.Ui.Run(() => (editor.CanAdd, editor.AddCommand.CanExecute(null))).ShouldBe((false, false));
    }

    [Fact]
    public async Task Each_part_of_a_row_says_whose_it_is_to_a_screen_reader()
    {
        ReviewRuleEditor editor = await OpenAsync(new ReviewRequirement("triage", "findings == 0", FromProject: true));

        _harness.Ui.Run(() => (editor.Rows[0].ChooseName, editor.Rows[0].ConditionName, editor.Rows[0].RemoveName))
            .ShouldBe(("Reviewer triage, this project's own agent", "What counts as passing for triage", "Remove triage"));
    }

    [Fact]
    public async Task Cancel_is_the_owners()
    {
        ReviewRuleEditor editor = await OpenAsync(new ReviewRequirement("reviewer", "ok == true"));

        _harness.Ui.Post(() => editor.CancelCommand.Execute(null));

        (_cancelled, _saved.Count).ShouldBe((1, 0));
    }
}
