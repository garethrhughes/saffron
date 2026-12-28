using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0047, DQ-343: what is selected has the theme's title-ink on its selection-bg, everywhere. No test sees the head, so its source is read here; EditorSelectionInkTests
/// draws that ink with the app's style sheet.
/// </summary>
public sealed partial class SelectionInkPlacementTests
{
    [Fact]
    public void The_head_gives_one_ink_to_every_selection()
    {
        string shell = File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App.Linux", "Gtk4Shell.cs"));

        Style().Match(shell).Groups["style"].Value.ShouldBe("Hex(palette.SelectionBg), Math.Round(palette.SelectionBg.Alpha, 2), Hex(palette.TitleInk)");
        Made().Count(shell).ShouldBe(0, "a selection's colours are made in one place");
        shell.ShouldContain("Selection: Selection(palette)", Case.Sensitive);
    }

    [GeneratedRegex(@"Gtk4SelectionStyle Selection\(SaffronPalette palette\) =>\s+new\((?<style>.*)\);")]
    private static partial Regex Style();

    [GeneratedRegex(@"new Gtk4SelectionStyle\(")]
    private static partial Regex Made();
}
