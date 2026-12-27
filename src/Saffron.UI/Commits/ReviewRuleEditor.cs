using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Commits;

/// <summary>
/// A project's review rule in rows (feature 0047, round B; DQ-218, CommitMessages): for each reviewer its agent, chosen from a list with the agent chip's headings, and
/// what counts as passing. It knows nothing of where it is shown, so the Commit panel and a project's settings can hold the same one (DQ-200). What it saves is what the
/// rows say; the engine checks the names and conditions, and Save waits for its answer.
/// </summary>
public sealed partial class ReviewRuleEditor : ObservableObject
{
    private readonly IReviewRules _rules;
    private readonly IUiDispatcher _ui;
    private readonly Func<CancellationToken, Task<IReadOnlyList<AgentChoice>>> _agents;
    private readonly Func<IReadOnlyList<ReviewRequirement>, Task> _save;
    private readonly Action _cancel;
    private readonly Action? _pressed;

    // Each change of the rows: an answer about an earlier one is not about these.
    private int _change;
    private ReviewerRow? _choosing;

    // The rule as the rows last had it from the engine.
    private IReadOnlyList<ReviewRequirement> _rule;

    /// <param name="agents">The agents of the project, as its new-thread form lists them.</param>
    /// <param name="save">Sets the rule; the owner closes the editor, or gives it <see cref="Refuse"/>.</param>
    /// <param name="pressed">Told of each press on the rows: the user acts in the window, whatever holds them.</param>
    public ReviewRuleEditor(
        IReviewRules rules, IUiDispatcher ui, IReadOnlyList<ReviewRequirement> reviewers, Func<CancellationToken, Task<IReadOnlyList<AgentChoice>>> agents,
        Func<IReadOnlyList<ReviewRequirement>, Task> save, Action cancel, Action? pressed = null)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        _rules = rules;
        _ui = ui;
        _agents = agents;
        _save = save;
        _cancel = cancel;
        _pressed = pressed;
        _rule = reviewers;
        foreach (ReviewRequirement reviewer in reviewers)
        {
            Rows.Add(new ReviewerRow(this, reviewer.Agent, reviewer.Condition, reviewer.FromProject));
        }

        _ = Changed();
    }

    public ObservableCollection<ReviewerRow> Rows { get; } = [];

    /// <summary>Why the rule could not be saved, or can't be; empty for nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool ShowsProblem => Problem.Length > 0;

    /// <summary>What it means that a reviewer is the project's own agent; a sentence for each, empty with none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsProjectNote))]
    public partial string ProjectNote { get; private set; } = string.Empty;

    public bool ShowsProjectNote => ProjectNote.Length > 0;

    /// <summary>The engine would take every row as it stands.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool CanSave { get; private set; }

    public bool CanAdd => Rows.Count < ReviewRuleView.MostReviewers;

    /// <summary>The agents a row can have, under the headings of the agent chip.</summary>
    public PopoverList Menu { get; } = new();

    [ObservableProperty]
    public partial bool IsMenuOpen { get; private set; }

    /// <summary>The latest check of the rows; complete when none is under way.</summary>
    public Task Checking { get; private set; } = Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        _pressed?.Invoke();
        Rows.Add(new ReviewerRow(this, string.Empty, string.Empty, fromProject: false));
        _ = Changed();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => _save([.. Rows.Select(row => row.Requirement)]);

    [RelayCommand]
    private void Cancel() => _cancel();

    [RelayCommand]
    private void CloseMenu()
    {
        IsMenuOpen = false;
        _choosing = null;
    }

    /// <summary>The engine did not take the rule: it says why, and the rows stay.</summary>
    public void Refuse(string problem) => Problem = problem;

    /// <summary>The rule was given reviewers while the rows are open (a suggestion accepted): each comes in as a row, and what the user has written stays.</summary>
    public void TakeIn(IReadOnlyList<ReviewRequirement> rule)
    {
        ReviewRequirement[] added = [.. rule.Except(_rule).Except(Rows.Select(row => row.Requirement))];
        _rule = rule;
        foreach (ReviewRequirement reviewer in added)
        {
            Rows.Add(new ReviewerRow(this, reviewer.Agent, reviewer.Condition, reviewer.FromProject));
        }

        _ = Changed();
    }

    internal void Remove(ReviewerRow row)
    {
        _pressed?.Invoke();
        CloseMenu();
        Rows.Remove(row);
        _ = Changed();
    }

    internal async Task ChooseAsync(ReviewerRow row)
    {
        _pressed?.Invoke();
        if (IsMenuOpen)
        {
            CloseMenu();
            return;
        }

        _choosing = row;
        IReadOnlyList<AgentChoice> agents = await Task.Run(() => _agents(CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (ReferenceEquals(_choosing, row))
            {
                Menu.Show(CommitSentences.ReviewerList, Items(row, agents));
                IsMenuOpen = true;
            }
        });
    }

    // The rule names an agent and does not run it, so one that can't start now can be named, with its reason under it.
    private IEnumerable<PopoverItem> Items(ReviewerRow row, IReadOnlyList<AgentChoice> agents)
    {
        AgentChoice[] named = [.. agents.Where(agent => agent.Kind == AgentChoiceKind.Agent && agent.Origin != AgentOrigin.BuiltIn)];
        if (named.Length == 0)
        {
            yield return PopoverItem.Empty(CommitSentences.NoReviewers);
        }

        AgentOrigin? section = null;
        foreach (AgentChoice agent in named)
        {
            if (agent.Origin != section && AgentSentences.SectionOf(agent.Origin) is string heading)
            {
                section = agent.Origin;
                yield return PopoverItem.Section(heading);
            }

            bool fromProject = agent.Origin == AgentOrigin.Project;
            yield return PopoverItem.Option(
                agent.Name, new RelayCommand(() => Take(row, agent.Name, fromProject)), isCurrent: row.Agent == agent.Name && row.FromProject == fromProject,
                detail: agent.Unavailable ?? agent.Description ?? string.Empty, detailIsWarning: !agent.CanChoose);
        }
    }

    private void Take(ReviewerRow row, string agent, bool fromProject)
    {
        _pressed?.Invoke();
        CloseMenu();
        row.Take(agent, fromProject);
        _ = Changed();
    }

    /// <summary>A row changed: Save is off until the engine has looked at what the rows say now.</summary>
    internal Task Changed()
    {
        int change = ++_change;
        CanSave = false;
        Problem = Rows.Count == 0 ? CommitSentences.OneReviewer : string.Empty;
        ProjectNote = string.Join('\n', Rows.Where(row => row.FromProject).Select(row => CommitSentences.ProjectsOwn(row.Agent, SecurityWords.ProjectAgent)).Distinct());
        AddCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanAdd));
        return Checking = CheckAsync(change, [.. Rows], [.. Rows.Select(row => row.Requirement)]);
    }

    private async Task CheckAsync(int change, ReviewerRow[] rows, ReviewRequirement[] reviewers)
    {
        IReadOnlyList<string?> problems = await Task.Run(() => _rules.CheckAsync(reviewers, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (change != _change)
            {
                return;
            }

            for (int index = 0; index < rows.Length; index++)
            {
                rows[index].Say(problems[index]);
            }

            CanSave = rows.Length > 0 && problems.All(problem => problem is null);
        });
    }
}

/// <summary>One reviewer of the rule in the editor.</summary>
public sealed partial class ReviewerRow : ObservableObject
{
    private readonly ReviewRuleEditor _editor;

    internal ReviewerRow(ReviewRuleEditor editor, string agent, string condition, bool fromProject)
    {
        _editor = editor;
        Agent = agent;
        FromProject = fromProject;
        Condition = condition;
    }

    /// <summary>Its name; empty until one is chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgentText), nameof(ChooseName), nameof(ConditionName), nameof(RemoveName))]
    public partial string Agent { get; private set; } = string.Empty;

    /// <summary>The project's own agent of that name, which only the user's own choice makes it (ADR 0063, point 11).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChooseName), nameof(NameWidth))]
    public partial bool FromProject { get; private set; }

    [ObservableProperty]
    public partial string Condition { get; set; } = string.Empty;

    /// <summary>Why the engine would not take it, under the row; empty for nothing, and while the row is not filled in yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool ShowsProblem => Problem.Length > 0;

    public string AgentText => Agent.Length > 0 ? CommitSentences.Visible(Agent) : CommitSentences.ChooseReviewer;

    public double NameWidth => FromProject ? Metrics.RuleEditor.NameWidth : Metrics.RuleEditor.NameAloneWidth;

    private string Named => Agent.Length > 0 ? CommitSentences.Visible(Agent) : CommitSentences.TheReviewer;

    public string ChooseName => Agent.Length == 0 ? CommitSentences.ChooseReviewer : FromProject ? $"Reviewer {Named}, this project's own agent" : $"Reviewer {Named}";

    public string ConditionName => $"What counts as passing for {Named}";

    public string RemoveName => $"Remove {Named}";

    internal ReviewRequirement Requirement => new(Agent, Condition, FromProject);

    partial void OnConditionChanged(string value) => _ = _editor.Changed();

    internal void Take(string agent, bool fromProject)
    {
        Agent = agent;
        FromProject = fromProject;
        if (Condition.Length == 0 && agent == ReviewRuleView.DefaultAgent && !fromProject)
        {
            Condition = ReviewRuleView.DefaultCondition;
        }
    }

    internal void Say(string? problem) => Problem = Agent.Length == 0 || Condition.Trim().Length == 0 ? string.Empty : problem ?? string.Empty;

    [RelayCommand]
    private Task ChooseAsync() => _editor.ChooseAsync(this);

    [RelayCommand]
    private void Remove() => _editor.Remove(this);
}
