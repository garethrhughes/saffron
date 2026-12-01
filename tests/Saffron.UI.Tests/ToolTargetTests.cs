using Saffron.Contracts.Threads;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>DQ-30: a path is cut in the middle, keeping its first folder and its file name; a command is cut at its end by the label.</summary>
public sealed class ToolTargetTests
{
    [Fact]
    public void A_path_that_fits_is_drawn_whole()
    {
        ToolTargets.Cut("src/core/session.ts", ToolKind.File, maxCharacters: 40).ShouldBe("src/core/session.ts");
    }

    [Fact]
    public void A_path_too_long_keeps_its_first_folder_and_its_file_name()
    {
        ToolTargets.Cut("src/providers/anthropic/adapters/provider.ts", ToolKind.File, maxCharacters: 20).ShouldBe("src/…/provider.ts");
    }

    [Fact]
    public void A_path_keeps_as_many_folders_before_its_file_name_as_fit()
    {
        ToolTargets.Cut("src/providers/anthropic/adapters/provider.ts", ToolKind.File, maxCharacters: 30).ShouldBe("src/…/adapters/provider.ts");
    }

    [Fact]
    public void A_path_from_the_root_keeps_its_leading_slash()
    {
        ToolTargets.Cut("/home/me/code/app/src/provider.ts", ToolKind.File, maxCharacters: 24).ShouldBe("/home/…/src/provider.ts");
    }

    [Fact]
    public void A_path_with_one_folder_is_left_for_the_label_to_cut()
    {
        ToolTargets.Cut("src/a-very-long-file-name-indeed.ts", ToolKind.File, maxCharacters: 10).ShouldBe("src/a-very-long-file-name-indeed.ts");
    }

    [Fact]
    public void A_command_is_never_cut_in_the_middle()
    {
        ToolTargets.Cut("npm test -- providers --reporter=dot --bail", ToolKind.Command, maxCharacters: 12).ShouldBe("npm test -- providers --reporter=dot --bail");
    }

    [Fact]
    public void An_unknown_width_draws_the_path_whole()
    {
        ToolTargets.Cut("src/providers/anthropic/provider.ts", ToolKind.File, maxCharacters: 0).ShouldBe("src/providers/anthropic/provider.ts");
    }

    [Theory]
    [InlineData(75, 12.5, 10)]
    [InlineData(74.9, 12.5, 9)]
    [InlineData(0, 12.5, 0)]
    public void The_characters_that_fit_come_from_the_mono_advance(double width, double fontSize, int expected)
    {
        ToolTargets.CharactersThatFit(width, fontSize).ShouldBe(expected);
    }
}
