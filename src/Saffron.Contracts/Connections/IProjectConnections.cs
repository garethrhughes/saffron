namespace Saffron.Contracts.Connections;

/// <summary>
/// The user's answer to the connections file a project brings (feature 0040, AC-18 to AC-23). A repository proposes a command and nothing
/// more: until the user accepts exactly this content nothing in it is started, looked at or offered, and no value is asked for. The question is
/// in <see cref="ConnectionGroup.File"/>; what the user sets of an accepted connection goes through <see cref="IConnectionSettings"/>.
/// </summary>
public interface IProjectConnections
{
    /// <summary>
    /// Accepts the content the question showed. Starts nothing. When the file is another by now, or has more than can be shown, nothing is done
    /// (<see cref="ConnectionChangeOutcome.FileChanged"/>, <see cref="ConnectionChangeOutcome.NotAccepted"/>). A connection that is run in another way than in the
    /// content accepted before starts again: every tool on Ask me, no agent, no folder.
    /// </summary>
    /// <param name="digest"><see cref="ConnectionQuestion.Digest"/> of the question the user answered.</param>
    Task<ConnectionChange> AcceptAsync(string projectId, string digest, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the file's servers, whatever runs in them, and forgets the acceptance with all the user set for its connections. Its values are deleted
    /// from the keychain with <paramref name="deleteValues"/>, which the page asks; otherwise they stay and are in <see cref="ConnectionsState.Leftovers"/>.
    /// </summary>
    Task<ConnectionChange> StopUsingAsync(string projectId, bool deleteValues, CancellationToken cancellationToken);
}

public enum ProjectFileState
{
    /// <summary>The user has not accepted what the file holds now: <see cref="ProjectConnectionsFile.Question"/>.</summary>
    Waiting,

    /// <summary>It holds what the user accepted, and is used.</summary>
    Accepted,

    /// <summary>It can't be used or accepted: <see cref="ConnectionGroup.Problems"/>.</summary>
    HasProblem,

    /// <summary>There is no file any more, or it lists nothing. What was accepted is still kept: with the same content back nothing is asked again.</summary>
    Gone,
}

/// <summary>How a project's file stands. While it isn't <see cref="ProjectFileState.Accepted"/> none of it is used, and the group has no row.</summary>
public sealed record ProjectConnectionsFile(ProjectFileState State)
{
    /// <summary>Only while <see cref="ProjectFileState.Waiting"/>.</summary>
    public ConnectionQuestion? Question { get; init; }

    /// <summary>A content of the file is accepted, this one or an earlier one, so there is something to stop using.</summary>
    public bool HasAcceptance { get; init; }
}

/// <summary>
/// What the user is asked about one content of a project's file, all of it read from the same bytes. Every text to draw is from the file: hidden
/// characters are drawn as codes, a line break too, and long gaps are named, so each is one line.
/// </summary>
/// <param name="Digest">Which content this is: to give back with the answer.</param>
/// <param name="Connections">All of them, in the file's order.</param>
public sealed record ConnectionQuestion(string Digest, IReadOnlyList<ProposedConnection> Connections)
{
    /// <summary>The characters of all that is drawn of the connections: names, commands, arguments and values' names.</summary>
    public int Characters { get; init; }

    /// <summary>The lines of the same, each command, argument and value's name being one.</summary>
    public int Lines { get; init; }

    /// <summary>There is more than a user could read before they answer (<see cref="MostCharacters"/>), so it can't be accepted.</summary>
    public bool IsTooLong => Characters > MostCharacters;

    public const int MostCharacters = 64 * 1024;

    public CommittedContent LastCommit { get; init; }

    /// <summary>Another content of this file was accepted before, and <see cref="ProposedConnection.Change"/> and <see cref="Removed"/> say what differs from it.</summary>
    public bool IsChanged { get; init; }

    /// <summary>The connections of the content accepted before that this one doesn't have.</summary>
    public IReadOnlyList<string> Removed { get; init; } = [];

    /// <summary>False when the user's own file can't be read whole, so that <see cref="ProposedConnection.Likeness"/> can miss one.</summary>
    public bool ComparedWithYours { get; init; } = true;
}

/// <summary>Whether the last commit of the project's repository has exactly this content.</summary>
public enum CommittedContent
{
    /// <summary>There is no repository, no commit, or git could not say.</summary>
    Unknown,
    Same,

    /// <summary>The last commit has another content of the file, or no such file.</summary>
    Different,
}

/// <summary>One connection a project's file proposes.</summary>
/// <param name="Arguments">In order; the page numbers them from 1.</param>
public sealed record ProposedConnection(string Id, string Command, IReadOnlyList<string> Arguments)
{
    public ConnectionLikeness Likeness { get; init; }

    /// <summary>The user's connection it equals or resembles.</summary>
    public string? LikeId { get; init; }

    /// <summary>The names of the values it asks for. Each would be given to this program.</summary>
    public IReadOnlyList<string> Values { get; init; } = [];

    /// <summary>The command is a bare name, looked for on the user's <c>PATH</c>.</summary>
    public bool IsBareName { get; init; }

    /// <summary>For a bare name, the program that was found, as a start would find it; null when there is none.</summary>
    public string? FoundAt { get; init; }

    public ConnectionCode Code { get; init; } = new(ConnectionCodeKind.Unknown);

    /// <summary>What the file sets that never counts, by its keys: <c>tools</c>, <c>agents</c>, <c>project_folders</c>.</summary>
    public IReadOnlyList<string> Ignored { get; init; } = [];

    public ProposedChange Change { get; init; }

    /// <summary>For <see cref="ProposedChange.Changed"/>, how it was run in the content accepted before.</summary>
    public ProposedBefore? Before { get; init; }

    /// <summary>
    /// Values are kept for another way of running it. Accept doesn't give them to this one: that is an answer of its own, <see cref="IConnectionSettings.UseKeptValuesAsync"/>.
    /// </summary>
    public bool HasKeptValues { get; init; }
}

public sealed record ProposedBefore(string Command, IReadOnlyList<string> Arguments, IReadOnlyList<string> Values);

public enum ConnectionLikeness
{
    None,

    /// <summary>The user has one of this name. In a turn that has both, the user's is used.</summary>
    Equal,

    /// <summary>The user has one of a name that is easily taken for this one.</summary>
    Similar,
}

public enum ProposedChange
{
    /// <summary>The content accepted before had none of this name, or nothing was accepted.</summary>
    New,

    /// <summary>It is run as it was. The user's settings for it stay.</summary>
    Same,
    Changed,
}

public enum ConnectionCodeKind
{
    /// <summary>Saffron can't tell what it runs.</summary>
    Unknown,

    /// <summary>It fetches code from the network when it starts, and runs it. The file stays the same when that code changes (ADR 0083, amendment 4).</summary>
    Fetched,

    /// <summary>It runs code that is written in the command itself.</summary>
    Written,
}

/// <summary>What a command runs, read from the command's own words alone.</summary>
public sealed record ConnectionCode(ConnectionCodeKind Kind)
{
    /// <summary>For <see cref="ConnectionCodeKind.Fetched"/>, what it fetches, as drawn. Empty when Saffron can't tell what.</summary>
    public IReadOnlyList<string> Packages { get; init; } = [];

    /// <summary>Each of <see cref="Packages"/> is one exact version. What they need in turn can still change.</summary>
    public bool IsFixed { get; init; }

    /// <summary>For <see cref="ConnectionCodeKind.Written"/>: that code names a program that fetches more.</summary>
    public bool AlsoFetches { get; init; }
}
