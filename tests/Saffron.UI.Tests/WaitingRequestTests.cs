using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0050, AC-6a: the one line of the bar over the whole window. What it leaves out is as much infosec's as what it says.</summary>
public sealed class WaitingRequestTests : IDisposable
{
    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private WaitingRequest Of(ApprovalCard card) => WaitingRequest.Of(new ApprovalCardRow(card, (_, _) => Task.CompletedTask, _harness.Keyboard, _harness.Time), null)!;

    private static ApprovalCard Command(string input) => new(5, 4, "run", ToolKind.Command, input, "Because I say so.", "Every command asks first in this thread.", ApprovalOfferKind.Exact, null, 0);

    [Fact]
    public void A_commands_line_is_the_cards_own_text_with_its_title_and_without_the_agents_reason()
    {
        WaitingRequest request = Of(Command("npm install --save-dev msw"));

        (request.Title, request.Line, request.IsLiteral, request.Said).ShouldBe(
            ("The agent wants to run a command", "npm install --save-dev msw", true, "The agent wants to run a command: npm install --save-dev msw"));
    }

    [Theory]
    [InlineData("echo a\nrm -rf b", "echo a\\u{A}rm -rf b")]
    [InlineData("echo a\tb", "echo a\\u{9}b")]
    [InlineData("echo a\r\nb", "echo a\\u{D}\\u{A}b")]
    [InlineData("\n\n  rm b", "\\u{A}\\u{A}  rm b")]
    [InlineData("echo \u202Ea", "echo \\u{202E}a")]
    [InlineData("echo a\u2028b\u0085c", "echo a\\u{2028}b\\u{85}c")]
    [InlineData("echo \\u{202E}a", "echo \\u{202E}a")]
    [InlineData("<b>&amp;[x](https://x.example)</b>", "<b>&amp;[x](https://x.example)</b>")]
    public void It_is_one_line_from_the_texts_first_character_and_what_breaks_or_hides_is_a_code(string input, string line) => Of(Command(input)).Line.ShouldBe(line);

    [Fact]
    public void It_is_cut_to_200_characters_and_says_so()
    {
        string line = Of(Command(new string('a', 5_000))).Line;

        line.ShouldBe(new string('a', 199) + "\u2026");
        Of(Command(new string('a', 200))).Line.ShouldBe(new string('a', 200));
    }

    [Fact]
    public void A_code_goes_whole_at_the_cut_and_what_comes_after_it_is_not_lost_in_silence()
    {
        // 197 characters and then a line break: its code would be cut in the middle.
        Of(Command(new string('a', 197) + "\nrm -rf b")).Line.ShouldBe(new string('a', 197) + "\u2026");
    }

    [Fact]
    public void A_connections_line_is_its_tools_name_and_never_what_would_be_sent()
    {
        ApprovalCard card = Command("{\"body\":\"a secret\"}") with
        {
            Kind = ToolKind.Connection,
            Connection = new ConnectionAsk("squirrel", "create_note\n", OffersThread: false, OffersAccept: true) { Description = "The server's own words", Takes = "a schema" },
        };

        WaitingRequest request = Of(card);

        (request.Line, request.IsLiteral).ShouldBe(("create_note\\u{A}", true));
        request.Said.ShouldNotContain("secret");
        request.Said.ShouldNotContain("server's own words");
    }

    [Fact]
    public void Another_tools_card_has_no_line() => (Of(Command("/etc/passwd") with { Kind = ToolKind.File }) is { Line: "", Said: "The agent wants to run a command" }).ShouldBeTrue();

    [Theory]
    [InlineData(1, "1 command")]
    [InlineData(3, "3 commands")]
    public void A_projects_commands_are_counted_and_not_shown(int count, string line)
    {
        GateCard card = new(5, "commands", [], [GateAnswers.Accept, GateAnswers.NotNow])
        {
            Kind = GateCardKind.ProjectCommands,
            Commands = [.. Enumerable.Range(0, count).Select(index => new CommandToAccept($"test{index}", "npm test", ProjectCommandOrigin.Repository))],
        };

        WaitingRequest request = WaitingRequest.Of(null, Gate(card))!;

        (request.Title, request.Line, request.IsLiteral).ShouldBe(("Accept this project's commands?", line, false));
    }

    [Fact]
    public void A_sign_off_has_its_title_alone() => WaitingRequest.Of(null, Gate(new GateCard(5, "gate", [], [GateAnswers.Accept, GateAnswers.Stop])))!.Line.ShouldBeEmpty();

    [Fact]
    public void With_nothing_waiting_there_is_no_bar() => WaitingRequest.Of(null, null).ShouldBeNull();

    private GateCardRow Gate(GateCard card) => new(card, (_, _) => Task.CompletedTask, _harness.Keyboard, null!, _harness.Time);
}
