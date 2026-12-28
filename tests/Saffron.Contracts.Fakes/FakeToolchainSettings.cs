using Saffron.Contracts.Sandbox;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The toolchain folders list for the fixtures (ADR 0059; Settings, Sandbox): one folder the sandbox allows and one it refuses, found by Saffron, until
/// <see cref="Set"/> gives others. Remove and Add change the list in memory.
/// </summary>
public sealed class FakeToolchainSettings : IToolchainSettings
{
    private readonly Lock _gate = new();
    private readonly List<ToolchainFolderRow> _rows =
    [
        new("/home/user/.dotnet", "~/.dotnet", null),
        new("/home/user/.ssh", "~/.ssh", "Refused: it is, or leads into, ~/.ssh, which commands never see."),
    ];

    private bool _changed;

    /// <summary>The user's own list.</summary>
    public void Set(params ToolchainFolderRow[] rows)
    {
        lock (_gate)
        {
            _changed = true;
            _rows.Clear();
            _rows.AddRange(rows);
        }
    }

    public Task<ToolchainList> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(List());

    public Task<ToolchainList> AddAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            _changed = true;
            _rows.Add(new ToolchainFolderRow(path, path, null));
            return Task.FromResult(List());
        }
    }

    public Task<ToolchainList> RemoveAsync(string path, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _changed = true;
            _rows.RemoveAll(row => row.Path == path);
            return Task.FromResult(List());
        }
    }

    private ToolchainList List()
    {
        lock (_gate)
        {
            return new ToolchainList([.. _rows], Detected: !_changed);
        }
    }
}
