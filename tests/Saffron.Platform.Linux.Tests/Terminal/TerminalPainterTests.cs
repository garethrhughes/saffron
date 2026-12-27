using System.Runtime.InteropServices;
using Saffron.Contracts.Shells;
using Saffron.Platform.Linux.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Terminal;

/// <summary>Feature 0045, AC-7: the nodes a frame is made of, with GTK's own but on no display; how they look is <c>scripts/fidelity/check-shell.sh</c>'s to show.</summary>
public sealed partial class TerminalPainterTests : IDisposable
{
    private const double Width = 400, Height = 100;
    private const int Marker = 0x123456;

    private readonly nint _context;
    private readonly List<string> _failures = [];
    private readonly SlowClock _clock = new();
    private TerminalPainter? _painter;

    public TerminalPainterTests()
    {
        Assert.SkipUnless(NodeTree.CanMakeNodes, "This GTK makes no render nodes without a display.");
        _context = pango_font_map_create_context(pango_cairo_font_map_get_default());
    }

    private static ShellRow Row(string text, int? cells = null) => new([new ShellRun(0, cells ?? text.Length, text, ShellStyle.Plain)]);

    private static ShellFrame Frame(params ShellRow[] rows) => new(new ShellSize(40, rows.Length), 1, 0, 0, rows.Length, [.. rows], null, null);

    private void Make(Func<ShellRow, (int From, int To)?, double, TerminalLook, RowDrawing>? drawing = null) =>
        _painter = new TerminalPainter(TerminalDrawingTests.Metrics, _context, _clock, _failures.Add, drawing);

    private (NodeTree Nodes, bool IsWhole) Draw(ShellFrame frame, TerminalLook? look = null, TerminalOverlay? overlay = null)
    {
        if (_painter is null)
        {
            Make();
        }

        nint snapshot = NodeTree.NewSnapshot();
        bool isWhole = _painter!.Draw(snapshot, new TerminalPicture(frame, look ?? TerminalDrawingTests.Look, null, 10), overlay ?? new TerminalOverlay(true, true, string.Empty), Width, Height);

        // Drawn after the terminal, and where it isn't: in no clip when the terminal has popped what it pushed.
        Mark(snapshot);
        return (new NodeTree(snapshot), isWhole);
    }

    private static unsafe void Mark(nint snapshot)
    {
        float* colour = stackalloc float[4] { 0x12 / 255f, 0x34 / 255f, 0x56 / 255f, 1 };
        float* bounds = stackalloc float[4] { -100, -100, 1, 1 };
        gtk_snapshot_append_color(snapshot, colour, bounds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("what the user typed")]
    public void What_throws_in_a_row_costs_that_row_alone(string? thrown)
    {
        ShellRow a = Row("a"), b = Row("b"), c = Row("c");
        Make((row, selected, tall, look) =>
        {
            RowDrawing drawing = RowDrawing.Of(row, selected, tall, look, TerminalDrawingTests.Metrics);
            if (row != b)
            {
                return drawing;
            }

            // Before anything is made of it, or with its clip pushed.
            return thrown is not null ? throw new InvalidOperationException(thrown) : drawing with { Texts = [drawing.Texts[0] with { Text = null! }] };
        });

        (NodeTree nodes, bool isWhole) = Draw(Frame(a, b, c));

        using (nodes)
        {
            nodes.Texts.Count.ShouldBe(2);
            nodes.Rows.Count.ShouldBe(2);
            nodes.Outside.ShouldContain(Marker);
        }

        isWhole.ShouldBeTrue();
        _failures.ShouldBe([thrown is null ? nameof(NullReferenceException) : nameof(InvalidOperationException)]);

        // It is not tried again at every frame.
        Draw(Frame(a, b, c)).Nodes.Dispose();
        _failures.Count.ShouldBe(1);
    }

    [Fact]
    public void A_keycap_is_drawn()
    {
        (NodeTree nodes, _) = Draw(Frame(Row("#\ufe0f", cells: 2)) with { Cursor = new ShellCursor(0, 0, 2, ShellCursorShape.Block, false) });
        using (nodes)
        {
            // Some fonts have no key: then a digit alone. Once in the row and once on the cursor.
            nodes.Texts.Count.ShouldBeGreaterThanOrEqualTo(2);
        }

        _failures.ShouldBeEmpty();
    }

    [Fact]
    public void A_rows_node_is_let_go_of_with_it()
    {
        ShellRow a = Row("a"), b = Row("b");
        List<nint> rows;
        using (NodeTree nodes = Draw(Frame(a, b)).Nodes)
        {
            rows = [.. nodes.Rows.Select(NodeTree.Keep)];
        }

        rows.Count.ShouldBe(2);
        rows.ShouldAllBe(row => NodeTree.References(row) > 1);

        // The second is gone from the screen.
        Draw(Frame(a, ShellRow.Blank)).Nodes.Dispose();
        NodeTree.References(rows[0]).ShouldBeGreaterThan(1);
        NodeTree.References(rows[1]).ShouldBe(1);

        _painter!.Release();
        _painter = null;
        NodeTree.References(rows[0]).ShouldBe(1);
        rows.ForEach(NodeTree.LetGo);
    }

    [Fact]
    public void In_other_colours_every_row_is_made_again()
    {
        ShellFrame frame = Frame(Row("a"), Row("b"));
        Draw(frame).Nodes.Dispose();

        using NodeTree nodes = Draw(frame, TerminalDrawingTests.Look with { Foreground = 0x00ff00 }).Nodes;

        nodes.Texts.Select(text => text.Rgb).ShouldBe([0x00ff00, 0x00ff00]);
        _painter!.RowsMade.ShouldBe(4);
    }

    [Fact]
    public void A_character_wider_than_its_cells_is_made_smaller()
    {
        // Three letters are wider than one cell in any font.
        using NodeTree nodes = Draw(Frame(Row("\u00e9\u00e9\u00e9", cells: 1), Row("\u00e9", cells: 1))).Nodes;

        nodes.Texts.Count.ShouldBe(2);
        nodes.Texts[0].Size.ShouldBeLessThan(6);
        nodes.Texts[1].Size.ShouldBeGreaterThan(8);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void The_character_on_a_filled_cursor_is_in_the_ground(bool hasKeys, int texts)
    {
        ShellFrame frame = Frame(Row("abc")) with { Cursor = new ShellCursor(1, 0, 1, ShellCursorShape.Block, false) };

        using NodeTree nodes = Draw(frame, overlay: new TerminalOverlay(true, hasKeys, string.Empty)).Nodes;

        nodes.Texts.Count.ShouldBe(texts);
        nodes.Texts[^1].Rgb.ShouldBe(hasKeys ? TerminalDrawingTests.Look.Background : TerminalDrawingTests.Look.Foreground);
    }

    /// <summary>V-11: a program can fill the screen with what takes long to lay out.</summary>
    [Fact]
    public void Rows_that_take_too_long_are_made_over_several_frames_and_show_what_they_did_until_then()
    {
        ShellRow[] old = [Row("a"), Row("b"), Row("c")], next = [Row("d"), Row("e"), Row("f")];
        Draw(Frame(old)).Nodes.Dispose();
        TerminalLook look = TerminalDrawingTests.Look;
        _clock.Step = TerminalPainter.MostTime + TimeSpan.FromMilliseconds(1);

        for (int made = 1; made <= 3; made++)
        {
            (NodeTree nodes, bool isWhole) = Draw(Frame(next), look);
            using (nodes)
            {
                // One at least, so it comes to an end; no place is ever empty.
                (_painter!.RowsMade, isWhole).ShouldBe((3 + made, made == 3));
                nodes.Texts.Count.ShouldBe(3);
            }
        }

        // What needs no making takes no time.
        (NodeTree again, bool isDone) = Draw(Frame(next), look);
        again.Dispose();
        isDone.ShouldBeTrue();
    }

    /// <summary>The cursor is the new frame's: over a row of the old one it would show a character that isn't there.</summary>
    [Theory]
    [InlineData(ShellCursorShape.Block, true)]
    [InlineData(ShellCursorShape.Bar, true)]
    [InlineData(ShellCursorShape.Block, false)]
    public void The_cursor_waits_for_its_row(ShellCursorShape shape, bool hasKeys)
    {
        ShellRow kept = Row("a");
        ShellFrame next = Frame(Row("d"), Row("e"), kept);
        TerminalOverlay overlay = new(true, hasKeys, string.Empty);
        Draw(Frame(Row("b"), Row("c"), kept)).Nodes.Dispose();
        _clock.Step = TerminalPainter.MostTime + TimeSpan.FromMilliseconds(1);

        // Its row is made in the second part.
        Cursors(next with { Cursor = At(1) }).ShouldBe((false, 0));
        Cursors(next with { Cursor = At(1) }).ShouldBe((true, 1));

        // One that needed no making has it at once, whatever is still to be made.
        Cursors(Frame(Row("f"), Row("g"), kept) with { Cursor = At(2) }).ShouldBe((false, 1));

        ShellCursor At(int row) => new(0, row, 1, shape, false);

        (bool IsWhole, int Cursors) Cursors(ShellFrame frame)
        {
            (NodeTree nodes, bool isWhole) = Draw(frame, overlay: overlay);
            using (nodes)
            {
                return (isWhole, nodes.Colours(TerminalDrawingTests.Look.Cursor));
            }
        }
    }

    [Fact]
    public void Nothing_of_a_shell_is_left_for_the_next()
    {
        Draw(Frame(Row("a"), Row("b"))).Nodes.Dispose();
        _clock.Step = TerminalPainter.MostTime + TimeSpan.FromMilliseconds(1);

        _painter!.Forget();
        using NodeTree nodes = Draw(Frame(Row("c"), Row("d"))).Nodes;

        nodes.Texts.Count.ShouldBe(1);
    }

    public void Dispose()
    {
        _painter?.Release();
        if (_context != 0)
        {
            g_object_unref(_context);
        }
    }

    /// <summary>Each look at it is a step later.</summary>
    private sealed class SlowClock : TimeProvider
    {
        private long _now;

        public TimeSpan Step { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now += Step.Ticks;
    }

    [LibraryImport("libpangocairo-1.0.so.0")]
    private static partial nint pango_cairo_font_map_get_default();

    [LibraryImport("libpango-1.0.so.0")]
    private static partial nint pango_font_map_create_context(nint map);

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial void g_object_unref(nint instance);

    [LibraryImport("libgtk-4.so.1")]
    private static unsafe partial void gtk_snapshot_append_color(nint snapshot, float* colour, float* bounds);
}
