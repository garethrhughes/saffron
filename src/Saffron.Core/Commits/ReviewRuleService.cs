using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Commits;
using Saffron.Core.Definitions;
using Saffron.Core.Diagnostics;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Commits;

/// <summary>
/// The projects' review rules (feature 0020, AC-1; ADR 0052): in Saffron's own settings, one setting per project, never read
/// from a project file. A project's repository may suggest reviewers in <c>.saffron/review.yml</c>; what it suggests binds only
/// once the user accepts it, and it can only add reviewers. Never logs an agent's name, a condition or a path.
/// </summary>
/// <param name="projectFolder">A registered project's folder by its id; null for no such project.</param>
internal sealed class ReviewRuleService(IThreadStore store, Func<string, string?> projectFolder, IYamlReader yaml, Func<string, string, FileOpening>? openRegular, TimeProvider time)
    : IReviewRules
{
    /// <summary>The setting's key: this, then the project's id.</summary>
    public const string SettingPrefix = "review.rule.";

    /// <summary>The suggestion file's bound.</summary>
    public const int MostSuggestionBytes = 16 * 1024;

    private const int MostConditionCharacters = 1024;

    private const string Unreadable = "Saffron couldn't read this project's saved review rule, so no commit meets it. Set the reviewers again.";

    private const string NoProject = "There is no such project.";

    private const string Stale = "The repository's suggestion changed since it was shown. Look at it again.";

    /// <summary>The id of a suggestion whose folder didn't answer.</summary>
    private const string NoAnswer = "no-answer";

    private static readonly ReviewRequirement[] DefaultRule = [new(ReviewRuleView.DefaultAgent, ReviewRuleView.DefaultCondition)];

    private readonly Lock _gate = new();

    /// <summary>
    /// The last read or change of a stored rule, any project's: each waits for the one before it, so two changes never write over each other. A project's folder is never
    /// looked at in here: one that doesn't answer would hold up every project's rule.
    /// </summary>
    private Task _tail = Task.CompletedTask;

    private Task<T> OneAtATimeAsync<T>(Func<Task<T>> work)
    {
        lock (_gate)
        {
            Task<T> next = AfterAsync(_tail, work);
            _tail = next;
            return next;
        }

        static async Task<T> AfterAsync(Task previous, Func<Task<T>> work)
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return await work().ConfigureAwait(false);
        }
    }

    public async Task<ReviewRuleView> ReadAsync(string projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        return await ViewAsync(projectId, problem: null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ReviewRuleView> SetAsync(string projectId, IReadOnlyList<ReviewRequirement> reviewers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        ArgumentNullException.ThrowIfNull(reviewers);
        if (projectFolder(projectId) is null)
        {
            return await ViewAsync(projectId, NoProject, cancellationToken).ConfigureAwait(false);
        }

        ReviewRequirement[] cleaned = [.. reviewers.Select(Cleaned)];
        if (Check(cleaned) is string problem)
        {
            return await ViewAsync(projectId, problem, cancellationToken).ConfigureAwait(false);
        }

        return await ChangeAsync(projectId, stored => stored with { Reviewers = [.. cleaned.Select(StoredRequirement.Of)] }, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<string?>> CheckAsync(IReadOnlyList<ReviewRequirement> reviewers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reviewers);
        return Task.FromResult<IReadOnlyList<string?>>([.. reviewers.Select(requirement => ProblemOf(Cleaned(requirement)))]);
    }

    private static ReviewRequirement Cleaned(ReviewRequirement requirement) => requirement with { Agent = requirement.Agent.Trim(), Condition = requirement.Condition.Trim() };

    public async Task<ReviewRuleView> AcceptSuggestionAsync(string projectId, string suggestionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        ArgumentNullException.ThrowIfNull(suggestionId);
        Suggested? suggested = await LookForSuggestionAsync(projectId, cancellationToken).ConfigureAwait(false);
        return await OneAtATimeAsync(async () =>
        {
            (StoredRule? stored, bool readable) = await LoadAsync(projectId, cancellationToken).ConfigureAwait(false);
            if (!readable || suggested is not { Problem: null } || !string.Equals(suggested.Id, suggestionId, StringComparison.Ordinal))
            {
                return await ViewCoreAsync(projectId, !readable ? Unreadable : suggested?.Id == NoAnswer ? suggested.Problem : Stale, suggested, cancellationToken).ConfigureAwait(false);
            }

            IReadOnlyList<ReviewRequirement> rule = RuleOf(stored);
            ReviewRequirement[] merged = [.. rule, .. Adds(rule, suggested.Reviewers)];
            if (merged.Length > ReviewRuleView.MostReviewers)
            {
                return await ViewCoreAsync(projectId, $"A rule names at most {ReviewRuleView.MostReviewers} reviewers.", suggested, cancellationToken).ConfigureAwait(false);
            }

            await SaveAsync(projectId, new StoredRule([.. merged.Select(StoredRequirement.Of)], suggestionId), cancellationToken).ConfigureAwait(false);
            return await ViewCoreAsync(projectId, problem: null, suggested, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public Task<ReviewRuleView> RefuseSuggestionAsync(string projectId, string suggestionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        ArgumentNullException.ThrowIfNull(suggestionId);

        // A folder that didn't answer holds a file nobody has seen: there is nothing to refuse, and the answer to an earlier file stays.
        return suggestionId == NoAnswer
            ? ViewAsync(projectId, problem: null, cancellationToken)
            : ChangeAsync(projectId, stored => stored with { Answered = suggestionId }, cancellationToken);
    }

    /// <summary>
    /// The rule a commit is checked against, each requirement with its condition read. Null when the stored rule cannot be read:
    /// nothing meets it (fail closed).
    /// </summary>
    internal async Task<IReadOnlyList<ReviewRequirement>?> RuleAsync(string projectId, CancellationToken cancellationToken)
    {
        (StoredRule? stored, bool readable) = await LoadAsync(projectId, cancellationToken).ConfigureAwait(false);
        return readable ? RuleOf(stored) : null;
    }

    private async Task<ReviewRuleView> ChangeAsync(string projectId, Func<StoredRule, StoredRule> change, CancellationToken cancellationToken)
    {
        string? problem = await OneAtATimeAsync(async () =>
        {
            (StoredRule? stored, bool readable) = await LoadAsync(projectId, cancellationToken).ConfigureAwait(false);

            // An unreadable rule is replaced only by setting the reviewers again: refusing a suggestion does not make a rule.
            StoredRule start = readable ? stored ?? new StoredRule(null, null) : new StoredRule([], null);
            StoredRule changed = change(start);
            if (!readable && changed.Reviewers is { Length: 0 })
            {
                return Unreadable;
            }

            await SaveAsync(projectId, changed, cancellationToken).ConfigureAwait(false);
            return null;
        }).ConfigureAwait(false);
        return await ViewAsync(projectId, problem, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ReviewRuleView> ViewAsync(string projectId, string? problem, CancellationToken cancellationToken)
    {
        Suggested? suggested = await LookForSuggestionAsync(projectId, cancellationToken).ConfigureAwait(false);
        return await OneAtATimeAsync(() => ViewCoreAsync(projectId, problem, suggested, cancellationToken)).ConfigureAwait(false);
    }

    private async Task<ReviewRuleView> ViewCoreAsync(string projectId, string? problem, Suggested? suggested, CancellationToken cancellationToken)
    {
        if (projectFolder(projectId) is null)
        {
            return new ReviewRuleView(projectId, DefaultRule, IsDefault: true, Suggestion: null, problem ?? NoProject);
        }

        (StoredRule? stored, bool readable) = await LoadAsync(projectId, cancellationToken).ConfigureAwait(false);
        if (!readable)
        {
            return new ReviewRuleView(projectId, [], IsDefault: false, Suggestion: null, problem ?? Unreadable);
        }

        IReadOnlyList<ReviewRequirement> rule = RuleOf(stored);
        RuleSuggestion? suggestion = null;
        if (suggested is not null && !string.Equals(stored?.Answered, suggested.Id, StringComparison.Ordinal))
        {
            ReviewRequirement[] adds = [.. Adds(rule, suggested.Reviewers)];
            if (suggested.Problem is not null || adds.Length > 0)
            {
                suggestion = new RuleSuggestion(suggested.Id, adds, suggested.Problem);
            }
        }

        return new ReviewRuleView(projectId, rule, IsDefault: stored?.Reviewers is null, suggestion, problem);
    }

    private static ReviewRequirement[] RuleOf(StoredRule? stored) =>
        stored?.Reviewers is { } reviewers ? [.. reviewers.Select(reviewer => reviewer.Requirement())] : DefaultRule;

    /// <summary>What a suggestion adds: the requirements the rule does not already have, by agent and condition alike.</summary>
    private static IEnumerable<ReviewRequirement> Adds(IReadOnlyList<ReviewRequirement> rule, IReadOnlyList<ReviewRequirement> suggested) =>
        suggested.Where(requirement => !rule.Contains(requirement)).Distinct();

    /// <summary>Why the reviewers cannot be a rule; null when they can.</summary>
    internal static string? Check(IReadOnlyList<ReviewRequirement> reviewers)
    {
        if (reviewers.Count == 0)
        {
            return "A rule names one reviewer at least.";
        }

        if (reviewers.Count > ReviewRuleView.MostReviewers)
        {
            return $"A rule names at most {ReviewRuleView.MostReviewers} reviewers.";
        }

        return reviewers.Select(ProblemOf).FirstOrDefault(problem => problem is not null);
    }

    /// <summary>Why one reviewer can't be in a rule; null when it can.</summary>
    private static string? ProblemOf(ReviewRequirement requirement) =>
        requirement.Condition.Length > MostConditionCharacters ? $"A condition is at most {MostConditionCharacters} characters."
        : ReviewRequirements.Parse(requirement, out string? problem) is null ? problem
        : null;

    /// <summary>The user set this project's rule, readable or not. Looks in Saffron's own store alone.</summary>
    internal async Task<bool> IsSetAsync(string projectId, CancellationToken cancellationToken) =>
        await LoadAsync(projectId, cancellationToken).ConfigureAwait(false) is not (null or { Reviewers: null }, true);

    private async Task<(StoredRule? Rule, bool Readable)> LoadAsync(string projectId, CancellationToken cancellationToken)
    {
        string? json = await store.ReadSettingAsync(SettingPrefix + projectId, cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            return (null, true);
        }

        try
        {
            StoredRule? stored = JsonSerializer.Deserialize(json, ReviewRuleJson.Default.StoredRule);
            if (stored is null
                || (stored.Reviewers is { } reviewers
                    && Check([.. reviewers.Select(reviewer => new ReviewRequirement(reviewer.Agent ?? string.Empty, reviewer.Condition ?? string.Empty, reviewer.FromProject == true))]) is not null))
            {
                return (null, false);
            }

            return (stored, true);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }

    private async Task SaveAsync(string projectId, StoredRule rule, CancellationToken cancellationToken) =>
        await store.WriteAsync(
            new WriteCommand([new SetSetting(SettingPrefix + projectId, JsonSerializer.Serialize(rule, ReviewRuleJson.Default.StoredRule), time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);

    /// <summary>The suggestion, or that the folder didn't answer: never none for a file that couldn't be looked for.</summary>
    private Task<Suggested?> LookForSuggestionAsync(string projectId, CancellationToken cancellationToken) =>
        FolderLook.AtMostAsync<Suggested?>(stop => ReadSuggestionAsync(projectId, stop), Refused(NoAnswer, "The project's folder didn't answer."), time, cancellationToken);

    /// <summary>
    /// The project's <c>.saffron/review.yml</c> as Saffron reads every repository file: no link on the way, a regular file, bounded,
    /// UTF-8. Null when there is none. Its id is the hash of its bytes, so a changed file is offered again.
    /// </summary>
    private async Task<Suggested?> ReadSuggestionAsync(string projectId, CancellationToken cancellationToken)
    {
        if (projectFolder(projectId) is not string project)
        {
            return null;
        }

        string folder = Path.Combine(project, ".saffron");
        string path = Path.Combine(folder, ReviewRuleView.SuggestionFile);
        if (!File.Exists(path) && !DefinitionStore.IsLink(path))
        {
            return null;
        }

        byte[] bytes;
        try
        {
            string? real = FolderPaths.Resolved(folder);
            if (DefinitionStore.HasLinkFrom(folder, path) || real is null || !DefinitionStore.IsWhereExpected(project, folder, real))
            {
                return Refused(DefinitionStore.Hash(System.Text.Encoding.UTF8.GetBytes(path)), "The file, or a folder on its way, is a symlink.");
            }

            bytes = await DefinitionStore.ReadFileAsync(path, MostSuggestionBytes, cancellationToken, openRegular, inside: real).ConfigureAwait(false);
        }
        catch (DefinitionFormatException failure)
        {
            return Refused(DefinitionStore.Hash(System.Text.Encoding.UTF8.GetBytes(failure.Message)), failure.Message);
        }
        catch (IOException)
        {
            return Refused("unreadable", "The file can't be read.");
        }
        catch (UnauthorizedAccessException)
        {
            return Refused("unreadable", "The file can't be read.");
        }

        string id = DefinitionStore.Hash(bytes);
        try
        {
            return new Suggested(id, ParseSuggestion(yaml, DefinitionStore.Decode(bytes)), Problem: null);
        }
        catch (DefinitionFormatException failure)
        {
            string where = failure.Line is int line ? string.Create(CultureInfo.InvariantCulture, $"line {line}: ") : string.Empty;
            return Refused(id, where + failure.Message);
        }
    }

    // The reason can echo the file's text (a key, a name): drawn as DefinitionProblem draws one (infosec over stream A, L-1).
    private static Suggested Refused(string id, string problem) =>
        new(id, [], HiddenCharacters.Replace($".saffron/{ReviewRuleView.SuggestionFile} can't be used: {problem}"));

    /// <summary>
    /// <c>reviewers:</c>, a list of <c>agent:</c> and <c>condition:</c> pairs. Pure. Throws <see cref="DefinitionFormatException"/> with the
    /// first problem; a requirement the rule could not hold is a problem.
    /// </summary>
    internal static IReadOnlyList<ReviewRequirement> ParseSuggestion(IYamlReader reader, string text)
    {
        YamlNode root;
        try
        {
            root = reader.Read(text);
        }
        catch (YamlReadException failure)
        {
            throw new DefinitionFormatException(failure.Line, failure.DuplicateKey ? "A key appears twice." : failure.Message, failure);
        }

        if (root is not YamlMap map || map.Entries.Count != 1 || map.Find("reviewers") is not YamlList list)
        {
            throw new DefinitionFormatException(root.Line, "The file is a list of reviewers under reviewers:.");
        }

        if (list.Items.Count is 0 or > ReviewRuleView.MostReviewers)
        {
            throw new DefinitionFormatException(list.Line, $"The file suggests one to {ReviewRuleView.MostReviewers} reviewers.");
        }

        List<ReviewRequirement> reviewers = [];
        foreach (YamlNode item in list.Items)
        {
            if (item is not YamlMap entry || entry.Entries.Count != 2 || entry.Find("agent") is not YamlScalar agent || entry.Find("condition") is not YamlScalar condition)
            {
                throw new DefinitionFormatException(item.Line, "Each reviewer has an agent: and a condition:, and nothing else.");
            }

            ReviewRequirement requirement = new(agent.Value.Trim(), condition.Value.Trim());
            if (Check([requirement]) is string problem)
            {
                throw new DefinitionFormatException(item.Line, problem);
            }

            reviewers.Add(requirement);
        }

        return reviewers;
    }

    private sealed record Suggested(string Id, IReadOnlyList<ReviewRequirement> Reviewers, string? Problem);
}

/// <summary>The setting's JSON. <see cref="Reviewers"/> null: the default rule. <see cref="Answered"/>: the suggestion last accepted or refused.</summary>
internal sealed record StoredRule(
    [property: JsonPropertyName("reviewers")] StoredRequirement[]? Reviewers,
    [property: JsonPropertyName("answered")] string? Answered);

/// <param name="FromProject">True only when the user named the project's own agent (ADR 0063, point 11); absent otherwise.</param>
internal sealed record StoredRequirement(
    [property: JsonPropertyName("agent")] string Agent,
    [property: JsonPropertyName("condition")] string Condition,
    [property: JsonPropertyName("from_project")] bool? FromProject = null)
{
    public static StoredRequirement Of(ReviewRequirement requirement) =>
        new(requirement.Agent, requirement.Condition, requirement.FromProject ? true : null);

    public ReviewRequirement Requirement() => new(Agent, Condition, FromProject == true);
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(StoredRule))]
internal sealed partial class ReviewRuleJson : JsonSerializerContext;
