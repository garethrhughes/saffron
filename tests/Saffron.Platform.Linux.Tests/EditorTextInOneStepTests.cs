using System.Collections.Generic;
using System.Runtime.InteropServices;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Issue #84: what a listener to a text view's buffer is told while its text is replaced from code. The backend tells the editor each text it
/// is told, and the editor's binding answered the passing empty one for ever. The buffer is GTK's own, and needs no display as long
/// as nothing calls <c>gtk_init</c>: <c>Gtk.Module.Initialize</c> does, and without a display that ends the test process (CI's test job has
/// none). So only the library is found here, which is all a buffer asks for.
/// </summary>
[Collection(nameof(GLibMainContext))]
public sealed class EditorTextInOneStepTests : IDisposable
{
    private readonly Gtk.TextBuffer _buffer;
    private readonly EditorTextInOneStep _step;
    private readonly List<string> _told = [];

    static EditorTextInOneStepTests()
    {
        GObject.Module.Initialize();
        NativeLibrary.SetDllImportResolver(typeof(Gtk.TextBuffer).Assembly, (name, _, _) => name == "Gtk" ? NativeLibrary.Load("libgtk-4.so.1") : IntPtr.Zero);
    }

    public EditorTextInOneStepTests()
    {
        _buffer = Gtk.TextBuffer.New(null);
        _step = new EditorTextInOneStep(_buffer);
        _buffer.OnChanged += (_, _) => _told.Add(Text());
    }

    public void Dispose() => _step.Dispose();

    [Fact]
    public void Text_replaced_by_other_text_is_told_once_and_never_as_empty()
    {
        Set("one");
        _told.Clear();

        Set("two\nlines");

        _told.ShouldBe(["two\nlines"]);
        Text().ShouldBe("two\nlines");
    }

    [Fact]
    public void Cleared_text_is_told_as_empty()
    {
        Set("one");
        _told.Clear();

        Set(string.Empty);

        _told.ShouldBe([string.Empty]);
    }

    /// <summary>GTK reads text up to its first NUL, so this one puts nothing in: the old text is gone, and that is told.</summary>
    [Fact]
    public void Replacing_text_that_puts_nothing_in_is_told_as_empty()
    {
        Set("one");
        _told.Clear();

        Set("\0two");

        _told.ShouldBe([string.Empty]);
        Text().ShouldBeEmpty();
    }

    [Fact]
    public void Replacing_text_that_puts_nothing_in_an_empty_buffer_is_not_told()
    {
        Set("\0two");

        _told.ShouldBeEmpty();
    }

    [Fact]
    public void Text_the_user_deletes_after_a_replacement_is_told_as_empty()
    {
        Set("one");
        Set("two");
        _told.Clear();

        // What a key does: the buffer is changed with nothing being set.
        _buffer.SetText(string.Empty, -1);

        _told.ShouldBe([string.Empty]);
    }

    [Fact]
    public void Once_let_go_it_holds_nothing_back()
    {
        Set("one");
        _step.Dispose();
        _told.Clear();

        Set("two");

        _told.ShouldBe([string.Empty, "two"]);
    }

    private void Set(string text) => _step.Set(text, () => _buffer.SetText(text, -1));

    private string Text()
    {
        _buffer.GetStartIter(out Gtk.TextIter start);
        _buffer.GetEndIter(out Gtk.TextIter end);
        return _buffer.GetText(start, end, false);
    }
}
