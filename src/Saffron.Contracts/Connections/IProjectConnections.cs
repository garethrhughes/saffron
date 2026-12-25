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
    /// Whether the last commit of the project's repository has the content the question shows: asked of git each time, so for the question the user
    /// looks at and no other. <see cref="CommittedContent.Unknown"/> too when the file is another by now.
    /// </summary>
    /// <param name="digest"><see cref="ConnectionQuestion.Digest"/> of that question.</param>
    /// <returns>With <paramref name="digest"/>, so an answer that comes when another question is on show can be dropped.</returns>
    Task<LastCommitAnswer> LastCommitAsync(string projectId, string digest, CancellationToken cancellationToken);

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

    /// <summary>Another content of this file was accepted before, and <see cref="ProposedConnection.Change"/> and <see cref="Removed"/> say what differs from it.</summary>
    public bool IsChanged { get; init; }

    /// <summary>The connections of the content accepted before that this one doesn't have.</summary>
    public IReadOnlyList<string> Removed { get; init; } = [];

    /// <summary>False when the user's own file can't be read whole, so that <see cref="ProposedConnection.Likeness"/> can miss one.</summary>
    public bool ComparedWithYours { get; init; } = true;
}

/// <param name="Digest">The <see cref="ConnectionQuestion.Digest"/> it was asked for: it says nothing of any other content.</param>
public sealed record LastCommitAnswer(string Digest, CommittedContent Content);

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
    /// <summary>For a web server, where it is; then <see cref="Command"/> is empty.</summary>
    public ConnectionWebRow? Web { get; init; }

    public ConnectionLikeness Likeness { get; init; }

    /// <summary>The user's connection it equals or resembles.</summary>
    public string? LikeId { get; init; }

    /// <summary>The names of the values it asks for, a web server's headers. Each would be given to this program, or sent to this server.</summary>
    public IReadOnlyList<string> Values { get; init; } = [];

    /// <summary>The command is a bare name, looked for on the user's <c>PATH</c>.</summary>
    public bool IsBareName { get; init; }

    /// <summary>For a bare name, the program that was found, as a start would find it; null when there is none.</summary>
    public string? FoundAt { get; init; }

    public ConnectionCode Code { get; init; } = new();

    /// <summary>The characters to point out, in order, each once for the command and once for each argument; for a web server those of its host as it reads, as 0.</summary>
    public IReadOnlyList<ProposedLetter> Letters { get; init; } = [];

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

public sealed record ProposedBefore(string Command, IReadOnlyList<string> Arguments, IReadOnlyList<string> Values)
{
    /// <summary>The whole address, when it was a web server. Null with a <see cref="ProposedConnection.Web"/>: a command became an address.</summary>
    public string? Address { get; init; }
}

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

/// <summary>
/// What a command runs, read from the command's own words alone. More than one of these can hold, and at least one always does. None of them says
/// that it is safe.
/// </summary>
public sealed record ConnectionCode
{
    /// <summary>Saffron can't tell what the program in front runs, so there can be more than is said here.</summary>
    public bool CannotTell { get; init; } = true;

    /// <summary>It fetches code from the network when it starts, and runs it. The file stays the same when that code changes (ADR 0083, amendment 4).</summary>
    public bool Fetches { get; init; }

    /// <summary>It runs code that is written in the command itself.</summary>
    public bool HasCode { get; init; }

    /// <summary>With <see cref="Fetches"/>, what it fetches, as drawn. Empty when Saffron can't tell what.</summary>
    public IReadOnlyList<string> Packages { get; init; } = [];

    /// <summary>
    /// The command names one exact version of the package in <see cref="Packages"/>, and no more than that: what the package needs in turn, or fetches
    /// when it runs, can still change. False too where Saffron sees something in the command that runs or fetches more.
    /// </summary>
    public bool IsFixed { get; init; }
}

/// <summary>A character outside plain ASCII in the command or an argument: it can look like another one. A package is a part of an argument, so its characters are here too.</summary>
/// <param name="Argument">The argument it is in, counted from 1; 0 for the command.</param>
/// <param name="Drawn">As it is drawn: an escape for one that can't be seen.</param>
/// <param name="CodePoint">Which it is, as <c>U+0430</c>.</param>
public sealed record ProposedLetter(int Argument, string Drawn, string CodePoint);
