using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>A part of an agent or skill file's front matter that is coloured.</summary>
public enum FrontMatterPart
{
    /// <summary>A <c>---</c> line.</summary>
    Fence,

    /// <summary>A key, with its indent, up to its colon.</summary>
    Key,
}

/// <summary>One coloured run: its 0-based line, its first character and its length in characters.</summary>
public readonly record struct FrontMatterSpan(int Line, int Start, int Length, FrontMatterPart Part);

/// <summary>The colours of the front matter an editor shows: the fences' and the keys'.</summary>
public sealed record Gtk4FrontMatterColours(Gtk4Colour Fence, Gtk4Colour Key);

/// <summary>
/// Which runs of a file's front matter are coloured (AgentsMarkdown.dc.html): the opening <c>---</c> on the first line,
/// each <c>key:</c> after it (a nested key with its indent), and the closing <c>---</c>; nothing after it. Reads the
/// file a line at a time and never more than <see cref="MaxLines"/> lines, so colouring as the user types is bounded.
/// </summary>
public static class FrontMatterColouring
{
    /// <summary>A front matter block longer than this is coloured only this far.</summary>
    public const int MaxLines = 200;

    // A key's name is looked for only this far into its line.
    private const int MaxKeyEnd = 128;

    /// <summary>
    /// How much of a line is read (infosec L-1, 2026-12-07): enough for a key and a fence, so a huge line costs no more
    /// than a short one. A longer line is read as this much and <see cref="CutMark"/>, which is never part of a fence.
    /// </summary>
    public const int MostCharsRead = MaxKeyEnd + 1;

    /// <summary>Stands for the rest of a line not read: not whitespace, so a cut line is never taken for a fence.</summary>
    public const char CutMark = '\u2026';

    private const string Fence = "---";
    private const char ByteOrderMark = '﻿';

    /// <param name="lineAt">The text of the 0-based line, without its line end; null past the last line.</param>
    public static IReadOnlyList<FrontMatterSpan> Spans(Func<int, string?> lineAt)
    {
        ArgumentNullException.ThrowIfNull(lineAt);
        List<FrontMatterSpan> spans = [];
        if (lineAt(0) is not { } first || !IsFence(first.TrimStart(ByteOrderMark)))
        {
            return spans;
        }

        spans.Add(new FrontMatterSpan(0, 0, Trimmed(first).Length, FrontMatterPart.Fence));
        for (int line = 1; line < MaxLines && lineAt(line) is { } text; line++)
        {
            if (IsFence(text))
            {
                spans.Add(new FrontMatterSpan(line, 0, Trimmed(text).Length, FrontMatterPart.Fence));
                break;
            }

            if (KeyEnd(text) is int end)
            {
                spans.Add(new FrontMatterSpan(line, 0, end, FrontMatterPart.Key));
            }
        }

        return spans;
    }

    /// <summary>A line as colouring reads it: whole up to <see cref="MostCharsRead"/>, else its start and the cut mark.</summary>
    public static string LineStart(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Length <= MostCharsRead ? line : string.Concat(line.AsSpan(0, MostCharsRead), [CutMark]);
    }

    private static string Trimmed(string line) => line.TrimEnd('\r', ' ', '\t');

    private static bool IsFence(string line) => Trimmed(line) == Fence;

    /// <summary>Where a <c>key:</c> line's key ends (its colon), or null when the line is not a key.</summary>
    private static int? KeyEnd(string line)
    {
        int index = 0;
        int limit = Math.Min(line.Length, MaxKeyEnd);
        while (index < limit && line[index] == ' ')
        {
            index++;
        }

        int nameStart = index;
        while (index < limit && IsNameCharacter(line[index]))
        {
            index++;
        }

        bool colonEndsKey = index < line.Length && line[index] == ':' && (index + 1 == line.Length || char.IsWhiteSpace(line[index + 1]));
        return index > nameStart && colonEndsKey ? index : null;
    }

    private static bool IsNameCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character is '_' or '-';
}

/// <summary>
/// MAUI's <c>Editor</c> draws its text in one colour, and the Markdown view of an agent or skill file colours its front
/// matter (AgentsMarkdown.dc.html): the fences in text-secondary, the keys in accent, the rest in the editor's own ink.
/// This gives every text view the head names two foreground tags and, once a frame after the text changes, reapplies them
/// to the runs <see cref="FrontMatterColouring"/> finds: only the front matter's lines are read, and at most
/// <see cref="FrontMatterColouring.MaxLines"/>. The colours come from the UI's palette and are set again when they change.
/// Stays until MAUI's editor can colour runs of its text.
/// </summary>
public static class EditorHasNoSyntaxColour
{
    // A key of its own: the mapper runs it when the handler is given its view, and never for a property.
    private const string MappingKey = "SaffronEditorFrontMatter";

    private static readonly ConditionalWeakTable<Gtk.TextView, Colouring> Colourings = [];

    /// <param name="coloursOf">The colours an editor's front matter takes, read again when the editor changes; null for an editor not coloured.</param>
    public static void Register(Func<BindableObject, Gtk4FrontMatterColours?> coloursOf) =>
        EditorHandler.Mapper.AppendToMapping(MappingKey, (handler, editor) =>
        {
            if (handler.PlatformView is not Gtk.TextView view || editor is not BindableObject bindable
                || coloursOf(bindable) is null || Colourings.TryGetValue(view, out _))
            {
                return;
            }

            Colourings.Add(view, new Colouring(view, bindable, coloursOf));
        });

    internal sealed class Colouring
    {
        private const string FenceTagName = "saffron-front-matter-fence";
        private const string KeyTagName = "saffron-front-matter-key";

        private readonly Gtk.TextView _view;
        private readonly BindableObject _editor;
        private readonly Func<BindableObject, Gtk4FrontMatterColours?> _coloursOf;
        private readonly Gtk.TextTag _fence;
        private readonly Gtk.TextTag _key;
        private Gtk4FrontMatterColours? _colours;

        // The end of what was coloured last. A mark moves with the text, so a line typed inside the front matter does not
        // push a coloured run past what is cleared next time; text typed at it stays after it (left gravity).
        private Gtk.TextMark? _colouredEnd;
        private bool _pending;

        public Colouring(Gtk.TextView view, BindableObject editor, Func<BindableObject, Gtk4FrontMatterColours?> coloursOf)
        {
            _view = view;
            _editor = editor;
            _coloursOf = coloursOf;
            Gtk.TextTagTable table = view.GetBuffer().GetTagTable();
            _fence = TagNamed(table, FenceTagName);
            _key = TagNamed(table, KeyTagName);
            SetColours();
            editor.PropertyChanged += (_, _) => SetColours();
            view.GetBuffer().OnChanged += (_, _) => Schedule();
            Schedule();
        }

        private static Gtk.TextTag TagNamed(Gtk.TextTagTable table, string name)
        {
            if (table.Lookup(name) is { } existing)
            {
                return existing;
            }

            Gtk.TextTag tag = Gtk.TextTag.New(name);
            table.Add(tag);
            return tag;
        }

        private void SetColours()
        {
            Gtk4FrontMatterColours? colours = _coloursOf(_editor);
            if (colours is null || colours == _colours)
            {
                return;
            }

            _colours = colours;
            _fence.ForegroundRgba = Rgba(colours.Fence);
            _key.ForegroundRgba = Rgba(colours.Key);
        }

        // Once a frame, however many changes it had: a paste or a replaced text is coloured once.
        private void Schedule()
        {
            if (_pending)
            {
                return;
            }

            _pending = true;
            _view.AddTickCallback((_, _) =>
            {
                _pending = false;
                Apply();
                return false;
            });
        }

        internal void Apply()
        {
            Gtk.TextBuffer buffer = _view.GetBuffer();
            int lines = buffer.GetLineCount();
            if (_colouredEnd is { } colouredEnd)
            {
                buffer.GetStartIter(out Gtk.TextIter start);
                buffer.GetIterAtMark(out Gtk.TextIter end, colouredEnd);
                buffer.RemoveTag(_fence, start, end);
                buffer.RemoveTag(_key, start, end);
            }

            IReadOnlyList<FrontMatterSpan> spans = FrontMatterColouring.Spans(line => line < lines ? LineText(buffer, line, lines) : null);
            foreach (FrontMatterSpan span in spans)
            {
                buffer.GetIterAtLineOffset(out Gtk.TextIter from, span.Line, span.Start);
                buffer.GetIterAtLineOffset(out Gtk.TextIter to, span.Line, span.Start + span.Length);
                buffer.ApplyTag(span.Part == FrontMatterPart.Fence ? _fence : _key, from, to);
            }

            Gtk.TextIter last = LineStart(buffer, spans.Count == 0 ? 0 : spans[^1].Line + 1, lines);
            if (_colouredEnd is null)
            {
                _colouredEnd = buffer.CreateMark(null, last, true);
            }
            else
            {
                buffer.MoveMark(_colouredEnd, last);
            }
        }

        private static Gtk.TextIter LineStart(Gtk.TextBuffer buffer, int line, int lines)
        {
            if (line >= lines)
            {
                buffer.GetEndIter(out Gtk.TextIter end);
                return end;
            }

            buffer.GetIterAtLine(out Gtk.TextIter start, line);
            return start;
        }

        private static string LineText(Gtk.TextBuffer buffer, int line, int lines)
        {
            // Only the line's start is copied out of GTK (infosec L-1): a key and a fence fit in it.
            Gtk.TextIter start = LineStart(buffer, line, lines);
            Gtk.TextIter end = start.Copy();
            if (!end.EndsLine())
            {
                end.ForwardToLineEnd();
            }

            if (end.GetLineOffset() - start.GetLineOffset() <= FrontMatterColouring.MostCharsRead)
            {
                return buffer.GetText(start, end, false);
            }

            end = start.Copy();
            end.ForwardChars(FrontMatterColouring.MostCharsRead);
            return buffer.GetText(start, end, false) + FrontMatterColouring.CutMark;
        }

        private static Gdk.RGBA Rgba(Gtk4Colour colour) => new()
        {
            Red = (float)colour.Red,
            Green = (float)colour.Green,
            Blue = (float)colour.Blue,
            Alpha = (float)colour.Alpha,
        };
    }
}
