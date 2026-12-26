using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Shell;
using Saffron.UI.Terminal;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// Feature 0045, stream B: a shell's view alone, over the drawer's places and with no page around it (that is <c>Gtk4Shell.ShellPage.cs</c>), for <c>scripts/fidelity/check-shell.sh</c> and <c>bench-shell.sh</c>. The text the drive types
/// is made up; it is written in the run's own folder, never in a log.
/// </summary>
public sealed partial class Gtk4Shell
{
    private const string ShellName = "The shell alone";

    private static void ShowUserShell(Page page, ShellViewModel shell, FakeWorld? world, Saffron.Platform.Startup.LaunchOptions options)
    {
        if (world is null || shell.Workspace is not { } workspace || options.FidelityFixture is not { } fixture || !fixture.StartsWith(Fixtures.Shell, StringComparison.Ordinal)
            || fixture.StartsWith(Fixtures.ShellPage, StringComparison.Ordinal))
        {
            return;
        }

        string? folder = options.FidelityOutputDirectory;
        WhenOpenThread(workspace, thread =>
        {
            thread.Terminal.Open();
            if (fixture is Fixtures.ShellLooks or Fixtures.ShellBenchPlainTall or Fixtures.ShellBenchColouredTall or Fixtures.ShellBenchMarksTall)
            {
                thread.Terminal.ToggleMaximiseCommand.Execute(null);
            }

            NextTurn(() =>
            {
                Grid drawer = (Grid)((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<TerminalDrawer>().Single().FindByName("Body");
                ShellId id = ((ShellOpened)world.Shells.OpenAsync(new ShellOpenRequest(Fixtures.MainThread, new ShellSize(80, 13)), CancellationToken.None).Result).Shell;
                switch (fixture)
                {
                    case Fixtures.Shell:
                        AddShell(drawer, new ShownScreens(world.Shells, Fixtures.FramesShell), id);
                        break;
                    case Fixtures.ShellLooks:
                        AddShell(drawer, new ShownScreens(world.Shells, Fixtures.LooksOfShell), id);
                        break;
                    case Fixtures.ShellLive when folder is not null:
                        PlayShell(
                            page, drawer, new DrivenScreens(world.Shells, Path.Combine(folder, "acts")), id,
                            ((ShellOpened)world.Shells.OpenAsync(new ShellOpenRequest(Fixtures.MainThread, new ShellSize(80, 13)), CancellationToken.None).Result).Shell);
                        break;
                    case Fixtures.ShellBenchPlain or Fixtures.ShellBenchPlainTall when folder is not null:
                        Measure(AddShell(drawer, new BenchScreens(world.Shells, (size, number) => Fixtures.BenchShell(size, number, coloured: false)), id), Path.Combine(folder, "bench"));
                        break;
                    case Fixtures.ShellBenchColoured or Fixtures.ShellBenchColouredTall when folder is not null:
                        Measure(AddShell(drawer, new BenchScreens(world.Shells, (size, number) => Fixtures.BenchShell(size, number, coloured: true)), id), Path.Combine(folder, "bench"));
                        break;
                    case Fixtures.ShellBenchMarks or Fixtures.ShellBenchMarksTall when folder is not null:
                        Measure(AddShell(drawer, new BenchScreens(world.Shells, Fixtures.BenchMarks), id), Path.Combine(folder, "bench"));
                        break;
                    case Fixtures.ShellLeaks when folder is not null:
                        CountLeaks(drawer, new ShownScreens(world.Shells, Fixtures.FramesShell), id, Path.Combine(folder, "leaks"));
                        break;
                    default:
                        break;
                }
            });
        });
    }

    private static ShellTerminal AddShell(Grid drawer, IShellScreens screens, ShellId id)
    {
        ShellTerminal view = new() { Screens = screens, Shell = id };
        SemanticProperties.SetDescription(view, ShellName);
        UI.Design.DesignId.SetId(view, "pre:shell");
        Grid.SetColumnSpan(view, 3);
        drawer.Children.Add(view);
        return view;
    }

    private static void PlayShell(Page page, Grid drawer, DrivenScreens screens, ShellId id, ShellId second)
    {
        ShellTerminal view = AddShell(drawer, screens, id);
        ShellPasteQuestion? asked = null;
        view.LeaveRequested += () =>
        {
            screens.Write("leave");
            ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<ThreadView>().Single().FocusMessageBox();
        };
        view.PasteAsked += question =>
        {
            asked = question;
            screens.Write($"asks {DrivenScreens.Shown(question.Asks.Text)}{(question.IsTypingDropped ? " typing dropped" : string.Empty)}");
        };
        view.PasteRefused += failure => screens.Write($"refused {failure.Reason}{(failure.IsTypingDropped ? " typing dropped" : string.Empty)}");
        view.MenuAsked += at => screens.Write(string.Create(CultureInfo.InvariantCulture, $"menu {at.X:0},{at.Y:0}"));
        view.KeysChanged += () => screens.Write($"keys {view.HasKeys}");
        screens.Answered += () =>
        {
            if (asked is { } question)
            {
                view.ConfirmPaste(question.Shell, question.Asks.Id);
            }
        };
        screens.Swapped += () => NextTurn(() =>
        {
            view.Shell = view.Shell == id ? second : null;
            screens.Write($"shows {(view.Shell is null ? "none" : "the second")}");
        });
    }

    /// <summary>The time GTK's main thread works on each frame, from the frame clock's beginning of it to its end: laying out, drawing the changed rows, and with the cairo renderer painting them too.</summary>
    private static void Measure(ShellTerminal view, string file)
    {
        const int warmUp = 60, counted = 600;
        Gtk.Widget widget = (Gtk.Widget)view.Handler!.PlatformView!;
        Gdk.FrameClock clock = widget.GetFrameClock()!;
        List<double> work = [], between = [];
        long began = 0, before = 0;
        clock.OnBeforePaint += (_, _) => began = Stopwatch.GetTimestamp();
        clock.OnAfterPaint += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            if (work.Count < warmUp + counted)
            {
                work.Add(Stopwatch.GetElapsedTime(began, now).TotalMilliseconds);
                between.Add(before == 0 ? 0 : Stopwatch.GetElapsedTime(before, now).TotalMilliseconds);
                before = now;
                if (work.Count == warmUp + counted)
                {
                    File.WriteAllText(
                        file, string.Create(CultureInfo.InvariantCulture, $"{widget.GetWidth()}x{widget.GetHeight()} frames {counted} work {Percentiles(work)} interval {Percentiles(between)}\n"));
                }
            }
        };

        static string Percentiles(List<double> all)
        {
            double[] sorted = [.. all.Skip(warmUp).Order()];
            return string.Create(CultureInfo.InvariantCulture, $"p50 {sorted[sorted.Length / 2]:0.00} p95 {sorted[sorted.Length * 95 / 100]:0.00} max {sorted[^1]:0.00} ms");
        }
    }

    // Each view is drawn before it is let go of; then the collector runs until nothing more is let go of, or a while has gone by.
    private static void CountLeaks(Grid drawer, IShellScreens screens, ShellId id, string file)
    {
        const int views = 40, turns = 40;
        const uint milliseconds = 50;
        List<WeakReference> made = [];
        int turn = 0;
        GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, milliseconds, () =>
        {
            if (made.Count < views)
            {
                Swap();
                return true;
            }

            if (turn == 0)
            {
                Remove(drawer);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (++turn < turns)
            {
                return true;
            }

            File.WriteAllText(file, string.Create(CultureInfo.InvariantCulture, $"made {made.Count} alive {made.Count(one => one.IsAlive)} watched {((ShownScreens)screens).Watched} widgets {Saffron.Platform.Linux.Terminal.TerminalWidgets.Living}\n"));
            return false;
        });

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Swap()
        {
            Remove(drawer);
            made.Add(new WeakReference(AddShell(drawer, screens, id)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Remove(Grid drawer)
        {
            if (drawer.Children.OfType<ShellTerminal>().SingleOrDefault() is { } before)
            {
                drawer.Children.Remove(before);
                before.Release();
            }
        }
    }

    /// <summary>The fake's shells, with something of its own for some calls.</summary>
    private abstract class PassedScreens(FakeUserShells shells) : IShellScreens
    {
        protected FakeUserShells Shells { get; } = shells;

        public virtual IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, CancellationToken cancellationToken) => Shells.ObserveAsync(shell, cancellationToken);

        public IAsyncEnumerable<ShellSpoken> ObserveSpokenAsync(ShellId shell, CancellationToken cancellationToken) => Shells.ObserveSpokenAsync(shell, cancellationToken);

        public void UseColours(ShellColours colours) => Shells.UseColours(colours);

        public virtual void Resize(ShellId shell, ShellSize size) => Shells.Resize(shell, size);

        public virtual void SetFocus(ShellId shell, bool focused) => Shells.SetFocus(shell, focused);

        public virtual void SendKey(ShellId shell, ShellKey key) => Shells.SendKey(shell, key);

        public virtual void SendText(ShellId shell, string text) => Shells.SendText(shell, text);

        public virtual void SendMouse(ShellId shell, ShellMouse mouse) => Shells.SendMouse(shell, mouse);

        public virtual void SendWheel(ShellId shell, int lines, int column, int row, ShellModifiers modifiers) => Shells.SendWheel(shell, lines, column, row, modifiers);

        public virtual Task<ShellPasteResult> PasteAsync(ShellId shell, string text, CancellationToken cancellationToken) => Shells.PasteAsync(shell, text, cancellationToken);

        public virtual Task<ShellPasteResult> ConfirmPasteAsync(ShellId shell, string question, CancellationToken cancellationToken) => Shells.ConfirmPasteAsync(shell, question, cancellationToken);

        public void ScrollBy(ShellId shell, int lines) => Shells.ScrollBy(shell, lines);

        public virtual void ScrollToLine(ShellId shell, long layout, long line) => Shells.ScrollToLine(shell, layout, line);

        public void ScrollToEnd(ShellId shell) => Shells.ScrollToEnd(shell);

        public virtual void BeginSelection(ShellId shell, ShellPoint at, ShellSelectionUnit unit) => Shells.BeginSelection(shell, at, unit);

        public void ExtendSelection(ShellId shell, ShellPoint until) => Shells.ExtendSelection(shell, until);

        public void SelectAll(ShellId shell) => Shells.SelectAll(shell);

        public void ClearSelection(ShellId shell) => Shells.ClearSelection(shell);

        public Task<ShellSelectionText?> ReadSelectionAsync(ShellId shell, long selection, ShellTextFor use, CancellationToken cancellationToken) =>
            Shells.ReadSelectionAsync(shell, selection, use, cancellationToken);
    }

    /// <summary>One picture, made for whatever size the view has.</summary>
    private class ShownScreens(FakeUserShells shells, Func<ShellSize, ShellFrame> picture) : PassedScreens(shells)
    {
        private int _watched;

        public int Watched => Volatile.Read(ref _watched);

        public override void Resize(ShellId shell, ShellSize size)
        {
            base.Resize(shell, size);
            Shells.Show(shell, picture(size));
        }

        public override async IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _watched);
            try
            {
                await foreach (ShellFrame frame in base.ObserveAsync(shell, cancellationToken))
                {
                    yield return frame;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _watched);
            }
        }
    }

    /// <summary>Another frame each time one is asked for, as a large file that prints gives.</summary>
    private sealed class BenchScreens(FakeUserShells shells, Func<ShellSize, long, ShellFrame> picture) : PassedScreens(shells)
    {
        private ShellSize _size = new(80, 13);

        public override void Resize(ShellId shell, ShellSize size) => _size = size;

        public override async IAsyncEnumerable<ShellFrame> ObserveAsync(ShellId shell, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            for (long number = 0; ; number++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return picture(_size, number);
            }
        }
    }

    /// <summary>The frame's shell for the drive: writes down each call, types what is typed on its last line, and answers F3 to F9.</summary>
    private sealed class DrivenScreens(FakeUserShells shells, string file) : ShownScreens(shells, Fixtures.FramesShell)
    {
        private readonly Lock _gate = new();
        private string _typed = string.Empty;
        private ShellFrame? _frame;

        /// <summary>F9: yes to the paste that was asked about.</summary>
        public event Action? Answered;

        /// <summary>The wheel's next turn after F3: another shell comes into the view, or none. A turn, as a key would end what is being composed.</summary>
        public event Action? Swapped;

        private bool _isSwapDue;
        private bool _blinks = true;

        public static string Shown(string text) => text.Replace("\n", "\\n", StringComparison.Ordinal).Replace("\u001b", "\\e", StringComparison.Ordinal);

        public void Write(string act)
        {
            lock (_gate)
            {
                File.AppendAllText(file, act + "\n");
            }
        }

        public override void Resize(ShellId shell, ShellSize size)
        {
            Write($"size {size.Columns}x{size.Rows}");
            base.Resize(shell, size);
            _frame = Fixtures.FramesShell(size);
            Print(shell);
        }

        public override void SetFocus(ShellId shell, bool focused) => Write($"focus {focused}");

        public override void SendKey(ShellId shell, ShellKey key)
        {
            Write($"key {key.Name} [{key.Text}] {key.Modifiers}");
            switch (key.Name)
            {
                case ShellKeyName.Character when key.Modifiers is ShellModifiers.None or ShellModifiers.Shift:
                    _typed += key.Text;
                    Print(shell);
                    break;
                case ShellKeyName.F3:
                    _isSwapDue = true;
                    break;
                case ShellKeyName.F4:
                    // The cursor stays lit, for a look at the pixels.
                    _blinks = !_blinks;
                    Print(shell);
                    break;
                case ShellKeyName.F5:
                    Change(shell, frame => frame with { Mouse = frame.Mouse == ShellMouseReports.None ? ShellMouseReports.Drags : ShellMouseReports.None });
                    break;
                case ShellKeyName.F6:
                    Shells.NextPasteAsks = true;
                    break;
                case ShellKeyName.F7:
                    // As when 100 lines were printed: at their end.
                    Change(shell, frame => frame with { TopLine = 100, EndLine = 100 + frame.Size.Rows });
                    break;
                case ShellKeyName.F9:
                    Answered?.Invoke();
                    break;
                default:
                    break;
            }
        }

        public override void SendText(ShellId shell, string text)
        {
            Write($"text [{text}]");
            _typed += text;
            Print(shell);
        }

        public override void SendMouse(ShellId shell, ShellMouse mouse) => Write($"mouse {mouse.Action} {mouse.Button} {mouse.Column},{mouse.Row} {mouse.Modifiers}");

        public override void SendWheel(ShellId shell, int lines, int column, int row, ShellModifiers modifiers)
        {
            if (_isSwapDue)
            {
                _isSwapDue = false;
                _typed = string.Empty;
                Swapped?.Invoke();
                return;
            }

            Write($"wheel {lines} {column},{row} {modifiers}");
        }

        public override void ScrollToLine(ShellId shell, long layout, long line)
        {
            Write($"scroll {line}");
            base.ScrollToLine(shell, layout, line);
        }

        public override void BeginSelection(ShellId shell, ShellPoint at, ShellSelectionUnit unit)
        {
            Write($"select {unit} {at.Line},{at.Column}");
            base.BeginSelection(shell, at, unit);
            Shells.SetSelectionText(shell, "what was selected");
        }

        public override async Task<ShellPasteResult> PasteAsync(ShellId shell, string text, CancellationToken cancellationToken)
        {
            ShellPasteResult result = await base.PasteAsync(shell, text, cancellationToken).ConfigureAwait(false);
            if (result is ShellPasted)
            {
                Write($"paste [{Shown(text)}]");
            }

            return result;
        }

        public override async Task<ShellPasteResult> ConfirmPasteAsync(ShellId shell, string question, CancellationToken cancellationToken)
        {
            ShellPasteResult result = await base.ConfirmPasteAsync(shell, question, cancellationToken).ConfigureAwait(false);
            Write($"confirmed {result is ShellPasted}");
            return result;
        }

        private void Change(ShellId shell, Func<ShellFrame, ShellFrame> change)
        {
            _frame = change(_frame!);
            Print(shell);
        }

        // The last prompt with what was typed after it.
        private void Print(ShellId shell)
        {
            if (_frame is not { } frame)
            {
                return;
            }

            const int row = 4, column = 44;
            ShellRow typed = FakeUserShells.RowOf(_typed);
            ShellRow line = new([.. frame.Rows[row].Runs, .. typed.Runs.Select(run => run with { Column = run.Column + column })]);
            int cells = typed.Runs.Sum(run => run.Cells);
            ShellFrame next = frame with { Rows = frame.Rows.SetItem(row, line), Cursor = new ShellCursor(column + cells, row, 1, ShellCursorShape.Block, _blinks) };
            Shells.Show(shell, next);
            string[] lines = [.. next.Rows.Select(TextOf)];
            lines[row] += _typed.Length == 0 ? " " : string.Empty;
            string text = string.Join('\n', lines);
            Shells.Speak(shell, new ShellSpoken(text, lines.Take(row + 1).Sum(one => one.Length + 1) - 1));
        }

        private static string TextOf(ShellRow row)
        {
            string text = string.Empty;
            int column = 0;
            foreach (ShellRun run in row.Runs)
            {
                text += new string(' ', run.Column - column) + run.Text;
                column = run.Column + run.Cells;
            }

            return text;
        }
    }
}
