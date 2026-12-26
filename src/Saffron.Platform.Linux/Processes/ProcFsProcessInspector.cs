using System.Globalization;
using System.Runtime.InteropServices;
using Saffron.Core.Diagnostics;

namespace Saffron.Platform.Linux.Processes;

/// <summary>
/// Process facts from <c>/proc</c> and kills by <c>kill(2)</c> (feature 0003, sections 2.5, 7.2 and 7.4). No package,
/// no child process. Every kill refuses an id that would reach more than one tree (0 and negatives), init, or this
/// process itself; a kill of a process that is gone is harmless.
/// </summary>
public sealed partial class ProcFsProcessInspector : IProcessInspector
{
    private const string LibC = "libc";
    private const string Proc = "/proc";
    private const int SigKill = 9;
    private const char Zombie = 'Z';
    private const char Asleep = 'S';

    // Fields of /proc/<pid>/stat, counted from 1 as proc(5) does: 3 is the state, after the parenthesised name.
    private const int StateField = 3;
    private const int ParentField = 4;
    private const int GroupField = 5;
    private const int SessionField = 6;
    private const int StartTimeField = 22;

    public bool IsSupported => Directory.Exists(Proc + "/self");

    public string? BootId
    {
        get
        {
            try
            {
                return File.ReadAllText(Proc + "/sys/kernel/random/boot_id").Trim();
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Whether a kill may be sent to <paramref name="id"/>: a real process or group that is neither init nor this process.</summary>
    public static bool IsSignallable(int id) => id > 1 && id != Environment.ProcessId;

    public ProcessFacts? Read(int pid) => ReadWithState(pid)?.Facts;

    public Stream? OpenImage(int pid)
    {
        if (pid <= 0)
        {
            return null;
        }

        try
        {
            return new FileStream($"{Proc}/{pid}/exe", FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1 << 16, FileOptions.SequentialScan);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The names in <c>/proc/&lt;pid&gt;/environ</c>: each entry up to its first <c>=</c>. Values are read with the file
    /// (the kernel gives it whole) and dropped at once; nothing of a value is kept or returned.
    /// </summary>
    public IReadOnlyList<string>? EnvironmentNames(int pid)
    {
        if (pid <= 0)
        {
            return null;
        }

        byte[] environ;
        try
        {
            environ = File.ReadAllBytes($"{Proc}/{pid}/environ");
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        List<string> names = [];
        int start = 0;
        for (int index = 0; index <= environ.Length; index++)
        {
            if (index < environ.Length && environ[index] != 0)
            {
                continue;
            }

            int equals = Array.IndexOf(environ, (byte)'=', start, index - start);
            if (equals > start)
            {
                names.Add(System.Text.Encoding.UTF8.GetString(environ, start, equals - start));
            }

            start = index + 1;
        }

        Array.Clear(environ);
        return names;
    }

    public IReadOnlyList<string>? MappedFiles(int pid)
    {
        if (pid <= 0)
        {
            return null;
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines($"{Proc}/{pid}/maps");
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        List<string> files = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            if (MappedPath(line) is string path && seen.Add(path))
            {
                files.Add(path);
            }
        }

        return files;
    }

    public IReadOnlyList<int> InSession(int sessionId, uint userId) =>
        [.. Living().Where(facts => facts.SessionId == sessionId && facts.UserId == userId).Select(facts => facts.Pid).Order()];

    public IReadOnlyList<ProcessFacts> Descendants(int pid)
    {
        ILookup<int, ProcessFacts> byParent = Living().ToLookup(facts => facts.ParentPid);
        List<ProcessFacts> found = [];
        HashSet<int> visited = [pid];
        Queue<int> parents = new([pid]);
        while (parents.TryDequeue(out int parent))
        {
            foreach (ProcessFacts child in byParent[parent].OrderBy(facts => facts.Pid))
            {
                if (visited.Add(child.Pid))
                {
                    found.Add(child);
                    parents.Enqueue(child.Pid);
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Every process of a session that can still run, whoever's it is (feature 0045, AC-5b). One whose first thread has ended looks like a zombie and isn't one while another of its threads runs.
    /// </summary>
    internal static List<ProcessFacts> LivingInSession(int sessionId) =>
        [.. All().Where(read => read.Facts.SessionId == sessionId && (read.State != Zombie || HasLivingThread(read.Facts.Pid))).Select(read => read.Facts).OrderBy(facts => facts.Pid)];

    public void KillGroup(int groupId)
    {
        if (IsSignallable(groupId))
        {
            _ = kill(-groupId, SigKill);
        }
    }

    public void Kill(int pid)
    {
        if (IsSignallable(pid))
        {
            _ = kill(pid, SigKill);
        }
    }

    /// <summary>
    /// The path of one maps line, or null for an anonymous mapping or a kernel pseudo-entry (<c>[heap]</c>, <c>[vdso]</c>,
    /// V2b-13). The path is everything after the fifth field and may hold spaces.
    /// </summary>
    public static string? MappedPath(string line)
    {
        int field = 0;
        int index = 0;
        while (field < 5)
        {
            while (index < line.Length && line[index] != ' ')
            {
                index++;
            }

            while (index < line.Length && line[index] == ' ')
            {
                index++;
            }

            field++;
        }

        if (index >= line.Length)
        {
            return null;
        }

        string path = line[index..];
        return path.StartsWith('/') ? path : null;
    }

    /// <summary>Every process that can still run: zombies are left out, they hold nothing and cannot be killed.</summary>
    private static IEnumerable<ProcessFacts> Living() => All().Where(read => read.State != Zombie).Select(read => read.Facts);

    private static bool HasLivingThread(int pid)
    {
        try
        {
            return Directory.EnumerateDirectories($"{Proc}/{pid}/task").Any(thread => Path.GetFileName(thread) != pid.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether <paramref name="pid"/> waits for something, as a program that asked for a key does. False when it can't be read.</summary>
    internal static bool IsAsleep(int pid) => ReadWithState(pid)?.State == Asleep;

    private static IEnumerable<(ProcessFacts Facts, char State)> All()
    {
        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateDirectories(Proc);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (string entry in entries)
        {
            if (int.TryParse(Path.GetFileName(entry), NumberStyles.None, CultureInfo.InvariantCulture, out int pid)
                && ReadWithState(pid) is { } read)
            {
                yield return read;
            }
        }
    }

    private static (ProcessFacts Facts, char State)? ReadWithState(int pid)
    {
        if (pid <= 0)
        {
            return null;
        }

        string stat;
        string status;
        try
        {
            stat = File.ReadAllText($"{Proc}/{pid}/stat");
            status = File.ReadAllText($"{Proc}/{pid}/status");
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        // The name is in parentheses and may hold anything, parentheses and spaces included: the fields start after the last ')'.
        int close = stat.LastIndexOf(')');
        if (close < 0 || close + 2 >= stat.Length)
        {
            return null;
        }

        string[] fields = stat[(close + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const int first = StateField;
        if (fields.Length <= StartTimeField - first
            || !int.TryParse(fields[ParentField - first], NumberStyles.None, CultureInfo.InvariantCulture, out int parent)
            || !int.TryParse(fields[GroupField - first], NumberStyles.None, CultureInfo.InvariantCulture, out int group)
            || !int.TryParse(fields[SessionField - first], NumberStyles.None, CultureInfo.InvariantCulture, out int session)
            || !ulong.TryParse(fields[StartTimeField - first], NumberStyles.None, CultureInfo.InvariantCulture, out ulong start)
            || EffectiveUser(status) is not uint user)
        {
            return null;
        }

        return (new ProcessFacts(pid, parent, group, session, user, start), fields[0][0]);
    }

    /// <summary>The effective uid: the second number of the <c>Uid:</c> line, as <c>SO_PEERCRED</c> reports it.</summary>
    private static uint? EffectiveUser(string status)
    {
        foreach (string line in status.Split('\n'))
        {
            if (line.StartsWith("Uid:", StringComparison.Ordinal))
            {
                string[] ids = line[4..].Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
                return ids.Length >= 2 && uint.TryParse(ids[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint user) ? user : null;
            }
        }

        return null;
    }

    [LibraryImport(LibC, EntryPoint = "kill", SetLastError = true)]
    private static partial int kill(int pid, int signal);
}
