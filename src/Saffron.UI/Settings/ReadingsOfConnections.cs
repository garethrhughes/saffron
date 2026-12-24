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

    /// <summary>A reading ended. True the first time: it may be tried once more, and is to be said.</summary>
    public bool Failed()
    {
        bool first = !_tried;
        _tried = true;
        return first;
    }

    /// <summary>The same in every part. The records compare their lists by identity, and the engine makes new ones each time; what isn't a list is compared by the record itself.</summary>
    internal static bool IsSame(ConnectionsState one, ConnectionsState other) =>
        one with { Groups = other.Groups, Leftovers = other.Leftovers } == other
        && one.Leftovers.SequenceEqual(other.Leftovers)
        && AreSame(one.Groups, other.Groups, IsSame);

    private static bool IsSame(ConnectionGroup one, ConnectionGroup other) =>
        one with { Connections = other.Connections, Problems = other.Problems } == other
        && one.Problems.SequenceEqual(other.Problems)
        && AreSame(one.Connections, other.Connections, IsSame);

    private static bool IsSame(ConnectionRow one, ConnectionRow other) =>
        one with
        {
            Arguments = other.Arguments,
            Tools = other.Tools,
            Agents = other.Agents,
            Values = other.Values,
            FoldersToAllow = other.FoldersToAllow,
            AllowedFolders = other.AllowedFolders,
        } == other
        && one.Arguments.SequenceEqual(other.Arguments)
        && one.Tools.SequenceEqual(other.Tools)
        && one.Agents.SequenceEqual(other.Agents)
        && one.Values.SequenceEqual(other.Values)
        && one.FoldersToAllow.SequenceEqual(other.FoldersToAllow)
        && one.AllowedFolders.SequenceEqual(other.AllowedFolders);

    private static bool AreSame<T>(IReadOnlyList<T> one, IReadOnlyList<T> other, Func<T, T, bool> same) =>
        one.Count == other.Count && one.Zip(other).All(pair => same(pair.First, pair.Second));
}
