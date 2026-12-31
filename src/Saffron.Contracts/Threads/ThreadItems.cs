using System.Globalization;
using Saffron.Contracts.Connections;

namespace Saffron.Contracts.Threads;

/// <summary>
/// What a row of a reply is (feature 0041). <see cref="ListItem"/> is an item's marker and its first paragraph; what else
/// is in the item follows as blocks of their own. An item that begins with another block (code, a quote, a list) is a
/// <see cref="ListItem"/> with no text and then that block.
/// </summary>
public enum TextBlockKind { Paragraph, Heading, ListItem, Code, Table, Rule }

/// <remarks><c>Quiet</c> is of words that Core put beside the reply's own: "Image:" before an image, and the address of a link that may not be opened (DQ-344, DQ-368). It says how they
/// are drawn and nothing else: an agent can write the same words itself, so nothing may take them for a proof.</remarks>
[Flags]
public enum SpanStyle { None = 0, Strong = 1, Emphasis = 2, Code = 4, Strikethrough = 8, Quiet = 16 }

/// <summary>What a block sits in.</summary>
public enum TextContainer { Quote, ListItem }

public enum ColumnAlignment { None, Left, Center, Right }

/// <summary>
/// A link that may be opened, and nothing else is one: Core has checked its address (feature 0041, AC-6). A link that may
/// not be opened has no <see cref="TextLink"/>; its text and its address are plain spans. The spans of one link share one instance.
/// </summary>
/// <param name="Address">The one canonical address, ASCII. This exact string is shown, copied and opened; it is never decoded.</param>
/// <param name="Host">The address's host as in <paramref name="Address"/>: ASCII, no port.</param>
/// <param name="ReadableHost">The host in its own script, when that differs from <paramref name="Host"/>.</param>
/// <param name="Title">The title the agent wrote with the link, as plain text with hidden characters replaced.</param>
public sealed record TextLink(string Address, string Host, string? ReadableHost = null, string? Title = null)
{
    /// <summary>The port, when it isn't the usual one for the address.</summary>
    public int? Port { get; init; }

    /// <summary>
    /// Where it leads, as every place says it: the host in ASCII, and the port when it isn't the usual one (feature 0047, G-S5). The tooltip, the dialog's line and
    /// what a screen reader hears all take it from here.
    /// </summary>
    public string Site => Port is { } port ? string.Create(CultureInfo.InvariantCulture, $"{Host}:{port}") : Host;

    /// <summary>False for <c>http</c>.</summary>
    public bool IsEncrypted { get; init; }

    /// <summary>It is on this computer or the local network, as far as the address itself says: nothing is looked up.</summary>
    public bool IsLocal { get; init; }

    /// <summary>
    /// The host the link's text names, when that isn't <see cref="Host"/> (AC-12): in ASCII, or as it stands in the text when it looks
    /// like an address and can't be read as one. Null when the text names no other.
    /// </summary>
    public string? OtherHost { get; init; }

    /// <summary>Its name alone, as for every record here that holds a reply's text: a log or an exception must never hold it.</summary>
    public override string ToString() => nameof(TextLink);
}

/// <param name="Link">The link the text is part of, or null.</param>
public sealed record TextSpan(string Text, SpanStyle Style = SpanStyle.None, TextLink? Link = null)
{
    public override string ToString() => nameof(TextSpan);
}

public sealed record TableCell(IReadOnlyList<TextSpan> Spans)
{
    public override string ToString() => nameof(TableCell);
}

/// <summary>A table: every row, and the header, has as many cells as there are columns.</summary>
public sealed record TextTable(IReadOnlyList<ColumnAlignment> Columns, IReadOnlyList<TableCell> Header, IReadOnlyList<IReadOnlyList<TableCell>> Rows);

/// <summary>
/// One row of a reply. The blocks of a message are a flat list; each says what it sits in (<see cref="Within"/>). Everything
/// here is ready to draw: hidden characters are replaced and no text has to be parsed.
/// </summary>
/// <param name="Spans">What is drawn. For a <see cref="TextBlockKind.Table"/> and a <see cref="TextBlockKind.Rule"/>, one span: its source, for a view that doesn't draw it.</param>
/// <param name="Level">Heading level 1 to 6; 0 for anything else.</param>
/// <param name="Marker">For a list item, what is drawn before it: a bullet or "3.". For code, the name of its language when that is all the opening fence says: nothing else a reply writes there is drawn as a label.</param>
/// <param name="IsClosed">
/// False only for the tail block of a streaming message, whose one span is the plain source text with its markers. A tail has
/// the kind it opened with and says nothing else; what it is comes with the closed block.
/// </param>
public sealed record TextBlock(TextBlockKind Kind, IReadOnlyList<TextSpan> Spans, int Level = 0, string? Marker = null, bool IsClosed = true)
{
    /// <summary>
    /// What the block sits in, outermost first, at most 8. A list item's own item is the last. It doesn't say whether two
    /// neighbours share one quote or one item: two quotes with only a blank line between them look the same as one, and are drawn joined.
    /// </summary>
    public IReadOnlyList<TextContainer> Within { get; init; } = [];

    /// <summary>For a task in a list, whether it is done; null for anything else.</summary>
    public bool? IsDone { get; init; }

    /// <summary>The cells, for a <see cref="TextBlockKind.Table"/> only.</summary>
    public TextTable? Table { get; init; }

    public int QuoteDepth => Within.Count(container => container == TextContainer.Quote);

    /// <summary>How many list items the block sits in. A list item counts its own: 1 at the outermost list.</summary>
    public int ListDepth => Within.Count(container => container == TextContainer.ListItem);

    public override string ToString() => nameof(TextBlock);
}

/// <summary>One thing the thread view draws. <paramref name="Seq"/> is the event sequence number it is keyed and ordered by.</summary>
public abstract record ThreadItem(long Seq);

/// <param name="Text">The message; for a Retry, the user's note alone, or empty when there was none (DQ-33).</param>
/// <param name="IsRetry">True for the message a Retry sent (feature 0002, section 5.3): drawn as a "Retried" divider, not a bubble.</param>
/// <param name="At">When a Retry was sent, for the divider's time (DQ-33). Null for a typed message.</param>
public sealed record UserMessageItem(long Seq, string Text, bool IsRetry = false, DateTimeOffset? At = null) : ThreadItem(Seq)
{
    /// <summary>
    /// The terminal lines sent with it, as chips (feature 0044, AC-16); an attachment's place here is its index in
    /// <see cref="IThreadService.ReadAttachmentAsync"/>. With any, <see cref="Text"/> may be empty for a typed message too.
    /// </summary>
    public IReadOnlyList<SentAttachment> Attachments { get; init; } = [];
}

/// <param name="Model">The model alias on the first message of a reply, for the line above it (DQ-17); null on the reply's later messages.</param>
public sealed record AgentMessageItem(long Seq, IReadOnlyList<TextBlock> Blocks, bool IsStreaming, bool WasInterrupted, string? Model = null) : ThreadItem(Seq);

/// <summary>How a returned field's value is drawn (feature 0008, section 6). Core decides it from the declared type.</summary>
/// <remarks>
/// Text: wrapped text. Value: a number or true/false. Status: a <c>one_of</c> value, as a status mark. Paths: Geist Mono,
/// one per line. List: one per line. Objects: one line per object, <c>field: value</c> joined by " · ".
/// </remarks>
public enum ReturnedValueKind { Text, Value, Status, Paths, List, Objects }

/// <summary>
/// What a <c>one_of</c> value means to Saffron, which decides its mark and colour (DQ-86): approved, done and passed are
/// Ok; changes_requested and failed are Danger; a value that asks for the user is NeedsYou; any other is Plain.
/// </summary>
public enum ReturnedMeaning { Plain, Ok, Danger, NeedsYou }

/// <summary>One <c>name: value</c> of an object's line. <paramref name="Literal"/>: a path, number or boolean, drawn in Geist Mono.</summary>
public sealed record ReturnedPair(string Name, string Value, bool Literal);

/// <param name="Name">The declared field's name, the user's own word.</param>
/// <param name="Lines">The value as lines to draw; one line for a single value, none for an empty list or a field not returned.</param>
/// <param name="Meaning">For a <see cref="ReturnedValueKind.Status"/> value: what Saffron knows it to mean.</param>
/// <param name="IsReturned">False for a declared field the reply left out: drawn "Not returned" (DQ-86).</param>
/// <param name="Objects">For <see cref="ReturnedValueKind.Objects"/>: each line's pairs, so names and literal values are drawn apart.</param>
/// <param name="PathLines">
/// How many of <paramref name="Lines"/>, from the first, are paths a step returned, which the file view may open (feature
/// 0018, AC-7); a count line after them ("And 10 more.") is not one. Zero for any field that is not a path or paths.
/// </param>
/// <param name="Note">
/// Drawn before <paramref name="Lines"/> in the note style, never as a value: "And 5 earlier lines." over a run step's
/// output kept to its last lines (review of c90393f, M2).
/// </param>
public sealed record ReturnedField(
    string Name, ReturnedValueKind Kind, IReadOnlyList<string> Lines, ReturnedMeaning Meaning = ReturnedMeaning.Plain, bool IsReturned = true,
    IReadOnlyList<IReadOnlyList<ReturnedPair>>? Objects = null, int PathLines = 0, string? Note = null)
{
    /// <summary>
    /// A <c>\u{...}</c> in <see cref="Lines"/> may be Saffron's, for a character nobody sees: a command's line, its output. False where one can only be the value's own text.
    /// </summary>
    public bool MayHoldCodes { get; init; } = true;
}

/// <summary>What an agent's step returned (feature 0008, AC-2): each declared field in declaration order, under its message. Keyed by the <c>step_finished</c>'s seq.</summary>
/// <param name="Json">The reply as indented JSON, for the block's { } JSON view (DQ-86); cut at a number of lines.</param>
/// <param name="JsonLines">
/// The reply laid out as <paramref name="Json"/> is, but with a string that has line ends drawn as its lines under its name
/// (feature 0022, AC-8): for the JSON shown beside the fields where there is no toggle back to them (an opened Stages row).
/// </param>
public sealed record ReturnedItem(long Seq, IReadOnlyList<ReturnedField> Fields, string Json = "", string JsonLines = "") : ThreadItem(Seq)
{
    /// <summary>As <see cref="ReturnedField.MayHoldCodes"/>, of <see cref="Json"/> and <see cref="JsonLines"/>.</summary>
    public bool MayHoldCodes { get; init; } = true;
}

/// <summary>
/// Saffron asked the agent again because its reply did not match the declared fields (feature 0008, section 6). Keyed by
/// the seq of the message it sent, which is not drawn as the user's.
/// </summary>
/// <param name="At">When it was asked, for the divider's time (DQ-86).</param>
public sealed record AskedAgainItem(long Seq, DateTimeOffset? At = null) : ThreadItem(Seq);

/// <summary>
/// The end of a turn whose changes could not be recorded (DQ-75): a divider in the transcript. Keyed by the seq of the
/// failed <c>snapshot</c> event.
/// </summary>
public sealed record ChangesNotRecordedItem(long Seq, DateTimeOffset At) : ThreadItem(Seq);

/// <summary>
/// A connection, or some of its tools, a turn went without (feature 0039, AC-6): a divider in the transcript, before what the agent says.
/// Keyed by the seq of its <c>connection_left_out</c> event.
/// </summary>
/// <param name="Text">The whole sentence, Saffron's own but for the connection's name and its project's, cut; nothing a server wrote.</param>
public sealed record ConnectionLeftOutItem(long Seq, string Text, DateTimeOffset At) : ThreadItem(Seq)
{
    /// <summary>Which connection, by what is stored and never by the text; null when it is a whole file.</summary>
    public ConnectionRef? Connection { get; init; }

    /// <summary>For a whole file, the project whose it is, by its stored id; null for the user's own.</summary>
    public string? FileOf { get; init; }

    /// <summary>The connection is used, without some of its tools.</summary>
    public bool IsSomeTools { get; init; }
}

/// <summary>
/// A commit Saffron made in the thread (feature 0020, AC-7): the commit row in the transcript. The message's first line is the
/// user's own text, shown as it is; nothing else of the message is.
/// </summary>
/// <param name="ShortCommit">The commit's first 7 characters, as git shows it.</param>
/// <param name="WithoutReview">The user chose "Commit without review".</param>
/// <param name="ChangedByHooks">A hook changed what was committed (risk R-073).</param>
public sealed record CommitItem(long Seq, string ShortCommit, string FirstLine, string Branch, bool WithoutReview, bool ChangedByHooks, DateTimeOffset At) : ThreadItem(Seq)
{
    /// <summary>Which steps ran on what was committed (AC-7; proposal 0003, C); empty for a commit recorded before it was kept.</summary>
    public IReadOnlyList<Commits.StepRan> Steps { get; init; } = [];

    /// <summary>The user pressed "Commit without hooks" (ADR 0075, amendment 8).</summary>
    public bool WithoutHooks { get; init; }
}

/// <summary>
/// A push Saffron made from the panel (feature 0035, AC-11): the data of the row "Pushed to origin as saffron/…", whose sentence the
/// UI writes (provisional, DQ-245). The remote is named, never its URL. Names are drawn with each hidden character as U+FFFD.
/// </summary>
/// <param name="Remote">The remote's name, such as <c>origin</c>.</param>
/// <param name="Branch">The local branch pushed.</param>
/// <param name="Destination">The branch it went to on the remote.</param>
/// <param name="ShortCommit">The commit's first 7 characters.</param>
/// <param name="HooksRan">The user's <c>pre-push</c> hooks were allowed to run.</param>
/// <param name="SetUpstream">The push set the branch's upstream (its first push).</param>
public sealed record PushItem(long Seq, string Remote, string Branch, string Destination, string ShortCommit, bool HooksRan, bool SetUpstream, DateTimeOffset At) : ThreadItem(Seq)
{
    /// <summary>The user pressed "Push without hooks" (ADR 0075, amendment 8).</summary>
    public bool WithoutHooks { get; init; }
}

/// <summary>
/// A pull request the thread opened, or took as its own because it was already open (feature 0036, AC-8; DQ-255: "Opened pull request
/// #12"). Never its title, body, repository or address: the link is the engine's to open (<see cref="Commits.IPullRequestService.OpenLinkAsync"/>).
/// </summary>
/// <param name="Host">The host's name, such as <c>github.com</c>.</param>
/// <param name="AlreadyOpen">It was open before Saffron asked: Saffron opened nothing.</param>
public sealed record PullRequestItem(long Seq, int Number, string Host, bool Draft, bool AlreadyOpen, DateTimeOffset At) : ThreadItem(Seq);

/// <summary>
/// What the merge watch did once it ended (feature 0036, AC-12; DQ-257): the worktree removed after the merge
/// (<see cref="Commits.MergeWatchStatus.Removed"/>), or kept with its reason.
/// </summary>
/// <param name="BranchDeleted">With <see cref="Commits.MergeWatchStatus.Removed"/>: the local branch went too. Never the remote's.</param>
public sealed record MergeOutcomeItem(long Seq, Commits.MergeWatchStatus Outcome, bool BranchDeleted, DateTimeOffset At) : ThreadItem(Seq);

/// <summary>
/// How a workflow step ended, for its header row (feature 0013, section 6). <see cref="None"/> while it has not ended: the
/// row then shows "Working" if it is the thread's running step (<c>StepHeaderRow.ShowsWorking</c>), and nothing otherwise.
/// </summary>
public enum StepOutcome
{
    None,

    /// <summary>The step finished and the next one began ("Handed off").</summary>
    HandedOff,

    /// <summary>The workflow's last step finished ("Done").</summary>
    Done,

    Failed,
}

/// <summary>
/// The header row drawn before a workflow step's first message (feature 0013, section 6, AC-8), keyed by the seq of the
/// step's first <c>step_started</c>. A retry or a resume of the step draws no second header; its outcome changes in place
/// (<c>ItemReplaced</c>).
/// </summary>
/// <param name="Number">The step's 1-based position: "Step N".</param>
/// <param name="Step">The step's id in the workflow file.</param>
/// <param name="Agent">The step's agent's name.</param>
/// <param name="Model">The model alias the step runs with (Geist Mono).</param>
/// <param name="Round">Feature 0016, section 4: the round of the innermost loop the step runs in (1-based); null outside a loop.</param>
/// <param name="Loop">
/// Which run of the innermost loop the step runs in, the same for each of its rounds and different for any other loop, or
/// for the same loop in another round of a loop around it; null outside a loop. Only compared, never shown: the thread
/// folds a loop's earlier rounds by it (third review of stream B, item 3).
/// </param>
public sealed record StepHeaderItem(
    long Seq, int Number, string Step, string Agent, string Model, StepOutcome Outcome = StepOutcome.None, int? Round = null, string? Loop = null) : ThreadItem(Seq)
{
    /// <summary>
    /// Feature 0028, AC-6: why the loop this step ran in ended after it without its condition met (its rounds were used, a round
    /// changed nothing, or an agent is blocked); null when it did not.
    /// </summary>
    public LoopEndReason? LoopEnd { get; init; }

    /// <summary>Feature 0047, DQ-484: the word the step's agent ended it with, drawn in place of "Handed off" and "Done"; null when it gave none that the workflow reads.</summary>
    public StepWord? Word { get; init; }

    /// <summary>Feature 0047, DQ-239: for Saffron's own first step that looks for the project's commands; null for any other.</summary>
    public CommandSearch? Search { get; init; }
}

/// <summary>What an agent's own word on its step's header means to Saffron, which is its colour (feature 0047, DQ-484).</summary>
public enum StepWordMeaning
{
    /// <summary>Nothing that Saffron knows, or nothing yet: never drawn as an approval.</summary>
    Plain,

    /// <summary>What the step returned met the condition of its loop.</summary>
    Met,

    /// <summary>It is against the change, or doesn't meet the condition of its loop (feature 0050, AC-7).</summary>
    Danger,

    /// <summary>The agent said that it is blocked.</summary>
    Blocked,

    /// <summary>The agent said that it failed, in a value that the workflow reads (DQ-537). Whether a step failed is Saffron's to say, so it is a warning.</summary>
    SaysFailed,
}

/// <param name="Text">
/// The agent's own value, in words: no hidden character, no underscore, a capital first; "Says it failed" for one that says so. Empty when what the step returned goes against its
/// loop and is no word, such as a count: "Handed off" and "Done" stay, in the colour of <paramref name="Meaning"/>.
/// </param>
public sealed record StepWord(string Text, StepWordMeaning Meaning)
{
    /// <summary>Never the word: it is the agent's.</summary>
    public override string ToString() => nameof(StepWord);
}

/// <summary>Saffron's own step "Find this project's commands", which has no number and no agent of the user's.</summary>
/// <param name="Found">How many commands it found, once it ended with an answer; null before, and when it gave none.</param>
public sealed record CommandSearch(int? Found);

public sealed record RunErrorItem(long Seq, RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter) : ThreadItem(Seq);

/// <summary>
/// Where a tool call has got to (feature 0002, section 6.1). WaitingForYou: the call asks the user first (feature 0003,
/// section 6.2). Refused: a fixed rule said no, such as the git guard or a path outside the folder (delta 2026-12-01, DQ-58).
/// </summary>
public enum ToolCallStatus { Running, Succeeded, Failed, Denied, Interrupted, WaitingForYou, Refused }

/// <summary>Who decided a call that was asked about, for the row's status word (delta 2026-12-01, DQ-41). None: no one was asked, or it is not known.</summary>
/// <remarks><see cref="AllowedForThread"/>: a project's named command the user allowed for the thread (feature 0023, AC-11).</remarks>
/// <remarks><see cref="AllowedByThreadAllowance"/>: a command a thread allowance covered, or the user gave one for (feature 0031, AC-4).</remarks>
/// <remarks><see cref="RanUnasked"/>: nobody looked at it, as the approving agent was on and it is one of those that run without asking (feature 0056, AC-11).</remarks>
public enum ToolCallDecision { None, AllowedOnce, AlwaysAllowed, DeniedByYou, AllowedForThread, AllowedByThreadAllowance, RanUnasked }

/// <summary>Decides the name's colour: the frames draw reads and writes in ok, commands in warn. The UI never matches a tool name (D-15).</summary>
/// <remarks><see cref="Connection"/>: a tool of one of the user's connections (feature 0039).</remarks>
public enum ToolKind { File, Command, Other, Connection }

/// <summary>One tool call, keyed by the seq of its <c>tool_call</c> event. Its result is not an item: it sets <paramref name="Status"/>.</summary>
/// <param name="Tool">The tool's name as the runtime gives it, to be shown and never decided by: on one line as <paramref name="Target"/> is, at most 64 characters; drawn in Geist Mono.</param>
/// <param name="Target">
/// A relative path, a pattern or a command, at most its first 200 characters; drawn in Geist Mono. On one line, each hidden character, line end and tab as a code
/// (<c>\u{202E}</c>), which makes it longer.
/// </param>
/// <param name="Tail">Only for Failed and Denied: up to two lines that say why.</param>
/// <param name="Decision">Who decided the call, when the user was asked or a thread rule the user made allowed it (DQ-41).</param>
/// <param name="Network">Feature 0024, AC-6: the run had the network, which the user allowed for it.</param>
/// <param name="Registries">Feature 0025, AC-10: the package registries the run's proxy reached and refused; null when it had none.</param>
public sealed record ToolCallItem(
    long Seq, string Tool, ToolKind Kind, string Target, ToolCallStatus Status, string? Tail, ToolCallDecision Decision = ToolCallDecision.None, bool Network = false,
    RegistryUse? Registries = null) : ThreadItem(Seq)
{
    /// <summary>Feature 0034, AC-9: for a workflow's run of a project command, where its line came from; null for any other call.</summary>
    public ProjectCommandOrigin? CommandOrigin { get; init; }

    /// <summary>With <see cref="CommandOrigin"/>, the name the project has the command under, hidden characters as codes; null in a log written before feature 0047's round D.</summary>
    public string? CommandName { get; init; }

    /// <summary>Feature 0038, AC-10: for a check of one of Saffron's own files that ended with an answer, which; else none.</summary>
    public FileCheckResult FileCheck { get; init; }

    /// <summary>For a <see cref="ToolKind.Connection"/> call that was sent and then broken off, where; none for any other.</summary>
    public ConnectionCallEnd CallEnd { get; init; }

    /// <summary>
    /// Feature 0045, AC-15a: a command that ran and has ended, so "Run again in my shell" is offered on it. Never for one that was denied, or that the git guard, the folder check
    /// or the sandbox refused. The engine holds it again (<see cref="Shells.IUserShells.RunAgainAsync"/>).
    /// </summary>
    public bool CanRunAgain { get; init; }

    /// <summary>
    /// Feature 0044: for a <see cref="ToolKind.Command"/> call, an agent's or a workflow's <c>run</c> step's, what its tab needs; null for any
    /// other. Its changes arrive as the row's do, with <see cref="ItemReplaced"/>.
    /// </summary>
    public CommandRun? Run { get; init; }

    /// <summary>Feature 0046, AC-13 and AC-17: for a command, what the checker is doing or did with it; null when it wasn't asked or left it to the user.</summary>
    public CheckerNote? Checker { get; init; }

    /// <summary>
    /// Feature 0047, round D: what Saffron itself says under the row, in place of <see cref="Tail"/>: why it didn't run the call, or that it couldn't read how a command
    /// ended (<see cref="CommandState.Unknown"/>). Null for any other row: words from a command's output are never here (D-S23).
    /// </summary>
    public WhyLines? Why { get; init; }

    /// <summary>
    /// Feature 0051, AC-26: what Saffron adds under a command's own <see cref="Tail"/> when it seems not to have started for want of a tool's version. Saffron's words, with
    /// a program's name from the command, plain versions and plain file names in them. Null for any other call.
    /// </summary>
    public string? Note { get; init; }

    /// <summary>With <see cref="Why"/>, what the opened row says; null for a row from before it was kept, whose <see cref="Tail"/> has it.</summary>
    public WhyOpened? Opened { get; init; }

    /// <summary>Feature 0047, DQ-276: for a search with a filter, its two parts as they are drawn; null for any other call.</summary>
    public SearchShown? Search { get; init; }

    /// <summary>Feature 0051, AC-20: for a check of a repository with more than one project, what it covered and what it didn't; null for any other call, and while it runs.</summary>
    public CheckCovered? Covered { get; init; }
}

/// <summary>What a check covered and what it didn't (feature 0051, AC-20): Saffron's sentences, with the names of the project's folders in them.</summary>
public sealed record CheckCovered(IReadOnlyList<string> Lines, IReadOnlyList<string> NotLines)
{
    /// <summary>Its counts alone: a log must never hold a folder's name.</summary>
    public override string ToString() => $"{nameof(CheckCovered)} {Lines.Count}, {NotLines.Count}";
}

/// <summary>What the model that answers approvals for the user did with a command (feature 0046; ADR 0086).</summary>
/// <param name="Reason">Its words, not Saffron's: one line of plain text, hidden characters as codes. Null while it decides.</param>
/// <param name="Hosts">For an allowed command that asked for the network, the only hosts it could reach beside the user's registries, on one line; null for any other.</param>
public sealed record CheckerNote(CheckerDecision Decision, string? Reason = null, string? Hosts = null)
{
    /// <summary>With <see cref="Hosts"/>: the command had the user's package registries too.</summary>
    public bool Registries { get; init; }

    /// <summary>Its decision alone: a log must never hold the reason.</summary>
    public override string ToString() => $"{nameof(CheckerNote)} {Decision}";
}

public enum CheckerDecision { Deciding, Allowed, Refused }

/// <summary>Why a card came to the user in a thread where the checker answers (feature 0046, AC-10 and AC-14 to AC-16).</summary>
public enum CheckerCardReason
{
    /// <summary>No answer in time, one Saffron couldn't read, or a provider that failed or can't be used.</summary>
    CouldNotAnswer,

    /// <summary>The provider wouldn't judge the command.</summary>
    Declined,

    /// <summary>It said that the user should decide.</summary>
    LeftToYou,

    /// <summary>It refused a workflow's own step, which has no agent to tell.</summary>
    RefusedStep,

    /// <summary>It refused so much since the user last answered that the next request is theirs.</summary>
    RefusedOften,

    /// <summary>It refused this command, or another one for the network, since the user last answered.</summary>
    RefusedBefore,

    /// <summary>It answered so many since the user last did that they are asked for one.</summary>
    AnsweredMany,

    /// <summary>The model isn't the one the user said yes to: <see cref="CheckerCardNote.Model"/> names it.</summary>
    ConfirmModel,

    /// <summary>None is set, or the one that was isn't listed any more.</summary>
    NoModel,

    /// <summary>It failed Saffron's test, so its answer doesn't count.</summary>
    ModelFailed,

    /// <summary>Its answer didn't say which one model gave it, or not one that counts as tested.</summary>
    ModelNotKnown,

    /// <summary>A run can't be held to the sites its command names on this computer now.</summary>
    NoProxy,

    /// <summary>The user said no to this very command.</summary>
    YouRefused,

    /// <summary>The user said no to a command that asked for the network.</summary>
    YouRefusedNetwork,
}

/// <summary>What a card says of the checker (feature 0046).</summary>
/// <param name="Reason">Its words, as <see cref="CheckerNote.Reason"/>; null when it gave none.</param>
/// <param name="Refused">The newest of what it refused since the user last let a command through or sent a message, oldest first.</param>
public sealed record CheckerCardNote(CheckerCardReason Why, string? Reason, IReadOnlyList<CheckerRefusal> Refused)
{
    /// <summary>The model's name, where the reason is about one; null when it isn't, or the name isn't known.</summary>
    public string? Model { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold the words.</summary>
    public override string ToString() => nameof(CheckerCardNote);
}

/// <param name="Command">As a card draws one.</param>
public sealed record CheckerRefusal(string Command, string Reason)
{
    public override string ToString() => nameof(CheckerRefusal);
}

/// <summary>A search's target as its row draws it; <see cref="ToolCallItem.Target"/> has the filter as it was sent. On one line, cleaned, as that is.</summary>
/// <param name="Pattern">What was searched for.</param>
/// <param name="Filter">" in " and the filter the agent gave.</param>
/// <param name="LeavesGitOut">
/// Saffron had the search leave git folders out, by the adapter's own record that it changed the filter. Never because the agent's own filter reads so (infosec, round D).
/// </param>
public sealed record SearchShown(string Pattern, string Filter, bool LeavesGitOut);

/// <summary>
/// The lines under a row, in Saffron's words, chosen from a reason's code (feature 0047; delta 2026-12-27, commands, item 1): what is in the way, then what to do. The user's
/// only: the second can hold a path or a process, so nothing that is sent to a provider may read them (D-S24).
/// </summary>
/// <param name="Second">Null when there is nothing to do about it, or nothing has been written for the reason.</param>
public sealed record WhyLines(string First, string? Second = null)
{
    /// <summary>Its name alone: a log or an exception must never hold a path.</summary>
    public override string ToString() => nameof(WhyLines);
}

/// <summary>
/// What the opened row of a command Saffron didn't run says (DQ-534): the text the agent was told, whole, and apart from it what of <see cref="WhyLines"/> and of the
/// refusal isn't in that text. The second is the user's only, as <see cref="WhyLines"/> are, and is never said to have been read by the agent.
/// </summary>
/// <param name="Apart">Null when the agent's text has every fact.</param>
public sealed record WhyOpened(string Told, string? Apart = null)
{
    /// <summary>Its name alone: a log or an exception must never hold a path.</summary>
    public override string ToString() => nameof(WhyOpened);
}

/// <summary>What Saffron puts before a server's own words in a call's tail; Saffron's own words are without it (features 0039 and 0047, DQ-297 to DQ-302).</summary>
public static class ConnectionTails
{
    public const string ServerSays = "The server says: ";
}

/// <summary>Where a call of a connection's tool was broken off (feature 0039, AC-18; feature 0047, item 7).</summary>
public enum ConnectionCallEnd
{
    None,

    /// <summary>Sent, and never answered: it may have taken effect.</summary>
    CutOff,

    /// <summary>Answered, but the agent's turn was over.</summary>
    NotDelivered,
}

/// <summary>What Saffron answered about one of its own files (feature 0038, AC-10): the row says it in place of "done".</summary>
public enum FileCheckResult { None, Loads, DoesNotLoad }

/// <summary>
/// Feature 0025, AC-10: the hosts a command's registry proxy reached and refused, for its row: each distinct, cleaned of hidden
/// characters, its first names and a count of the rest.
/// </summary>
public sealed record RegistryUse(IReadOnlyList<string> Reached, int ReachedMore, IReadOnlyList<string> Refused, int RefusedMore);

/// <summary>A finished command's kept output, as its opened row draws it (feature 0022, AC-3): cleaned, one string per line.</summary>
/// <param name="Truncated">More was written than the record keeps (4 MiB), or than is opened (100,000 lines): the opened output says it was cut.</param>
public sealed record ToolOutput(IReadOnlyList<string> Lines, bool Truncated)
{
    /// <summary>Feature 0039, AC-19: for a call of a connection's tool, what the agent gave it, as <see cref="Lines"/> are; null for a command.</summary>
    public IReadOnlyList<string>? Input { get; init; }

    /// <summary>
    /// Feature 0044: for a command, the same lines as <see cref="Lines"/> with their colours; null for any other call. The first is line 0 of the
    /// output, so a line has the number it had live (<see cref="ToolOutputChanged.FirstLine"/>). When <see cref="Truncated"/>, the end is what is missing.
    /// </summary>
    public IReadOnlyList<StyledLine>? Styled { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(ToolOutput);
}

/// <summary>What the WsFailed card shows while a thread is Failed. A projection of the last error, not an item (D-11).</summary>
/// <param name="CanRetry">False for a kind that cannot be retried; the card then offers Open Providers instead.</param>
/// <param name="RetryAfter">For a usage limit: Retry stays disabled until then.</param>
/// <param name="ToolCallsFinished">Calls that finished in the step that broke; the card's sentence counts them.</param>
/// <param name="Agent">For <see cref="RunErrorKind.OutputInvalid"/>: the thread's agent, which the card's Open the agent opens (DQ-86).</param>
/// <param name="AskedAgain">
/// For <see cref="RunErrorKind.OutputInvalid"/>: the reply was asked for a second time before the turn failed. False when
/// there was no session to ask again in (review 0001, 3b n6).
/// </param>
public sealed record FailureCard(RunErrorKind Kind, bool CanRetry, DateTimeOffset? RetryAfter, int ToolCallsFinished, DefinitionRef? Agent = null, bool AskedAgain = true);

/// <summary>What Always allow would store for the waiting call (feature 0003, section 4.3); None: the button is not drawn.</summary>
/// <remarks>
/// <see cref="ForThread"/> (feature 0023, AC-11): a workflow's run of the project's named command, which "Allow for this
/// thread" allows again in this thread while its text is the same.
/// </remarks>
/// <remarks><see cref="Network"/> (feature 0024, AC-3): a command that asks for the network: Allow with network, Run without network, Deny; nothing is kept.</remarks>
public enum ApprovalOfferKind { None, Prefix, Exact, ForThread, Network }

/// <summary>
/// What a thread can allow for the rest of the thread from a command's card (feature 0031; ADR 0072, point 1): commands that
/// only read, and builds and tests of a known toolchain, which include reading. Given only by the user's answer on a card.
/// </summary>
public enum ThreadAllowance { Reading, BuildsAndTests }

/// <summary>A connection's tool the user allowed in a thread (feature 0039, AC-8): that tool of that connection, as it was described then, and nothing else.</summary>
/// <param name="Tool">The server's own name for the tool: text from outside, to be drawn from <see cref="Shown"/> only.</param>
/// <param name="Shown">Both names, hidden characters drawn as codes.</param>
public sealed record ConnectionAllowance(string Connection, string Tool, string Shown)
{
    /// <summary>The project whose connection it is, by its stored id; null for the user's own. Part of which connection it is (feature 0040, AC-22).</summary>
    public string? ProjectId { get; init; }
}

/// <summary>What the approval card shows while a call waits for the user (feature 0003, section 6.2). A projection, not an item (D-18).</summary>
/// <param name="RequestSeq">The request event's seq; passed back with the answer.</param>
/// <param name="CallSeq">The tool_call's seq: the row that shows "waiting for you".</param>
/// <param name="Input">The command exactly as it will run, with control and bidirectional characters escaped.</param>
/// <param name="Reason">The agent's own words, or null.</param>
/// <param name="RuleSentence">Which rule caught it, as a sentence (Core writes it).</param>
/// <param name="OfferLabel">For Prefix: the words, drawn in Geist Mono. Null otherwise.</param>
/// <param name="MoreWaiting">Requests queued behind this one.</param>
/// <param name="Workflow">
/// For a workflow's <c>run</c> step (feature 0016, section 6): the workflow's name, cleaned of hidden characters, which the
/// title names; null for an agent's call.
/// </param>
/// <param name="Source">For a workflow's <c>run</c> step: where its command came from (infosec L-1, DQ-187); null for an agent's call.</param>
/// <param name="Allowance">
/// Feature 0031, AC-3: the thread allowance "Allow for this thread" gives (<see cref="ApprovalAnswer.AllowForThread"/>);
/// null when the card offers none.
/// </param>
/// <param name="StartFolder">
/// Feature 0031, round 2 (infosec L-4): the folder the command starts in, relative to the working folder and drawn safe,
/// when an earlier <c>cd</c> left it somewhere else; null when it starts in the working folder.
/// </param>
public sealed record ApprovalCard(
    long RequestSeq, long CallSeq, string Tool, ToolKind Kind, string Input, string? Reason,
    string RuleSentence, ApprovalOfferKind Offer, string? OfferLabel, int MoreWaiting, string? Workflow = null, RunCommandSource? Source = null,
    ThreadAllowance? Allowance = null, string? StartFolder = null)
{
    /// <summary>Feature 0039, AC-7: the call is one of a connection's tool, and <see cref="Input"/> exactly what would be sent; null for any other.</summary>
    public ConnectionAsk? Connection { get; init; }

    /// <summary>Feature 0046: why the checker didn't decide this; null where it isn't asked, and for what is never its to answer.</summary>
    public CheckerCardNote? Checker { get; init; }

    /// <summary>Feature 0056, AC-3: for a command that asks for the network, the sites it asks for, as they are stored; empty when it names none that Saffron can read. Null for any other.</summary>
    public IReadOnlyList<string>? Sites { get; init; }

    /// <summary>What looks like a code in <see cref="Input"/> may be Saffron's, for a hidden character; false when it is the call's text letter for letter (feature 0048, AC-14).</summary>
    public bool InputMayHoldCodes { get; init; } = true;

    /// <summary>
    /// On a network card (<see cref="ApprovalOfferKind.Network"/>): this computer can't keep the run from abstract sockets, such as the display's (ADR 0068, point 10). A fact
    /// of its own, so that nothing is read out of a sentence (feature 0047, D-S22).
    /// </summary>
    public bool ReachesAbstractSockets { get; init; }

    /// <summary>
    /// Feature 0051, AC-13: for a check of several projects, each folder and the line that runs in it, those the user is asked about; <see cref="Input"/> then only says what they are.
    /// Empty for any other card.
    /// </summary>
    public IReadOnlyList<CheckLine> Lines { get; init; } = [];

    /// <summary>With <see cref="Lines"/>: what runs with them because the user allowed it for this thread before.</summary>
    public IReadOnlyList<CheckLine> LinesAllowedBefore { get; init; } = [];
}

/// <summary>One project's check on a card (feature 0051, AC-13).</summary>
/// <param name="Folder">The folder it starts in, whole and on one line, each hidden character, line end and tab as a code; empty for the project's own folder.</param>
/// <param name="Kind">The project's kind as it is shown: ".NET", "Node".</param>
/// <param name="Line">What runs there, drawn as <see cref="ApprovalCard.Input"/> is.</param>
public sealed record CheckLine(string Folder, string Kind, string Line, ProjectCommandOrigin Origin)
{
    /// <summary>What looks like a code in <see cref="Folder"/> or <see cref="Line"/> may be Saffron's, for a character nobody sees.</summary>
    public bool MayHoldCodes { get; init; }

    /// <summary>Its kind alone: a log must never hold a folder's name or a line.</summary>
    public override string ToString() => $"{nameof(CheckLine)} {Kind}";
}

/// <summary>
/// The connection's tool a card asks about (feature 0039, AC-7). The names are the user's and the server's own, hidden characters drawn as
/// codes: text from outside, never a sentence of Saffron's.
/// </summary>
/// <param name="Connection">Its id; for a project's <see cref="Project"/> says whose it is.</param>
/// <param name="OffersThread">
/// "Allow this tool in this thread" is offered (<see cref="ApprovalAnswer.AllowForThread"/>): never in a project's workflow nor to a project's
/// agent, where every call asks.
/// </param>
/// <param name="OffersAccept">
/// The tool is on Allow but is described in another way than when it was first used so: <see cref="ApprovalAnswer.AlwaysAllow"/> accepts it as
/// it is now (AC-10).
/// </param>
public sealed record ConnectionAsk(string Connection, string Tool, bool OffersThread, bool OffersAccept)
{
    /// <summary>
    /// Who asks: the name of the agent whose turn it is, as drawn; one from a project can be called as one of the user's. Null for Saffron's own assistant, when none was
    /// chosen: an agent's file can be named assistant too.
    /// </summary>
    public string? Agent { get; init; }

    /// <summary>The name of the project the connection is from, whole and as drawn; null for the user's own.</summary>
    public string? Project { get; init; }

    /// <summary>An earlier call of the tool was cut off, and may have taken effect (AC-18).</summary>
    public bool AfterCutOff { get; init; }

    /// <summary>How the tool differs from when the user last saw it (AC-10).</summary>
    public ConnectionAskChange Change { get; init; }

    /// <summary>Whether something of the project's asks, whose calls all ask (feature 0040, AC-25).</summary>
    public ConnectionAskOrigin Origin { get; init; }

    /// <summary>Where in <see cref="ApprovalCard.Input"/> what is there is Saffron's word for a gap, not the agent's text.</summary>
    public IReadOnlyList<TextMark> InputMarks { get; init; } = [];

    /// <summary>The same in <see cref="Description"/>.</summary>
    public IReadOnlyList<TextMark> DescriptionMarks { get; init; } = [];

    /// <summary>The same in <see cref="Takes"/>.</summary>
    public IReadOnlyList<TextMark> TakesMarks { get; init; } = [];

    /// <summary>
    /// With <see cref="OffersAccept"/>, how the server describes the tool now, which is what is accepted: the server's words, hidden characters
    /// drawn as codes; empty when it gives none. Null when nothing is accepted. Never stored: a card does not outlive Saffron.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// With <see cref="OffersAccept"/>, what the tool takes now (its schema), as the server gives it; the model reads the texts in it. Null when
    /// nothing is accepted, and when it is known not to have changed.
    /// </summary>
    public string? Takes { get; init; }

    /// <summary>The server's description was longer than Saffron keeps, for the agent too.</summary>
    public bool DescriptionIsCut { get; init; }
}

/// <summary>How a tool on Allow differs from when it was first used so.</summary>
public enum ConnectionAskChange
{
    None,

    /// <summary>Its description.</summary>
    Description,

    /// <summary>What it takes.</summary>
    Takes,

    /// <summary>Both.</summary>
    Both,

    /// <summary>The user has not seen it as it is described now.</summary>
    NotSeen,

    /// <summary>In another way.</summary>
    Other,
}

/// <summary>What of a project's asks to use a connection's tool.</summary>
public enum ConnectionAskOrigin
{
    None,
    ProjectAgent,
    ProjectWorkflow,
}

/// <summary>
/// A stretch of an outside text as it is drawn that Saffron put there: "[3 blank lines]". Known by its place alone, which Core gives: a server can write the same words.
/// </summary>
/// <param name="Start">The first character of it, in the text as drawn.</param>
/// <param name="Length">How many characters.</param>
public readonly record struct TextMark(int Start, int Length);

/// <summary>An outside text as it is drawn, with the places of Saffron's own marks in it.</summary>
/// <param name="Text">What is drawn, and what is copied.</param>
/// <param name="Marks">In order, none over another.</param>
public sealed record MarkedText(string Text, IReadOnlyList<TextMark> Marks)
{
    public static MarkedText Empty { get; } = new(string.Empty, []);
}

/// <summary>
/// Where a workflow's <c>run</c> step's command came from (feature 0016, section 6; infosec L-1, final review): the project's
/// commands file, or the workflow file itself, and whose that file is.
/// </summary>
/// <param name="ProjectCommand">
/// The command's name in the project's <c>.saffron/commands.yml</c>, for a step that runs <c>project.commands.&lt;name&gt;</c>;
/// null for a command written in the workflow file.
/// </param>
/// <param name="WorkflowFrom">Whose workflow file the step is in: the project's, the home folder's or Saffron's own.</param>
public sealed record RunCommandSource(string? ProjectCommand, AgentOrigin WorkflowFrom)
{
    /// <summary>
    /// Feature 0034, AC-9: where a project command's line came from; <see cref="ProjectCommandOrigin.Repository"/> when none
    /// was said (what every project command was before feature 0034). Read only with <see cref="ProjectCommand"/>.
    /// </summary>
    public ProjectCommandOrigin Origin { get; init; }
}

/// <summary>
/// Where a project command came from (feature 0034, ADR 0074 points 5 and 9). <see cref="Repository"/> is the default, so a
/// project command recorded before feature 0034, which could only come from the project's file, reads as that.
/// </summary>
public enum ProjectCommandOrigin
{
    /// <summary>The project's own <c>.saffron/commands.yml</c>.</summary>
    Repository,

    /// <summary>Saffron found it from the project's marker files.</summary>
    Detected,

    /// <summary>An agent named it.</summary>
    Agent,

    /// <summary>The user's own.</summary>
    User,
}

/// <summary>Feature 0034, AC-7: one command the acceptance card lists: its name and its one line, drawn as data, and where it came from.</summary>
public sealed record CommandToAccept(string Name, string Line, ProjectCommandOrigin Origin)
{
    /// <summary>The source whose command of this name the thread uses instead (review round 2, Major 1); null when this one is used.</summary>
    public ProjectCommandOrigin? ShadowedBy { get; init; }

    /// <summary>A <c>\u{...}</c> in <see cref="Line"/> may be Saffron's, for a character nobody sees; false when the line is exactly what runs.</summary>
    public bool MayHoldCodes { get; init; } = true;
}

/// <summary>The user's answer to the approval card.</summary>
/// <remarks>
/// <see cref="AllowWithNetwork"/> (feature 0024, AC-3): that one run has the network, on a card that offers it; on any other card
/// it is <see cref="AllowOnce"/>. On a network card, <see cref="AllowOnce"/> is "Run without network".
/// <see cref="AllowForThread"/> (feature 0031, AC-4): runs it and gives the thread the card's allowance; on a card that offers
/// none it is <see cref="AllowOnce"/>.
/// On a connection's card (feature 0039) <see cref="AllowForThread"/> and <see cref="AlwaysAllow"/> are what <see cref="ConnectionAsk"/>
/// offers, and <see cref="AllowOnce"/> when it doesn't.
/// </remarks>
public enum ApprovalAnswer { AllowOnce, AlwaysAllow, Deny, AllowWithNetwork, AllowForThread }

/// <summary>
/// The answers to a loop whose rounds ran out with <c>on_exhausted: ask</c> (feature 0016, section 4; WsRounds): One more
/// round, Accept as it is (go on after the loop), Stop (the thread stops).
/// </summary>
public enum RoundsAnswer { OneMoreRound, Accept, Stop }

/// <summary>
/// Why a workflow's loop ended without its condition met (feature 0028, AC-1 and AC-5; ADR 0069): its rounds were used, a
/// round changed nothing, or an agent said it is blocked.
/// </summary>
public enum LoopEndReason { Rounds, Unchanged, Blocked }

/// <summary>
/// What the rounds card shows while a workflow's loop has used its rounds and asks the user (feature 0016, section 4;
/// WsRounds). A projection of the thread's state, not an item.
/// </summary>
/// <param name="RequestSeq">The loop's <c>request</c> event's seq; passed back with the answer, so an answer is to this question only.</param>
/// <param name="Rounds">How many rounds the loop has run.</param>
/// <param name="Agent">
/// The agent of the step whose part of the loop's condition is not met (feature 0028, round 2; before it, the step the
/// condition names first), for the title; null when that is no agent step.
/// </param>
public sealed record RoundsCard(long RequestSeq, int Rounds, string? Agent)
{
    /// <summary>Why the loop ended (feature 0028, AC-6): its rounds were used, a round changed nothing, or an agent is blocked.</summary>
    public LoopEndReason Reason { get; init; }

    /// <summary>
    /// What the blocked agent said (<see cref="LoopEndReason.Blocked"/>), its hidden characters as codes, its long gaps folded and at most 2,000
    /// characters; shown as data, never as Saffron's words. Null for any other reason.
    /// </summary>
    public MarkedText? Blocked { get; init; }

    /// <summary>
    /// The blocked step is outside any loop (feature 0028, AC-5): One more round runs that step again, and Accept as it is goes
    /// on past it.
    /// </summary>
    public bool OutsideLoop { get; init; }

    /// <summary>The loop runs a <c>run</c> step (feature 0028, round 2): only then does a round that changed nothing say the same checks failed.</summary>
    public bool Checks { get; init; }

    /// <summary>The gate whose answer is the part of the loop's condition not met (feature 0028, round 2; infosec I-1); null for none.</summary>
    public string? Gate { get; init; }

    /// <summary>
    /// A blocked agent's round changed the working tree, so the rest of the round (its checks and review) ran before the loop
    /// stopped (ADR 0069, amendment 2). False when the round stopped at the agent.
    /// </summary>
    public bool RoundRan { get; init; }

    /// <summary>
    /// ADR 0069, amendment 2: the round a blocked agent was in ran to its end and met the loop's condition; the loop still
    /// asks, because the agent said it is blocked.
    /// </summary>
    public bool Met { get; init; }
}

/// <summary>The words a gate's answer is written with (feature 0016, section 5; ADR 0058, point 4). A gate may list others.</summary>
public static class GateAnswers
{
    /// <summary>Approve.</summary>
    public const string Accept = "accept";

    /// <summary>Request changes: the composer's text is the feedback.</summary>
    public const string Revise = "revise";

    /// <summary>Stop: the gate's output is written and the thread stops.</summary>
    public const string Stop = "stop";

    /// <summary>Feature 0034, AC-7: the acceptance card's Not now: the thread goes on with the commands not accepted.</summary>
    public const string NotNow = "not_now";
}

/// <summary>The user's answer to a gate: one of its words, and the composer's text as feedback (required for <see cref="GateAnswers.Revise"/>).</summary>
/// <param name="Feedback">The user's own words: confidential, never logged. Null for none.</param>
public sealed record GateAnswer(string Decision, string? Feedback = null);

/// <summary>
/// What the sign-off card shows while a workflow's gate waits for the user (feature 0016, section 5; ThreadCards, DQ-10).
/// A projection of the thread's state, not an item.
/// </summary>
/// <param name="RequestSeq">The gate's <c>request</c> event's seq; passed back with the answer.</param>
/// <param name="Step">The gate's id, for the title "Your sign-off: &lt;id&gt;".</param>
/// <param name="Shown">Each <c>show:</c> field, drawn as the returned block draws a field; a value that is not there reads "(none)".</param>
/// <param name="Answers">The words the gate takes, in file order; <see cref="GateAnswers.Stop"/> is always taken, listed or not.</param>
/// <param name="Agent">The agent of the step that ran last, which Request changes goes back to; null when none ran.</param>
/// <param name="Round">The round of the loop the gate is in; null outside a loop.</param>
/// <param name="MaxRounds">That loop's <c>max_rounds</c>; null when it has none, or outside a loop.</param>
public sealed record GateCard(
    long RequestSeq, string Step, IReadOnlyList<ReturnedField> Shown, IReadOnlyList<string> Answers, string? Agent = null, int? Round = null, int? MaxRounds = null)
{
    /// <summary>A workflow's sign-off, or Saffron's own question when the check fails before any change (feature 0023, AC-9).</summary>
    public GateCardKind Kind { get; init; }

    /// <summary>
    /// Feature 0034, AC-9: for <see cref="GateCardKind.CheckFailsBefore"/>, where the check's line came from; null for any other
    /// card.
    /// </summary>
    public ProjectCommandOrigin? CheckOrigin { get; init; }

    /// <summary>For <see cref="GateCardKind.CheckFailsBefore"/>, the check's line, drawn safe (DQ-229); null for any other card, and where the copy has none.</summary>
    public string? CheckLine { get; init; }

    /// <summary>Feature 0051, AC-28: for <see cref="GateCardKind.CheckFailsBefore"/>, that the check seems not to have started, and why, as its row's <see cref="ToolCallItem.Note"/>; null for any other end.</summary>
    public string? CheckNote { get; init; }

    /// <summary>Feature 0051, AC-22: for <see cref="GateCardKind.CheckFailsBefore"/>, in which of several projects: "2 of 6 projects: infra/, mcp/."; null for any other card.</summary>
    public string? CheckFailsIn { get; init; }

    /// <summary>Feature 0034, AC-7: for <see cref="GateCardKind.ProjectCommands"/>, the commands it asks the user to accept; empty otherwise.</summary>
    public IReadOnlyList<CommandToAccept> Commands { get; init; } = [];
}

/// <summary>Which question a gate's card asks.</summary>
public enum GateCardKind
{
    /// <summary>A workflow's own gate: "Your sign-off: &lt;id&gt;".</summary>
    SignOff,

    /// <summary>
    /// Saffron's own (feature 0023, AC-9): "The check fails before any change.", its last lines, Carry on (the
    /// <see cref="GateAnswers.Accept"/> word) and Stop.
    /// </summary>
    CheckFailsBefore,

    /// <summary>
    /// Saffron's own (feature 0034, AC-7): the project's commands from its <c>.saffron/commands.yml</c> or an agent, not yet
    /// accepted, with Accept (the <see cref="GateAnswers.Accept"/> word) and Not now (<see cref="GateAnswers.NotNow"/>).
    /// </summary>
    ProjectCommands,
}

/// <summary>NotPending: the request was already answered, stopped or expired; nothing changed.</summary>
public enum AnswerResult { Accepted, NotPending }

/// <param name="OldestLoadedSeq">The lowest Seq in <paramref name="Items"/>; pass it to ReadOlderAsync.</param>
/// <param name="Failure">The failure card while the thread is Failed; null otherwise.</param>
/// <param name="Approval">The approval card while a call waits for the user; null otherwise.</param>
/// <param name="ChangesNotRecorded">The thread's last snapshot could not be written (feature 0005, section 6.3): the Changes button says so.</param>
/// <param name="Rounds">The rounds card while a loop's rounds ran out and the workflow asks (feature 0016, section 4); null otherwise.</param>
/// <param name="Gate">The sign-off card while a gate waits (feature 0016, section 5); null otherwise.</param>
public sealed record ThreadSnapshot(
    ThreadHeader Header, IReadOnlyList<ThreadItem> Items, long OldestLoadedSeq, bool HasOlder, ComposerState Composer, FailureCard? Failure = null,
    ApprovalCard? Approval = null, bool ChangesNotRecorded = false, RoundsCard? Rounds = null, GateCard? Gate = null,
    Commits.PullRequestView? PullRequest = null);

public sealed record ThreadPage(IReadOnlyList<ThreadItem> Items, bool HasOlder);
