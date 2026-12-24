using System.Collections.Generic;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Issue #84: what a listener to a text view's buffer is told while its text is replaced from code. The backend tells the editor each text it
/// is told, and the editor's binding answered the passing empty one for ever. The buffer is GTK's own; it needs no display.
/// </summary>
public sealed class EditorTextInOneStepTests : IDisposable
{
    private readonly Gtk.TextBuffer _buffer;
    private readonly EditorTextInOneStep _step;
    private readonly List<string> _told = [];

    public EditorTextInOneStepTests()
    {
        Gtk.Module.Initialize();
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
