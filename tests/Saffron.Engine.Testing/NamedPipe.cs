using System.Diagnostics;

namespace Saffron.Engine.Testing;

/// <summary>
/// A named pipe between a test and a process it runs (feature 0014). Opening one end blocks until the other end is
/// opened, so a process that writes to it is known to have reached that line once the test has read it, and a process
/// that reads from it waits there until the test writes: a definite moment both ways, with no file to look for again
/// and no sleep in the script.
/// <para>
/// Its limit: the open is a blocking call on a pool thread, and the hang guard ends the test's wait, not that call. When
/// the other end never comes (a test already failing), the thread stays in <c>open()</c> until the process that would
/// have opened it ends, or the test run does; the run's own teardown kills such processes. Nothing passes because of it.
/// </para>
/// </summary>
public static class NamedPipe
{
    /// <summary>Makes the pipe at <paramref name="path"/>, as <c>mkfifo</c> does.</summary>
    public static void Make(string path)
    {
        using Process made = Process.Start(new ProcessStartInfo("mkfifo", [path]) { UseShellExecute = false, RedirectStandardError = true })!;
        string error = made.StandardError.ReadToEnd();
        made.WaitForExit();
        if (made.ExitCode != 0)
        {
            throw new InvalidOperationException($"mkfifo {path} failed: {error}");
        }
    }

    /// <summary>
    /// Everything a process writes to the pipe, once it has opened it, written and closed it. The open blocks a pool thread
    /// until the writer comes; <see cref="Patience.Limit"/> is a hang guard only.
    /// </summary>
    public static Task<string> ReadAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => File.ReadAllText(path), cancellationToken).WaitAsync(Patience.Limit, cancellationToken);

    /// <summary>Writes <paramref name="text"/> to the pipe once a process has opened it to read; the same hang guard.</summary>
    public static Task WriteAsync(string path, string text, CancellationToken cancellationToken) =>
        Task.Run(() => File.WriteAllText(path, text), cancellationToken).WaitAsync(Patience.Limit, cancellationToken);
}
