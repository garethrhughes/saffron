using System.Text;
using Saffron.Core.Providers;
using Saffron.Core.Workspace;
using Saffron.Providers.ClaudeCode.Tools;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The after-turn tidy-up of Z-1 (feature 0004, section 5.2, point 3), on real folders: only entries on the fixed list,
/// only those absent before the turn, only while still empty and not links; the CLI's <c>info/exclude</c> block stripped
/// only when byte-identical after the recorded bytes.
/// </summary>
public sealed class CliLeftoversTests : IDisposable
{
    private const string ExcludeStart = "# git ls-files --others --exclude-from=.git/info/exclude\n# Lines that start with '#' are comments.\n";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-leftovers-").FullName;
    private readonly string _checkout;
    private readonly string _git;
    private readonly string _exclude;

    public CliLeftoversTests()
    {
        _checkout = Path.Combine(_root, "app");
        _git = Path.Combine(_checkout, ".git");
        Directory.CreateDirectory(Path.Combine(_git, "info"));
        Directory.CreateDirectory(Path.Combine(_git, "objects", "info"));
        _exclude = Path.Combine(_git, "info", "exclude");
        File.WriteAllText(_exclude, ExcludeStart);
        File.WriteAllText(Path.Combine(_checkout, "package.json"), "{\"name\":\"x\"}\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FolderPolicy Checkout => new(_checkout, FolderKind.Checkout, [_git]);

    private string In(params string[] parts) => Path.Combine([_checkout, .. parts]);

    /// <summary>What the CLI 2.1.333 makes at start (V2c-2), done by hand.</summary>
    private void PlantWhatTheCliMakes()
    {
        foreach (string file in (string[])[".env", "bunfig.toml", ".npmrc", "package.json"])
        {
            if (!File.Exists(In(file)))
            {
                File.WriteAllBytes(In(file), []);
            }
        }

        Directory.CreateDirectory(In(".claude", "agents"));
        Directory.CreateDirectory(In(".claude", "commands"));
        Directory.CreateDirectory(In("node_modules", ".bin"));
        Directory.CreateDirectory(In(".git", "branches"));
        Directory.CreateDirectory(In(".git", "objects", "info", "commit-graphs", ".claude-sandbox-noreplace"));
        Directory.CreateDirectory(In(".git", "info", ".claude-sandbox-noreplace"));
        File.WriteAllBytes(In(".git", "config.worktree"), []);
        File.WriteAllBytes(In(".git", "objects", "info", "alternates"), []);
        File.WriteAllText(In(".git", "commondir"), ".");
        File.AppendAllText(_exclude, CliLeftovers.ExcludeBlock);
    }

    [Fact]
    public void The_write_tracking_folder_the_cli_makes_in_a_project_claude_folder_is_tidied()
    {
        // X2c-I3: the integrated run saw CLI 2.1.333 make an empty .claude/.cc-writes (0700) in a worktree whose .claude is tracked.
        Directory.CreateDirectory(In(".claude", "skills"));
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        Directory.CreateDirectory(In(".claude", ".cc-writes"));

        CliLeftovers.Tidy(before);

        Directory.Exists(In(".claude", ".cc-writes")).ShouldBeFalse();
        Directory.Exists(In(".claude", "skills")).ShouldBeTrue();
    }

    [Fact]
    public void In_a_worktree_turn_what_the_cli_makes_in_the_main_checkout_is_tidied()
    {
        // X2c-I3, from the integrated run: a worktree turn that runs a command makes .claude/.cc-writes, and .claude when
        // absent, in the main checkout, outside the worktree.
        string worktree = Path.Combine(_root, "data", "t1");
        string admin = Path.Combine(_git, "worktrees", "t1");
        Directory.CreateDirectory(worktree);
        Directory.CreateDirectory(admin);
        FolderPolicy inWorktree = new(worktree, FolderKind.Worktree, [admin, _git]);
        LeftoverRecord before = CliLeftovers.Record(inWorktree);
        Directory.CreateDirectory(In(".claude", ".cc-writes"));

        CliLeftovers.Tidy(before);

        Directory.Exists(In(".claude")).ShouldBeFalse();
    }

    [Fact]
    public void In_a_worktree_turn_the_main_checkouts_own_claude_folder_stays()
    {
        string worktree = Path.Combine(_root, "data", "t1");
        string admin = Path.Combine(_git, "worktrees", "t1");
        Directory.CreateDirectory(worktree);
        Directory.CreateDirectory(admin);
        Directory.CreateDirectory(In(".claude"));
        File.WriteAllText(In(".claude", "settings.json"), "{}\n");
        LeftoverRecord before = CliLeftovers.Record(new FolderPolicy(worktree, FolderKind.Worktree, [admin, _git]));
        Directory.CreateDirectory(In(".claude", ".cc-writes"));

        CliLeftovers.Tidy(before);

        Directory.Exists(In(".claude", ".cc-writes")).ShouldBeFalse();
        File.Exists(In(".claude", "settings.json")).ShouldBeTrue();
    }

    [Fact]
    public void The_tidy_up_removes_only_listed_entries_that_were_absent_and_are_empty()
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        PlantWhatTheCliMakes();

        // What the agent or the user made meanwhile: not on the list, with content, inside a listed folder, or a link.
        File.WriteAllText(In("notes.txt"), "kept");
        File.WriteAllText(In(".env.local"), "TOKEN=1\n");
        Directory.CreateDirectory(In(".git", "remotes"));
        File.WriteAllText(In(".git", "remotes", "origin"), "url\n");
        File.CreateSymbolicLink(In(".yarnrc"), Path.Combine(_root, "elsewhere"));
        File.WriteAllText(In(".claude", "commands", "mine.md"), "kept");

        TidyResult tidy = CliLeftovers.Tidy(before);

        Directory.Exists(In(".claude", "agents")).ShouldBeFalse();
        Directory.Exists(In("node_modules")).ShouldBeFalse();
        File.Exists(In(".env")).ShouldBeFalse();
        File.Exists(In("bunfig.toml")).ShouldBeFalse();
        Directory.Exists(In(".git", "branches")).ShouldBeFalse();
        Directory.Exists(In(".git", "objects", "info", "commit-graphs")).ShouldBeFalse();
        Directory.Exists(In(".git", "info", ".claude-sandbox-noreplace")).ShouldBeFalse();
        File.Exists(In(".git", "config.worktree")).ShouldBeFalse();
        File.Exists(In(".git", "objects", "info", "alternates")).ShouldBeFalse();
        File.Exists(In(".git", "commondir")).ShouldBeFalse();

        File.ReadAllText(In("package.json")).ShouldBe("{\"name\":\"x\"}\n");
        File.Exists(In("notes.txt")).ShouldBeTrue();
        File.ReadAllText(In(".env.local")).ShouldBe("TOKEN=1\n");
        File.Exists(In(".git", "remotes", "origin")).ShouldBeTrue();
        new FileInfo(In(".yarnrc")).LinkTarget.ShouldNotBeNull();
        File.Exists(In(".claude", "commands", "mine.md")).ShouldBeTrue();
        Directory.Exists(In(".git", "objects", "info")).ShouldBeTrue();
        Directory.Exists(In(".git", "info")).ShouldBeTrue();
        tidy.Removed.ShouldBe(13);
    }

    [Fact]
    public void An_entry_that_was_there_before_the_turn_is_left_even_when_empty()
    {
        File.WriteAllBytes(In(".env"), []);
        Directory.CreateDirectory(In(".git", "branches"));
        LeftoverRecord before = CliLeftovers.Record(Checkout);

        CliLeftovers.Tidy(before);

        File.Exists(In(".env")).ShouldBeTrue();
        Directory.Exists(In(".git", "branches")).ShouldBeTrue();
    }

    [Fact]
    public void The_lfs_stubs_cli_2_1_340_makes_are_tidied()
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        Directory.CreateDirectory(In(".git", "lfs", "tmp", ".claude-sandbox-noreplace"));
        File.WriteAllBytes(In(".git", "lfs", ".claude-sandbox-noreplace"), []);

        TidyResult tidy = CliLeftovers.Tidy(before);

        (Directory.Exists(In(".git", "lfs")), tidy.Removed).ShouldBe((false, 4));
    }

    [Fact]
    public void An_lfs_folder_holding_a_file_with_content_is_left()
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        Directory.CreateDirectory(In(".git", "lfs", "tmp", ".claude-sandbox-noreplace"));
        File.WriteAllText(In(".git", "lfs", "tmp", "object"), "content\n");

        CliLeftovers.Tidy(before);

        File.ReadAllText(In(".git", "lfs", "tmp", "object")).ShouldBe("content\n");
    }

    [Fact]
    public void An_lfs_folder_that_was_there_before_the_turn_is_left()
    {
        Directory.CreateDirectory(In(".git", "lfs"));
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        Directory.CreateDirectory(In(".git", "lfs", "tmp"));

        CliLeftovers.Tidy(before);

        Directory.Exists(In(".git", "lfs")).ShouldBeTrue();
    }

    [Fact]
    public void A_commondir_holding_anything_but_a_dot_is_left()
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        File.WriteAllText(In(".git", "commondir"), "../..");

        CliLeftovers.Tidy(before);

        File.Exists(In(".git", "commondir")).ShouldBeTrue();
    }

    [Fact]
    public void The_exclude_block_is_stripped_only_when_byte_identical()
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        File.AppendAllText(_exclude, CliLeftovers.ExcludeBlock + CliLeftovers.ExcludeBlock);

        CliLeftovers.Tidy(before).Exclude.ShouldBe(ExcludeOutcome.Stripped);

        File.ReadAllText(_exclude).ShouldBe(ExcludeStart);
    }

    [Theory]
    [InlineData("a line the user added\n")]
    [InlineData("BLOCK/extra\n")]
    [InlineData("BLOCK-changed")]
    public void An_exclude_file_that_is_anything_else_is_left_and_said_so(string appended)
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        string block = CliLeftovers.ExcludeBlock;
        string text = appended.Replace("BLOCK-changed", block.Replace("/.npmrc", "/.npmrx", StringComparison.Ordinal), StringComparison.Ordinal).Replace("BLOCK", block, StringComparison.Ordinal);
        File.AppendAllText(_exclude, text);

        CliLeftovers.Tidy(before).Exclude.ShouldBe(ExcludeOutcome.ExcludeChanged);

        File.ReadAllText(_exclude).ShouldBe(ExcludeStart + text);
    }

    [Fact]
    public void An_exclude_file_the_turn_did_not_change_is_unchanged()
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);

        CliLeftovers.Tidy(before).Exclude.ShouldBe(ExcludeOutcome.Unchanged);
    }

    [Fact]
    public void The_block_is_the_one_cli_2_1_333_writes()
    {
        // Recorded from CLI 2.1.333 with the scrub on (V2c-2): 276 bytes, naming 15 of its placeholders.
        Encoding.UTF8.GetByteCount(CliLeftovers.ExcludeBlock).ShouldBe(276);
        CliLeftovers.ExcludeBlock.ShouldStartWith("\n# claude-code scrub-mode stubs\n/bunfig.toml\n");
    }

    [Fact]
    public void A_snapshot_survives_being_written_and_read_as_the_pending_record()
    {
        LeftoverRecord before = CliLeftovers.Record(Checkout);
        string pending = Path.Combine(_root, "leftovers.pending.json");

        CliLeftovers.WritePending(pending, before);
        LeftoverRecord? read = CliLeftovers.ReadPending(pending);

        read.ShouldNotBeNull();
        read.AbsentPaths.ShouldBe(before.AbsentPaths);
        read.ExcludeFile.ShouldBe(_exclude);
        read.ExcludeBytes.ShouldBe(Encoding.UTF8.GetBytes(ExcludeStart));
    }

    [Fact]
    public void A_pending_record_that_cannot_be_read_is_none()
    {
        string pending = Path.Combine(_root, "leftovers.pending.json");
        File.WriteAllText(pending, "{not json");

        CliLeftovers.ReadPending(pending).ShouldBeNull();
        CliLeftovers.ReadPending(Path.Combine(_root, "absent.json")).ShouldBeNull();
    }

    [Fact]
    public void A_scratchpad_records_nothing()
    {
        LeftoverRecord record = CliLeftovers.Record(FolderPolicy.Scratchpad(_checkout));

        record.AbsentPaths.ShouldBeEmpty();
        record.ExcludeFile.ShouldBeNull();
    }

    [Fact]
    public void In_a_worktree_the_exclude_file_is_the_common_dirs()
    {
        string gitDirectory = Path.Combine(_git, "worktrees", "t1");

        CliLeftovers.ExcludeFile(new FolderPolicy(_root, FolderKind.Worktree, [gitDirectory, _git])).ShouldBe(_exclude);
    }
}
