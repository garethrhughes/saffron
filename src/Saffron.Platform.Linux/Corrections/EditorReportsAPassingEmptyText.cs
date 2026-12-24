using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Issue #84: setting an <c>Editor</c>'s text from code while it held other text left the app at full CPU for ever. GTK replaces a buffer's
/// text by deleting it and then inserting the new one, and says "changed" after each; the stock <c>EditorHandler</c> gives the editor whatever
/// the buffer holds at each, so first the passing empty text. MAUI keeps both for after the set it is in, then sets the editor to empty, which
/// empties the buffer again, then to the new text, and so on: each set asks for the next. Text set where there was none, or cleared, is one
/// change and ends; so does what the user types. Here the first of the two is kept from every listener, so a replacement is told once, as it
/// ends. Needs <see cref="WholePixelEditorHandler"/>, whose buffer it is told of. Delete when <c>EditorHandler.MapText</c> stops listening to
/// the buffer while it sets it.
/// <para>
/// GTK also leaves the caret at the end of a text it is given. When that text ends with the one it replaces, which is a kept draft put before
/// what the user has begun to type (the new thread's form), the caret stays where it was in theirs.
/// </para>
/// </summary>
public static class EditorReportsAPassingEmptyText
{
    // The box around the editor grows over the three frames after its text changed (EditorDoesNotGrowWithItsText), then is laid out.
    private const int FramesUntilTheBoxHasGrown = 4;

    public static void Register() =>
        EditorHandler.Mapper.ModifyMapping(nameof(IText.Text), (handler, editor, backend) =>
        {
            if (handler is WholePixelEditorHandler { TextInOneStep: { } step })
            {
                if (step.Set(editor.Text, () => backend?.Invoke(handler, editor)) && handler.PlatformView is { } view)
                {
                    KeepCaretInView(view);
                }
            }
            else
            {
                backend?.Invoke(handler, editor);
            }
        });

    private static void KeepCaretInView(Gtk.TextView view)
    {
        int left = FramesUntilTheBoxHasGrown;
        view.AddTickCallback((_, _) =>
        {
            view.ScrollMarkOnscreen(view.GetBuffer().GetInsert());
            return --left > 0;
        });
    }
}

/// <summary>
/// Keeps a buffer's listeners from the empty text between a text and the one that replaces it. Make it before any other listens: GTK tells
/// them in the order they came, and this one ends the telling.
/// </summary>
public sealed class EditorTextInOneStep : IDisposable
{
    private const string Changed = "changed";

    private readonly Gtk.TextBuffer _buffer;
    private bool _textIsComing;

    public EditorTextInOneStep(Gtk.TextBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        _buffer = buffer;
        _buffer.OnChanged += OnChanged;
    }

    /// <summary>
    /// Runs <paramref name="set"/>, which gives the buffer <paramref name="text"/>. True when that only put text before what was there: the
    /// caret is then where it was in it.
    /// </summary>
    public bool Set(string? text, Action set)
    {
        ArgumentNullException.ThrowIfNull(set);
        int afterCaret = CharactersAfterCaretWhenPutBefore(text);
        bool before = _textIsComing;
        // GTK reads text up to its first NUL: one that starts with it puts nothing in, so the emptying is the end and is told.
        _textIsComing = !string.IsNullOrEmpty(text) && text[0] != '\0';
        try
        {
            set();
        }
        finally
        {
            _textIsComing = before;
        }

        if (afterCaret < 0)
        {
            return false;
        }

        _buffer.GetIterAtOffset(out Gtk.TextIter caret, _buffer.GetCharCount() - afterCaret);
        _buffer.PlaceCursor(caret);
        return true;
    }

    /// <summary>How many characters, as GTK counts them, follow the caret; -1 unless <paramref name="text"/> is what is there with more before it.</summary>
    private int CharactersAfterCaretWhenPutBefore(string? text)
    {
        int count = _buffer.GetCharCount();
        if (text is null || count == 0 || text.Length <= count)
        {
            return -1;
        }

        _buffer.GetBounds(out Gtk.TextIter start, out Gtk.TextIter end);
        string there = _buffer.GetText(start, end, true);
        if (text.Length <= there.Length || !text.EndsWith(there, StringComparison.Ordinal))
        {
            return -1;
        }

        _buffer.GetIterAtMark(out Gtk.TextIter caret, _buffer.GetInsert());
        return count - caret.GetOffset();
    }

    public void Dispose() => _buffer.OnChanged -= OnChanged;

    private void OnChanged(Gtk.TextBuffer sender, EventArgs args)
    {
        if (_textIsComing && _buffer.GetCharCount() == 0)
        {
            GObject.Functions.SignalStopEmissionByName(_buffer, Changed);
        }
    }
}
