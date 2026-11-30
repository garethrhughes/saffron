using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// "Never a raw hex in a component" (ADR 0015). The banned-API analyzer already fails the build on a colour
/// constructed in C# or written in XAML (MAUI 11 compiles XAML to C#); this guard reads the sources, so it
/// also catches a literal inside a string or a suppressed diagnostic. Generated files are the one exemption.
/// </summary>
public sealed partial class NoRawColourGuardTests
{
    private static readonly string UiDirectory = RepositoryRoot.Combine("src", "Saffron.UI");
    private static readonly string GeneratedDirectory = Path.Combine(UiDirectory, "Design", "Generated") + Path.DirectorySeparatorChar;

    public static TheoryData<string, bool> Samples => new()
    {
        { "<Border BackgroundColor=\"#282c34\" />", true },
        { "<Border BackgroundColor=\"#FFF\" />", true },
        { "<Label TextColor=\"#80ffffff\" />", true },
        { "Color c = Color.FromArgb(\"282c34\");", true },
        { "Color c = Color.FromRgb(1, 2, 3);", true },
        { "Color c = Color.FromRgba(1, 2, 3, 4);", true },
        { "Color c = new Color(1, 2, 3);", true },
        { "view.BackgroundColor = Colors.White;", true },
        { "<Border BackgroundColor=\"Red\" />", true },
        { "<Label TextColor=\"White\" />", true },
        { "<Path Stroke=\"Black\" />", true },
        { "<Path Fill=\"transparent\" />", true },
        { "string css = \"rgba(255, 255, 255, 0.16)\";", true },
        { "#pragma warning disable RS0030", true },
        { "[SuppressMessage(\"ApiDesign\", \"RS0030\")]", true },
        { "<Border BackgroundColor=\"{DynamicResource Color.Surface}\" />", false },
        { "<Label Text=\"Issue #1234\" />", false },
        { "SetValue(Label.TextColorProperty, palette.Surface);", false },
        { "/// The plan's banned list: Color.FromArgb and Colors.* are errors.", false },
        { "<!-- was #282c34 before tokens -->", false },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void The_guard_recognises_a_raw_colour(string line, bool isRawColour)
    {
        (Violations("Sample.xaml", line).Count > 0).ShouldBe(isRawColour, line);
    }

    [Fact]
    public void No_source_file_in_Saffron_UI_outside_the_generated_folder_holds_a_raw_colour()
    {
        string[] files = [.. SourceFiles()];
        files.Length.ShouldBeGreaterThan(10, "the guard found too few files to mean anything");

        string[] violations = [.. files.SelectMany(file => Violations(Path.GetRelativePath(UiDirectory, file), File.ReadAllText(file)))];

        violations.ShouldBeEmpty();
    }

    [Fact]
    public void The_generated_folder_is_the_only_place_the_guard_skips_and_it_does_hold_colours()
    {
        string palette = File.ReadAllText(Path.Combine(GeneratedDirectory, "SaffronPalette.g.cs"));

        Violations("SaffronPalette.g.cs", palette).ShouldNotBeEmpty();
        SourceFiles().ShouldNotContain(file => file.StartsWith(GeneratedDirectory, StringComparison.Ordinal));
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(UiDirectory, "*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => !file.StartsWith(GeneratedDirectory, StringComparison.Ordinal));

    private static List<string> Violations(string file, string text)
    {
        List<string> found = [];
        string[] lines = Comment().Replace(text, match => new string('\n', match.Value.Count(character => character == '\n'))).Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            foreach (Regex pattern in (Regex[])[HexColour(), ColourFactory(), ColourConstructor(), NamedColours(), NamedColourAttribute(), CssColourFunction(), Suppression()])
            {
                if (pattern.IsMatch(lines[index]))
                {
                    found.Add($"{file}:{index + 1}: {lines[index].Trim()}");
                    break;
                }
            }
        }

        return found;
    }

    // C# and XAML comments may mention colours; code and markup may not.
    [GeneratedRegex(@"<!--.*?-->|/\*.*?\*/|//[^\n]*", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex("\"#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\"|[>\\s]#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\\b")]
    private static partial Regex HexColour();

    [GeneratedRegex(@"\bColor\.(From\w+|Parse)\s*\(")]
    private static partial Regex ColourFactory();

    [GeneratedRegex(@"\bnew\s+Color\s*\(")]
    private static partial Regex ColourConstructor();

    [GeneratedRegex(@"\bColors\.\w+")]
    private static partial Regex NamedColours();

    [GeneratedRegex("\\b(?:\\w*Color|Stroke|Fill|Background|Color)=\"(?!\\{)[A-Za-z]+\"")]
    private static partial Regex NamedColourAttribute();

    [GeneratedRegex(@"\b(?:rgba?|hsla?)\s*\(")]
    private static partial Regex CssColourFunction();

    [GeneratedRegex(@"\bRS0030\b")]
    private static partial Regex Suppression();
}
