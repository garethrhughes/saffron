using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// One row of a thread's transcript. A row is a block, not a message (feature brief 0001, section 6.3
/// rule 1): a user bubble, each block of an agent message, an error row.
/// </summary>
public abstract class TranscriptRow(long seq) : ObservableObject
{
    /// <summary>The sequence number of the item this row belongs to.</summary>
    public long Seq { get; } = seq;

    /// <summary>The row takes no room (<see cref="ToolRuns"/>): it is of a reply that has no words.</summary>
    internal bool DrawsNothing { get; set; }

    /// <summary>There is text in it that a selection goes through (feature 0048); one without is passed over.</summary>
    internal virtual bool HasText => false;

    /// <summary>That text never changes.</summary>
    internal virtual bool IsTextFixed => true;

    /// <summary>What it draws in a thread so wide, as it is now; null when there is no text in it.</summary>
    internal virtual RowText? TextAt(double width) => null;

    /// <summary>
    /// It stands where <paramref name="before"/> did and is about the same: the same block of a reply, the same request's card. A selection goes over to it when what is selected
    /// is still the same, and never to another request's (AC-16).
    /// </summary>
    internal virtual bool Follows(TranscriptRow before) => false;

    /// <summary>Which of its letters are in the thread's selection. Set by <see cref="ThreadSelection"/> alone; a view draws it.</summary>
    internal RowSelection? Selected
    {
        get;
        set => SetProperty(ref field, value);
    }
}

public sealed class UserMessageRow(long seq, string text) : TranscriptRow(seq)
{
    public string Text { get; } = text;

    /// <summary>The terminal lines that went with the words (feature 0044, AC-16).</summary>
    public IReadOnlyList<Terminal.SentAttachmentChip> Attachments { get; init; } = [];

    internal override bool HasText => Text.Length > 0;

    internal override RowText? TextAt(double width) => HasText ? ReplyTexts.OfMessage(Text) : null;
}

/// <summary>
/// One block of an agent message. While it streams it is the tail: plain text that grows. When it closes it
/// takes its parsed block once and never changes again.
/// </summary>
public sealed partial class AgentBlockRow : TranscriptRow
{
    public AgentBlockRow(long seq, int blockIndex, TextBlockKind kind)
        : base(seq)
    {
        BlockIndex = blockIndex;
        Kind = kind;
    }

    public AgentBlockRow(long seq, int blockIndex, TextBlock block)
        : this(seq, blockIndex, block.Kind)
    {
        if (block.IsClosed)
        {
            Block = block;
        }
        else
        {
            TailText = string.Concat(block.Spans.Select(span => span.Text));
        }
    }

    public int BlockIndex { get; }

    public TextBlockKind Kind { get; }

    /// <summary>The plain source text so far. Only the tail block's changes.</summary>
    [ObservableProperty]
    public partial string TailText { get; private set; } = string.Empty;

    /// <summary>The parsed block, once the block has closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClosed))]
    public partial TextBlock? Block { get; private set; }

    public bool IsClosed => Block is not null;

    /// <summary>
    /// How many of the things this block sits in, outermost first, the next block sits in too: a quote's bar goes on to the next row then.
    /// It never changes the row's height.
    /// </summary>
    [ObservableProperty]
    public partial int JoinsNext { get; set; }

    /// <summary>The same for the block before it.</summary>
    [ObservableProperty]
    public partial int JoinsPrevious { get; set; }

    /// <summary>
    /// The list the block before is an item of ends there: an item's own gap is small, so this block starts after what the ordinary gap has more. Set before the
    /// row is measured, or as its block closes.
    /// </summary>
    [ObservableProperty]
    public partial bool EndsList { get; set; }

    /// <summary>Puts text on the clipboard, for a table's Ctrl+C; null where there is none.</summary>
    public Action<string>? CopyText { get; init; }

    /// <summary>What a press on one of its links does, told the link and its words; null where links can't be opened, and are text with their address.</summary>
    public Action<TextLink, string>? OpenLink { get; init; }

    /// <summary>What a table's view worked out for it, kept while the row is: no cell is measured again as the row comes and goes.</summary>
    internal ReplyTableLayout? TableLayout { get; set; }

    // A block with no words yet takes no room of its own (ToolRuns).
    internal override bool HasText => !DrawsNothing && (Block is { } block ? block.Kind != TextBlockKind.Rule : TailText.Length > 0);

    internal override bool IsTextFixed => IsClosed;

    internal override RowText? TextAt(double width) => !HasText ? null : Block is { } block ? ReplyTexts.Of(block, OpenLink is not null) : ReplyTexts.OfTail(Kind, TailText);

    internal override bool Follows(TranscriptRow before) => before is AgentBlockRow block && block.Seq == Seq && block.BlockIndex == BlockIndex;

    /// <summary>Appends streamed text. A closed block ignores it.</summary>
    public void Append(string text)
    {
        if (!IsClosed)
        {
            TailText += text;
        }
    }

    /// <summary>Replaces the plain text with the parsed block. Returns false, and changes nothing, on a block already closed.</summary>
    public bool Close(TextBlock block)
    {
        if (IsClosed)
        {
            return false;
        }

        Block = block;
        return true;
    }
}

/// <summary>
/// The three dots under a reply's tail block while its text arrives (ThreadSingle, DQ-17): a row of their own after the
/// message's newest block, from its first block until the message closes. Kept out of the block rows so that a block
/// closing never changes its height, which would move the view and bring rows already measured back in (AC-24).
/// </summary>
public sealed partial class WritingRow(long seq) : TranscriptRow(seq)
{
    /// <summary>The space the block above leaves under its text; the dots are drawn <c>DotsTop</c> under that text.</summary>
    [ObservableProperty]
    public partial double GapAbove { get; set; }
}

/// <summary>An interrupted message (ThreadSingle, DQ-17): a 12px line under its last block, after a small square.</summary>
public sealed class InterruptedRow(long seq) : TranscriptRow(seq)
{
    public string Text { get; } = RunSentences.Interrupted;

    internal override bool HasText => true;

    internal override RowText TextAt(double width) => DividerTexts.Of(this);
}

/// <summary>
/// The line above a reply's first block (ThreadSingle, DQ-17): "Claude" in 12px secondary ink, then "· sonnet" in Geist
/// Mono 11. The first word is the adapter's (<see cref="ProviderWords.ModelFamily"/>), never written here.
/// </summary>
public sealed partial class ModelLineRow(long seq, string family, string model) : TranscriptRow(seq)
{
    /// <summary>Written again if the provider's words arrive after the row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Family { get; set; } = family;

    /// <summary>The model alias as drawn, after its separator: "· sonnet".</summary>
    public string Model { get; } = "· " + model;

    public string ModelAlias { get; } = model;

    public string AccessibleName => $"{Family}, {ModelAlias}";
}

/// <summary>
/// PLACEHOLDER (design question DQ-18): an error in a thread before the failed card exists. One row: the
/// cross mark, the sentence, and a button to Providers where that is the way out.
/// </summary>
public sealed partial class RunErrorRow(long seq, RunErrorKind kind, DateTimeOffset? retryAfter, string sentence, IRelayCommand? openProviders) : TranscriptRow(seq)
{
    public RunErrorKind Kind { get; } = kind;

    /// <summary>When a usage limit resets, as the engine sent it.</summary>
    public DateTimeOffset? RetryAfter { get; } = retryAfter;

    /// <summary>Written from the kind with the provider's names; written again if those names arrive later.</summary>
    [ObservableProperty]
    public partial string Sentence { get; set; } = sentence;

    public IRelayCommand? OpenProvidersCommand { get; } = openProviders;

    public bool OffersProviders => OpenProvidersCommand is not null;

    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => CardTexts.Of(this);
}
