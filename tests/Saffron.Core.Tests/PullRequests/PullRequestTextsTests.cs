using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Core.PullRequests;
using Saffron.Core.Threads;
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
            .ShouldBe(new PullRequestText("Title", "Commit body.\n\nFrom the developer.", "developer.pr_draft") { BodyFromLines = 1, BodyFromCharacters = 19 });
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
            .ShouldBe(new PullRequestText("Title", "A\tB\nC\n\nDE", "x.y") { BodyFromLines = 1, BodyFromCharacters = 2 });
    }

    // Infosec over feature 0036, M-2: an agent's text cannot hide anything in blank space below what the editor shows.

    [Fact]
    public void A_body_from_value_has_no_run_of_more_than_one_blank_line_and_no_trailing_spaces()
    {
        string hidden = "Summary.   \n" + string.Concat(Enumerable.Repeat("\n", 200)) + "   \t\n" + new string(' ', 500) + "\nHidden below." + new string(' ', 300);

        string body = PullRequestTexts.Draft("Title", hidden, "developer.pr_draft").Body;

        (body.Contains("\n\n\n", StringComparison.Ordinal), body.Split('\n').Any(line => line.Length > 0 && char.IsWhiteSpace(line[^1])), body)
            .ShouldBe((false, false, "Summary.\n\nHidden below."));
    }

    // Issue #51: nor in a run of white space inside a line, whatever it is made of.

    [Theory]
    [InlineData(" ")]
    [InlineData(" \t")]
    [InlineData("\u3000")]
    [InlineData("\u00A0")]
    [InlineData("\u2003")]
    [InlineData("\u1680")]
    [InlineData(" \u200B")]
    [InlineData("\u3000\u2060\u3164\u2800")]
    [InlineData("\U0001D159")]
    [InlineData("\U0001D159\uFE0F")]
    [InlineData("\U00013441\U00013442")]
    public void A_long_run_of_white_space_in_a_body_from_line_is_forty_spaces(string blank)
    {
        string run = string.Concat(Enumerable.Repeat(blank, 500));

        PullRequestText draft = PullRequestTexts.Draft("Title", $"Summary.{run}Hidden.\n{run}Also hidden.", "developer.pr_draft");

        string gap = new(' ', 40);
        draft.Body.ShouldBe($"Summary.{gap}Hidden.\n{gap}Also hidden.");
        PullRequestTexts.Refusal(new PullRequestEdit(draft.Title, draft.Body, Draft: false)).ShouldBeNull();
    }

    [Theory]
    [InlineData("- One\n    - Two\n        - Three")]
    [InlineData("- a\n\t\t\t\t\t\tsix tabs deep\n\t\t\t\t\t\t   * and aligned")]
    [InlineData("```\n\t\t\tif (x)\n                    return y;    // why\n```")]
    [InlineData("| Name                           | Value |\n| ------------------------------ | ----- |\n| a                              | 1     |")]
    [InlineData("\u65E5\u672C\u3000\u8A9E\n10\u00A0000\n\u3000\u3000Indented")]
    public void Indentation_code_and_tables_in_a_body_from_value_are_kept_exactly(string text)
    {
        PullRequestTexts.Draft("Title", text, "developer.pr_draft").Body.ShouldBe(text);
    }

    [Theory]
    [InlineData(40, 40)]
    [InlineData(41, 40)]
    public void A_run_is_kept_up_to_forty_columns(int spaces, int kept) =>
        PullRequestTexts.Draft("Title", "a" + new string(' ', spaces) + "b", "developer.pr_draft").Body.ShouldBe("a" + new string(' ', kept) + "b");

    // Review 2026-12-23, point 6: a line's own tabs stay tabs, up to 80 columns of them.
    [Theory]
    [InlineData(10, "", 10, 0)]
    [InlineData(11, "", 10, 0)]
    [InlineData(500, "", 10, 0)]
    [InlineData(10, "    ", 10, 0)]
    [InlineData(6, "                                 ", 6, 32)]
    [InlineData(1, "\u3000\u3000\u3000\u3000\u3000\u3000\u3000\u3000\u3000\u3000\u3000", 1, 40)]
    public void A_lines_first_tabs_are_kept_up_to_ten_and_what_follows_up_to_eighty_columns_in_all(int tabs, string then, int kept, int spaces) =>
        PullRequestTexts.Draft("Title", "a\n" + new string('\t', tabs) + then + "b", "developer.pr_draft").Body
            .ShouldBe("a\n" + new string('\t', kept) + new string(' ', spaces) + "b");

    [Theory]
    [InlineData("\t", 5, true)]
    [InlineData("\t", 6, false)]
    [InlineData("\u3000", 10, true)]
    [InlineData("\u3000", 11, false)]
    public void Inside_a_line_a_tab_counts_as_eight_columns_and_any_other_blank_as_four(string blank, int count, bool isKept)
    {
        string run = string.Concat(Enumerable.Repeat(blank, count));

        PullRequestTexts.Draft("Title", $"a{run}b", "developer.pr_draft").Body.ShouldBe($"a{(isKept ? run : new string(' ', 40))}b");
    }

    // Infosec 2026-12-23, L-3: a model's commit message is tidied as an agent's part of a body is; the user's own text never is.

    [Fact]
    public void A_model_drafted_commit_message_hides_nothing_in_white_space()
    {
        string reply = "Title" + new string(' ', 500) + "x\n\n\n\n\nWhy.  \n" + new string('\n', 300) + "\U0001D159" + new string('\u3000', 90) + "More\u202E.";

        ThreadEngine.CleanedDraft(reply).ShouldBe("Title" + new string(' ', 40) + "x\n\nWhy.\n\n" + new string(' ', 40) + "More\uFFFD.");
    }

    [Fact]
    public void A_model_drafted_commit_message_keeps_its_lists_and_code()
    {
        ThreadEngine.CleanedDraft("```\nTitle\n\n- One\n  - Two\n\n\tcode\n```").ShouldBe("Title\n\n- One\n  - Two\n\n\tcode");
        ThreadEngine.CleanedDraft("  \n\n").ShouldBeNull();
    }

    [Fact]
    public void A_model_drafted_commit_message_is_cut_where_an_agents_part_of_a_body_is()
    {
        ThreadEngine.CleanedDraft(new string('x', 20_000)).ShouldBe(new string('x', PullRequestTexts.MostBodyFromBytes));
    }

    [Fact]
    public void The_commit_messages_own_white_space_is_left_alone()
    {
        string line = "a" + new string(' ', 100) + "b";

        PullRequestTexts.Draft("Title\n\n" + line, "From the developer.", "developer.pr_draft").Body.ShouldBe(line + "\n\nFrom the developer.");
    }

    [Fact]
    public void The_draft_says_how_many_lines_the_agent_part_adds()
    {
        PullRequestTexts.Draft("Title\n\nMine.", "One\n\n\n\nTwo\nThree", "developer.pr_draft").BodyFromLines.ShouldBe(4);
    }

    [Fact]
    public void A_body_from_value_over_8_KiB_is_cut_and_the_draft_says_so()
    {
        string body = PullRequestTexts.Draft("Title", new string('x', 20_000), "developer.pr_draft").Body;

        (body.Length, body.EndsWith("\n\n" + PullRequestTexts.CutNote, StringComparison.Ordinal), body.StartsWith(new string('x', PullRequestTexts.MostBodyFromBytes), StringComparison.Ordinal))
            .ShouldBe((PullRequestTexts.MostBodyFromBytes + 2 + PullRequestTexts.CutNote.Length, true, true));
    }

    [Fact]
    public void The_cut_counts_bytes_and_never_splits_a_character()
    {
        // Three bytes each in UTF-8: 8 KiB holds 2,730 of them and a third of one more.
        string body = PullRequestTexts.Draft("Title", new string('\u20AC', 5_000), "developer.pr_draft").Body;

        body.ShouldBe(new string('\u20AC', PullRequestTexts.MostBodyFromBytes / 3) + "\n\n" + PullRequestTexts.CutNote);
    }

    [Fact]
    public void A_body_from_value_within_8_KiB_is_not_cut()
    {
        PullRequestTexts.Draft("Title", new string('x', PullRequestTexts.MostBodyFromBytes), "developer.pr_draft").Body.ShouldBe(new string('x', PullRequestTexts.MostBodyFromBytes));
    }

    [Fact]
    public void The_text_never_shows_in_its_own_description()
    {
        PullRequestText text = new("Secret title", "Secret body", "developer.pr_draft") { BodyFromLines = 3 };

        (text.ToString().Contains("Secret", StringComparison.Ordinal), new PullRequestEdit("Secret title", "Secret body", false).ToString().Contains("Secret", StringComparison.Ordinal))
            .ShouldBe((false, false));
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
