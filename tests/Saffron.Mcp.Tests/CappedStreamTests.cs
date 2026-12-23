using System.Text;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0039, AC-16: a message past the limit is stopped before the library has all of it.</summary>
public sealed class CappedStreamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("12345\n12345\n12345\n")]
    [InlineData("12345\n12345")]
    [InlineData("\n\n\n\n\n\n\n\n")]
    public async Task Lines_within_the_limit_pass_whatever_the_reads_are(string text)
    {
        foreach (int buffer in new[] { 1, 4, 100 })
        {
            using CappedStream stream = Over(text);
            (await ReadAllAsync(stream, buffer)).ShouldBe(text);
            stream.Passed.ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData("123456\n")]
    [InlineData("1\n1234567")]
    [InlineData("12345\n123456\n")]
    public async Task A_line_past_the_limit_ends_the_stream_for_good(string text)
    {
        foreach (int buffer in new[] { 1, 4, 100 })
        {
            using CappedStream stream = Over(text);
            await Should.ThrowAsync<MessageTooLargeException>(() => ReadAllAsync(stream, buffer));
            stream.Passed.ShouldBeTrue();
            Should.Throw<MessageTooLargeException>(() => stream.Read(new byte[1]));
        }
    }

    private static CappedStream Over(string text) => new(new MemoryStream(Encoding.ASCII.GetBytes(text)), 6);

    private static async Task<string> ReadAllAsync(CappedStream stream, int buffer)
    {
        StringBuilder read = new();
        byte[] bytes = new byte[buffer];
        while (await stream.ReadAsync(bytes, Token) is > 0 and int count)
        {
            read.Append(Encoding.ASCII.GetString(bytes, 0, count));
        }

        return read.ToString();
    }
}
