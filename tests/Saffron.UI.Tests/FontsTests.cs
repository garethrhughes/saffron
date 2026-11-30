using Saffron.Testing;
using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class FontsTests
{
    [Fact]
    public void Registers_the_seven_weights_the_frames_load_one_alias_each()
    {
        Fonts.All.Select(face => face.Alias).ShouldBe(
            ["Geist400", "Geist500", "Geist600", "Geist700", "GeistMono400", "GeistMono500", "GeistMono600"]);
    }

    [Fact]
    public void Every_registered_file_is_bundled_and_nothing_else_is()
    {
        string directory = RepositoryRoot.Combine("assets", "fonts");

        Directory.GetFiles(directory, "*.ttf").Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .ShouldBe(Fonts.All.Select(face => face.FileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_open_font_licence_ships_with_the_fonts()
    {
        File.ReadAllText(RepositoryRoot.Combine("assets", "fonts", "OFL.txt")).ShouldContain("SIL Open Font License, Version 1.1");
    }

    [Fact]
    public void An_unknown_alias_is_an_error_not_a_silent_fallback()
    {
        Should.Throw<ArgumentException>(() => Fonts.Face("Arial"));
    }

    [Fact]
    public void The_mark_metrics_are_the_top_bar_deltas_section_8_values()
    {
        Metrics.TopBar.MarkSize.ShouldBe(19);
        Metrics.TopBar.MarkViewBox.ShouldBe(64);
        Metrics.TopBar.MarkSidePetalRotation.ShouldBe(30);
        Metrics.TopBar.MarkPivotX.ShouldBe(32);
        Metrics.TopBar.MarkPivotY.ShouldBe(56);
        Metrics.TopBar.MarkThreadStroke.ShouldBe(3.5);
        Metrics.TopBar.MarkNameGap.ShouldBe(8);
    }
}
