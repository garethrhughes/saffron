using Saffron.Core.Diagnostics;

namespace Saffron.Engine.Testing;

/// <summary>
/// Processes in memory (feature 0003, section 8.3): a test adds the processes it wants seen; a kill removes them and
/// is recorded. A killed group or session takes every process in it; descendants are found by parent pid.
/// </summary>
public sealed class FakeProcessInspector : IProcessInspector
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, ProcessFacts> _processes = [];
    private readonly Dictionary<int, byte[]> _images = [];
    private readonly Dictionary<int, IReadOnlyList<string>> _maps = [];
    private readonly List<string> _kills = [];

    public bool IsSupported { get; init; } = true;

    public string? BootId { get; init; } = "boot-0001";

    /// <summary>Every kill asked for, in order: <c>group:&lt;id&gt;</c> or <c>pid:&lt;id&gt;</c>.</summary>
    public IReadOnlyList<string> Kills
    {
        get
        {
            lock (_gate)
            {
                return [.. _kills];
            }
        }
    }

    /// <summary>Adds a process, with the bytes of its running image and the files it maps when given.</summary>
    public void Add(ProcessFacts process, byte[]? image = null, IReadOnlyList<string>? mappedFiles = null)
    {
        ArgumentNullException.ThrowIfNull(process);
        lock (_gate)
        {
            _processes[process.Pid] = process;
            if (image is not null)
            {
                _images[process.Pid] = image;
            }

            if (mappedFiles is not null)
            {
                _maps[process.Pid] = mappedFiles;
            }
        }
    }

    public bool IsAlive(int pid)
    {
        lock (_gate)
        {
            return _processes.ContainsKey(pid);
        }
    }

    public ProcessFacts? Read(int pid)
    {
        lock (_gate)
        {
            return _processes.GetValueOrDefault(pid);
        }
    }

    public Stream? OpenImage(int pid)
    {
        lock (_gate)
        {
            return _images.TryGetValue(pid, out byte[]? image) ? new MemoryStream(image, writable: false) : null;
        }
    }

    /// <summary>Each process's environment names, as the canary's <c>env</c> signal reads them (feature 0004, section 7.3).</summary>
    public Dictionary<int, IReadOnlyList<string>> Environments { get; } = [];

    public IReadOnlyList<string>? EnvironmentNames(int pid)
    {
        lock (_gate)
        {
            return Environments.GetValueOrDefault(pid);
        }
    }

    public IReadOnlyList<string>? MappedFiles(int pid)
    {
        lock (_gate)
        {
            return _maps.GetValueOrDefault(pid);
        }
    }

    public IReadOnlyList<int> InSession(int sessionId, uint userId)
    {
        lock (_gate)
        {
            return [.. _processes.Values.Where(process => process.SessionId == sessionId && process.UserId == userId).Select(process => process.Pid).Order()];
        }
    }

    public IReadOnlyList<ProcessFacts> Descendants(int pid)
    {
        lock (_gate)
        {
            List<ProcessFacts> found = [];
            Queue<int> parents = new([pid]);
            while (parents.TryDequeue(out int parent))
            {
                foreach (ProcessFacts child in _processes.Values.Where(process => process.ParentPid == parent).OrderBy(process => process.Pid))
                {
                    found.Add(child);
                    parents.Enqueue(child.Pid);
                }
            }

            return found;
        }
    }

    public void KillGroup(int groupId)
    {
        lock (_gate)
        {
            _kills.Add("group:" + groupId);
            foreach (int pid in _processes.Values.Where(process => process.GroupId == groupId).Select(process => process.Pid).ToList())
            {
                _processes.Remove(pid);
            }
        }
    }

    public void Kill(int pid)
    {
        lock (_gate)
        {
            _kills.Add("pid:" + pid);
            _processes.Remove(pid);
        }
    }
}
