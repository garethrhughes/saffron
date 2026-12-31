using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0051, AC-2, AC-3 and AC-33 test 5: the last commit's file names, whole or not at all, and never from the index.</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class CommittedPathsTests : IDisposable
{
    private const int Plenty = 1024 * 1024;

    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private readonly GitSandbox _sandbox = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public async Task The_last_commits_files_are_listed_and_not_what_was_added_since()
    {
        string repository = Filled("b/package.json", "a/x.csproj", "top.txt");
        File.WriteAllText(Path.Combine(repository, "staged.txt"), "x");
        _sandbox.Git(repository, "add", "staged.txt");
        GitTool tool = await _sandbox.ToolAsync();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(await FactsAsync(tool, repository), Plenty, Long, Token);

        listed.State.ShouldBe(CommittedPathsState.Listed);
        listed.Paths.ShouldBe(["README.md", "a/x.csproj", "b/package.json", "top.txt"]);
        listed.NotText.ShouldBe(0);
    }

    [Fact]
    public async Task Only_the_opened_folders_files_are_listed_by_their_names_in_it()
    {
        string repository = Filled("apps/[x]*/web/package.json", "apps/other/package.json");
        GitTool tool = await _sandbox.ToolAsync();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(await FactsAsync(tool, Path.Combine(repository, "apps", "[x]*")), Plenty, Long, Token);

        listed.Paths.ShouldBe(["web/package.json"]);
    }

    [Fact]
    public async Task One_git_command_lists_them_with_no_fetch_and_the_index_is_not_read()
    {
        string repository = Filled("a/package.json");
        List<(IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment)> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, environment) => started.Add((arguments, environment)) });
        RepositoryFacts facts = await FactsAsync(tool, repository);
        File.WriteAllText(Path.Combine(repository, ".git", "index"), "not an index");
        started.Clear();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(facts, Plenty, Long, Token);

        listed.Paths.ShouldBe(["README.md", "a/package.json"]);
        (IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment) = started.ShouldHaveSingleItem();
        arguments.ShouldBe(["--no-pager", "--git-dir=" + facts.GitDirectory, "ls-tree", "-r", "-z", "--name-only", "--full-tree", "--end-of-options", "HEAD"]);
        environment["GIT_NO_LAZY_FETCH"].ShouldBe("1");
        environment["GIT_CONFIG_COUNT"].ShouldBe(GitEnvironment.FixedPairs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_list_over_the_most_bytes_gives_no_name()
    {
        string repository = Filled("a/package.json", "b/package.json");
        GitTool tool = await _sandbox.ToolAsync();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(await FactsAsync(tool, repository), mostBytes: 12, Long, Token);

        (listed.State, listed.Paths.Count).ShouldBe((CommittedPathsState.Cut, 0));
    }

    [Fact]
    public async Task A_list_that_is_late_gives_no_name()
    {
        string repository = Filled("a/package.json");
        string real = ExecutableSearch.Find("git", _sandbox.PathValue)!;
        string script = _sandbox.Combine("bin", "git");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);

        // The listing never ends by itself, so only the limit under test can end it.
        GitSandbox.WriteExecutable(script, $"#!/bin/sh\ncase \" $* \" in *\" ls-tree \"*) exec sleep 300;; esac\nexec '{real}' \"$@\"\n");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { FindExecutable = (_, _) => script, ReadFirstBytes = _ => [0x7F, (byte)'E', (byte)'L', (byte)'F'] });

        CommittedPaths listed = await tool.ListCommittedPathsAsync(await FactsAsync(tool, repository), Plenty, TimeSpan.FromMilliseconds(1), Token);

        (listed.State, listed.Paths.Count).ShouldBe((CommittedPathsState.Late, 0));
    }

    [Fact]
    public async Task With_no_commit_there_is_nothing_to_list()
    {
        string folder = _sandbox.Combine("empty");
        Directory.CreateDirectory(folder);
        _sandbox.Git(folder, "init", "-q", "-b", "main");
        GitTool tool = await _sandbox.ToolAsync();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(
            new RepositoryFacts(folder, Path.Combine(folder, ".git"), Path.Combine(folder, ".git"), string.Empty, "main", null), Plenty, Long, Token);

        listed.State.ShouldBe(CommittedPathsState.NoCommit);
    }

    [Fact]
    public async Task A_name_that_is_not_text_is_dropped_and_counted()
    {
        string repository = Filled("a/package.json");
        string blob = _sandbox.Git(repository, "rev-parse", "HEAD:README.md").Trim();
        string list = _sandbox.Combine("tree");

        // The name's bytes are written to a file and piped in by git's own reader: a string can't hold them.
        File.WriteAllBytes(list, [.. System.Text.Encoding.ASCII.GetBytes("100644 blob " + blob + "\tb"), 0xFF, (byte)'\n', .. System.Text.Encoding.ASCII.GetBytes("100644 blob " + blob + "\tz\n")]);
        string tree = MakeTree(repository, list);
        string commit = _sandbox.Git(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit-tree", "-m", "x", tree).Trim();
        _sandbox.Git(repository, "update-ref", "HEAD", commit);
        GitTool tool = await _sandbox.ToolAsync();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(await FactsAsync(tool, repository), Plenty, Long, Token);

        listed.Paths.ShouldBe(["z"]);
        listed.NotText.ShouldBe(1);
    }

    [Fact]
    public async Task A_submodules_files_are_not_listed()
    {
        string inner = _sandbox.Repository("inner");
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", inner, "sub");
        _sandbox.Commit(repository, "sub");
        GitTool tool = await _sandbox.ToolAsync();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(await FactsAsync(tool, repository), Plenty, Long, Token);

        listed.Paths.ShouldBe([".gitmodules", "README.md", "sub"]);
    }

    [Fact]
    public async Task A_partial_clone_with_a_missing_tree_fails_and_fetches_nothing()
    {
        string source = Filled("a/package.json");
        _sandbox.Git(source, "config", "uploadpack.allowFilter", "true");
        _sandbox.Git(source, "config", "uploadpack.allowAnySHA1InWant", "true");
        string clone = _sandbox.Combine("partial");
        _sandbox.Git(_sandbox.Root, "-c", "protocol.file.allow=always", "clone", "-q", "--no-checkout", "--filter=tree:0", "file://" + source, clone);
        string missing = _sandbox.Git(source, "rev-parse", "HEAD^{tree}").Trim();
        GitTool tool = await _sandbox.ToolAsync();

        CommittedPaths listed = await tool.ListCommittedPathsAsync(
            new RepositoryFacts(clone, Path.Combine(clone, ".git"), Path.Combine(clone, ".git"), string.Empty, "main", null), Plenty, Long, Token);

        (listed.State, listed.Paths.Count).ShouldBe((CommittedPathsState.Failed, 0));
        _sandbox.PlainGitWith(new Dictionary<string, string> { ["GIT_NO_LAZY_FETCH"] = "1" }, clone, "cat-file", "-e", missing).Exit.ShouldNotBe(0);
    }

    [Fact]
    public async Task Another_command_on_the_index_is_still_refused()
    {
        List<IReadOnlyList<string>> started = [];
        GitOptions options = new() { PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = _sandbox.PathValue }, Starting = (arguments, _) => started.Add(arguments) };
        GitRunner runner = new(options, _sandbox.Logger);

        GitRun run = await runner.RunAsync("git", "listing", ["--no-pager", "ls-files", "-z"], readOnly: true, [], Long, Token);

        (run.Succeeded, started.Count).ShouldBe((false, 0));
    }

    [Fact]
    public async Task No_name_is_logged()
    {
        string repository = Filled("marked-folder/package.json");
        GitTool tool = await _sandbox.ToolAsync();
        await tool.ListCommittedPathsAsync(await FactsAsync(tool, repository), Plenty, Long, Token);

        _sandbox.Logger.Lines.ShouldNotBeEmpty();
        _sandbox.Logger.Lines.ShouldAllBe(line => !line.Text.Contains("marked-folder"));
    }

    private static async Task<RepositoryFacts> FactsAsync(GitTool tool, string folder) => (await tool.ProbeAsync(folder, Token)).ShouldBeOfType<Repository>().Facts;

    private string Filled(params string[] files)
    {
        string repository = _sandbox.Repository();
        foreach (string file in files)
        {
            string path = Path.Combine(repository, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }

        _sandbox.Commit(repository, "files");
        return repository;
    }

    /// <summary>Plain <c>git mktree</c> fed from a file.</summary>
    private string MakeTree(string repository, string list)
    {
        System.Diagnostics.ProcessStartInfo start = new("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in (string[])["-c", "exec git -C \"$0\" mktree < \"$1\"", repository, list])
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["HOME"] = _sandbox.Home;
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        Task<string> errors = process.StandardError.ReadToEndAsync();
        string tree = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();

        // It once gave nothing in a full run and passed alone (2026-12-31): say what git said, rather than fail later without it.
        process.ExitCode.ShouldBe(0, errors.GetAwaiter().GetResult());
        tree.ShouldNotBeEmpty(errors.GetAwaiter().GetResult());
        return tree;
    }
}
