using System.Diagnostics;

namespace Saffron.Git.Tests;

/// <summary>A test's background processes, by the pid a script wrote: looked at and killed, never by a pattern (re-review of feature 0035 stream A).</summary>
public static class Leftovers
{
    private const string Sleep = "sleep";

    /// <summary>The pid in <paramref name="pidFile"/>, or null when there is none.</summary>
    public static int? PidIn(string pidFile) =>
        File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), System.Globalization.CultureInfo.InvariantCulture, out int id) ? id : null;

    /// <summary>
    /// Whether the <c>sleep</c> the script started is still running: its <c>/proc</c> entry is there, names <c>sleep</c>, and is not
    /// a zombie (killed, waiting to be reaped).
    /// </summary>
    public static bool Running(int id)
    {
        string stat;
        try
        {
            stat = File.ReadAllText($"/proc/{id}/stat");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        int open = stat.IndexOf('(', StringComparison.Ordinal);
        int close = stat.LastIndexOf(')');
        return open >= 0 && close > open && stat[(open + 1)..close] == Sleep && stat[(close + 2)..].Split(' ')[0] is not ("Z" or "X");
    }

    /// <summary>Kills the <c>sleep</c> the script started, if it is still running. Only that pid, and only while it is a <c>sleep</c>.</summary>
    public static void Kill(string pidFile)
    {
        if (PidIn(pidFile) is not int id || !Running(id))
        {
            return;
        }

        try
        {
            using Process leftover = Process.GetProcessById(id);
            leftover.Kill();
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Gone already.
        }
    }
}
