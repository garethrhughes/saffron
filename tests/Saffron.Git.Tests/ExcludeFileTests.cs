using System.Diagnostics;
using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Infosec F-2 (feature 0005, section 3.4, step 2): the user's <c>info/exclude</c> is copied into the store only when it
/// is a regular file within the bound. Anything else there (a FIFO, a link, a device, a file over the bound) is "the
/// user has none": it is not opened for its content, cannot block a capture and is never copied.
/// </summary>
// Needs the host: the real git, which Saffron refuses where its files are not root's, as in the sandbox's user namespace. The sandboxed check in .saffron/commands.yml leaves it out
// (-trait- Category=Host); CI runs it.
[Trait("Category", "Host")]
public sealed class ExcludeFileTests : IDisposable
{
    private const int TestTimeoutMilliseconds = 30_000;

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private string Checkout()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, "notes.private"), "mine\n");
        return repository;
    }

    private static string StoreExclude(SnapshotPlace place) => Path.Combine(place.StoreDirectory, "info", "exclude");

    [Fact(Timeout = TestTimeoutMilliseconds)]
    public async Task A_fifo_where_the_exclude_file_was_does_not_block_a_capture()
    {
        string repository = Checkout();
        string exclude = Path.Combine(repository, ".git", "info", "exclude");
        File.WriteAllText(exclude, "*.private\n");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        TreeCapture first = await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);
        File.Delete(exclude);
        Run("mkfifo", exclude);
        try
        {
            // The capture runs off this thread: were it to block in an open, the wait below still ends.
            Task<TreeCapture> capture = Task.Run(() => tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
            TreeCapture second = await capture.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            _sandbox.PathsOf(place, first.Tree).ShouldBe(["README.md"]);
            _sandbox.PathsOf(place, second.Tree).ShouldBe(["README.md", "notes.private"]);
            File.Exists(StoreExclude(place)).ShouldBeFalse();
        }
        finally
        {
            // Whatever is blocked reading the FIFO is let go: a writer opens it and closes it.
            Run("timeout", "0.5", "sh", "-c", ": > \"$1\"", "sh", exclude);
        }
    }

    [Fact]
    public async Task A_link_where_the_exclude_file_was_is_not_followed_and_its_target_is_not_copied()
    {
        string repository = Checkout();
        string secret = _sandbox.Combine("id_key");
        File.WriteAllText(secret, "*.private\n-----BEGIN PRIVATE KEY-----\n");
        string exclude = Path.Combine(repository, ".git", "info", "exclude");
        File.Delete(exclude);
        File.CreateSymbolicLink(exclude, secret);
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);

        TreeCapture capture = await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);

        File.Exists(StoreExclude(place)).ShouldBeFalse();
        Directory.EnumerateFiles(_sandbox.Combine("data"), "*", SearchOption.AllDirectories)
            .Where(file => new FileInfo(file).Length < 4096 && File.ReadAllText(file).Contains("PRIVATE KEY", StringComparison.Ordinal)).ShouldBeEmpty();
        _sandbox.PathsOf(place, capture.Tree).ShouldBe(["README.md", "notes.private"]);
    }

    [Fact(Timeout = TestTimeoutMilliseconds)]
    public async Task A_device_or_a_file_over_the_bound_is_the_user_having_none_and_fails_no_capture()
    {
        string repository = Checkout();
        string exclude = Path.Combine(repository, ".git", "info", "exclude");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { MostExcludeBytes = 64 });
        SnapshotPlace place = _sandbox.Place(repository);

        File.WriteAllText(exclude, "*.private\n");
        TreeCapture within = await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);
        File.WriteAllText(exclude, "*.private\n" + new string('#', 64));
        TreeCapture over = await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);
        bool copiedWhenOver = File.Exists(StoreExclude(place));
        File.Delete(exclude);
        File.CreateSymbolicLink(exclude, "/dev/zero");
        TreeCapture device = await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);

        _sandbox.PathsOf(place, within.Tree).ShouldBe(["README.md"]);
        _sandbox.PathsOf(place, over.Tree).ShouldBe(["README.md", "notes.private"]);
        copiedWhenOver.ShouldBeFalse();
        device.Tree.ShouldBe(over.Tree);
    }

    [Fact]
    public async Task An_exclude_file_that_is_there_and_not_honoured_is_said_in_the_log_by_the_threads_id_alone()
    {
        // Review round 2, G-3: X2d-R4 was silent. One fixed warning a capture, with the thread's id and nothing of the file.
        string repository = Checkout();
        string exclude = Path.Combine(repository, ".git", "info", "exclude");
        string elsewhere = _sandbox.Combine("canary-shared-ignore");
        File.WriteAllText(elsewhere, "*.private\n");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { MostExcludeBytes = 64 });
        SnapshotPlace place = _sandbox.Place(repository, thread: "thread-7");
        int Said() => _sandbox.Logger.Lines.Count(line => line.Id.Id == 6010);

        File.WriteAllText(exclude, "*.private\n");
        await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);
        int honoured = Said();
        File.Delete(exclude);
        await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);
        int absent = Said();
        File.CreateSymbolicLink(exclude, elsewhere);
        await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);
        int linked = Said();
        File.Delete(exclude);
        File.WriteAllText(exclude, new string('#', 65));
        await tool.CaptureTreeAsync(place, TestContext.Current.CancellationToken);
        int oversize = Said();

        (honoured, absent, linked, oversize).ShouldBe((0, 0, 1, 2));
        string[] said = [.. _sandbox.Logger.Lines.Where(line => line.Id.Id == 6010).Select(line => line.Text)];
        said.ShouldAllBe(text => text.Contains("thread-7", StringComparison.Ordinal));
        _sandbox.Logger.Lines.ShouldAllBe(line => !line.Text.Contains("canary-shared-ignore", StringComparison.Ordinal) && !line.Text.Contains(exclude, StringComparison.Ordinal));
    }

    private static void Run(string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program) { UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        process.WaitForExit(TimeSpan.FromSeconds(10)).ShouldBeTrue();
    }
}
