using Saffron.Contracts.Connections;
using Saffron.Core.Connections;

namespace Saffron.Mcp.Tests;

/// <summary>What the servers are told of projects' files: as the test says, from one read to the next.</summary>
internal sealed class FakeProjects : IProjectConnectionFiles
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ConnectionsRead> _reads = new(StringComparer.Ordinal);

    public event Action? Changed;

    /// <summary>Done after each read, before what it found is used, with how many there were.</summary>
    public Action<int>? Read { get; set; }

    public int Reads { get; private set; }

    /// <summary>The user accepted a file with these connections, and it still holds that.</summary>
    public void Accept(string project, params ConnectionDefinition[] connections) => Set(project, new ConnectionsRead([.. connections.Select(connection => connection with { ProjectId = project })], []));

    /// <summary>The file holds something else now.</summary>
    public void Wait(string project, bool tell = true) => Set(project, ConnectionsRead.Nothing with { Waiting = [project] }, tell);

    public void Set(string project, ConnectionsRead read, bool tell = true)
    {
        lock (_gate)
        {
            _reads[project] = read;
        }

        if (tell)
        {
            Changed?.Invoke();
        }
    }

    public Task<ConnectionsRead> ReadAsync(string projectId, CancellationToken cancellationToken)
    {
        ConnectionsRead read;
        int count;
        lock (_gate)
        {
            read = _reads.GetValueOrDefault(projectId, ConnectionsRead.Nothing);
            count = ++Reads;
        }

        Read?.Invoke(count);
        return Task.FromResult(read);
    }

    public IReadOnlyList<ConnectionAgent> AgentsOf(ConnectionDefinition usersConnection) => [];

    public bool IsThere(string projectId) => true;

    public string? FolderOf(string projectId) => null;
}
