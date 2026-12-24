using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>
/// How the engine reads replies as Markdown, and how it is told of one that could not be read and is shown as its text
/// (feature 0041, AC-4). It is told the exception's type and nothing else: what an exception says could hold the text.
/// </summary>
internal sealed class ReplyReader(Func<IBlockSplitter> newSplitter, Action<string> shownAsText)
{
    /// <summary>Tells no one.</summary>
    public static ReplyReader Quiet { get; } = new(static () => new BlockSplitter(), static _ => { });

    public IBlockSplitter NewSplitter() => newSplitter();

    /// <summary>A stored message. It is told of once, however many of its blocks could not be read.</summary>
    public IReadOnlyList<TextBlock> ParseMessage(string text) => new Telling(this).ParseMessage(text);

    /// <summary>What tells of one message, once.</summary>
    internal sealed class Telling(ReplyReader replies)
    {
        private bool _told;

        public IReadOnlyList<TextBlock> ParseMessage(string text) => BlockParser.ParseMessage(text, replies.NewSplitter, Tell);

        public void Tell(Exception failure)
        {
            if (!_told)
            {
                _told = true;
                replies.Told(failure.GetType().Name);
            }
        }
    }

    private void Told(string exceptionType) => shownAsText(exceptionType);
}
