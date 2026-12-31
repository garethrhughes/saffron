namespace Saffron.Contracts.Threads;

/// <summary>Who answered a request (feature 0056, AC-4).</summary>
public enum AnswerGiver
{
    /// <summary>The model that answers approvals for the user (feature 0046).</summary>
    ApprovingAgent,

    /// <summary>The user, on its card.</summary>
    You,

    /// <summary>A rule of the thread's, from an earlier Always allow or a project command's Allow for this thread.</summary>
    ThreadRule,

    /// <summary>What the user allowed for the thread: reading, builds and tests, or a connection's tool.</summary>
    ThreadAllowance,

    /// <summary>Nobody looked at it: with the approving agent on, reading, known builds and tests, and the project's accepted commands run without asking (feature 0056, AC-6 to AC-8).</summary>
    Unasked,

    /// <summary>The connection's tool is set to Allow in the user's file.</summary>
    ConnectionSwitch,
}

/// <summary>What the answer to a request for the network opened.</summary>
public enum NetworkOpened
{
    /// <summary>It didn't ask for the network, or was refused or run without it.</summary>
    Nothing,

    /// <summary>Only <see cref="AnsweredRequest.Sites"/>, besides the user's own list.</summary>
    Sites,

    /// <summary>The whole network.</summary>
    Everything,
}

/// <summary>One request of a thread that was answered (feature 0056, AC-4), read from what is stored. A workflow's own questions are none.</summary>
/// <remarks>
/// An Allow of the user's that Saffron voided, as a check's lines were no longer those they were shown, isn't one: nothing ran by it, and it is stored as a rule of Saffron's own.
/// Listed, it would say either that the user allowed what never ran, or that they refused it.
/// </remarks>
/// <param name="CallSeq">The call's seq: its row in the thread.</param>
/// <param name="At">When it was answered.</param>
/// <param name="Asked">The command, or the call's target, as its row draws it.</param>
public sealed record AnsweredRequest(long CallSeq, DateTimeOffset At, ToolKind Kind, string Asked, bool Allowed, AnswerGiver By)
{
    /// <summary>For a command, <see cref="Asked"/> is all of it; false when only a part is to hand, or when it stands for several.</summary>
    public bool AskedIsWhole { get; init; }

    /// <summary>What looks like a code in <see cref="Asked"/> is Saffron's, for a hidden character.</summary>
    public bool AskedHoldsCodes { get; init; }

    /// <summary>It came to the user in a thread where the approving agent answers. <see cref="Why"/> says why, where a card says it.</summary>
    public bool CameToYou { get; init; }

    public CheckerCardReason? Why { get; init; }

    /// <summary>
    /// The exact model that answered, or that left it to the user, as its provider named it; every one if it named several. With a <see cref="Why"/> of
    /// <see cref="CheckerCardReason.ConfirmModel"/> or <see cref="CheckerCardReason.ModelFailed"/>, the model that is about, whose answer didn't count. Null when none was named, or it isn't known.
    /// </summary>
    public string? Model { get; init; }

    /// <summary>A model answered and its provider didn't say which. False too for an answer from before this was kept.</summary>
    public bool ModelNotNamed { get; init; }

    /// <summary>The model's words, never Saffron's or the user's: one line of plain text, hidden characters as codes. Null when there are none.</summary>
    public string? Reason { get; init; }

    public bool AskedForNetwork { get; init; }

    /// <summary>The sites it asked for, whatever became of it; empty when Saffron read none. Empty never proves that the command names none, whatever <see cref="SitesNotRead"/> says.</summary>
    public IReadOnlyList<string> Sites { get; init; } = [];

    /// <summary>Saffron couldn't take the command apart. False doesn't mean that it names no site: it can name one in a form Saffron doesn't accept.</summary>
    public bool SitesNotRead { get; init; }

    public NetworkOpened Opened { get; init; }

    /// <summary>Who and which way alone: a log or an exception must never hold a command, a reason or a site.</summary>
    public override string ToString() => $"{nameof(AnsweredRequest)} {By} {(Allowed ? "allowed" : "refused")}";
}
