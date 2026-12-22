using System.Globalization;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// The test runner's own processes, which the rigs leave out of the host's process table (issue #31). <c>dotnet test</c> keeps
/// a listening pipe under <c>/tmp</c> for each test host it starts, and for some of them removes the pipe's file while it
/// still listens, until the whole run ends. Where <c>/tmp</c> is on a file system commands see (the CI runner's ext4 root;
/// on a machine whose <c>/tmp</c> is a tmpfs of its own it is passed over by its device), each is a socket named in a
/// hidden place, not there, and held in Saffron's own mount namespace: Saffron refuses every command while it lasts, as it
/// must for any such holder (<see cref="HostSockets"/>). On CI every later probe then failed with
/// <c>host_socket_unsafe</c> (docs/ci.md). No test is about the runner, so the rigs read <c>/proc</c> without this
/// process's ancestors; the rule itself is tested with holders the tests start (<c>python3</c>, this process) and with a table laid out for it.
/// </summary>
internal static class TestRunner
{
    private const int Init = 1;

    /// <summary>This process's ancestors below init, read once: a process keeps its parent until that parent exits.</summary>
    public static readonly Lazy<IReadOnlySet<int>> Ancestors = new(() => AncestorsOf(Environment.ProcessId, ParentOf));

    /// <summary>
    /// The host's sockets as every rig reads them: <paramref name="sources"/> with the runner's processes left out. Its
    /// <see cref="HostSocketSources.Processes"/> is replaced by the host's own table, so pass a <c>HostSocketSources.System</c>
    /// variant, never one with a fake table. Read once: an ancestor that exits and whose pid a helper then takes would be left
    /// out too, which can only fail a probe, never pass one.
    /// </summary>
    public static HostSocketSources Sources(HostSocketSources sources) =>
        sources with { Processes = static stop => new SystemProcessTable(list: Without(Ancestors.Value), stop: stop) };

    /// <summary>Each parent of <paramref name="pid"/> in turn, up to init or the first whose parent cannot be read.</summary>
    public static IReadOnlySet<int> AncestorsOf(int pid, Func<int, int?> parentOf)
    {
        HashSet<int> ancestors = [];
        for (int? parent = parentOf(pid); parent is int each && each > Init && ancestors.Add(each); parent = parentOf(each))
        {
        }

        return ancestors;
    }

    /// <summary>A listing of <c>/proc</c> without the folders of <paramref name="left"/>.</summary>
    public static Func<string, IEnumerable<string>> Without(IReadOnlySet<int> left) => proc =>
        Directory.EnumerateDirectories(proc).Where(folder =>
            !int.TryParse(Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || !left.Contains(pid));

    /// <summary>The process's parent, from <c>/proc/&lt;pid&gt;/status</c>; null when it cannot be read.</summary>
    private static int? ParentOf(int pid)
    {
        try
        {
            string? line = File.ReadLines(Path.Combine("/proc", pid.ToString(CultureInfo.InvariantCulture), "status"))
                .FirstOrDefault(each => each.StartsWith("PPid:", StringComparison.Ordinal));
            return line is not null && int.TryParse(line.AsSpan(5).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int parent) ? parent : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
