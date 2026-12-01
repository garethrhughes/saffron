using System.Text;
using Saffron.Core.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Storage;

/// <summary>
/// Feature 0004, section 5.2 point 3 and departure Z-1 (AC-3's <c>The_tidy_up_removes_only_listed_entries_that_were_absent_and_are_empty</c>
/// and <c>The_exclude_block_is_stripped_only_when_byte_identical</c>), on real folders. The entry names here are the test's own; the
/// adapter owns the real list.
/// </summary>
public sealed class LeftoverTidyTests : IDisposable
{
    private static readonly byte[] Block = Encoding.UTF8.GetBytes("# stubs\n/a.txt\n/b.txt\n");

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-tidy-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Folder => Path.Combine(_root, "work");

    private string GitDir => Path.Combine(_root, "git");

    private string Exclude => Path.Combine(GitDir, "info", "exclude");

    [Fact]
    public void The_tidy_up_removes_only_listed_entries_that_were_absent_and_are_empty()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "kept.txt"), string.Empty);
        LeftoverRecord record = LeftoverTidy.Record([Place()], excludeFile: null);
        File.WriteAllText(Path.Combine(Folder, "a.txt"), string.Empty);
        File.WriteAllText(Path.Combine(Folder, "b.txt"), "the agent wrote this");
        Directory.CreateDirectory(Path.Combine(Folder, "tools", "bin"));
        File.WriteAllText(Path.Combine(Folder, "unlisted.txt"), string.Empty);

        TidyResult result = LeftoverTidy.Tidy(record, Block);

        result.ShouldBe(new TidyResult(Removed: 3, ExcludeOutcome.Unchanged));
        File.Exists(Path.Combine(Folder, "a.txt")).ShouldBeFalse();
        File.ReadAllText(Path.Combine(Folder, "b.txt")).ShouldBe("the agent wrote this");
        Directory.Exists(Path.Combine(Folder, "tools")).ShouldBeFalse();
        File.Exists(Path.Combine(Folder, "kept.txt")).ShouldBeTrue();
        File.Exists(Path.Combine(Folder, "unlisted.txt")).ShouldBeTrue();
    }

    [Fact]
    public void An_exclude_file_changed_between_the_check_and_the_write_is_left_as_it_is()
    {
        // Review F (reviewer 8): read again just before writing.
        Directory.CreateDirectory(Path.GetDirectoryName(Exclude)!);
        File.WriteAllText(Exclude, "# mine\n");
        LeftoverRecord record = LeftoverTidy.Record([], Exclude);
        File.AppendAllText(Exclude, Encoding.UTF8.GetString(Block));
        LeftoverTidy.BeforeExcludeWrite.Value = path => File.AppendAllText(path, "/typed-by-the-user\n");

        try
        {
            LeftoverTidy.Tidy(record, Block).Exclude.ShouldBe(ExcludeOutcome.ExcludeChanged);
        }
        finally
        {
            LeftoverTidy.BeforeExcludeWrite.Value = null;
        }

        File.ReadAllText(Exclude).ShouldEndWith("/typed-by-the-user\n");
    }

    [Fact]
    public void A_stripped_exclude_file_is_replaced_whole_and_leaves_no_temporary_file()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Exclude)!);
        File.WriteAllText(Exclude, "# mine\n");
        LeftoverRecord record = LeftoverTidy.Record([], Exclude);
        File.AppendAllText(Exclude, Encoding.UTF8.GetString(Block));
        long before = Inode(Exclude);

        LeftoverTidy.Tidy(record, Block).Exclude.ShouldBe(ExcludeOutcome.Stripped);

        File.ReadAllText(Exclude).ShouldBe("# mine\n");
        Inode(Exclude).ShouldNotBe(before);
        Directory.GetFiles(Path.GetDirectoryName(Exclude)!).ShouldBe([Exclude]);
    }

    private static long Inode(string path)
    {
        using System.Diagnostics.Process stat = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("stat", ["-c", "%i", path]) { RedirectStandardOutput = true })!;
        string text = stat.StandardOutput.ReadToEnd();
        stat.WaitForExit();
        return long.Parse(text.Trim(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void A_late_replay_removes_only_entries_changed_within_the_turns_start_up_window()
    {
        // Review G (F6): a turn cut short is tidied later; an entry the user made since, of a listed name, stays.
        Directory.CreateDirectory(Folder);
        LeftoverRecord record = LeftoverTidy.Record([Place()], excludeFile: null) with { StartedAtUnixMs = 1_000_000 };
        File.WriteAllText(Path.Combine(Folder, "a.txt"), string.Empty);
        File.WriteAllText(Path.Combine(Folder, "b.txt"), string.Empty);
        Dictionary<string, long> changed = new() { [Path.Combine(Folder, "a.txt")] = 1_002_000, [Path.Combine(Folder, "b.txt")] = 9_000_000 };

        TidyResult result = LeftoverTidy.TidyLate(record, Block, path => changed.TryGetValue(path, out long at) ? at : null, TimeSpan.FromSeconds(10));

        result.Removed.ShouldBe(1);
        File.Exists(Path.Combine(Folder, "a.txt")).ShouldBeFalse();
        File.Exists(Path.Combine(Folder, "b.txt")).ShouldBeTrue();
    }

    [Fact]
    public void A_late_replay_with_no_start_time_or_no_change_time_removes_nothing()
    {
        Directory.CreateDirectory(Folder);
        LeftoverRecord record = LeftoverTidy.Record([Place()], excludeFile: null);
        File.WriteAllText(Path.Combine(Folder, "a.txt"), string.Empty);

        LeftoverTidy.TidyLate(record, Block, _ => 1_000_000, TimeSpan.FromSeconds(10)).Removed.ShouldBe(0);
        LeftoverTidy.TidyLate(record with { StartedAtUnixMs = 1_000_000 }, Block, _ => null, TimeSpan.FromSeconds(10)).Removed.ShouldBe(0);
        File.Exists(Path.Combine(Folder, "a.txt")).ShouldBeTrue();
    }

    [Fact]
    public void A_folder_with_something_in_it_stays()
    {
        Directory.CreateDirectory(Folder);
        LeftoverRecord record = LeftoverTidy.Record([Place()], excludeFile: null);
        Directory.CreateDirectory(Path.Combine(Folder, "tools", "bin"));
        File.WriteAllText(Path.Combine(Folder, "tools", "bin", "x"), "x");

        LeftoverTidy.Tidy(record, Block).Removed.ShouldBe(0);

        File.Exists(Path.Combine(Folder, "tools", "bin", "x")).ShouldBeTrue();
    }

    [Fact]
    public void A_link_or_a_path_through_a_link_is_never_removed()
    {
        Directory.CreateDirectory(Folder);
        string elsewhere = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(Path.Combine(elsewhere, "bin"));
        File.WriteAllText(Path.Combine(_root, "target.txt"), string.Empty);
        LeftoverRecord record = LeftoverTidy.Record([Place()], excludeFile: null);
        Directory.CreateSymbolicLink(Path.Combine(Folder, "tools"), elsewhere);
        File.CreateSymbolicLink(Path.Combine(Folder, "a.txt"), Path.Combine(_root, "target.txt"));

        LeftoverTidy.Tidy(record, Block).Removed.ShouldBe(0);

        Directory.Exists(Path.Combine(elsewhere, "bin")).ShouldBeTrue();
        File.Exists(Path.Combine(_root, "target.txt")).ShouldBeTrue();
        new FileInfo(Path.Combine(Folder, "a.txt")).LinkTarget.ShouldNotBeNull();
    }

    [Fact]
    public void A_commondir_holding_exactly_a_dot_is_removed_and_one_holding_more_stays()
    {
        Directory.CreateDirectory(GitDir);
        LeftoverPlace place = new(GitDir, ["commondir", "modules"]);
        LeftoverRecord record = LeftoverTidy.Record([place], excludeFile: null);
        File.WriteAllText(Path.Combine(GitDir, "commondir"), ".");
        LeftoverTidy.Tidy(record, Block).Removed.ShouldBe(1);

        File.WriteAllText(Path.Combine(GitDir, "commondir"), "../..");
        LeftoverTidy.Tidy(record, Block).Removed.ShouldBe(0);
        File.Exists(Path.Combine(GitDir, "commondir")).ShouldBeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void The_exclude_block_is_stripped_only_when_byte_identical(int copies)
    {
        byte[] before = Encoding.UTF8.GetBytes("# user's own\n*.log\n");
        WriteExclude(before);
        LeftoverRecord record = LeftoverTidy.Record([], Exclude);
        WriteExclude([.. before, .. Enumerable.Repeat(Block, copies).SelectMany(block => block)]);

        LeftoverTidy.Tidy(record, Block).Exclude.ShouldBe(ExcludeOutcome.Stripped);

        File.ReadAllBytes(Exclude).ShouldBe(before);
    }

    [Theory]
    [InlineData("# stubs\n/a.txt\n/b.txt\n/c.txt\n")]
    [InlineData("# stubs\n/a.txt\n/B.txt\n")]
    [InlineData("# stubs\n/a.txt\n")]
    public void An_exclude_that_differs_from_the_block_by_a_byte_is_left(string appended)
    {
        byte[] before = Encoding.UTF8.GetBytes("*.log\n");
        WriteExclude(before);
        LeftoverRecord record = LeftoverTidy.Record([], Exclude);
        byte[] after = [.. before, .. Encoding.UTF8.GetBytes(appended)];
        WriteExclude(after);

        LeftoverTidy.Tidy(record, Block).Exclude.ShouldBe(ExcludeOutcome.ExcludeChanged);

        File.ReadAllBytes(Exclude).ShouldBe(after);
    }

    [Fact]
    public void An_exclude_whose_recorded_part_changed_is_left()
    {
        WriteExclude(Encoding.UTF8.GetBytes("*.log\n"));
        LeftoverRecord record = LeftoverTidy.Record([], Exclude);
        byte[] after = [.. Encoding.UTF8.GetBytes("*.tmp\n"), .. Block];
        WriteExclude(after);

        LeftoverTidy.Tidy(record, Block).Exclude.ShouldBe(ExcludeOutcome.ExcludeChanged);

        File.ReadAllBytes(Exclude).ShouldBe(after);
    }

    [Fact]
    public void An_exclude_made_of_blocks_only_where_there_was_none_is_removed()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Exclude)!);
        LeftoverRecord record = LeftoverTidy.Record([], Exclude);
        WriteExclude(Block);

        LeftoverTidy.Tidy(record, Block).Exclude.ShouldBe(ExcludeOutcome.Stripped);

        File.Exists(Exclude).ShouldBeFalse();
    }

    [Fact]
    public void An_unchanged_exclude_is_unchanged()
    {
        WriteExclude(Encoding.UTF8.GetBytes("*.log\n"));
        LeftoverRecord record = LeftoverTidy.Record([], Exclude);

        LeftoverTidy.Tidy(record, Block).Exclude.ShouldBe(ExcludeOutcome.Unchanged);
    }

    private LeftoverPlace Place() => new(Folder, ["a.txt", "b.txt", "kept.txt", "tools/bin", "tools"]);

    private void WriteExclude(byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Exclude)!);
        File.WriteAllBytes(Exclude, bytes);
    }
}
