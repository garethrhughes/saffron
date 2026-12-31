using System.Diagnostics;

namespace Saffron.Core.Tests.Permissions;

/// <summary>A folder of a test's own, with a repository in it, whose commands see none of the user's git settings.</summary>
internal sealed class StandInFolder : IDisposable
{
    public StandInFolder()
    {
        Root = Directory.CreateTempSubdirectory("saffron-git-").FullName;
        Repository = Path.Combine(Root, "r");
        Home = Path.Combine(Root, "home");
        _ = Directory.CreateDirectory(Repository);
        _ = Directory.CreateDirectory(Home);
        File.WriteAllText(Path.Combine(Repository, "a.txt"), "pat\n");
        foreach (string[] arguments in (string[][])[["init", "-q", "-b", "main"], ["add", "a.txt"], ["-c", "user.name=t", "-c", "user.email=t@t", "commit", "-qm", "one"]])
        {
            (int code, string said) = Run("git", arguments);
            if (code != 0)
            {
                throw new InvalidOperationException("git " + arguments[0] + " failed: " + said);
            }
        }
    }

    public string Root { get; }

    public string Repository { get; }

    public string Home { get; }

    /// <summary>How <paramref name="program"/> ended and all it printed, run in the repository with an empty input and <see cref="Home"/> as its home.</summary>
    public (int Code, string Said) Run(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment = null)
    {
        ProcessStartInfo start = new(program, arguments) { WorkingDirectory = Repository, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/local/bin:/usr/bin:/bin";
        start.Environment["HOME"] = Home;
        start.Environment["LC_ALL"] = "C";
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CEILING_DIRECTORIES"] = Root;
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        string said = output + errors.GetAwaiter().GetResult();
        process.WaitForExit();
        return (process.ExitCode, said);
    }

    /// <summary>
    /// Makes a program of <paramref name="text"/> at <paramref name="path"/>. Another process writes it: while this one held it open, a program started by a test beside
    /// this one could be given the open file too, and Linux runs no file that is open for writing ("Text file busy").
    /// </summary>
    public void Program(string path, string text)
    {
        string source = Path.Combine(Root, "program.txt");
        File.WriteAllText(source, text);
        (int code, string said) = Run("install", ["-m", "755", source, path]);
        if (code != 0)
        {
            throw new InvalidOperationException("install failed: " + said);
        }
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
