using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Infosec F-4 (feature 0005, section 3.2; V2d-18): a snapshot is the same whatever the user's own git configuration
/// says about how a changed file is noticed. A call on a store reads neither the global nor the system configuration;
/// the one global key kept on purpose, the user's ignore file, is read by Saffron's scan and handed over as a pair.
/// </summary>
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class UserConfigurationTests : IDisposable
{
    private static readonly DateTime Earlier = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    /// <summary>
    /// Two committed files whose times are well before the index's, so git trusts their stat data: were they written in
    /// the index's own second git would compare content whatever the configuration says, and no test here could fail.
    /// </summary>
    private string QuietCheckout(string globalConfig)
    {
        string repository = _sandbox.Combine("repo");
        Directory.CreateDirectory(repository);
        _sandbox.Git(repository, "init", "-q", "-b", "main");
        foreach (string name in new[] { "a.txt", "b.txt" })
        {
            File.WriteAllText(Path.Combine(repository, name), "one\ntwo\n");
            File.SetLastWriteTimeUtc(Path.Combine(repository, name), Earlier);
        }

        _sandbox.Commit(repository, "c1");
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), globalConfig);
        return repository;
    }

    [Theory]
    [InlineData("checkStat = minimal")]
    [InlineData("trustctime = false")]
    public async Task An_edit_of_the_same_length_with_its_old_time_put_back_is_recorded(string key)
    {
        string repository = QuietCheckout("[core]\n\t" + key + "\n");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        TreeCapture first = await tool.CaptureTreeAsync(place, Token);

        // The same length and the same modification time: only the status-change time tells, which the key switches off.
        // Git compares that time in whole seconds, so the edit is made in a later second than the commit. Kept on purpose
        // (issue #19): the status-change time is the one stat field left to tell the edit (the size is kept and the
        // modification time put back on purpose, and a new inode would let git see the edit under the user's key too).
        // No call can set it; the kernel stamps it from the wall clock, so a real second must pass between the two.
        await Task.Delay(TimeSpan.FromSeconds(1.1), Token);
        File.WriteAllText(Path.Combine(repository, "a.txt"), "ONE\ntwo\n");
        File.SetLastWriteTimeUtc(Path.Combine(repository, "a.txt"), Earlier);
        TreeCapture second = await tool.CaptureTreeAsync(place, Token);

        second.Tree.ShouldNotBe(first.Tree);
        _sandbox.TreeOf(place, second.Tree).ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "a.txt")) + " a.txt");
    }

    [Fact]
    public async Task A_second_edit_is_recorded_when_the_user_tells_git_to_assume_files_unchanged()
    {
        string repository = QuietCheckout("[core]\n\tignoreStat = true\n");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);

        // With the key, the entry the first capture updates is marked "assume unchanged" and never looked at again.
        File.WriteAllText(Path.Combine(repository, "a.txt"), "first edit\n");
        await tool.CaptureTreeAsync(place, Token);
        File.WriteAllText(Path.Combine(repository, "a.txt"), "second edit, longer\n");
        TreeCapture second = await tool.CaptureTreeAsync(place, Token);

        _sandbox.TreeOf(place, second.Tree).ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "a.txt")) + " a.txt");
    }

    // A guard for another git, not a proof of the fix (review round 2, N7): on git 2.53.0 this passes with the user's
    // configuration read too (V2d-18: the status-change time moves and the new mode is recorded either way), so today
    // it cannot fail. Kept because the key is one that could lose a change on a git that reads it differently.
    [Fact]
    public async Task A_file_made_executable_is_recorded_when_the_user_tells_git_to_ignore_modes()
    {
        string repository = QuietCheckout("[core]\n\tfileMode = false\n");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        await tool.CaptureTreeAsync(place, Token);

        File.SetUnixFileMode(Path.Combine(repository, "b.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        TreeCapture second = await tool.CaptureTreeAsync(place, Token);

        _sandbox.TreeOf(place, second.Tree).ShouldContain("100755 " + _sandbox.BlobIdOf(Path.Combine(repository, "b.txt")) + " b.txt");
    }

    // As the test above: it passes on git 2.53.0 before the fix as after, so today it cannot fail (N7). A guard only.
    [Fact]
    public async Task A_file_replaced_by_a_link_is_recorded_as_a_link_when_the_user_tells_git_there_are_no_links()
    {
        string repository = QuietCheckout("[core]\n\tsymlinks = false\n");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        await tool.CaptureTreeAsync(place, Token);

        File.Delete(Path.Combine(repository, "b.txt"));
        File.CreateSymbolicLink(Path.Combine(repository, "b.txt"), "a.txt");
        TreeCapture second = await tool.CaptureTreeAsync(place, Token);

        _sandbox.TreeOf(place, second.Tree).Single(line => line.EndsWith(" b.txt", StringComparison.Ordinal)).ShouldStartWith("120000 ");
    }

    [Theory]
    [InlineData("~/my-ignore")]
    [InlineData("absolute")]
    public async Task The_users_own_global_ignore_file_still_applies(string written)
    {
        string ignore = Path.Combine(_sandbox.Home, "my-ignore");
        File.WriteAllText(ignore, "*.mine\n");
        string repository = QuietCheckout("[core]\n\texcludesFile = " + (written == "absolute" ? ignore : written) + "\n");
        File.WriteAllText(Path.Combine(repository, "notes.mine"), "ignored by the user\n");
        File.WriteAllText(Path.Combine(repository, "notes.txt"), "not ignored\n");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);

        TreeCapture capture = await tool.CaptureTreeAsync(place, Token);

        _sandbox.PathsOf(place, capture.Tree).ShouldBe(["a.txt", "b.txt", "notes.txt"]);
    }

    [Fact]
    public async Task The_default_global_ignore_file_still_applies()
    {
        // With no core.excludesFile git reads $HOME/.config/git/ignore, which is found from HOME and not from a config file.
        string repository = QuietCheckout("[user]\n\tname = someone\n");
        Directory.CreateDirectory(Path.Combine(_sandbox.Home, ".config", "git"));
        File.WriteAllText(Path.Combine(_sandbox.Home, ".config", "git", "ignore"), "*.mine\n");
        File.WriteAllText(Path.Combine(repository, "notes.mine"), "ignored by the user\n");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);

        TreeCapture capture = await tool.CaptureTreeAsync(place, Token);

        _sandbox.PathsOf(place, capture.Tree).ShouldBe(["a.txt", "b.txt"]);
    }

    [Fact]
    public async Task No_call_on_a_store_reads_the_users_or_the_systems_configuration()
    {
        string repository = QuietCheckout("[core]\n\texcludesFile = ~/my-ignore\n");
        List<(string Subcommand, IReadOnlyDictionary<string, string> Environment)> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, environment) => started.Add((GitCommands.Subcommand(arguments) ?? string.Empty, environment)) });
        SnapshotPlace place = _sandbox.Place(repository);
        started.Clear();

        (_, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);
        File.WriteAllText(Path.Combine(repository, "a.txt"), "changed\n");
        (_, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);
        ChangeList list = await tool.ListChangesAsync(place, first, second, 10, Token);
        await tool.ReadPatchAsync(place, first, second, list.Entries.Single(), new DiffLimits(1 << 20, 1000, 1 << 20), Token);

        // Every call but the scans (which read configuration as facts and run nothing) and the one that reads the user's HEAD.
        List<(string Subcommand, IReadOnlyDictionary<string, string> Environment)> onStore = [.. started.Where(call => call.Subcommand is not ("config" or "rev-parse"))];
        onStore.Select(call => call.Subcommand).Distinct().Order(StringComparer.Ordinal).ShouldBe(
            ["cat-file", "commit-tree", "diff-files", "diff-tree", "init", "ls-files", "update-index", "update-ref", "write-tree"]);
        onStore.ShouldAllBe(call => call.Environment["GIT_CONFIG_GLOBAL"] == "/dev/null" && call.Environment["GIT_CONFIG_NOSYSTEM"] == "1");
    }
}
