using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Providers;

/// <summary>Feature 0017, D-10 and D-11: the set of stray files, as kept, counted and named.</summary>
public sealed class PreflightStrayFilesTests
{
    [Fact]
    public void The_set_is_in_ordinal_order_without_repeats()
    {
        PreflightStrayFiles stray = PreflightStrayFiles.Of(["repo/b", "repo/a", "repo/B", "repo/a"]);

        stray.Paths.ShouldBe(["repo/B", "repo/a", "repo/b"]);
        stray.Total.ShouldBe(3);
    }

    [Fact]
    public void The_same_files_in_another_order_are_the_same_set()
    {
        PreflightStrayFiles.Of(["repo/b", "repo/a"]).ShouldBe(PreflightStrayFiles.Of(["repo/a", "repo/b"]));
    }

    [Fact]
    public void Another_file_is_another_set_even_past_the_twenty_kept()
    {
        List<string> twentyOne = [.. Enumerable.Range(0, 21).Select(index => $"repo/{index:00}")];
        List<string> other = [.. twentyOne.Take(20), "repo/99"];

        PreflightStrayFiles first = PreflightStrayFiles.Of(twentyOne);
        PreflightStrayFiles second = PreflightStrayFiles.Of(other);

        first.Paths.ShouldBe(second.Paths);
        first.Fingerprint.ShouldNotBe(second.Fingerprint);
        first.ShouldNotBe(second);
    }

    [Fact]
    public void A_path_holding_the_separator_cannot_stand_for_two()
    {
        PreflightStrayFiles.Of(["a\nb"]).Fingerprint.ShouldNotBe(PreflightStrayFiles.Of(["a", "b"]).Fingerprint);
    }

    [Fact]
    public void Past_twenty_the_first_twenty_are_kept_with_the_count_of_all()
    {
        PreflightStrayFiles stray = PreflightStrayFiles.Of(Enumerable.Range(0, 25).Select(index => $"repo/{index:00}"));

        (stray.Paths.Count, stray.Total, stray.Paths[^1]).ShouldBe((20, 25, "repo/19"));
        stray.Fingerprint.Length.ShouldBe(64);
    }
}
