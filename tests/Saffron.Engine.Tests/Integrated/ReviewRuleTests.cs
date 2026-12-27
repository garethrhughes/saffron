using System.Runtime.Versioning;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0020, AC-1 and AC-9: a project's review rule lives in the user's own settings; a repository's <c>.saffron/review.yml</c>
/// only suggests, binds once accepted, and can only add. Against a real SQLite file and a real repository.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class ReviewRuleTests : IAsyncDisposable
{
    private const string SettingKey = "review.rule.";
    private const string Security = "verdict == \"pass\"";

    private readonly RealGitWorld _world = new();

    private IReviewRules Rules => _world.Fixture.Engine.ReviewRules;

    private string SuggestionFile => Path.Combine(_world.Repository, ".saffron", "review.yml");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    private async Task StartAsync()
    {
        _world.MakeRepository();
        await _world.StartAsync();
    }

    private void Suggest(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SuggestionFile)!);
        File.WriteAllText(SuggestionFile, text);
    }

    [Fact]
    public async Task A_new_project_waits_for_the_shipped_reviewer_to_pass_or_pass_with_comments()
    {
        await StartAsync();

        ReviewRuleView view = await Rules.ReadAsync(_world.ProjectId, Token);

        view.IsDefault.ShouldBeTrue();
        view.Reviewers.ShouldBe([new ReviewRequirement("reviewer", """verdict in ["pass", "pass_with_comments"]""")]);
        view.Suggestion.ShouldBeNull();
    }

    [Fact]
    public async Task A_check_says_what_set_would_say_of_each_reviewer_and_sets_nothing()
    {
        await StartAsync();
        ReviewRequirement good = new("reviewer", " ok == true ");
        ReviewRequirement[] bad = [new("Mine Own", "ok == true"), new("reviewer", "ok ="), new("reviewer", new string('a', 1025)), new(string.Empty, "ok == true")];

        IReadOnlyList<string?> problems = await Rules.CheckAsync([good, .. bad], Token);

        problems[0].ShouldBeNull();
        List<string?> refusals = [];
        foreach (ReviewRequirement reviewer in bad)
        {
            refusals.Add((await Rules.SetAsync(_world.ProjectId, [reviewer], Token)).Problem);
        }

        problems.Skip(1).ShouldBe(refusals);
        refusals.ShouldAllBe(problem => problem != null);
        (await Rules.ReadAsync(_world.ProjectId, Token)).IsDefault.ShouldBeTrue();
    }

    [Fact]
    public async Task A_set_rule_is_kept_in_saffrons_settings_across_a_restart()
    {
        await StartAsync();

        await Rules.SetAsync(_world.ProjectId, [new("reviewer", Security), new("security", "findings_count == 0")], Token);
        await _world.Fixture.RestartAsync();

        ReviewRuleView view = await Rules.ReadAsync(_world.ProjectId, Token);
        view.IsDefault.ShouldBeFalse();
        view.Reviewers.Select(reviewer => reviewer.Agent).ShouldBe(["reviewer", "security"]);
        _world.Fixture.Column($"SELECT key FROM setting WHERE key = '{SettingKey}{_world.ProjectId}'").ShouldHaveSingleItem();
        Directory.Exists(Path.Combine(_world.Repository, ".saffron")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_condition_that_cannot_be_read_leaves_the_rule_as_it_was()
    {
        await StartAsync();

        ReviewRuleView view = await Rules.SetAsync(_world.ProjectId, [new("reviewer", "verdict ==")], Token);

        view.Problem.ShouldNotBeNull();
        view.IsDefault.ShouldBeTrue();
    }

    [Fact]
    public async Task A_stored_rule_that_cannot_be_read_is_never_met_until_it_is_set_again()
    {
        await StartAsync();
        await Rules.SetAsync(_world.ProjectId, [new("reviewer", Security)], Token);
        _world.Fixture.Execute($"UPDATE setting SET value_json = '{{\"reviewers\":[{{\"agent\":\"Not A Name\",\"condition\":\"x\"}}]}}' WHERE key = '{SettingKey}{_world.ProjectId}'");
        await _world.Fixture.RestartAsync();

        ReviewRuleView view = await Rules.ReadAsync(_world.ProjectId, Token);

        view.Reviewers.ShouldBeEmpty();
        view.IsDefault.ShouldBeFalse();
        view.Problem.ShouldNotBeNull();
        (await Rules.SetAsync(_world.ProjectId, [new("reviewer", Security)], Token)).Problem.ShouldBeNull();
    }

    [Fact]
    public async Task A_repositorys_suggestion_binds_only_once_accepted_and_only_adds()
    {
        await StartAsync();
        Suggest("reviewers:\n  - agent: reviewer\n    condition: verdict in [\"pass\", \"pass_with_comments\"]\n  - agent: security\n    condition: verdict == \"pass\"\n");

        ReviewRuleView offered = await Rules.ReadAsync(_world.ProjectId, Token);
        offered.Reviewers.Select(reviewer => reviewer.Agent).ShouldBe(["reviewer"]);
        RuleSuggestion suggestion = offered.Suggestion.ShouldNotBeNull();
        suggestion.Adds.ShouldBe([new ReviewRequirement("security", Security)]);

        ReviewRuleView accepted = await Rules.AcceptSuggestionAsync(_world.ProjectId, suggestion.Id, Token);

        accepted.Reviewers.Select(reviewer => reviewer.Agent).ShouldBe(["reviewer", "security"]);
        accepted.Suggestion.ShouldBeNull();
    }

    [Fact]
    public async Task A_refused_suggestion_is_not_offered_again_until_the_file_changes()
    {
        await StartAsync();
        Suggest("reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n");
        RuleSuggestion suggestion = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion!;

        ReviewRuleView refused = await Rules.RefuseSuggestionAsync(_world.ProjectId, suggestion.Id, Token);

        refused.Suggestion.ShouldBeNull();
        refused.IsDefault.ShouldBeTrue();
        Suggest("reviewers:\n  - agent: security\n    condition: verdict != \"block\"\n");
        (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion.ShouldNotBeNull().Id.ShouldNotBe(suggestion.Id);
    }

    [Fact]
    public async Task A_suggestion_that_changed_after_it_was_shown_is_not_accepted()
    {
        await StartAsync();
        Suggest("reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n");
        RuleSuggestion shown = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion!;
        Suggest("reviewers:\n  - agent: lenient\n    condition: verdict != \"\"\n");

        ReviewRuleView view = await Rules.AcceptSuggestionAsync(_world.ProjectId, shown.Id, Token);

        view.Problem.ShouldNotBeNull();
        view.Reviewers.Select(reviewer => reviewer.Agent).ShouldBe(["reviewer"]);
    }

    [Fact]
    public async Task A_rule_naming_the_projects_own_agent_is_kept_across_a_restart()
    {
        // ADR 0063, point 11.
        await StartAsync();
        await Rules.SetAsync(_world.ProjectId, [new ReviewRequirement("reviewer", Security, FromProject: true)], Token);
        await _world.Fixture.RestartAsync();

        (await Rules.ReadAsync(_world.ProjectId, Token)).Reviewers.ShouldBe([new ReviewRequirement("reviewer", Security, FromProject: true)]);
    }

    [Fact]
    public async Task A_suggestion_can_never_name_a_projects_own_agent()
    {
        await StartAsync();
        Suggest("reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n    from_project: true\n");
        RuleSuggestion refused = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion!;
        Suggest("reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n");
        RuleSuggestion shown = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion!;

        ReviewRuleView view = await Rules.AcceptSuggestionAsync(_world.ProjectId, shown.Id, Token);

        refused.Adds.ShouldBeEmpty();
        refused.Problem.ShouldNotBeNull();
        view.Reviewers.ShouldAllBe(reviewer => !reviewer.FromProject);
    }

    [Fact]
    public async Task A_suggestions_hidden_characters_are_refused_and_never_shown()
    {
        // Infosec over stream A, L-1: the file is the repository's; a direction mark in it would reorder what the panel shows.
        await StartAsync();
        Suggest("reviewers:\n  - agent: security\n    condition: summary != \"a\u202Eb\"\n");
        RuleSuggestion inCondition = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion!;
        Suggest("reviewers:\n  - agent: secu\u202Erity\n    condition: verdict == \"pass\"\n");
        RuleSuggestion inName = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion!;
        Suggest("reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n    note\u202E: x\n");
        RuleSuggestion inKey = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion!;

        foreach (RuleSuggestion suggestion in new[] { inCondition, inName, inKey })
        {
            suggestion.Adds.ShouldBeEmpty();
            suggestion.Problem.ShouldNotBeNull().ShouldNotContain("\u202E");
        }
    }

    [Fact]
    public async Task A_suggestion_file_behind_a_link_is_not_read()
    {
        await StartAsync();
        string elsewhere = Path.Combine(_world.Root, "elsewhere.yml");
        File.WriteAllText(elsewhere, "reviewers:\n  - agent: security\n    condition: verdict == \"pass\"\n");
        Directory.CreateDirectory(Path.GetDirectoryName(SuggestionFile)!);
        File.CreateSymbolicLink(SuggestionFile, elsewhere);

        RuleSuggestion suggestion = (await Rules.ReadAsync(_world.ProjectId, Token)).Suggestion.ShouldNotBeNull();

        suggestion.Adds.ShouldBeEmpty();
        suggestion.Problem.ShouldNotBeNull();
        (await Rules.AcceptSuggestionAsync(_world.ProjectId, suggestion.Id, Token)).IsDefault.ShouldBeTrue();
    }

    [Fact]
    public async Task A_scratchpad_thread_has_no_commit()
    {
        await StartAsync();
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning("""{"summary":"ok"}"""));
        _world.Fixture.Provider.Enqueue(FakeTurn.Returning("Done."));
        StartThreadResult started = await _world.Threads.StartAsync(new ScratchpadSource(), "Hello", new Placement(WorkspaceKind.Scratchpad, null), null, Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _world.Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        (await _world.Fixture.Engine.Commits.ReadStateAsync(thread, Token)).Unavailable.ShouldBe(CommitUnavailable.Scratchpad);
        (await _world.Fixture.Engine.Commits.CommitWithoutReviewAsync(new CommitRequest(thread, "tree", "Message"), Token))
            .ShouldBe(new CommitRefused(CommitRefusal.Unavailable, Unavailable: CommitUnavailable.Scratchpad));
    }
}
