using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The GTK4 correction for an editor whose text is replaced (src/Saffron.Platform.Linux/README.md; the slice 3 live check).</summary>
[Collection(nameof(EditorTextReplacementTests))]
public sealed class EditorTextReplacementTests : IDisposable
{
    public void Dispose() => EditorTextReplacement.GoesThroughEmpty = false;

    [Theory]
    [InlineData(true, "old", "new", new[] { "", "new" })]
    [InlineData(true, "", "new", new[] { "new" })]
    [InlineData(true, "old", "", new[] { "" })]
    [InlineData(true, "same", "same", new[] { "same" })]
    [InlineData(false, "old", "new", new[] { "new" })]
    public void Other_non_empty_text_goes_through_empty_only_where_the_head_says(bool throughEmpty, string current, string next, string[] sets)
    {
        EditorTextReplacement.GoesThroughEmpty = throughEmpty;
        List<string> seen = [];

        EditorTextReplacement.Replace(current, next, seen.Add);

        seen.ShouldBe(sets);
    }
}
