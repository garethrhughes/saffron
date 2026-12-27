using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0047: a scroll view has no colour of its own. GTK gives a widget's colour to its unnamed parts too, and a scrolled window has one at its top and one at its bottom,
/// 40 px high, that lie over the content wherever there is more of it (<c>undershoot</c>): lines the user has to read were painted over, and still counted as in view. The
/// colour goes on what the scroll view stands in. That each line is drawn is checked in the pixels (<c>scripts/fidelity/reading.py</c>).
/// </summary>
public sealed partial class ScrollViewColourTests
{
    private const string Sets = @"(?:(?:SetDynamicResource|SetValue|SetBinding|SetAppThemeColor)\(\s*(?:\w+\.)*Background(?:Color)?Property|Background(?:Color)?\s*=(?!=))";

    [GeneratedRegex(@"\bclass\s+(\w+)[^{;\n]*?:\s*(\w+)")]
    private static partial Regex Class();

    [Fact]
    public void No_scroll_view_has_a_colour_of_its_own()
    {
        (string Path, string Text)[] files = [.. Sources()];
        string[] kinds = ScrollViews(files.Select(file => file.Text));
        kinds.ShouldContain("VirtualList");
        Dictionary<string, string> texts = files.ToDictionary(file => file.Path, file => file.Text);
        files.Where(file => IsColoured(file.Text, kinds, texts.GetValueOrDefault(file.Path[..^".cs".Length]))).Select(file => file.Path).ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: each way a scroll view gets a colour is found.</summary>
    [Theory]
    [InlineData("<ScrollView x:Name=\"A\"\n BackgroundColor=\"{DynamicResource Color.TermBg}\">")]
    [InlineData("<c:VirtualList Background=\"Red\" />")]
    [InlineData("<Style TargetType=\"ScrollView\">")]
    [InlineData("private readonly VirtualList _list = new();\n _list.SetDynamicResource(BackgroundColorProperty, \"Color.TermBg\");")]
    [InlineData("private VirtualList? _list;\n _list = new VirtualList { Source = rows };\n _list.SetDynamicResource(VisualElement.BackgroundColorProperty, \"Color.TermBg\");")]
    [InlineData("ScrollView area = new();\n area.BackgroundColor = colour;")]
    [InlineData("return new ScrollView { Content = text, BackgroundColor = colour };")]
    [InlineData("class Pane : ScrollView { public Pane() => this.SetDynamicResource(BackgroundColorProperty, \"Color.TermBg\"); }")]
    [InlineData("class Pane : ScrollView\n{\n public Pane()\n {\n  Spacing = 1;\n  SetDynamicResource(BackgroundColorProperty, \"Color.TermBg\");\n }\n}")]
    [InlineData("class Pane : ScrollView\n{\n public Pane()\n {\n  BackgroundColor = colour;\n }\n}")]
    [InlineData("Style style = new Style(typeof(VirtualList));")]
    [InlineData("Style style = new(typeof(VirtualList));")]
    [InlineData("<c:VirtualList>\n <c:VirtualList.Background>\n  <SolidColorBrush />\n </c:VirtualList.Background>\n</c:VirtualList>")]
    [InlineData("Page.BackgroundColor = colour;", "<Grid><ScrollView Grid.Row=\"1\"\n x:Name=\"Page\" /></Grid>")]
    [InlineData("Page.SetDynamicResource(BackgroundColorProperty, \"Color.TermBg\");", "<c:VirtualList x:Name=\"Page\">")]
    public void Each_way_to_colour_one_is_found(string source, string? markup = null) => IsColoured(source, ["ScrollView", "VirtualList"], markup).ShouldBeTrue();

    [Theory]
    [InlineData("<ScrollView><Grid BackgroundColor=\"{DynamicResource Color.TermBg}\" /></ScrollView>")]
    [InlineData("ScrollView area = new();\n Border box = new() { Content = area };\n box.SetDynamicResource(BackgroundColorProperty, \"Color.TermBg\");")]
    [InlineData("class Pane : ScrollView { public Pane() => Content = _text; }\nclass Box : Border { public Box() => SetDynamicResource(BackgroundColorProperty, \"Color.TermBg\"); }")]
    [InlineData("class Pane : ScrollView { public Pane() { _holder.BackgroundColor = colour; } }")]
    [InlineData("Page.BackgroundColor = colour;", "<Grid x:Name=\"Page\"><ScrollView x:Name=\"List\" /></Grid>")]
    public void What_it_stands_in_or_holds_may_have_one(string source, string? markup = null) => IsColoured(source, ["ScrollView", "VirtualList"], markup).ShouldBeFalse();

    /// <param name="markup">The .xaml that <paramref name="text"/> is the code of, whose scroll views it can name.</param>
    private static bool IsColoured(string text, string[] kinds, string? markup)
    {
        string kind = $"(?:{string.Join('|', kinds)})";
        if (Regex.IsMatch(text, $@"<(?:\w+:)?{kind}\b[^>]*?\sBackground(?:Color)?\s*=") || Regex.IsMatch(text, $@"TargetType=""(?:\{{x:Type\s+)?(?:\w+:)?{kind}\b")
            || Regex.IsMatch(text, $@"\bnew\s+{kind}\s*(?:\([^)]*\))?\s*\{{[^;]*?\bBackground(?:Color)?\s*=")
            || Regex.IsMatch(text, $@"<(?:\w+:)?{kind}\.Background(?:Color)?\b") || Regex.IsMatch(text, $@"\bnew(?:\s+Style)?\s*\(\s*typeof\(\s*(?:\w+\.)*{kind}\s*\)")
            || Regex.Matches(text, $@"\bclass\s+\w+[^{{;\n]*?:\s*{kind}\b").Any(own => Regex.IsMatch(BodyAt(text, own.Index), $@"(?<![\w.])(?:this\.)?{Sets}")))
        {
            return true;
        }

        string[] names =
        [
            .. Regex.Matches(text, $@"\b{kind}\??\s+(\w+)\s*(?:=|;|\{{|,|\))").Select(match => match.Groups[1].Value),
            .. Regex.Matches(text, $@"\b(\w+)\s*=\s*new\s+{kind}\b").Select(match => match.Groups[1].Value),
            .. Regex.Matches(markup ?? string.Empty, $@"<(?:\w+:)?{kind}\b[^>]*?\sx:Name=""(\w+)""").Select(match => match.Groups[1].Value),
        ];
        return names.Distinct().Any(name => Regex.IsMatch(text, $@"\b{name}[?!]?\.{Sets}"));
    }

    /// <summary>From the first brace after <paramref name="at"/> to the one that closes it.</summary>
    private static string BodyAt(string text, int at)
    {
        int begin = text.IndexOf('{', at);
        int depth = 0;
        for (int index = Math.Max(begin, 0); begin >= 0 && index < text.Length; index++)
        {
            depth += text[index] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return text[begin..index];
            }
        }

        return begin < 0 ? string.Empty : text[begin..];
    }

    /// <summary>MAUI's, and each of Saffron's own that is one.</summary>
    private static string[] ScrollViews(IEnumerable<string> texts)
    {
        (string Name, string Base)[] classes = [.. texts.SelectMany(text => Class().Matches(text)).Select(match => (match.Groups[1].Value, match.Groups[2].Value))];
        HashSet<string> kinds = ["ScrollView"];
        while (classes.Any(type => kinds.Contains(type.Base) && kinds.Add(type.Name)))
        {
        }

        return [.. kinds];
    }

    private static IEnumerable<(string Path, string Text)> Sources() =>
        Directory.EnumerateFiles(RepositoryRoot.Combine("src"), "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal))
            .Select(file => (Path: Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/'), Text: File.ReadAllText(file)))
            .Where(file => !file.Path.Contains("/obj/", StringComparison.Ordinal) && !file.Path.Contains("/bin/", StringComparison.Ordinal));
}
