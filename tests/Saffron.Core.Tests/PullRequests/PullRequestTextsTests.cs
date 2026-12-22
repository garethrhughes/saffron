using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Core.PullRequests;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.PullRequests;

/// <summary>Feature 0036, AC-5: the title and body drafted from a commit message, and the user's edit checked before it is sent.</summary>
public sealed class PullRequestTextsTests
{
    [Fact]
    public void The_title_is_the_messages_first_line_and_the_body_the_rest_trimmed()
    {
        PullRequestTexts.Draft("Add the thing\n\n  Why it was needed.\nMore.\n\n", bodyFromText: null, bodyFrom: null)
            .ShouldBe(new PullRequestText("Add the thing", "Why it was needed.\nMore."));
    }

    [Fact]
    public void A_body_from_value_goes_under_the_commit_body_after_a_blank_line()
    {
        PullRequestTexts.Draft("Title\n\nCommit body.", "From the developer.", "developer.pr_draft")
            .ShouldBe(new PullRequestText("Title", "Commit body.\n\nFrom the developer.", "developer.pr_draft"));
    }

    [Fact]
    public void A_body_from_value_with_no_commit_body_is_the_whole_body()
    {
        PullRequestTexts.Draft("Title", "From the developer.", "developer.pr_draft").Body.ShouldBe("From the developer.");
    }

    [Fact]
    public void Carriage_returns_become_line_feeds()
    {
        PullRequestTexts.Draft("Title\r\n\r\nOne\r\nTwo", null, null).ShouldBe(new PullRequestText("Title", "One\nTwo"));
    }

    [Fact]
    public void Control_and_format_characters_are_removed_from_the_draft_but_tabs_and_line_breaks_are_kept()
    {
        PullRequestTexts.Draft("Ti\u202Etle\u0007\n\nA\tB\u200B\nC", "D\u2066E", "x.y")
            .ShouldBe(new PullRequestText("Title", "A\tB\nC\n\nDE", "x.y"));
    }

    [Fact]
    public void A_text_value_is_taken_as_it_is_and_anything_else_as_compact_json()
    {
        (PullRequestTexts.TextOf(JsonElement.Parse("\"plain\"")), PullRequestTexts.TextOf(JsonElement.Parse("{ \"a\" : [1, 2] }")), PullRequestTexts.TextOf(JsonElement.Parse("null")))
            .ShouldBe(("plain", "{\"a\":[1,2]}", (string?)null));
    }

    [Fact]
    public void An_edit_within_the_limits_is_accepted()
    {
        PullRequestTexts.Refusal(new PullRequestEdit(new string('t', 256), "Body\twith a tab\nand lines.", Draft: false)).ShouldBeNull();
    }

    [Theory]
    [InlineData("Title\u202E", "Body")]
    [InlineData("Title", "Body\u200B")]
    [InlineData("Title", "Body\r")]
    [InlineData("Two\nlines", "Body")]
    public void An_edit_holding_a_hidden_character_is_refused(string title, string body)
    {
        PullRequestTexts.Refusal(new PullRequestEdit(title, body, Draft: false)).ShouldBe(PullRequestRefusal.HiddenCharacters);
    }

    [Fact]
    public void The_limits_are_refused_each_with_its_own_reason()
    {
        (PullRequestTexts.Refusal(new PullRequestEdit("  ", "Body", false)),
         PullRequestTexts.Refusal(new PullRequestEdit(new string('t', 257), "Body", false)),
         PullRequestTexts.Refusal(new PullRequestEdit("Title", new string('b', (64 * 1024) + 1), false)))
            .ShouldBe((PullRequestRefusal.TitleEmpty, PullRequestRefusal.TitleTooLong, PullRequestRefusal.BodyTooLong));
    }
}
