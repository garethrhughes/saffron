using Saffron.Core.PullRequests;

namespace Saffron.Engine.Testing;

/// <summary>The platform's launcher in memory (feature 0036, AC-14): notes each link it was handed; starts nothing.</summary>
public sealed class FakeLinkOpener : ILinkOpener
{
    private readonly Lock _gate = new();
    private readonly List<Uri> _opened = [];

    /// <summary>What the launcher answers.</summary>
    public bool Opens { get; set; } = true;

    public IReadOnlyList<Uri> Opened
    {
        get
        {
            lock (_gate)
            {
                return [.. _opened];
            }
        }
    }

    public Task<bool> OpenAsync(Uri link, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _opened.Add(link);
        }

        return Task.FromResult(Opens);
    }
}
