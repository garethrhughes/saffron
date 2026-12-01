using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>DQ-62: the delete dialog says how many changes a worktree has, counted from <c>git status --porcelain=v1 -z</c>.</summary>
public sealed class PorcelainStatusTests
{
    [Fact]
    public void Each_entry_is_one_change_and_a_rename_or_copy_is_one_with_its_old_name_skipped()
    {
        string output = " M src/a.txt\0?? new\nline.txt\0R  moved.txt\0was.txt\0C  copy.txt\0orig.txt\0 D gone\0";

        PorcelainStatus.CountChanges(output).ShouldBe(5);
    }

    [Fact]
    public void Nothing_listed_is_no_change()
    {
        PorcelainStatus.CountChanges(string.Empty).ShouldBe(0);
    }

    [Fact]
    public void A_rename_in_the_work_tree_column_also_carries_its_old_name()
    {
        PorcelainStatus.CountChanges(" R new.txt\0old.txt\0").ShouldBe(1);
    }
}
