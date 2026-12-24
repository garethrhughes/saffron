using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0041, AC-13a: text from an agent never reaches a label as markup, where GTK would draw a link of its own that opens at a press. Markup is given to a
/// widget in one file, which escapes every text it is made of.
/// </summary>
public sealed partial class MarkupPlacementTests
{
    [GeneratedRegex(@"\bSetMarkup|\bset_markup|\bUseMarkup\b|\bSetUseMarkup\b|\bSetTooltipMarkup\b|TextType\.Html")]
    private static partial Regex Markup();

    [Fact]
    public void Markup_is_given_to_a_widget_in_one_file() =>
        Directory.EnumerateFiles(RepositoryRoot.Combine("src"), "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal))
            .Where(file => Markup().IsMatch(File.ReadAllText(RepositoryRoot.Combine(file.Split('/')))))
            .ShouldBe(["src/Saffron.Platform.Linux/Corrections/SpanMarkupUsesAliasAndPoints.cs"]);
}
