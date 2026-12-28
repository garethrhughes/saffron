using Saffron.Contracts.Commits;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Each project's review rule for the fixtures (feature 0020, AC-1): the default, the shipped reviewer, until a test sets one.
/// <see cref="Suggest"/> puts a repository's suggestion in front of the rule; accepting adds its reviewers, refusing hides it.
/// Nothing here checks a condition's grammar: <see cref="RefuseNextSet"/> makes the next set fail with a problem.
/// </summary>
public sealed class FakeReviewRules : IReviewRules
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<ReviewRequirement>> _rules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RuleSuggestion> _suggestions = new(StringComparer.Ordinal);

    /// <summary>The next <see cref="SetAsync"/> is refused with this problem, once.</summary>
    public string? RefuseNextSet { get; set; }

    /// <summary>Puts a rule there, as a project that has set one.</summary>
    public void Set(string projectId, IReadOnlyList<ReviewRequirement> reviewers)
    {
        lock (_gate)
        {
            _rules[projectId] = [.. reviewers];
        }
    }

    public void Suggest(string projectId, RuleSuggestion suggestion)
    {
        lock (_gate)
        {
            _suggestions[projectId] = suggestion;
        }
    }

    /// <summary>The next read of a rule fails with this, once.</summary>
    public Exception? FailNextRead { get; set; }

    /// <summary>Holds the next read of a rule, once, after it has looked (issue #64).</summary>
    public TaskCompletionSource? ReadHold { get; set; }

    /// <summary>Completed when a held read has looked.</summary>
    public TaskCompletionSource ReadHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<ReviewRuleView> ReadAsync(string projectId, CancellationToken cancellationToken)
    {
        if (FailNextRead is { } failure)
        {
            FailNextRead = null;
            throw failure;
        }

        ReviewRuleView read = View(projectId, problem: null);
        if (ReadHold is { } hold)
        {
            ReadHold = null;
            ReadHeld.TrySetResult();
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return read;
    }

    public Task<ReviewRuleView> SetAsync(string projectId, IReadOnlyList<ReviewRequirement> reviewers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        lock (_gate)
        {
            string? problem = RefuseNextSet ?? (reviewers.Count == 0 ? "A rule names one reviewer at least." : null);
            RefuseNextSet = null;
            if (problem is not null)
            {
                return Task.FromResult(View(projectId, problem));
            }

            _rules[projectId] = [.. reviewers];
            return Task.FromResult(View(projectId, problem: null));
        }
    }

    /// <summary>What is wrong with a reviewer; null for nothing. By default an empty condition is.</summary>
    public Func<ReviewRequirement, string?> ProblemOf { get; set; } = reviewer => reviewer.Condition.Length == 0 ? "Write what the reviewer must return." : null;

    /// <summary>Holds the next check, once, after it has looked.</summary>
    public TaskCompletionSource? CheckHold { get; set; }

    /// <summary>Set once a check is held.</summary>
    public TaskCompletionSource CheckHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<IReadOnlyList<string?>> CheckAsync(IReadOnlyList<ReviewRequirement> reviewers, CancellationToken cancellationToken)
    {
        IReadOnlyList<string?> problems = [.. reviewers.Select(ProblemOf)];
        if (CheckHold is { } hold)
        {
            CheckHold = null;
            CheckHeld.TrySetResult();
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return problems;
    }

    public Task<ReviewRuleView> AcceptSuggestionAsync(string projectId, string suggestionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_suggestions.TryGetValue(projectId, out RuleSuggestion? suggestion) || suggestion.Id != suggestionId)
            {
                return Task.FromResult(View(projectId, "The repository's suggestion changed since it was shown. Look at it again."));
            }

            _rules[projectId] = [.. Rule(projectId), .. suggestion.Adds];
            _suggestions.Remove(projectId);
            return Task.FromResult(View(projectId, problem: null));
        }
    }

    public Task<ReviewRuleView> RefuseSuggestionAsync(string projectId, string suggestionId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_suggestions.TryGetValue(projectId, out RuleSuggestion? suggestion) && suggestion.Id == suggestionId)
            {
                _suggestions.Remove(projectId);
            }

            return Task.FromResult(View(projectId, problem: null));
        }
    }

    private List<ReviewRequirement> Rule(string projectId) =>
        _rules.TryGetValue(projectId, out List<ReviewRequirement>? rule) ? rule : [new(ReviewRuleView.DefaultAgent, ReviewRuleView.DefaultCondition)];

    private ReviewRuleView View(string projectId, string? problem)
    {
        lock (_gate)
        {
            return new ReviewRuleView(projectId, [.. Rule(projectId)], IsDefault: !_rules.ContainsKey(projectId), _suggestions.GetValueOrDefault(projectId), problem);
        }
    }
}
