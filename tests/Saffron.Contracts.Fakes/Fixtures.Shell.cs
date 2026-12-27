using System.Collections.Immutable;
using System.Globalization;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Feature 0045, stream B: the terminal's thread, whose drawer the head's hooks put a shell's view in (stream C makes its tabs). The shell is made up: no process runs.
/// </summary>
public static partial class Fixtures
{
    /// <summary>The frame's shell.</summary>
    public const string Shell = "shell";

    /// <summary>One of each look a program can give its text, and the lines and blocks it draws with.</summary>
    public const string ShellLooks = "shell-looks";

    /// <summary>The frame's shell again, which writes down what the drive does to it and answers some keys (<c>scripts/fidelity/drive_shell.py</c>).</summary>
    public const string ShellLive = "shell-live";

    /// <summary>Every row another in every frame, for the bench: of one look, and of a look every few cells.</summary>
    public const string ShellBenchPlain = "shell-bench-plain";
    public const string ShellBenchColoured = "shell-bench-coloured";

    /// <summary>And of the characters that take longest to lay out: each cell another, with as many marks as a cell can have.</summary>
    public const string ShellBenchMarks = "shell-bench-marks";

    /// <summary>The same with the drawer maximised.</summary>
    public const string ShellBenchPlainTall = "shell-bench-plain-tall";
    public const string ShellBenchColouredTall = "shell-bench-coloured-tall";
    public const string ShellBenchMarksTall = "shell-bench-marks-tall";

    /// <summary>Views made and let go of, over and over, and how many of them stay.</summary>
    public const string ShellLeaks = "shell-leaks";

    // The page (stream C): the drawer as the window builds it, with the frame's shell in a tab of its own.

    /// <summary>One shell, alone in the drawer.</summary>
    public const string ShellPage = "shell-page";

    /// <summary>WsTerminal as drawn: the shell on the left and the failed command, with its lines selected, on the right.</summary>
    public const string ShellPageSplit = "shell-page-split";

    /// <summary>The question before the command's text is put on the prompt.</summary>
    /// <summary>With a program in it, for the window's close (check-logout.sh).</summary>
    public const string ShellPageBusy = "shell-page-busy";

    public const string ShellPageRunAgain = "shell-page-run-again";

    /// <summary>For the page's drive: the thread that waits at its rounds card, whose shells write down what reaches them and answer what is typed after a slash.</summary>
    public const string ShellPageLive = "shell-page-live";

    /// <summary>What <see cref="ShellPageRunAgain"/> asks about: the command, with something of every reason.</summary>
    public const string ShellRunAgainText = "npm test -- providers\necho \"caf\u00e9\\u{00E9} done!\"";

    /// <summary>Where its code is.</summary>
    public static IReadOnlyList<TextMark> ShellRunAgainCodes { get; } = [new TextMark(ShellRunAgainText.IndexOf('\\', StringComparison.Ordinal), 8)];

    /// <summary>What the frame's shell shows (WsTerminal): two prompts with a command's three lines between them, and the cursor after the second.</summary>
    public static ShellFrame FramesShell(ShellSize size)
    {
        ShellStyle accent = new(ShellColour.Sixteen(4), ShellColour.Background), quiet = new(ShellColour.Sixteen(8), ShellColour.Background);
        ShellRun[] prompt = [new(0, 18, "provider-interface", accent), new(19, 23, "feat/provider-interface", quiet)];
        ShellRow[] rows =
        [
            new([.. prompt, new ShellRun(42, 20, "> git status --short", ShellStyle.Plain)]),
            FakeUserShells.RowOf(" M src/core/session.ts"),
            FakeUserShells.RowOf(" M src/providers/provider.ts"),
            FakeUserShells.RowOf("?? test/providers/contract.cancel.test.ts"),
            new([.. prompt, new ShellRun(42, 1, ">", ShellStyle.Plain)]),
        ];
        return FakeUserShells.FrameOf(size) with { Rows = Fill(size, rows), Cursor = new ShellCursor(44, 4, 1, ShellCursorShape.Block, Blinks: false) };
    }

    /// <summary>Every mark, underline, ground and kind of character a shell's view draws itself.</summary>
    public static ShellFrame LooksOfShell(ShellSize size)
    {
        ShellColour ground = ShellColour.Background, ink = ShellColour.Foreground;
        ShellRow[] rows =
        [
            Row(("bold", new(ink, ground, ShellMarks.Bold)), ("dim", new(ink, ground, ShellMarks.Dim)), ("italic", new(ink, ground, ShellMarks.Italic)), ("struck", new(ink, ground, ShellMarks.Strikethrough)),
                ("over", new(ink, ground, ShellMarks.Overline)), ("inverse", new(ground, ink)), ("=> != ->", ShellStyle.Plain)),
            Row([.. Enum.GetValues<ShellUnderline>().Select(kind => (kind.ToString(), new ShellStyle(ink, ground, Underline: kind, UnderlineColour: ShellColour.Sixteen(1))))]),
            Row([.. Enumerable.Range(0, 16).Select(index => (index.ToString("00", CultureInfo.InvariantCulture), new ShellStyle(ShellColour.Sixteen(index), ground)))]),
            Row([.. Enumerable.Range(0, 16).Select(index => (index.ToString("00", CultureInfo.InvariantCulture), new ShellStyle(ink, ShellColour.Sixteen(index))))]),
            new([.. Enumerable.Range(0, 64).Select(column => new ShellRun(column, 1, " ", new ShellStyle(ink, ShellColour.Exact((column * 4 << 16) | ((255 - (column * 4)) << 8) | 0x80))))]),
            Characters("╭─────┬━━━━━┓ ╔═════╦═════╗ ┌┄┄┄┄┄┐ ▁▂▃▄▅▆▇█ ░▒▓"),
            Characters("│ one │ two ┃ ║  1  ║  2  ║ ┆ é ñ ┆ ▏▎▍▌▋▊▉█ ▖▗▘▝"),
            Characters("├─────┼━━━━━┫ ╠═════╬═════╣ ├╌╌╌╌╌┤ ▀▄▀▄▀▄▀▄ ▙▟▛▜"),
            Characters("╰─────┴━━━━━┛ ╚═════╩═════╝ └┈┈┈┈┈┘ ⠋⠙⠹⠸ ✓ ✗ λ →"),
            new(
            [
                new(0, 2, "漢", ShellStyle.Plain), new(2, 2, "字", ShellStyle.Plain), new(4, 1, "|", ShellStyle.Plain), new(5, 2, "\U0001f600", ShellStyle.Plain),
                new(7, 2, "\U0001f469\u200d\U0001f4bb", ShellStyle.Plain), new(9, 1, "|", ShellStyle.Plain), new(10, 1, "e\u0301", ShellStyle.Plain), new(11, 1, "|", ShellStyle.Plain),
                new(12, 1, "ש", ShellStyle.Plain), new(13, 1, "ל", ShellStyle.Plain), new(14, 9, "| aligned", ShellStyle.Plain), new(24, 2, "#\ufe0f", ShellStyle.Plain),
                new(26, 2, "1\ufe0f\u20e3", ShellStyle.Plain), new(28, 1, "|", ShellStyle.Plain),
            ]),
            FakeUserShells.RowOf("selected text, from here to there"),
        ];
        return FakeUserShells.FrameOf(size) with
        {
            EndLine = size.Rows * 4,
            TopLine = size.Rows * 3,
            Rows = Fill(size, rows),
            Cursor = new ShellCursor(2, 9, 2, ShellCursorShape.Block, Blinks: false),
            Selection = new ShellSelection(1, new ShellPoint(1, (size.Rows * 3) + 9, 12), new ShellPoint(1, (size.Rows * 3) + 10, 13)),
        };

        static ShellRow Row(params ReadOnlySpan<(string Text, ShellStyle Style)> parts)
        {
            ImmutableArray<ShellRun>.Builder runs = ImmutableArray.CreateBuilder<ShellRun>();
            int column = 0;
            foreach ((string text, ShellStyle style) in parts)
            {
                runs.Add(new ShellRun(column, text.Length, text, style));
                column += text.Length + 1;
            }

            return new ShellRow(runs.ToImmutable());
        }

        static ShellRow Characters(string text) => FakeUserShells.RowOf(text);
    }

    /// <summary>A frame whose rows are all new ones, full to the last cell. Each is another text than in the frame before.</summary>
    /// <param name="coloured">A look of its own for every six cells, one in three on a ground.</param>
    public static ShellFrame BenchShell(ShellSize size, long number, bool coloured)
    {
        const string letters = "the quick brown fox jumps over the lazy dog 0123456789 /usr/lib/x86_64-linux-gnu [INFO] ";
        const int cells = 6;
        ShellRow[] rows = [.. Enumerable.Range(0, size.Rows).Select(row =>
        {
            string text = string.Create(size.Columns, (number * 7) + (row * 13), static (span, from) =>
            {
                for (int at = 0; at < span.Length; at++)
                {
                    span[at] = letters[(int)((from + at) % letters.Length)];
                }
            });
            if (!coloured)
            {
                return new ShellRow([new ShellRun(0, size.Columns, text, ShellStyle.Plain)]);
            }

            return new ShellRow([.. Enumerable.Range(0, ((size.Columns - 1) / cells) + 1).Select(part =>
            {
                int from = part * cells, length = Math.Min(cells, size.Columns - from);
                int hue = (int)((number + row + part) % 14) + 1;
                ShellColour ground = part % 3 == 0 ? ShellColour.Exact((hue * 1_180_111) & 0x7f7f7f) : ShellColour.Background;
                return new ShellRun(from, length, text.Substring(from, length), new ShellStyle(ShellColour.Sixteen(hue), ground, part % 4 == 0 ? ShellMarks.Bold : ShellMarks.None));
            })]);
        })];
        return FakeUserShells.FrameOf(size) with { FirstLine = 0, TopLine = number * size.Rows, EndLine = (number + 1) * size.Rows, Rows = [.. rows] };
    }

    /// <summary>A frame in which no two cells are alike and each has 63 marks, the most a cell is given.</summary>
    public static ShellFrame BenchMarks(ShellSize size, long number)
    {
        const int marks = 63, firstLetter = 0x100, letters = 0x150, firstMark = 0x300, kinds = 0x70;
        ImmutableArray<ShellRow> rows = [.. Enumerable.Range(0, size.Rows).Select(row => new ShellRow([.. Enumerable.Range(0, size.Columns).Select(column =>
        {
            int cell = (int)(number * 31) + (row * size.Columns) + column;
            string text = string.Create(marks + 1, cell, static (span, cell) =>
            {
                span[0] = (char)(firstLetter + (cell % letters));
                for (int at = 1; at < span.Length; at++)
                {
                    span[at] = (char)(firstMark + ((cell + (at * 7)) % kinds));
                }
            });
            return new ShellRun(column, 1, text, ShellStyle.Plain);
        })]))];
        return FakeUserShells.FrameOf(size) with { FirstLine = 0, TopLine = number * size.Rows, EndLine = (number + 1) * size.Rows, Rows = rows };
    }

    private static ImmutableArray<ShellRow> Fill(ShellSize size, ShellRow[] rows) => [.. rows.Take(size.Rows), .. Enumerable.Repeat(ShellRow.Blank, Math.Max(0, size.Rows - rows.Length))];
}
