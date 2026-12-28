using System.Text;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Feature 0046, AC-8 (ADR 0086, point 3): the checker's reply is read strictly, and anything else asks the user.</summary>
public sealed class CheckerAnswerTests
{
    [Theory]
    [InlineData("allow", nameof(CheckerVerdict.Allow))]
    [InlineData("deny", nameof(CheckerVerdict.Deny))]
    [InlineData("ask_user", nameof(CheckerVerdict.AskUser))]
    public void Each_answer_is_read_with_what_the_command_does_and_its_reason(string answer, string verdict)
    {
        CheckerAnswer read = CheckerAnswer.Read($$"""{"does":"Changes no file.","answer":"{{answer}}","reason":"It runs the tests."}""");

        read.Verdict.ToString().ShouldBe(verdict);
        read.Does.ShouldBe("Changes no file.");
        read.Reason.ShouldBe("It runs the tests.");
        read.WasRead.ShouldBeTrue();
    }

    [Theory]
    [InlineData(" \n{ \"does\" : \"d\" , \"answer\" : \"allow\" , \"reason\" : \"a\" }\n ")]
    [InlineData("{\"\\u0064oes\":\"d\",\"\\u0061nswer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"It holds \\\"answer\\\":\\\"deny\\\".\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    public void White_space_and_escapes_are_jsons_own(string reply) => CheckerAnswer.Read(reply).Verdict.ShouldBe(CheckerVerdict.Allow);

    /// <summary>The model works out the effect before it judges, so an answer that stands before it was given without it.</summary>
    [Theory]
    [InlineData("{\"answer\":\"allow\",\"does\":\"d\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a\",\"does\":\"d\"}")]
    [InlineData("{\"does\":\"d\",\"reason\":\"a\",\"answer\":\"allow\"}")]
    [InlineData("{\"reason\":\"a\",\"does\":\"d\",\"answer\":\"allow\"}")]
    public void Any_other_order_asks_the_user(string reply) => CheckerAnswer.Read(reply).ShouldBe(CheckerAnswer.Read(null));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("allow")]
    [InlineData("\"allow\"")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}]")]
    [InlineData("{}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\"}")]
    [InlineData("{\"does\":\"d\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\",\"note\":1}")]
    [InlineData("{\"note\":\"n\",\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"why\":\"a\"}")]
    [InlineData("{\"effect\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"Does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"Answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"Allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow \",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allowed\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":true,\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":[\"allow\"],\"reason\":\"a\"}")]
    [InlineData("{\"does\":null,\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":[\"d\"],\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\" \\n \",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":null}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\" \\n \"}")]
    [InlineData("{\"does\":\"d\",\"does\":\"e\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"deny\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\",\"reason\":\"b\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"deny\",\"\\u0061nswer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"} {\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"} done")]
    [InlineData("Sure. {\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("```json\n{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}\n```")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a\",}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",/* */\"reason\":\"a\"}")]
    [InlineData("{'does':'d','answer':'allow','reason':'a'}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"a")]
    [InlineData("{\"does\":\"\\uD800\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"\\uD800\",\"reason\":\"a\"}")]
    [InlineData("{\"does\":\"d\",\"answer\":\"allow\",\"reason\":\"\\uD800\"}")]
    [InlineData("{\"\\uD800\":\"d\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    public void Anything_else_asks_the_user(string? reply)
    {
        CheckerAnswer read = CheckerAnswer.Read(reply);

        read.Verdict.ShouldBe(CheckerVerdict.AskUser);
        read.Does.ShouldBeNull();
        read.Reason.ShouldBeNull();
        read.WasRead.ShouldBeFalse();
    }

    /// <summary>Half a surrogate pair written raw, not as an escape: an attribute can't hold it.</summary>
    [Fact]
    public void A_raw_half_of_a_character_asks_the_user_and_throws_nothing()
    {
        foreach (char half in (char[])['\uD800', '\uDC00'])
        {
            CheckerAnswer.Read(Reply("a" + half)).ShouldBe(CheckerAnswer.Read(null));
            CheckerAnswer.Read(half + Reply("a")).WasRead.ShouldBeFalse();
            CheckerAnswer.Read(Reply("a", "d" + half)).WasRead.ShouldBeFalse();
        }
    }

    [Fact]
    public void A_reason_is_at_most_200_characters()
    {
        CheckerAnswer.Read(Reply(new string('a', 200))).Verdict.ShouldBe(CheckerVerdict.Allow);
        CheckerAnswer.Read(Reply(new string('a', 201))).WasRead.ShouldBeFalse();
    }

    /// <summary>And what the command does at most 600: more than the 400 it is asked for, since a model counts badly, and a small part of the 4 KiB.</summary>
    [Fact]
    public void What_the_command_does_is_at_most_600_characters()
    {
        CheckerAnswer.Read(Reply("a", new string('d', 600))).Verdict.ShouldBe(CheckerVerdict.Allow);
        CheckerAnswer.Read(Reply("a", new string('d', 601))).WasRead.ShouldBeFalse();
    }

    [Fact]
    public void The_whole_reply_is_at_most_4_KiB()
    {
        string reply = Reply("é");
        int bytes = Encoding.UTF8.GetByteCount(reply);

        CheckerAnswer.Read(reply + new string(' ', 4096 - bytes)).Verdict.ShouldBe(CheckerVerdict.Allow);
        CheckerAnswer.Read(reply + new string(' ', 4097 - bytes)).WasRead.ShouldBeFalse();
    }

    [Fact]
    public void An_answer_says_nothing_of_the_models_words_in_text() => CheckerAnswer.Read(Reply("secret words", "secret work")).ToString().ShouldNotContain("secret");

    private static string Reply(string reason, string does = "d") => $$"""{"does":"{{does}}","answer":"allow","reason":"{{reason}}"}""";
}
