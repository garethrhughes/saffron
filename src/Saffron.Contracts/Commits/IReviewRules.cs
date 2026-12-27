namespace Saffron.Contracts.Commits;

/// <summary>
/// A project's review rule (feature 0020, AC-1; ADR 0052): the reviewer agents a commit waits for, each with the condition its
/// returned JSON must meet. It lives only in the user's own Saffron settings, never in a project file. A repository's
/// <c>.saffron/review.yml</c> may suggest reviewers; they bind only once the user accepts them, and a suggestion can only add.
/// </summary>
public interface IReviewRules
{
    /// <summary>The project's rule, and what its repository suggests that the rule does not already have.</summary>
    Task<ReviewRuleView> ReadAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the project's rule to <paramref name="reviewers"/> (one at least). An agent name or condition that cannot be read is
    /// refused: the rule is unchanged and <see cref="ReviewRuleView.Problem"/> says why.
    /// </summary>
    Task<ReviewRuleView> SetAsync(string projectId, IReadOnlyList<ReviewRequirement> reviewers, CancellationToken cancellationToken);

    /// <summary>
    /// What <see cref="SetAsync"/> would say is wrong with each of <paramref name="reviewers"/>, in order; null for one it would take. It reads and changes nothing.
    /// </summary>
    Task<IReadOnlyList<string?>> CheckAsync(IReadOnlyList<ReviewRequirement> reviewers, CancellationToken cancellationToken);

    /// <summary>Adds the suggestion's reviewers to the rule. Refused, with a problem, when the file changed since <paramref name="suggestionId"/> was read.</summary>
    Task<ReviewRuleView> AcceptSuggestionAsync(string projectId, string suggestionId, CancellationToken cancellationToken);

    /// <summary>Leaves the rule as it is; this suggestion is not offered again until the file changes.</summary>
    Task<ReviewRuleView> RefuseSuggestionAsync(string projectId, string suggestionId, CancellationToken cancellationToken);
}

/// <param name="Agent">The reviewer agent's name, such as <c>reviewer</c>.</param>
/// <param name="Condition">
/// What its returned JSON must meet, in the workflow condition grammar with the agent's fields named directly:
/// <c>verdict in ["pass", "pass_with_comments"]</c>, <c>findings_count == 0</c>.
/// </param>
/// <param name="FromProject">
/// The project's own agent of this name, which the user names explicitly (ADR 0063, point 11). Otherwise only an agent from the
/// home folder or Saffron's own root counts, in a workflow from one of them. Only <see cref="IReviewRules.SetAsync"/> sets it:
/// a repository's suggestion never does.
/// </param>
public sealed record ReviewRequirement(string Agent, string Condition, bool FromProject = false);

/// <param name="Reviewers">The rule, in order. Empty only when the stored rule could not be read (see <paramref name="Problem"/>).</param>
/// <param name="IsDefault">The user has not set this project's rule: it is the default, the shipped <c>reviewer</c>.</param>
/// <param name="Suggestion">What the repository suggests adding; null when it suggests nothing new, or the user answered this suggestion.</param>
/// <param name="Problem">Why the last change was refused, or why the stored rule can't be read; null otherwise.</param>
public sealed record ReviewRuleView(string ProjectId, IReadOnlyList<ReviewRequirement> Reviewers, bool IsDefault, RuleSuggestion? Suggestion, string? Problem = null)
{
    /// <summary>The most reviewers a rule names.</summary>
    public const int MostReviewers = 8;

    /// <summary>A new project's reviewer: Saffron's shipped one.</summary>
    public const string DefaultAgent = "reviewer";

    /// <summary>What the shipped reviewer must return to pass: its <c>verdict</c> field, <c>pass</c> or <c>pass_with_comments</c>.</summary>
    public const string DefaultCondition = """verdict in ["pass", "pass_with_comments"]""";

    /// <summary>The repository's suggestion file, under its <c>.saffron/</c> folder.</summary>
    public const string SuggestionFile = "review.yml";
}

/// <param name="Id">Opaque: names this version of the file, for accept and refuse.</param>
/// <param name="Adds">The reviewers it would add: those it names that the rule does not already have.</param>
/// <param name="Problem">The file is there but can't be read: a sentence; <paramref name="Adds"/> is then empty and it cannot be accepted.</param>
public sealed record RuleSuggestion(string Id, IReadOnlyList<ReviewRequirement> Adds, string? Problem = null);
