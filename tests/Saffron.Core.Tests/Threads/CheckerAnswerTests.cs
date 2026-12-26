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
    public void Each_answer_is_read_with_its_reason(string answer, string verdict)
    {
        CheckerAnswer read = CheckerAnswer.Read($$"""{"answer":"{{answer}}","reason":"It runs the tests."}""");

        read.Verdict.ToString().ShouldBe(verdict);
        read.Reason.ShouldBe("It runs the tests.");
        read.WasRead.ShouldBeTrue();
    }

    [Theory]
    [InlineData(" \n{ \"reason\" : \"a\" , \"answer\" : \"allow\" }\n ")]
    [InlineData("{\"\\u0061nswer\":\"allow\",\"reason\":\"a\"}")]
    public void White_space_order_and_escapes_are_jsons_own(string reply) => CheckerAnswer.Read(reply).Verdict.ShouldBe(CheckerVerdict.Allow);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("allow")]
    [InlineData("\"allow\"")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[{\"answer\":\"allow\",\"reason\":\"a\"}]")]
    [InlineData("{}")]
    [InlineData("{\"answer\":\"allow\"}")]
    [InlineData("{\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a\",\"note\":1}")]
    [InlineData("{\"answer\":\"allow\",\"why\":\"a\"}")]
    [InlineData("{\"Answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"Allow\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow \",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allowed\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":true,\"reason\":\"a\"}")]
    [InlineData("{\"answer\":[\"allow\"],\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":null}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\" \\n \"}")]
    [InlineData("{\"answer\":\"deny\",\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a\",\"reason\":\"b\"}")]
    [InlineData("{\"answer\":\"deny\",\"\\u0061nswer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a\"} {\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a\"} done")]
    [InlineData("Sure. {\"answer\":\"allow\",\"reason\":\"a\"}")]
    [InlineData("```json\n{\"answer\":\"allow\",\"reason\":\"a\"}\n```")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a\",}")]
    [InlineData("{\"answer\":\"allow\",/* */\"reason\":\"a\"}")]
    [InlineData("{'answer':'allow','reason':'a'}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"a")]
    [InlineData("{\"answer\":\"\\uD800\",\"reason\":\"a\"}")]
    [InlineData("{\"answer\":\"allow\",\"reason\":\"\\uD800\"}")]
    [InlineData("{\"\\uD800\":\"allow\",\"reason\":\"a\"}")]
    public void Anything_else_asks_the_user(string? reply)
    {
        CheckerAnswer read = CheckerAnswer.Read(reply);

        read.Verdict.ShouldBe(CheckerVerdict.AskUser);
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
        }
    }

    [Fact]
    public void A_reason_is_at_most_200_characters()
    {
        CheckerAnswer.Read(Reply(new string('a', 200))).Verdict.ShouldBe(CheckerVerdict.Allow);
        CheckerAnswer.Read(Reply(new string('a', 201))).WasRead.ShouldBeFalse();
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
    public void An_answer_says_nothing_of_its_reason_in_text() => CheckerAnswer.Read(Reply("secret words")).ToString().ShouldNotContain("secret");

    private static string Reply(string reason) => $$"""{"answer":"allow","reason":"{{reason}}"}""";
}
