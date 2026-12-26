using Saffron.Contracts.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Contracts;

/// <summary>Feature 0044, AC-14: the limits the UI and the engine both ask.</summary>
public sealed class MessageAttachmentsTests
{
    [Theory]
    [InlineData(0, AttachmentRefusal.None)]
    [InlineData(MessageAttachments.Most, AttachmentRefusal.None)]
    [InlineData(MessageAttachments.Most + 1, AttachmentRefusal.TooMany)]
    public void TakesAtMostFive(int count, AttachmentRefusal expected) =>
        MessageAttachments.Check([.. Enumerable.Repeat(new MessageAttachment("npm test", "failed"), count)]).ShouldBe(expected);

    [Theory]
    [InlineData(0, AttachmentRefusal.None)]
    [InlineData(1, AttachmentRefusal.TooLong)]
    public void TheirTextsAndCommandsShareOneLimit(int over, AttachmentRefusal expected)
    {
        const string Command = "npm test";
        const int Half = MessageAttachments.MostCharacters / 2;
        MessageAttachment one = new(Command, new string('a', Half - Command.Length));
        MessageAttachment other = new(Command, new string('b', Half - Command.Length + over));

        MessageAttachments.Check([one, other]).ShouldBe(expected);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("one", 1)]
    [InlineData("one\n\nthree", 3)]
    public void CountsItsLines(string text, int lines) => new MessageAttachment("ls", text).LineCount.ShouldBe(lines);

    [Fact]
    public void NothingOfTheTextIsInWhatALogWouldPrint()
    {
        const string Secret = "kept-out";
        object[] printed =
        [
            new MessageAttachment(Secret, Secret), new SentAttachment(Secret, 1), new CommandRun(Secret, CommandState.Running, null, CommandActor.Agent, Secret),
            new StyledLine(Secret, []), new ToolOutputChanged(1, Secret, Secret), new ToolOutput([Secret], Truncated: false),
        ];

        printed.ShouldAllBe(value => !value.ToString()!.Contains(Secret));
    }
}
