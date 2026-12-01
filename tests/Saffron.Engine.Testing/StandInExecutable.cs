using System.Diagnostics;

namespace Saffron.Engine.Testing;

/// <summary>A program a test writes and then runs, or has Saffron run: a stand-in for git.</summary>
public static class StandInExecutable
{
    /// <summary>
    /// Writes <paramref name="text"/> as an executable file. A child writes it, not this process: a file this process has
    /// open for writing is also open in every child another test forks at that moment, until that child execs, and running
    /// the file meanwhile fails with "Text file busy" (feature 0005, X2d-I2; the Git tests keep the same few lines, having
    /// no reference to this project).
    /// </summary>
    public static void Write(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);
        ProcessStartInfo start = new("/bin/sh") { RedirectStandardInput = true, UseShellExecute = false };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("cat > \"$1\" && chmod 700 \"$1\"");
        start.ArgumentList.Add("sh");
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start)!;
        process.StandardInput.Write(text);
        process.StandardInput.Close();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)) || process.ExitCode != 0)
        {
            throw new InvalidOperationException("The executable could not be written.");
        }
    }
}
