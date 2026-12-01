using Saffron.Core.Git;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Diagnostics;

/// <summary>Feature 0004, section 4.1 (O-5; X2c-I5): <c>saffron/&lt;slug&gt;-&lt;6 hex&gt;</c>, and git's ref rules checked in code.</summary>
public sealed class WorktreeBranchesTests
{
    private const string ThreadId = "0193a6f2c4d84e1b9a7c5d3e2f1a0b9c";

    [Theory]
    [InlineData("Tidy the notes", "saffron/tidy-the-notes-1a0b9c")]
    [InlineData("  Fix: café ‘crash’ — now!  ", "saffron/fix-cafe-crash-now-1a0b9c")]
    [InlineData("--force", "saffron/force-1a0b9c")]
    [InlineData("日本語", "saffron/thread-1a0b9c")]
    [InlineData("", "saffron/thread-1a0b9c")]
    [InlineData("a.lock..b", "saffron/a-lock-b-1a0b9c")]
    public void The_branch_is_the_prefix_the_slug_and_the_last_six_hex_of_the_thread(string title, string expected)
    {
        WorktreeBranches.Name(title, ThreadId).ShouldBe(expected);
    }

    [Fact]
    public void Two_threads_with_the_same_title_made_at_the_same_moment_get_different_branches()
    {
        // X2c-I5, found in the integrated run: thread ids are version 7 (time first), so their first hex is shared for hours.
        DateTimeOffset now = DateTimeOffset.UnixEpoch.AddYears(56);
        string first = Guid.CreateVersion7(now).ToString("N");
        string second = Guid.CreateVersion7(now).ToString("N");

        WorktreeBranches.Name("Use only these tools", first).ShouldNotBe(WorktreeBranches.Name("Use only these tools", second));
    }

    [Fact]
    public void The_slug_is_at_most_32_characters_and_never_ends_in_a_dash()
    {
        string slug = WorktreeBranches.Slug("Add a very long title that goes on and on past the limit");

        slug.Length.ShouldBeLessThanOrEqualTo(WorktreeBranches.MostSlugLength);
        slug.ShouldBe("add-a-very-long-title-that-goes");
        WorktreeBranches.IsValid(WorktreeBranches.Name("Add a very long title that goes on and on past the limit", ThreadId)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("saffron/x-000000", true)]
    [InlineData("-x", false)]
    [InlineData("saffron/x..y", false)]
    [InlineData("saffron/x.lock", false)]
    [InlineData("saffron/.x", false)]
    [InlineData("saffron//x", false)]
    [InlineData("saffron/x/", false)]
    [InlineData("saffron/x.", false)]
    [InlineData("saffron/x y", false)]
    [InlineData("saffron/x~1", false)]
    [InlineData("saffron/x@{1}", false)]
    [InlineData("saffron/x:y", false)]
    [InlineData("", false)]
    public void Git_ref_rules_are_checked_in_code(string name, bool valid)
    {
        WorktreeBranches.IsValid(name).ShouldBe(valid);
    }
}
