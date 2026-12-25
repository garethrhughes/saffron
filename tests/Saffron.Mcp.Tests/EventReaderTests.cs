using System.Text;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0042, AC-8: the messages of a stream of events, as the standard reads one, and no more of it than its limits.</summary>
public sealed class EventReaderTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("data: a\n\ndata: b\n\n", "a|b")]
    [InlineData("data:a\r\n\r\ndata: b\r\rdata: c\n\n", "a|b|c")]
    [InlineData("data: a\ndata:  b\ndata\n\n", "a\n b\n")]
    [InlineData(": still here\n\nid: 7\nretry: 1\nevent: message\ndata: a\n\n", "a")]
    [InlineData("event: other\ndata: a\n\ndata: b\n\n", "b")]
    [InlineData("event: other\nevent:\ndata: a\n\n", "a")]
    [InlineData("\uFEFFdata: a\n\n", "a")]
    [InlineData("data: é\n\n", "é")]
    [InlineData("dataX: a\ndat: b\n\n", "")]
    [InlineData("data: a\n\ndata: cut", "a")]
    [InlineData("data: a\n\ndata: cut\n", "a")]
    [InlineData("", "")]
    public async Task It_gives_each_message_whole_however_the_bytes_come(string stream, string messages)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(stream);
        foreach (int most in (int[])[1, 2, 3, 4096])
        {
            EventReader events = new(new Pieces(bytes, most));
            List<string> read = [];
            while (await events.NextAsync(Token) is byte[] one)
            {
                read.Add(Encoding.UTF8.GetString(one));
            }

            string.Join('|', read).ShouldBe(messages);
        }
    }

    [Fact]
    public async Task A_message_past_the_limit_is_refused_as_one_line_and_as_many()
    {
        string line = "data: " + new string('x', 1024 * 1024) + "\n";

        await Should.ThrowAsync<MessageTooLargeException>(() => NextAsync("data: " + new string('x', ConnectionLimits.MessageBytes + 1) + "\n\n"));
        await Should.ThrowAsync<MessageTooLargeException>(() => NextAsync(string.Concat(Enumerable.Repeat(line, 5)) + "\n"));
        (await NextAsync("data: " + new string('x', ConnectionLimits.MessageBytes - 100) + "\n\n")).ShouldNotBeNull().Length.ShouldBe(ConnectionLimits.MessageBytes - 100);
    }

    /// <summary>Small ones that never end: by their number, by their bytes, and those that say nothing.</summary>
    [Theory]
    [InlineData("data: a\n\n", true)]
    [InlineData("event: other\ndata: a\n\n", true)]
    [InlineData(": x\n\n", true)]
    [InlineData("\n", true)]
    [InlineData(": a line that ends no event, over and over again\n", false)]
    public async Task A_stream_without_end_is_left(string over, bool byNumber)
    {
        using Endless stream = new(Encoding.UTF8.GetBytes(over));
        EventReader events = new(stream);

        await Should.ThrowAsync<MessageTooLargeException>(async () =>
        {
            while (await events.NextAsync(Token) is not null)
            {
            }
        });

        // It reads some at a time, so a little more than was needed.
        int most = byNumber ? ConnectionLimits.AnswerEvents * over.Length : ConnectionLimits.AnswerBytes;
        stream.Given.ShouldBeInRange(most, most + (32 * 1024));
    }

    private static Task<byte[]?> NextAsync(string text) => new EventReader(new MemoryStream(Encoding.UTF8.GetBytes(text))).NextAsync(Token);

    private sealed class Pieces(byte[] bytes, int most) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer[..Math.Min(most, buffer.Length)], cancellationToken);
    }

    private sealed class Endless(byte[] over) : MemoryStream
    {
        private int _at;

        public int Given => _at;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            for (int index = 0; index < buffer.Length; index++)
            {
                buffer.Span[index] = over[_at++ % over.Length];
            }

            return ValueTask.FromResult(buffer.Length);
        }
    }
}
