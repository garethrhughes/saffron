using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>
/// Whether the page may read once more by itself after a reading that failed: once, until a state comes that no reading gave before, or the
/// user asks. A reading that gives the same few states and fails each time is then not started for ever.
/// </summary>
internal sealed class ReadingsOfConnections
{
    // A reading fails after a few states or after many: the last ones are enough to know it again.
    private const int Remembered = 16;

    private readonly Queue<ConnectionsState> _given = [];
    private bool _tried;

    /// <summary>The user asked for a reading, or opened the page.</summary>
    public void Asked()
    {
        _tried = false;
        _given.Clear();
    }

    public void Gave(ConnectionsState state)
    {
        if (_given.Any(given => IsSame(given, state)))
        {
            return;
        }

        if (_tried)
        {
            Asked();
        }

        _given.Enqueue(state);
        if (_given.Count > Remembered)
        {
            _given.Dequeue();
        }
    }

    /// <summary>A reading ended. True the first time: it may be tried once more.</summary>
    public bool Failed()
    {
        bool first = !_tried;
        _tried = true;
        return first;
    }

    /// <summary>The same in every part. The records compare their lists by identity, and the engine makes new ones each time; what isn't a list is compared by the record itself.</summary>
    internal static bool IsSame(ConnectionsState one, ConnectionsState other) =>
        one with { Groups = other.Groups, Leftovers = other.Leftovers, Projects = other.Projects, SignInsLeft = other.SignInsLeft } == other
        && one.Projects.SequenceEqual(other.Projects)
        && one.Leftovers.SequenceEqual(other.Leftovers)
        && one.SignInsLeft.SequenceEqual(other.SignInsLeft)
        && AreSame(one.Groups, other.Groups, IsSame);

    private static bool IsSame(ConnectionGroup one, ConnectionGroup other) =>
        one with { Connections = other.Connections, Problems = other.Problems, File = other.File } == other
        && IsSame(one.File, other.File)
        && one.Problems.SequenceEqual(other.Problems)
        && AreSame(one.Connections, other.Connections, IsSame);

    /// <summary>Of a question, all that is drawn of it.</summary>
    private static bool IsSame(ProjectConnectionsFile? one, ProjectConnectionsFile? other) =>
        ReferenceEquals(one, other)
        || (one is not null && other is not null
            && one with { Question = other.Question } == other
            && (one.Question is null || other.Question is null ? ReferenceEquals(one.Question, other.Question) : IsSame(one.Question, other.Question)));

    private static bool IsSame(ConnectionQuestion one, ConnectionQuestion other) =>
        one with { Connections = other.Connections, Removed = other.Removed } == other
        && one.Connections.Count == other.Connections.Count
        && one.Removed.SequenceEqual(other.Removed)
        && ConnectionQuestionLines.Of(one).SequenceEqual(ConnectionQuestionLines.Of(other));

    private static bool IsSame(ConnectionRow one, ConnectionRow other) =>
        one with
        {
            Arguments = other.Arguments,
            Tools = other.Tools,
            Agents = other.Agents,
            Values = other.Values,
            FoldersToAllow = other.FoldersToAllow,
            AllowedFolders = other.AllowedFolders,
            SignIn = other.SignIn,
        } == other
        && IsSame(one.SignIn, other.SignIn)
        && one.Arguments.SequenceEqual(other.Arguments)
        && one.Tools.SequenceEqual(other.Tools)
        && one.Agents.SequenceEqual(other.Agents)
        && one.Values.SequenceEqual(other.Values)
        && one.FoldersToAllow.SequenceEqual(other.FoldersToAllow)
        && one.AllowedFolders.SequenceEqual(other.AllowedFolders);

    private static bool IsSame(ConnectionSignInRow? one, ConnectionSignInRow? other) =>
        one == other
        || (one?.Attempt is { Question: { } asked } && other?.Attempt is { Question: { } now }
            && one with { Attempt = one.Attempt with { Question = asked with { Scopes = now.Scopes } } } == other
            && asked.Scopes.SequenceEqual(now.Scopes));

    private static bool AreSame<T>(IReadOnlyList<T> one, IReadOnlyList<T> other, Func<T, T, bool> same) =>
        one.Count == other.Count && one.Zip(other).All(pair => same(pair.First, pair.Second));
}
