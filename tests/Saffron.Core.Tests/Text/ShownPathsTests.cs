using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0017, AC-8, infosec L-2 and L-3: a path someone else chose, as shown and logged.</summary>
public sealed class ShownPathsTests
{
    [Fact]
    public void A_short_path_is_whole()
    {
        ShownPaths.Of("repo/notes.txt").ShouldBe("repo/notes.txt");
    }

    [Fact]
    public void Hidden_characters_are_drawn_visibly()
    {
        ShownPaths.Of("repo/evil\u202Etxt.md\n").ShouldBe("repo/evil\uFFFDtxt.md\uFFFD");
    }

    [Fact]
    public void A_long_path_is_cut_in_its_middle_keeping_its_first_folder_and_its_name()
    {
        string shown = ShownPaths.Of("repo/" + new string('a', 300) + "/end.txt");

        shown.Length.ShouldBe(ShownPaths.MostCharacters);
        shown.ShouldStartWith("repo/aaa");
        shown.ShouldEndWith("aaa/end.txt");
        shown.Count(character => character == '\u2026').ShouldBe(1);
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        string emoji = char.ConvertFromUtf32(0x1F600);
        string shown = ShownPaths.Of(string.Concat(Enumerable.Repeat(emoji, 100)), 11);

        shown.Where(char.IsSurrogate).Count().ShouldBe(shown.Length - 1);
        shown.ShouldBe(emoji + emoji + "\u2026" + emoji + emoji);
    }
}
