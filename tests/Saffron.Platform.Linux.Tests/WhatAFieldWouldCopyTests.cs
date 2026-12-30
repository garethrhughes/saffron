using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0047, DQ-492: whose Ctrl+C is in a dialog's field (skipped but on an X display, <see cref="GtkLibrary"/>).</summary>
[Collection(nameof(GLibMainContext))]
public sealed class WhatAFieldWouldCopyTests
{
    public WhatAFieldWouldCopyTests() => Assert.SkipUnless(GtkLibrary.IsX11, "GTK has no X display here.");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_field_says_whether_it_hides_what_is_typed_and_whether_something_is_selected(bool isShown)
    {
        Gtk.Text text = Gtk.Text.New();
        text.SetText("typed");
        text.SetVisibility(isShown);

        WhatAFieldWouldCopy.HasSelection(text).ShouldBeFalse();
        WhatAFieldWouldCopy.Of(text).ShouldBe(isShown ? FieldText.NothingSelected : FieldText.Hidden);
        text.SelectRegion(1, 3);

        WhatAFieldWouldCopy.HasSelection(text).ShouldBeTrue();
        WhatAFieldWouldCopy.IsHidden(text).ShouldBe(!isShown);

        // Hidden before selected: a password is never said to be there to copy.
        WhatAFieldWouldCopy.Of(text).ShouldBe(isShown ? FieldText.Selected : FieldText.Hidden);
    }

    [Fact]
    public void So_does_a_text_of_several_lines_and_nothing_else_is_a_field()
    {
        Gtk.TextView view = Gtk.TextView.New();
        Gtk.TextBuffer buffer = view.GetBuffer();
        buffer.SetText("typed", -1);
        buffer.GetBounds(out Gtk.TextIter start, out Gtk.TextIter end);
        buffer.PlaceCursor(start);
        WhatAFieldWouldCopy.HasSelection(view).ShouldBeFalse();

        buffer.SelectRange(start, end);

        (WhatAFieldWouldCopy.HasSelection(view), WhatAFieldWouldCopy.IsHidden(view)).ShouldBe((true, false));
        (WhatAFieldWouldCopy.HasSelection(null), WhatAFieldWouldCopy.IsHidden(Gtk.Button.New())).ShouldBe((false, false));
        (WhatAFieldWouldCopy.Of(view), WhatAFieldWouldCopy.Of(null), WhatAFieldWouldCopy.Of(Gtk.Button.New())).ShouldBe((FieldText.Selected, FieldText.None, FieldText.None));
    }
}
