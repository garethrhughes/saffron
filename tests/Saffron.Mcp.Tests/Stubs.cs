using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Saffron.Core.Diagnostics;

namespace Saffron.Mcp.Tests;

/// <summary>An environment that does not answer until it is disposed, as a <c>PATH</c> folder on a dead network does not.</summary>
internal sealed class StuckEnvironment : IReadOnlyDictionary<string, string>, IDisposable
{
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _answers = new();

    /// <summary>Someone is waiting for it.</summary>
    public Task Asked => _asked.Task;

    public IEnumerable<string> Keys => [];

    public IEnumerable<string> Values => [];

    public int Count => 0;

    public string this[string key] => throw new KeyNotFoundException();

    public bool ContainsKey(string key) => false;

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
    {
        _asked.TrySetResult();
        _answers.Task.Wait();
        value = null;
        return false;
    }

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => Enumerable.Empty<KeyValuePair<string, string>>().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void Dispose() => _answers.TrySetResult();
}

/// <summary>The real processes, none of which can be ended.</summary>
internal sealed class NoKillInspector(IProcessInspector real) : IProcessInspector
{
    public string? BootId => real.BootId;

    public bool IsSupported => real.IsSupported;

    public ProcessFacts? Read(int pid) => real.Read(pid);

    public Stream? OpenImage(int pid) => real.OpenImage(pid);

    public IReadOnlyList<string>? MappedFiles(int pid) => real.MappedFiles(pid);

    public IReadOnlyList<string>? EnvironmentNames(int pid) => real.EnvironmentNames(pid);

    public IReadOnlyList<int> InSession(int sessionId, uint userId) => real.InSession(sessionId, userId);

    public IReadOnlyList<ProcessFacts> Descendants(int pid) => real.Descendants(pid);

    public void KillGroup(int groupId)
    {
    }

    public void Kill(int pid)
    {
    }
}
