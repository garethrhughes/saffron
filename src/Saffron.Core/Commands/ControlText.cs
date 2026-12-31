using System.Globalization;
using System.Text;

namespace Saffron.Core.Commands;

/// <summary>
/// What a sandbox's control stream says, read as it arrives (ADR 0079; issue #58): the wrapper's status and folder lines, wherever
/// they come, and the stream's start, where the sandbox says why a program never ran. A command can write on the stream too, as much
/// as it likes and until the sandbox ends, so nothing is looked for in kept text afterwards; memory is bounded by <see cref="Kept"/>
/// characters of the start and as much again, twice, of a line not yet ended.
/// <para>
/// A line counts from its marker, not from the line's start: bash writes the newline before it and the line itself in two writes, so
/// another writer's text can come between them. The line itself is one write, and never comes apart.
/// </para>
/// </summary>
internal sealed class ControlText
{
    /// <summary>How many characters of the stream's start, and of the end of a line not yet ended, are kept.</summary>
    internal const int Kept = 32 * 1024;

    private readonly StringBuilder _start = new();
    private readonly StringBuilder _line = new();

    /// <summary>The sandbox showed the command a repository's reflogs empty (<see cref="ISandboxProcess.HidesReflogs"/>).</summary>
    public bool HidesReflogs { get; init; }

    /// <summary>How many files the sandbox showed the command empty (<see cref="ISandboxProcess.SecretFilesHidden"/>).</summary>
    public int SecretFilesHidden { get; init; }

    /// <summary>How many other worktrees it showed the command empty (<see cref="ISandboxProcess.WorktreesHidden"/>).</summary>
    public int WorktreesHidden { get; init; }

    /// <summary>The stream's first characters, for <see cref="ICommandSandbox.ReasonFor"/>.</summary>
    public string Start => _start.ToString();

    /// <summary>
    /// The exit status the lines tell: the first that is not 0, whatever comes before or after it (infosec, feature 0028 round 5);
    /// else 0 when one says so; null when no status line came.
    /// </summary>
    public int? Status { get; private set; }

    /// <summary>Saffron's own outer shell started (issue #63): a sandbox that stopped before its program never says so.</summary>
    public bool Started { get; private set; }

    /// <summary>The command's shell couldn't start in its folder, so it ran nothing (<see cref="CommandRunner.FolderGoneMarker"/>).</summary>
    public bool FolderGone { get; private set; }

    /// <summary>The folder on the last folder line that holds an absolute path. One with a NUL is none: only a command that writes the line itself can put it there.</summary>
    public string? Directory { get; private set; }

    public void Append(string chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        _start.Append(chunk, 0, Math.Min(chunk.Length, Kept - _start.Length));
        ReadOnlySpan<char> rest = chunk;
        for (int end = rest.IndexOf('\n'); end >= 0; end = rest.IndexOf('\n'))
        {
            if (_line.Length == 0)
            {
                Take(rest[..end], ended: true);
            }
            else
            {
                _line.Append(rest[..end]);
                Take(_line.ToString(), ended: true);
                _line.Clear();
            }

            rest = rest[(end + 1)..];
        }

        _line.Append(rest);
        if (_line.Length > 2 * Kept)
        {
            // A line that never ends: only its end can still hold a marker's line.
            _line.Remove(0, _line.Length - Kept);
        }
    }

    /// <summary>The stream has ended: a last line with no newline is read for a status, never for a folder, whose name may be cut.</summary>
    public void End()
    {
        Take(_line.ToString(), ended: false);
        _line.Clear();
    }

    private void Take(ReadOnlySpan<char> line, bool ended)
    {
        int exit = line.LastIndexOf(CommandRunner.ExitMarker, StringComparison.Ordinal);
        if (exit >= 0 && Status is null or 0
            && int.TryParse(line[(exit + CommandRunner.ExitMarker.Length)..], NumberStyles.None, CultureInfo.InvariantCulture, out int status))
        {
            Status = status;
        }

        Started |= ended && line.SequenceEqual(CommandRunner.StartMarker);
        FolderGone |= ended && line.SequenceEqual(CommandRunner.FolderGoneMarker);
        int folder = ended ? line.IndexOf(CommandRunner.DirectoryMarker, StringComparison.Ordinal) : -1;
        if (folder >= 0 && line[(folder + CommandRunner.DirectoryMarker.Length)..] is ['/', ..] directory && !directory.Contains('\0'))
        {
            Directory = directory.ToString();
        }
    }
}
