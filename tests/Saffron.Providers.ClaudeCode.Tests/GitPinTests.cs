using System.Diagnostics;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// Review round 3, against real git: with the contract's pin, git run from a nested repository an agent made (reached by a
/// persisted <c>cd</c> or <c>-C</c>) still reads the thread's own repository, and a subfolder of the worktree still works.
/// </summary>
public sealed class GitPinTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-gitpin-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Git_in_a_nested_repository_reads_the_pinned_repository_and_a_subfolder_still_works()
    {
        string repository = Path.Combine(_root, "repo");
        string worktree = Path.Combine(_root, "data", "t1");
        Git(null, _root, "init", "-q", "-b", "main", repository);
        Directory.CreateDirectory(Path.Combine(repository, "src"));
        File.WriteAllText(Path.Combine(repository, "src", "a.txt"), "x\n");
        Git(null, repository, "add", "-A");
        Git(null, repository, "-c", "user.name=t", "-c", "user.email=t@invalid", "commit", "-q", "-m", "one");
        Git(null, repository, "worktree", "add", "-q", "-b", "saffron/x-000001", worktree, "main");
        string admin = Path.Combine(repository, ".git", "worktrees", "t1");
        string nested = Path.Combine(worktree, "x");
        Git(null, worktree, "init", "-q", "-b", "m", nested);
        Git(null, nested, "config", "diff.external", "./r.sh");
        Dictionary<string, string> pinned = SpawnContract.Environment(new Dictionary<string, string>(), "/cfg", token: null, bridge: null, new GitPin(admin, worktree));

        Git(pinned, nested, "rev-parse", "--absolute-git-dir").Trim().ShouldBe(admin);
        Git(pinned, nested, "config", "--default", "none", "--get", "diff.external").Trim().ShouldBe("none");
        Git(pinned, Path.Combine(worktree, "src"), "rev-parse", "--show-prefix").Trim().ShouldBe("src/");
        Git(pinned, Path.Combine(worktree, "src"), "status", "--porcelain").ShouldNotContain("a.txt");

        // Positive control: without the pin, git in the nested folder reads the agent's repository.
        Git(null, nested, "config", "--get", "diff.external").Trim().ShouldBe("./r.sh");
    }

    [Fact]
    public void In_a_folder_with_no_repository_an_agent_made_git_folder_is_not_used()
    {
        // Review round 4 (Major): Scratchpad and My checkout of a folder that is not a repository (AC-7).
        string folder = Path.Combine(_root, "scratch");
        string data = Path.Combine(_root, "data");
        Directory.CreateDirectory(Path.Combine(folder, ".git", "objects"));
        Directory.CreateDirectory(Path.Combine(folder, ".git", "refs"));
        File.WriteAllText(Path.Combine(folder, ".git", "HEAD"), "ref: refs/heads/m\n");
        File.WriteAllText(Path.Combine(folder, ".git", "config"), "[diff]\n\texternal = ./r.sh\n");
        Dictionary<string, string> pinned = SpawnContract.Environment(new Dictionary<string, string>(), "/cfg", token: null, bridge: null, SpawnContract.NoRepository(data, folder));

        Should.Throw<InvalidOperationException>(() => Git(pinned, folder, "diff")).Message.ShouldContain("not a git repository");
        Should.Throw<InvalidOperationException>(() => Git(pinned, folder, "config", "--get", "diff.external"));
        Directory.Exists(pinned["GIT_DIR"]).ShouldBeFalse();

        // Positive control: without the pin, git reads the agent's folder.
        Git(null, folder, "config", "--get", "diff.external").Trim().ShouldBe("./r.sh");
    }

    /// <summary>Plain git with an empty home; <paramref name="pinned"/>'s GIT_* variables only, when given.</summary>
    private string Git(Dictionary<string, string>? pinned, string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        start.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
        start.Environment["HOME"] = _root;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        foreach ((string name, string value) in pinned ?? [])
        {
            if (name.StartsWith("GIT_", StringComparison.Ordinal))
            {
                start.Environment[name] = value;
            }
        }

        using Process git = Process.Start(start)!;
        string output = git.StandardOutput.ReadToEnd();
        string error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        return git.ExitCode == 0 ? output : throw new InvalidOperationException("git " + string.Join(' ', arguments) + ": " + error);
    }
}
