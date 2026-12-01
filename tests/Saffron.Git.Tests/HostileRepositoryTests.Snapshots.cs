using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0005, AC-5 (sections 3.2, 4 and 8.1): a repository, a tree and a user configuration that name a program in
/// every way V2d-4, 5, 7, 8 and 10 planted. No snapshot and no diff runs any of them; then the user's own git, as a
/// positive control, shows each plant is live.
/// </summary>
public sealed partial class HostileRepositoryTests
{
    [Fact]
    public async Task A_hostile_tree_and_config_run_nothing_in_a_snapshot_or_a_diff()
    {
        string repository = HostileForSnapshots();
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        // After the baseline, hooks in the store's own folder, were anything ever to put one there (V2d-7).
        (TreeCapture capture, string baseline) = await GitSandbox.SnapshotAsync(tool, place, 0, kind: SnapshotKinds.Baseline);
        string storeHooks = Path.Combine(place.StoreDirectory, "hooks");
        Directory.CreateDirectory(storeHooks);
        File.Copy(_sandbox.MarkerScript("store-post-index-change"), Path.Combine(storeHooks, "post-index-change"));
        File.Copy(_sandbox.MarkerScript("store-reference-transaction"), Path.Combine(storeHooks, "reference-transaction"));

        File.WriteAllText(Path.Combine(repository, "notes.txt"), "changed by the agent\n");
        File.WriteAllText(Path.Combine(repository, "added.bin"), "new\n");
        File.Delete(Path.Combine(repository, "README.md"));
        (_, string after) = await GitSandbox.SnapshotAsync(tool, place, 1, baseline);
        ChangeList list = await tool.ListChangesAsync(place, baseline, after, 100, Token);
        foreach (ChangedEntry entry in list.Entries)
        {
            await tool.ReadPatchAsync(place, baseline, after, entry, new DiffLimits(1 << 20, 1000, 1 << 20), Token);
        }

        await tool.WriteSnapshotAsync(place, 2, SnapshotKinds.AfterTurn, capture.Tree, after, DateTimeOffset.UnixEpoch, Token);
        (await tool.PruneSnapshotRefsAsync(place, new HashSet<int> { 0, 1 }, Token)).ShouldBe(1);

        list.Entries.Count.ShouldBe(3);
        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Positive controls, one plant at a time, through the user's own git with the same home.
        // The repository's own config and hooks, and the global filter the tree's attributes name.
        _sandbox.PlainGit(repository, "add", "-A");
        _sandbox.MarkersLeft().ShouldBe(["filter-clean", "repo-fsmonitor", "repo-post-index-change"], ignoreOrder: true);
        _sandbox.PlainGit(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "-m", "control");
        _sandbox.MarkersLeft().ShouldContain("gpg");
        _sandbox.PlainGit(repository, "update-ref", "refs/heads/control", "HEAD");
        _sandbox.MarkersLeft().ShouldContain("repo-reference-transaction");

        // The diff drivers, in the user's own diff of the same change.
        File.WriteAllText(Path.Combine(repository, "notes.txt"), "changed again\n");
        _sandbox.PlainGit(repository, "diff", "--ext-diff", "--textconv");
        _sandbox.MarkersLeft().ShouldContain("diff-external");
        _sandbox.PlainGit(repository, "diff", "--no-ext-diff", "--textconv");
        _sandbox.MarkersLeft().ShouldContain("diff-textconv");

        // The store's hooks fire for a git that does not carry the hooks pair.
        _sandbox.PlainGitWith(new Dictionary<string, string> { ["GIT_INDEX_FILE"] = place.IndexFile }, _sandbox.Root, "--git-dir=" + place.StoreDirectory, "read-tree", capture.Tree);
        _sandbox.PlainGit(_sandbox.Root, "--git-dir=" + place.StoreDirectory, "update-ref", "refs/saffron/control", baseline);
        _sandbox.MarkersLeft().ShouldContain("store-post-index-change");
        _sandbox.MarkersLeft().ShouldContain("store-reference-transaction");
    }

    [Fact]
    public async Task A_snapshot_stores_each_files_bytes_whatever_its_attributes_say()
    {
        // V2d-4: line endings, a required clean filter, ident, a working-tree encoding the bytes do not have, a macro.
        string repository = _sandbox.Repository("attributes");
        File.WriteAllText(
            Path.Combine(_sandbox.Home, ".gitconfig"),
            "[core]\n\tautocrlf = true\n[filter \"evil\"]\n\tclean = " + _sandbox.MarkerScript("filter-clean") + "\n\trequired = true\n");
        File.WriteAllText(
            Path.Combine(repository, ".gitattributes"),
            "[attr]shout text eol=crlf\n* text eol=crlf\n*.bin filter=evil\n*.id ident\n*.u16 working-tree-encoding=UTF-16\n*.m shout\n");
        Directory.CreateDirectory(Path.Combine(repository, "deep"));
        File.WriteAllText(Path.Combine(repository, "deep", ".gitattributes"), "*.txt text eol=lf filter=evil\n");
        Dictionary<string, byte[]> files = new()
        {
            ["c.txt"] = "crlf\r\nlf\nmixed\r\n"u8.ToArray(),
            ["d.bin"] = "filtered\n"u8.ToArray(),
            ["e.id"] = "$Id: x $\n$Id$\n"u8.ToArray(),
            ["f.u16"] = [0xFF, 0x00, 0x41, 0x0A, 0x80],
            ["g.m"] = "macro\r\nlines\n"u8.ToArray(),
            ["deep/h.txt"] = "deep\r\nlines\r\n"u8.ToArray(),
        };
        foreach ((string name, byte[] content) in files)
        {
            File.WriteAllBytes(Path.Combine(repository, name), content);
        }

        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        (_, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        IReadOnlyList<string> tree = _sandbox.TreeOf(place, commit);
        foreach (string name in files.Keys)
        {
            tree.ShouldContain("100644 " + _sandbox.BlobIdOf(Path.Combine(repository, name)) + " " + name);
        }

        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Positive control: as the user's own git would store them, the filter runs and the bytes differ.
        _sandbox.Git(repository, "hash-object", "--path=c.txt", "--", Path.Combine(repository, "c.txt")).Trim().ShouldNotBe(_sandbox.BlobIdOf(Path.Combine(repository, "c.txt")));
        _sandbox.PlainGit(repository, "hash-object", "--path=d.bin", "--", Path.Combine(repository, "d.bin"));
        _sandbox.MarkersLeft().ShouldBe(["filter-clean"]);
        _sandbox.PlainGit(repository, "add", "f.u16").Exit.ShouldNotBe(0);
    }

    [Fact]
    public async Task A_nested_repository_is_counted_and_never_opened()
    {
        // V2d-5: with and without a commit, a .git file naming another, one deeper down, and a tracked submodule.
        string repository = _sandbox.Repository("nested");
        string head = _sandbox.Git(repository, "rev-parse", "HEAD").Trim();
        _sandbox.Git(repository, "update-index", "--add", "--cacheinfo", "160000," + head + ",mod");
        _sandbox.Git(repository, "-c", GitSandbox.Identity, "-c", GitSandbox.Email, "commit", "-q", "-m", "a submodule");
        NestedRepository(Path.Combine(repository, "mod"), "mod-fsmonitor", commit: true);
        File.WriteAllText(Path.Combine(repository, "mod", "dirty.txt"), "dirty\n");
        NestedRepository(Path.Combine(repository, "n1"), null, commit: false);
        NestedRepository(Path.Combine(repository, "n2"), "n2-fsmonitor", commit: true);
        Directory.CreateDirectory(Path.Combine(repository, "n3"));
        File.WriteAllText(Path.Combine(repository, "n3", ".git"), "gitdir: ../n2/.git\n");
        File.WriteAllText(Path.Combine(repository, "n3", "inside.txt"), "inside\n");
        NestedRepository(Path.Combine(repository, "deep", "n6"), "n6-fsmonitor", commit: true);
        File.WriteAllText(Path.Combine(repository, "deep", "plain.txt"), "plain\n");
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();

        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        capture.Skips.ShouldBe(new SnapshotSkips(TooLarge: 0, Nested: 4, Other: 0));
        _sandbox.TreeOf(place, commit).ShouldBe(
        [
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "README.md")) + " README.md",
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "deep", "plain.txt")) + " deep/plain.txt",
            "160000 " + head + " mod",
        ]);
        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Positive control: the user's own status looks into the submodule and each nested repository's config is live.
        _sandbox.PlainGit(repository, "status");
        _sandbox.MarkersLeft().ShouldContain("mod-fsmonitor");
        _sandbox.PlainGit(Path.Combine(repository, "n2"), "status");
        _sandbox.PlainGit(Path.Combine(repository, "deep", "n6"), "status");
        _sandbox.MarkersLeft().ShouldBe(["mod-fsmonitor", "n2-fsmonitor", "n6-fsmonitor"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_link_is_recorded_as_a_link_and_never_followed()
    {
        // V2d-6, Z2d-1: links to a file, a folder and nowhere; and a link swapped in for the folder of a tracked file.
        string repository = _sandbox.Repository("links");
        Directory.CreateDirectory(Path.Combine(repository, "src"));
        File.WriteAllText(Path.Combine(repository, "src", "a.txt"), "tracked\n");
        Directory.CreateDirectory(Path.Combine(repository, "lib"));
        File.WriteAllText(Path.Combine(repository, "lib", "kept.txt"), "kept\n");
        _sandbox.Commit(repository, "src");
        string outside = _sandbox.Combine("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "a secret outside the work tree\n");
        File.WriteAllText(Path.Combine(outside, "a.txt"), "another secret, where src/a.txt now leads\n");
        File.WriteAllText(Path.Combine(outside, "new.txt"), "an untracked secret behind the link\n");
        SnapshotPlace place = _sandbox.Place(repository);
        GitTool tool = await _sandbox.ToolAsync();
        (_, string first) = await GitSandbox.SnapshotAsync(tool, place, 0);

        File.CreateSymbolicLink(Path.Combine(repository, "to-file"), Path.Combine(outside, "secret.txt"));
        File.CreateSymbolicLink(Path.Combine(repository, "to-folder"), "lib");
        File.CreateSymbolicLink(Path.Combine(repository, "to-nowhere"), "/nowhere/at/all");
        Directory.Delete(Path.Combine(repository, "src"), recursive: true);
        File.CreateSymbolicLink(Path.Combine(repository, "src"), outside);
        (TreeCapture capture, string second) = await GitSandbox.SnapshotAsync(tool, place, 1, first);

        capture.Skips.ShouldBe(SnapshotSkips.None);
        _sandbox.TreeOf(place, second).ShouldBe(
        [
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "README.md")) + " README.md",
            "100644 " + _sandbox.BlobIdOf(Path.Combine(repository, "lib", "kept.txt")) + " lib/kept.txt",
            "120000 " + LinkBlob(outside) + " src",
            "120000 " + LinkBlob(Path.Combine(outside, "secret.txt")) + " to-file",
            "120000 " + LinkBlob("lib") + " to-folder",
            "120000 " + LinkBlob("/nowhere/at/all") + " to-nowhere",
        ]);

        // Nothing from behind a link is in the store: not the linked file's bytes, not what src/a.txt now resolves to.
        foreach (string secret in (string[])["secret.txt", "a.txt", "new.txt"])
        {
            _sandbox.PlainGit(_sandbox.Root, "--git-dir=" + place.StoreDirectory, "cat-file", "-e", _sandbox.BlobIdOf(Path.Combine(outside, secret))).Exit.ShouldNotBe(0);
        }

        // The control for that check: a blob that is in the store answers 0.
        _sandbox.PlainGit(_sandbox.Root, "--git-dir=" + place.StoreDirectory, "cat-file", "-e", LinkBlob(outside)).Exit.ShouldBe(0);

        string LinkBlob(string target)
        {
            string file = _sandbox.Combine("link-text");
            File.WriteAllText(file, target);
            return _sandbox.BlobIdOf(file);
        }
    }

    [Fact]
    public async Task The_repositorys_own_config_is_never_needed_and_a_refused_one_is_not_run_against()
    {
        // ADR 0028 refuses a repository whose config includes a file. A snapshot reads no config of the repository's, so it
        // still works; the one command that would name the user's git folder (HEAD) is then not run at all.
        string repository = _sandbox.Repository("included");
        File.WriteAllText(_sandbox.Combine("hostile.cfg"), "[core]\n\tfsmonitor = " + _sandbox.MarkerScript("included-fsmonitor") + "\n");
        _sandbox.Git(repository, "config", "include.path", _sandbox.Combine("hostile.cfg"));
        File.WriteAllText(Path.Combine(repository, "new.txt"), "new\n");
        List<string> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, _) => started.Add(string.Join(' ', arguments)) });
        SnapshotPlace place = _sandbox.Place(repository);

        (TreeCapture capture, string commit) = await GitSandbox.SnapshotAsync(tool, place, 0);

        capture.Head.ShouldBeNull();
        _sandbox.PathsOf(place, commit).ShouldBe(["README.md", "new.txt"]);
        _sandbox.MarkersLeft().ShouldBeEmpty();

        // Only the config scan names the user's git folder as the git folder; every other command names the store.
        string users = "--git-dir=" + Path.Combine(repository, ".git");
        started.Where(command => command.Contains(users, StringComparison.Ordinal)).ShouldAllBe(command => command.Contains(" config --list ", StringComparison.Ordinal));
        started.Count(command => command.Contains("--git-dir=" + place.StoreDirectory, StringComparison.Ordinal)).ShouldBeGreaterThan(5);

        // In a repository Saffron does not refuse, HEAD is read, and that is the only other command there.
        string plain = _sandbox.Repository("plain");
        started.Clear();
        (await tool.CaptureTreeAsync(_sandbox.Place(plain, "t2"), Token)).Head.ShouldBe(_sandbox.Git(plain, "rev-parse", "HEAD").Trim());
        started.Where(command => command.Contains("--git-dir=" + Path.Combine(plain, ".git"), StringComparison.Ordinal)).Select(command => command.Split(' ')[2]).ShouldBe(["config", "rev-parse"]);

        // Positive control: the user's own git runs the included program.
        _sandbox.PlainGit(repository, "status");
        _sandbox.MarkersLeft().ShouldBe(["included-fsmonitor"]);
    }

    /// <summary>A repository with one commit made in <paramref name="folder"/>, whose own config names a program when <paramref name="marker"/> is given.</summary>
    private void NestedRepository(string folder, string? marker, bool commit)
    {
        Directory.CreateDirectory(folder);
        _sandbox.Git(folder, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(folder, "inside.txt"), "inside a nested repository\n");
        if (commit)
        {
            _sandbox.Commit(folder, "nested");
        }

        if (marker is not null)
        {
            _sandbox.Git(folder, "config", "core.fsmonitor", _sandbox.MarkerScript(marker));
        }
    }

    /// <summary>
    /// The plants: in the repository's own config and hooks (never read by a snapshot), in the user's global config (read,
    /// and overridden or locked out), and in the tree's attributes.
    /// </summary>
    private string HostileForSnapshots()
    {
        string repository = _sandbox.Repository("hostile");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "* filter=evil diff=evil\n");
        File.WriteAllText(Path.Combine(repository, "notes.txt"), "notes\n");
        _sandbox.Commit(repository, "attributes");

        _sandbox.Git(repository, "config", "core.fsmonitor", _sandbox.MarkerScript("repo-fsmonitor"));
        string hooks = Path.Combine(repository, ".git", "hooks");
        Directory.CreateDirectory(hooks);
        File.Copy(_sandbox.MarkerScript("repo-post-index-change"), Path.Combine(hooks, "post-index-change"));
        File.Copy(_sandbox.MarkerScript("repo-reference-transaction"), Path.Combine(hooks, "reference-transaction"));
        File.WriteAllText(Path.Combine(repository, ".git", "info", "attributes"), "* filter=evil diff=evil\n");

        File.WriteAllText(
            Path.Combine(_sandbox.Home, ".gitconfig"),
            "[filter \"evil\"]\n\tclean = " + _sandbox.MarkerScript("filter-clean") + "\n\tsmudge = " + _sandbox.MarkerScript("filter-smudge") + "\n\trequired = true\n"
            + "[diff]\n\texternal = " + _sandbox.MarkerScript("diff-external") + "\n"
            + "[diff \"evil\"]\n\ttextconv = " + _sandbox.MarkerScript("diff-textconv") + "\n"
            + "[commit]\n\tgpgSign = true\n[gpg]\n\tprogram = " + _sandbox.MarkerScript("gpg") + "\n"
            + "[user]\n\tsigningkey = ABCDEF\n");
        return repository;
    }
}
