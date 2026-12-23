using Saffron.Contracts.Connections;

namespace Saffron.Core.Connections;

/// <summary>
/// Whose file a connection is from, as one text for a row, a digest or a name (feature 0040, AC-22). Never logged. A connection's id has no
/// ':' and no '_' (<see cref="ConnectionToolNames.IsId"/>), so nothing made here is another connection's.
/// </summary>
public static class ConnectionScope
{
    private const string User = "user";
    private const string Project = "project:";

    /// <summary>The scope alone: the user's, or the project with its stored id.</summary>
    public static string Of(ConnectionRef connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.ProjectId is string project ? Project + project : User;
    }

    /// <summary>As an event has it (feature 0040, AC-22): null for the user's, which an event written before there were others doesn't say either.</summary>
    public static string? OfEvent(ConnectionRef connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.IsUsers ? null : Of(connection);
    }

    /// <summary>The connection <paramref name="id"/> of what <see cref="Of"/> gave.</summary>
    public static ConnectionRef Read(string scope, string id)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope == User ? ConnectionRef.User(id)
            : scope.StartsWith(Project, StringComparison.Ordinal) ? new ConnectionRef(scope[Project.Length..], id)
            : throw new FormatException("Not a connection's scope.");
    }

    /// <summary>
    /// The one folder name that is this connection's (<c>IAppPaths.ConnectionDirectory</c>): the user's is its id, and a project's has the
    /// project before it, as a digest of one length.
    /// </summary>
    public static string FolderName(ConnectionRef connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.ProjectId is string project ? Digest.Of([project]) + "_" + connection.Id : connection.Id;
    }
}
