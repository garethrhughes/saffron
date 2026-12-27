namespace Saffron.Contracts.Threads;

/// <summary>One part of what the user copies as Markdown (feature 0048, AC-4c). Its text is the user's (confidential) and never in its name.</summary>
public abstract record CopiedPart
{
    public sealed override string ToString() => nameof(CopiedPart);
}

/// <summary>A reply's block, all of it.</summary>
/// <param name="FollowsTheLast">Nothing of the same reply is between it and the part before, so it may be in the same list or quote.</param>
public sealed record CopiedBlock(TextBlock Block, bool FollowsTheLast) : CopiedPart;

/// <summary>Text that is drawn as it is: the user's own message, a block that isn't all selected. It stays plain text when the copy is read as Markdown.</summary>
public sealed record CopiedText(string Text) : CopiedPart;

/// <summary>What is drawn as lines, a call with its output: a code block that nothing in it can end.</summary>
public sealed record CopiedLines(string Text) : CopiedPart;

/// <summary>
/// Writes what is drawn as Markdown (feature 0048, AC-4c), from the blocks after hidden characters were replaced and never from the message they were made of. Beyond the
/// drawn text there are only Markdown's own marks, a code block's language, and each link's title and the address that Saffron opens; never an image, and no HTML.
/// Runs on any thread.
/// </summary>
public interface IReplyMarkdown
{
    /// <summary>The Markdown; null when it is more than <paramref name="most"/> characters.</summary>
    string? Write(IReadOnlyList<CopiedPart> parts, int most);
}
