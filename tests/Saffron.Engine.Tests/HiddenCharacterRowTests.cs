using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0048, AC-4: what a row shows is what a copy of it has, so a character no one sees, or one that turns the text around it, is never drawn as nothing: the same while the
/// thread runs and once it is read again. What is stored and sent is what was written.
/// </summary>
public sealed class HiddenCharacterRowTests : IAsyncDisposable
{
    private const string Family = "\U0001F469\u200D\U0001F469\u200D\U0001F467";
    private const string Tag = "\U000E0041";

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Theory]
    [InlineData("before\u202Eafter", "before\uFFFDafter")]
    [InlineData("before\u2066after", "before\uFFFDafter")]
    [InlineData("before\u001B[31mafter", "before\uFFFD[31mafter")]
    [InlineData("before" + Tag + "after", "before\uFFFDafter")]
    [InlineData("a " + Family + " joined\tand\ntwo lines", "a " + Family + " joined\tand\ntwo lines")]
    [InlineData("two\r\nlines", "two\nlines")]
    public async Task The_users_message_shows_what_is_hidden_in_it_and_is_sent_as_it_was_written(string written, string shown)
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync(written);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            view.Items.OfType<UserMessageItem>().ShouldHaveSingleItem().Text.ShouldBe(shown);
        }

        _fixture.Provider.Requests[0].UserMessage.EndsWith("\n" + written, StringComparison.Ordinal).ShouldBeTrue("it is sent as it was written");
        _fixture.Column("SELECT json_extract(payload_json, '$.text') FROM event WHERE kind = 'message'").ShouldBe([written]);

        await _fixture.RestartAsync();
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        after.Items.OfType<UserMessageItem>().ShouldHaveSingleItem().Text.ShouldBe(shown);
    }

    [Theory]
    [InlineData(ToolOutcome.Failed)]
    [InlineData(ToolOutcome.Denied)]
    public async Task The_last_lines_of_a_call_that_failed_or_was_denied_show_what_is_hidden_in_them(ToolOutcome outcome)
    {
        const string Said = "first\r\nno \u202Efile\u2066\r\n\u001B[2Khere" + Tag + "\r\n";
        const string Shown = "no \\u{202E}file\\u{2066}\n\\u{001B}[2Khere\\u{E0041}";
        (string? live, string? reloaded) = await TailsAsync(new ToolResult("c1", outcome, Said, OmittedBlocks: 0));

        live.ShouldBe(Shown);
        reloaded.ShouldBe(Shown, "cleaning it again changes nothing");
    }

    /// <summary>The tail is cut at 200 characters: half of an emoji there would be drawn as another text once it is read again.</summary>
    [Fact]
    public async Task A_tail_is_never_cut_inside_a_character()
    {
        string line = new string('x', 199) + "\U0001F600 and more";
        (string? live, string? reloaded) = await TailsAsync(new ToolResult("c1", ToolOutcome.Failed, line, OmittedBlocks: 0));

        live.ShouldBe(new string('x', 199));
        reloaded.ShouldBe(live);
    }

    /// <summary>One stored before its hidden characters were drawn is cleaned as it is read.</summary>
    [Fact]
    public async Task A_tail_from_before_is_cleaned_as_it_is_read()
    {
        (_, string? reloaded) = await TailsAsync(
            new ToolResult("c1", ToolOutcome.Failed, "plain", OmittedBlocks: 0),
            () => _fixture.Execute("UPDATE event SET payload_json = json_set(payload_json, '$.tail', 'no ' || char(0x202E) || 'file') WHERE kind = 'tool_result'"));

        reloaded.ShouldBe("no \\u{202E}file");
    }

    private async Task<(string? Live, string? Reloaded)> TailsAsync(ToolResult result, Action? between = null)
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(ToolEventTests.Read("c1")).Emit(result).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync("Read it");
        string? live;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            live = view.ToolCalls.ShouldHaveSingleItem().Tail;
        }

        between?.Invoke();
        await _fixture.RestartAsync();
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        return (live, after.ToolCalls.ShouldHaveSingleItem().Tail);
    }
}
