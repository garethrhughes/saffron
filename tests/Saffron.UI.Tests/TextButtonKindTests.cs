using Saffron.UI.Controls;
using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The text-only button kinds (DELTA-2026-12-01-design-answers.md, item 1) and their stylesheet classes.</summary>
public sealed class TextButtonKindTests
{
    /// <summary>DQ-29: "Use this version anyway" is a ghost with warn text: no fill, no border, the transparent kind's washes.</summary>
    [Fact]
    public void The_warn_ghost_has_its_own_class_and_follows_the_transparent_row()
    {
        ButtonStates.ClassOf(TextButtonKind.GhostWarn).ShouldBe(ControlClasses.TextGhostWarn);
        ButtonStates.KindOf(TextButtonKind.GhostWarn).ShouldBe(ButtonKind.Transparent);
    }

    [Fact]
    public void Every_text_button_kind_has_a_class_of_its_own_that_no_variant_shares()
    {
        string[] classes = [.. Enum.GetValues<TextButtonKind>().Select(ButtonStates.ClassOf)];

        classes.ShouldBeUnique();
        classes.ShouldAllBe(name => ButtonStates.Shapes.All(shape => shape.Name != name));
    }
}
