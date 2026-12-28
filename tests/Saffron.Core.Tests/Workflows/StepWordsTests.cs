using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0047, DQ-484 (infosec H-S25 and H-S26): the word an agent ended its step with, and what it means.</summary>
public sealed class StepWordsTests
{
    private const string Loop = """
        name: Review
        steps:
          - loop:
              until: { all: ['reviewer.verdict == "approved"', 'check.exit_code == 0'] }
              steps:
                - agent: developer
                - run: npm test
                  id: check
                - agent: reviewer
          - if: developer.risk == "high"
            steps:
              - agent: infosec
          - report:
              headline: { title: Security review, field: infosec.verdict }
        """;

    private static readonly Dictionary<string, string> Verdict = new() { ["privacy_pia"] = "one_of", ["verdict"] = "one_of", ["summary"] = "text" };

    private static StepWord? WordOf(string step, string returned, IReadOnlyDictionary<string, string>? types = null, string workflow = Loop) =>
        StepWords.Of(WorkflowParser.Parse(new YamlDotNetReader(), "w.yml", workflow), step, JsonElement.Parse(returned), types ?? Verdict);

    /// <summary>The loop's own condition is met by what this step returned, whatever the check of the same round did.</summary>
    [Theory]
    [InlineData("approved", "Approved", StepWordMeaning.Met)]
    [InlineData("changes_requested", "Changes requested", StepWordMeaning.Danger)]
    [InlineData("requires_changes", "Requires changes", StepWordMeaning.Danger)]
    [InlineData("blocked", "Blocked", StepWordMeaning.Blocked)]
    [InlineData("needs_info", "Needs info", StepWordMeaning.Plain)]
    [InlineData("done", "Done", StepWordMeaning.Plain)]
    [InlineData("not_sure", "Not sure", StepWordMeaning.Plain)]
    public void What_the_loop_reads_is_the_word_and_only_what_met_it_is_ok(string verdict, string text, StepWordMeaning meaning)
    {
        StepWord word = WordOf("reviewer", $$"""{"privacy_pia":"not_needed","verdict":"{{verdict}}","summary":"s"}""").ShouldNotBeNull();

        (word.Text, word.Meaning).ShouldBe((text, meaning));
        word.ToString().ShouldNotContain(text);
    }

    /// <summary>A value that is against the change is never in the approving colour, though its loop waits for it.</summary>
    [Fact]
    public void A_value_against_the_change_is_danger_also_when_it_meets_the_condition() =>
        WordOf("reviewer", """{"verdict":"requires_changes"}""", workflow: Loop.Replace("\"approved\"", "\"requires_changes\"", StringComparison.Ordinal))!.Meaning.ShouldBe(StepWordMeaning.Danger);

    [Theory]
    [InlineData("any: ['reviewer.verdict == \"approved\"', 'reviewer.verdict == \"fine\"']", StepWordMeaning.Met)]
    [InlineData("all: ['reviewer.verdict == \"approved\"', 'reviewer.summary == \"none\"']", StepWordMeaning.Plain)]
    [InlineData("any: ['check.exit_code == 0', 'reviewer.verdict in [\"fine\"]']", StepWordMeaning.Plain)]
    public void The_steps_own_share_of_the_condition_decides(string until, StepWordMeaning meaning) =>
        WordOf("reviewer", """{"verdict":"approved","summary":"s"}""", workflow: Loop.Replace("all: ['reviewer.verdict == \"approved\"', 'check.exit_code == 0']", until, StringComparison.Ordinal))!.Meaning.ShouldBe(meaning);

    /// <summary>Another condition or the report's headline can read a step too, but only a loop's condition is met.</summary>
    [Fact]
    public void A_field_that_another_condition_or_the_headline_reads_is_quiet()
    {
        WordOf("developer", """{"privacy_pia":"updated","risk":"high"}""", new Dictionary<string, string> { ["privacy_pia"] = "one_of", ["risk"] = "one_of" }).ShouldBe(new StepWord("High", StepWordMeaning.Plain));
        WordOf("infosec", """{"verdict":"approved"}""").ShouldBe(new StepWord("Approved", StepWordMeaning.Plain));
    }

    /// <summary>The loop that the step is in goes before one around that.</summary>
    [Fact]
    public void The_innermost_loop_says_which_field_it_is()
    {
        const string Nested = """
            name: Review
            steps:
              - loop:
                  until: reviewer.size == "small"
                  steps:
                    - loop:
                        until: reviewer.verdict == "approved"
                        steps:
                          - agent: reviewer
            """;

        WordOf("reviewer", """{"verdict":"approved","size":"large"}""", new Dictionary<string, string> { ["verdict"] = "one_of", ["size"] = "one_of" }, Nested)
            .ShouldBe(new StepWord("Approved", StepWordMeaning.Met));
    }

    /// <summary>"Handed off" and "Done" stay: nothing reads the field, it isn't declared so, there is none, or it says "failed", which is Saffron's to say.</summary>
    [Theory]
    [InlineData("developer", """{"privacy_pia":"not_needed","verdict":"approved"}""")]
    [InlineData("developer", """{"privacy_pia":"not_needed","risk":"high"}""")]
    [InlineData("reviewer", """{"privacy_pia":"not_needed"}""")]
    [InlineData("reviewer", """{"verdict":null}""")]
    [InlineData("reviewer", """{"verdict":" "}""")]
    [InlineData("reviewer", """{"verdict":true}""")]
    [InlineData("reviewer", """{"verdict":"failed"}""")]
    [InlineData("reviewer", """{"verdict":"_FAILED"}""")]
    [InlineData("reviewer", "[]")]
    public void Without_a_word_that_the_workflow_reads_there_is_none(string step, string returned) => WordOf(step, returned).ShouldBeNull();

    [Fact]
    public void Without_what_was_declared_there_is_no_word()
    {
        StepWords.Of(WorkflowParser.Parse(new YamlDotNetReader(), "w.yml", Loop), "reviewer", JsonElement.Parse("""{"verdict":"approved"}"""), types: null).ShouldBeNull();
        StepWords.Of(WorkflowParser.Parse(new YamlDotNetReader(), "w.yml", Loop), "reviewer", returned: null, Verdict).ShouldBeNull();
    }

    /// <summary>An agent says that it is blocked in a field that nothing reads, or in the one that every agent has: its reason is never the word.</summary>
    [Theory]
    [InlineData("""{"privacy_pia":"blocked","verdict":"approved"}""")]
    [InlineData("""{"verdict":"changes_requested","blocked":"I can't reach the server."}""")]
    public void Blocked_goes_before_any_other_word(string returned) => WordOf("reviewer", returned).ShouldBe(new StepWord("Blocked", StepWordMeaning.Blocked));

    /// <summary>A log from before a declaration was as strict can hold one.</summary>
    [Fact]
    public void A_hidden_character_is_seen_and_a_line_is_one() =>
        WordOf("reviewer", """{"verdict":"a\u202Eb\nc"}""")!.Text.ShouldBe("A\uFFFDb\uFFFDc");
}
