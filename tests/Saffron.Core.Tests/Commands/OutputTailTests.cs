using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>Feature 0016, section 6: a run step's <c>output</c> is the last 64 KiB of what it printed, in UTF-16 characters, never half a pair.</summary>
public sealed class OutputTailTests
{
    [Fact]
    public void Output_within_the_capacity_is_kept_whole_across_chunks()
    {
        OutputTail tail = new(8);
        tail.Append("abc");
        tail.Append("def");

        tail.ToString().ShouldBe("abcdef");
    }

    [Fact]
    public void Output_over_the_capacity_keeps_its_last_characters()
    {
        OutputTail tail = new(4);
        tail.Append("abcdef");
        tail.Append("gh");

        tail.ToString().ShouldBe("efgh");
    }

    [Fact]
    public void A_cut_through_a_surrogate_pair_drops_its_low_half()
    {
        // The emoji is two UTF-16 characters: the last three are its low half and "yz".
        OutputTail tail = new(3);
        tail.Append("ab\U0001F600yz");

        tail.ToString().ShouldBe("yz");
    }

    [Fact]
    public void A_whole_pair_at_the_cut_is_kept()
    {
        OutputTail tail = new(4);
        tail.Append("abc\U0001F600");
        tail.Append("yz");

        tail.ToString().ShouldBe("\U0001F600yz");
    }

    // --- Feature 0028, round 2: a cut tail says so, and its first line may be a part of one

    [Fact]
    public void Output_within_the_capacity_was_not_cut()
    {
        OutputTail tail = new(8);
        tail.Append("abcdefgh");

        (tail.WasCut, tail.WholeLines()).ShouldBe((false, "abcdefgh"));
    }

    [Fact]
    public void Output_over_the_capacity_was_cut()
    {
        OutputTail tail = new(8);
        tail.Append("abcdefgh");
        tail.Append("i");

        tail.WasCut.ShouldBeTrue();
    }

    [Fact]
    public void A_cut_tails_whole_lines_leave_out_its_first_partial_line()
    {
        OutputTail tail = new(10);
        tail.Append("one\ntwo\nthree\n");

        tail.WholeLines().ShouldBe("three\n");
    }

    [Fact]
    public void A_cut_tail_with_no_line_end_has_no_whole_lines()
    {
        OutputTail tail = new(4);
        tail.Append("abcdef");

        tail.WholeLines().ShouldBeEmpty();
    }

    [Fact]
    public void The_capacity_a_run_step_keeps_is_64_ki_characters() => OutputTail.RunStepCharacters.ShouldBe(64 * 1024);
}
