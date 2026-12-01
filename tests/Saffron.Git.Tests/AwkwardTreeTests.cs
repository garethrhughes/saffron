using System.Diagnostics;
using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0005, section 4 against real git: the awkward trees. Saffron looks at every path before git is handed it
/// (section 3.4, step 6), the bounds of O-8, and what a git that died leaves behind (Z2d-2).
/// </summary>
public sealed class AwkwardTreeTests : IDisposable
{
    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    /// <summary>Three committed files: <c>README.md</c>, <c>b.txt</c> and <c>src/a.txt</c>.</summary>
    private string Checkout(string name = "repo")
    {
        string repository = _sandbox.Repository(name);
        Directory.CreateDirectory(Path.Combine(repository, "src"));
        File.WriteAllText(Path.Combine(repository, "src", "a.txt"), "one\ntwo\n");
        File.WriteAllText(Path.Combine(repository, "b.txt"), "keep\n");
        _sandbox.Commit(repository, "files");
        return repository;
    }

    [Fact]
    public async Task A_file_over_the_snapshot_bound_is_skipped_and_counted()
    {
        string repository = Checkout();
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { MostSnapshotFileBytes = 1000 });
        SnapshotPlace place = _sandbox.Place(repository);
        (TreeCapture baseline, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);
        string before = _sandbox.BlobIdOf(Path.Combine(repository, "b.txt"));

        // A tracked file that grew past the bound, a new one past it, and one exactly on it.
        File.WriteAllText(Path.Combine(repository, "b.txt"), new string('x', 1001));
        File.WriteAllText(Path.Combine(repository, "huge.bin"), new string('y', 5000));
        File.WriteAllText(Path.Combine(repository, "just-fits.txt"), new string('z', 1000));
        (TreeCapture capture, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);

        baseline.Skips.ShouldBe(SnapshotSkips.None);
        capture.Skips.ShouldBe(new SnapshotSkips(TooLarge: 2, Nested: 0, Other: 0));
        _sandbox.PathsOf(place, second).ShouldBe(["README.md", "b.txt", "just-fits.txt", "src/a.txt"]);

        // The index keeps what it had for the tracked one.
        _sandbox.TreeOf(place, second).ShouldContain("100644 " + before + " b.txt");
    }

    [Fact]
    public async Task More_new_files_or_more_data_than_the_bounds_fails_the_capture()
    {
        string repository = Checkout();
        for (int index = 0; index < 4; index++)
        {
            File.WriteAllText(Path.Combine(repository, $"new-{index}.txt"), new string('n', 100));
        }

        SnapshotPlace place = _sandbox.Place(repository);
        GitTool fewPaths = await _sandbox.ToolAsync(change: options => options with { MostSnapshotPaths = 3 });
        GitTool fewBytes = await _sandbox.ToolAsync(change: options => options with { MostSnapshotBytes = 399 });
        GitTool shortList = await _sandbox.ToolAsync(change: options => options with { MostListOutputBytes = 20 });
        GitTool enough = await _sandbox.ToolAsync(change: options => options with { MostSnapshotPaths = 4, MostSnapshotBytes = 400 });

        (await Should.ThrowAsync<GitOperationException>(() => fewPaths.CaptureTreeAsync(place, Token))).Code.ShouldBe(SnapshotCodes.TooManyFiles);
        (await Should.ThrowAsync<GitOperationException>(() => fewBytes.CaptureTreeAsync(place, Token))).Code.ShouldBe(SnapshotCodes.TooMuchData);
        (await Should.ThrowAsync<GitOperationException>(() => shortList.CaptureTreeAsync(place, Token))).Code.ShouldBe(SnapshotCodes.TooManyFiles);

        // Nothing of the failed captures was written; the same tree within the bounds is recorded whole.
        TreeCapture capture = await enough.CaptureTreeAsync(place, Token);
        _sandbox.PathsOf(place, capture.Tree).ShouldBe(["README.md", "b.txt", "new-0.txt", "new-1.txt", "new-2.txt", "new-3.txt", "src/a.txt"]);
    }

    [Fact]
    public async Task A_tracked_path_that_is_no_longer_a_file_leaves_the_snapshot()
    {
        string repository = Checkout();
        File.WriteAllText(Path.Combine(repository, "gone.txt"), "x\n");
        File.WriteAllText(Path.Combine(repository, "pipe"), "x\n");
        Directory.CreateDirectory(Path.Combine(repository, "lib"));
        File.WriteAllText(Path.Combine(repository, "lib", "inner.txt"), "x\n");
        _sandbox.Commit(repository, "more");
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        (_, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);

        // Deleted; a file that became a folder; a folder that became a file; a file that became a FIFO.
        File.Delete(Path.Combine(repository, "gone.txt"));
        File.Delete(Path.Combine(repository, "b.txt"));
        Directory.CreateDirectory(Path.Combine(repository, "b.txt"));
        File.WriteAllText(Path.Combine(repository, "b.txt", "x"), "inside\n");
        Directory.Delete(Path.Combine(repository, "lib"), recursive: true);
        File.WriteAllText(Path.Combine(repository, "lib"), "now a file\n");
        File.Delete(Path.Combine(repository, "pipe"));
        MakeFifo(Path.Combine(repository, "pipe"));
        MakeFifo(Path.Combine(repository, "untracked-pipe"));
        (TreeCapture capture, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);

        _sandbox.PathsOf(place, first).ShouldBe(["README.md", "b.txt", "gone.txt", "lib/inner.txt", "pipe", "src/a.txt"]);
        _sandbox.PathsOf(place, second).ShouldBe(["README.md", "b.txt/x", "lib", "src/a.txt"]);

        // Git never names an untracked FIFO, so it is not counted (V2d-6); a tracked path that became one is just gone.
        capture.Skips.ShouldBe(SnapshotSkips.None);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_is_counted_and_does_not_fail_the_snapshot()
    {
        Assert.SkipWhen(Environment.UserName == "root", "Root can read every file.");
        string repository = Checkout();
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        (_, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);
        string before = _sandbox.BlobIdOf(Path.Combine(repository, "b.txt"));

        File.WriteAllText(Path.Combine(repository, "b.txt"), "changed and locked\n");
        File.SetUnixFileMode(Path.Combine(repository, "b.txt"), UnixFileMode.None);
        File.WriteAllText(Path.Combine(repository, "secret.txt"), "locked\n");
        File.SetUnixFileMode(Path.Combine(repository, "secret.txt"), UnixFileMode.None);
        File.WriteAllText(Path.Combine(repository, "open.txt"), "readable\n");
        (TreeCapture capture, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);

        capture.Skips.ShouldBe(new SnapshotSkips(TooLarge: 0, Nested: 0, Other: 2));
        _sandbox.PathsOf(place, second).ShouldBe(["README.md", "b.txt", "open.txt", "src/a.txt"]);
        _sandbox.TreeOf(place, second).ShouldContain("100644 " + before + " b.txt");
    }

    [Fact]
    public async Task Odd_file_names_are_recorded_as_they_are_and_one_that_is_not_utf8_is_counted()
    {
        string repository = Checkout();
        string[] names = ["with space.txt", "quo\"te.txt", "new\nline.txt", "tab\there.txt", "-leading-dash", "--output=x", ":(glob)*", "*.txt", "héllo-ünï.txt", "back\\slash", "[a]"];
        foreach (string name in names)
        {
            File.WriteAllText(Path.Combine(repository, name), name + "\n");
        }

        // A name with a byte that is not UTF-8: .NET cannot write one, a shell can.
        Run("/bin/sh", "-c", "printf 'x\\n' > \"$1/$(printf 'bad\\377name')\"", "sh", repository);
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);

        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        // .NET cannot delete it either: gone before the sandbox is.
        Run("/bin/sh", "-c", "rm \"$1\"/bad*name", "sh", repository);
        capture.Skips.ShouldBe(new SnapshotSkips(TooLarge: 0, Nested: 0, Other: 1));
        _sandbox.PathsOf(place, commit).ShouldBe([.. names.Concat(["README.md", "b.txt", "src/a.txt"]).Order(StringComparer.Ordinal)], ignoreOrder: true);
        foreach (string name in names)
        {
            _sandbox.TreeOf(place, commit).ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(repository, name)) + " " + name);
        }

        // Each odd name goes too when its file does: the names travel to git on standard input, never as arguments.
        foreach (string name in names)
        {
            File.Delete(Path.Combine(repository, name));
        }

        (_, string after) = await GitSandbox.SnapshotAsync(tool, place, 1, commit);
        _sandbox.PathsOf(place, after).ShouldBe(["README.md", "b.txt", "src/a.txt"]);
    }

    [Fact]
    public async Task Git_ended_by_a_signal_is_retried_once_after_what_it_left_is_swept()
    {
        string repository = Checkout();
        SnapshotPlace place = _sandbox.Place(repository);
        string flags = _sandbox.Combine("die");
        Directory.CreateDirectory(flags);
        GitTool tool = await DyingToolAsync(flags, place);
        (_, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);

        // Once: the retry sweeps the lock and the temporary object the dead git left, and the snapshot is written.
        File.WriteAllText(Path.Combine(repository, "b.txt"), "changed under a dying git\n");
        File.WriteAllText(Path.Combine(flags, "1"), string.Empty);
        (TreeCapture capture, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);

        _sandbox.TreeOf(place, second).ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "b.txt")) + " b.txt");
        File.Exists(place.IndexFile + ".lock").ShouldBeFalse();
        File.Exists(Path.Combine(place.StoreDirectory, "objects", "aa", "tmp_obj_left")).ShouldBeFalse();
        File.Exists(Path.Combine(place.StoreDirectory, "objects", "pack", "tmp_pack_left")).ShouldBeFalse();
        Directory.GetFiles(flags).ShouldBeEmpty();

        // Twice running: the snapshot fails as a tree that is changing, and the next capture works again.
        File.WriteAllText(Path.Combine(repository, "b.txt"), "changed again\n");
        File.WriteAllText(Path.Combine(flags, "1"), string.Empty);
        File.WriteAllText(Path.Combine(flags, "2"), string.Empty);
        (await Should.ThrowAsync<GitOperationException>(() => tool.CaptureTreeAsync(place, Token))).Code.ShouldBe(SnapshotCodes.TreeChanging);
        Directory.GetFiles(flags).ShouldBeEmpty();
        TreeCapture later = await tool.CaptureTreeAsync(place, Token);
        later.Tree.ShouldNotBe(capture.Tree);
        later.Seed.ShouldBe(SnapshotSeeds.Kept);
    }

    [Fact]
    public async Task A_stale_lock_in_saffrons_own_folder_is_swept_and_one_in_the_users_is_left()
    {
        string repository = Checkout();
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        (_, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);

        // What a killed git leaves in Saffron's folder (V2d-12), and a lock the user's own git holds on its index.
        string[] left =
        [
            place.IndexFile + ".lock", Path.Combine(place.StoreDirectory, "refs", "saffron", "threads", "t1", "1.lock"), Path.Combine(place.StoreDirectory, "HEAD.lock"),
            Path.Combine(place.StoreDirectory, "objects", "ab", "tmp_obj_AbCdEf"), Path.Combine(place.StoreDirectory, "objects", "pack", "tmp_pack_123456"),
        ];
        foreach (string file in left)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, string.Empty);
        }

        string users = Path.Combine(repository, ".git", "index.lock");
        File.WriteAllText(users, string.Empty);
        File.WriteAllText(Path.Combine(repository, "b.txt"), "changed\n");

        (_, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);

        second.ShouldNotBe(first);
        left.Where(File.Exists).ShouldBeEmpty();
        File.Exists(users).ShouldBeTrue();

        // Positive control: with such a lock in place, git itself refuses.
        File.WriteAllText(place.IndexFile + ".lock", string.Empty);
        (int exit, _, string error) = _sandbox.PlainGitWith(
            new Dictionary<string, string> { ["GIT_INDEX_FILE"] = place.IndexFile }, _sandbox.Root, "--git-dir=" + place.StoreDirectory, "read-tree", "--empty");
        exit.ShouldBe(128);
        error.ShouldContain("index.lock': File exists");
    }

    [Fact]
    public async Task An_object_the_store_borrowed_and_the_repository_lost_is_written_into_the_store()
    {
        // R-044, section 3.4 step 8: the index names a blob only the user's repository held; it goes; write-tree fails,
        // the index is seeded again from HEAD's tree, and the content on disk is stored in the store itself.
        string repository = Checkout();
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace place = _sandbox.Place(repository);
        TreeCapture first = await tool.CaptureTreeAsync(place, Token);
        string blob = _sandbox.BlobIdOf(Path.Combine(repository, "b.txt"));
        string borrowed = Path.Combine(repository, ".git", "objects", blob[..2], blob[2..]);
        File.Exists(borrowed).ShouldBeTrue();
        File.SetUnixFileMode(borrowed, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Delete(borrowed);
        File.WriteAllText(Path.Combine(repository, "new.txt"), "forces a new tree\n");

        TreeCapture second = await tool.CaptureTreeAsync(place, Token);

        second.Seed.ShouldBe(SnapshotSeeds.HeadTree);
        second.Tree.ShouldNotBe(first.Tree);
        File.Exists(Path.Combine(place.StoreDirectory, "objects", blob[..2], blob[2..])).ShouldBeTrue();
        _sandbox.TreeOf(place, second.Tree).ShouldContain("100644 " + blob + " b.txt");
    }

    /// <summary>
    /// Saffron's git as a script in front of the real one: while a flag file is in <paramref name="flags"/>, an
    /// <c>update-index</c> leaves an index lock and temporary object files as a dying git does (V2d-12) and is ended by a
    /// signal. SIGKILL, not the SIGBUS git really dies of: the exit code Saffron reads is the same rule (128 plus the
    /// signal), and the system keeps no crash record of a kill.
    /// </summary>
    private async Task<GitTool> DyingToolAsync(string flags, SnapshotPlace place)
    {
        string real = ExecutableSearch.Find("git", _sandbox.PathValue)!;
        string script = _sandbox.Combine("bin", "git");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, $$"""
            #!/bin/sh
            case " $* " in
              *" update-index "*)
                for flag in '{{flags}}'/*; do
                  if [ -e "$flag" ]; then
                    rm "$flag"
                    : > "$GIT_INDEX_FILE.lock"
                    mkdir -p '{{place.StoreDirectory}}/objects/aa' '{{place.StoreDirectory}}/objects/pack'
                    : > '{{place.StoreDirectory}}/objects/aa/tmp_obj_left'
                    : > '{{place.StoreDirectory}}/objects/pack/tmp_pack_left'
                    kill -KILL $$
                  fi
                  break
                done;;
            esac
            exec '{{real}}' "$@"

            """);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return await _sandbox.ToolAsync(change: options => options with
        {
            FindExecutable = (_, _) => script,
            ReadFirstBytes = _ => [0x7F, (byte)'E', (byte)'L', (byte)'F'],
            TreeChangingRetryDelay = TimeSpan.FromMilliseconds(10),
        });
    }

    private static void MakeFifo(string path) => Run("mkfifo", path);

    private static void Run(string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program) { UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
    }
}
