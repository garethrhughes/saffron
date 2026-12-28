using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Selecting;

/// <summary>A thread in its own list, laid out by a stand-in platform, with the pointer, the keys, the frames and the scrolls in the test's hand.</summary>
internal sealed class ShownThread : IDisposable
{
    public const double Width = 900;

    private readonly List<Action> _posted = [];
    private readonly ThreadSelector _selector;

    static ShownThread() => PopoverHeightTests.Prepare();

    public ShownThread(double height, params ThreadItem[] items)
    {
        Height = height;
        Harness = new Harness();
        Harness.Keyboard.HoldsFrames = true;
        Thread = new ThreadViewModel(Harness.Services with { PrimarySelection = Primary }, new ThreadId("selecting"));
        Thread.Announced += Said.Add;
        List = new VirtualList { RowTemplate = new LaidOutRows(), Post = _posted.Add, TopInset = 16, FinishesClampedScrolls = true };
        _selector = new ThreadSelector(List);
        Do(() =>
        {
            LaidOut.Attach(List);
            ThreadHeader header = new(Thread.Id, "Thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true);
            Thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, [])))]));
            List.Source = Thread.Rows;
            ((IScrollViewController)List).ScrollToRequested += (_, args) => ScrollTo(args.ScrollY);
            ((IView)List).Arrange(new Rect(0, 0, Width, Height));
            _selector.Follow(Thread.Selectable);
        });
        Settle();
    }

    public double Height { get; }

    public Harness Harness { get; }

    public PrimaryDouble Primary { get; } = new();

    public ThreadViewModel Thread { get; }

    public VirtualList List { get; }

    public List<string> Said { get; } = [];

    /// <summary>The first row's opened output, a list of its own; set by the test that opens it.</summary>
    public VirtualList? Output { get; private set; }

    public void Open(int row)
    {
        Do(() => ((ToolCallRow)Row(row)).ToggleCommand.Execute(null));
        Output = ((IVisualTreeElement)ViewOf(row)).GetVisualTreeDescendants().OfType<VirtualList>().Single();
        ((IScrollViewController)Output).ScrollToRequested += (_, args) =>
            ((IScrollViewController)Output).SetScrolledPosition(args.ScrollX, Math.Clamp(args.ScrollY, 0, Math.Max(0, Output.Extent - Output.Height)));
        Settle();
    }

    public ThreadSelection Selection => Thread.Selection;

    private TextDrag Pointer => TextDrag.GetDrag(List)!;

    public void Do(Action act) => Harness.Ui.Run(() =>
    {
        act();
        return true;
    });

    public void Apply(params ThreadDelta[] deltas) => Do(() => Thread.Apply(new ThreadDeltaBatch(deltas)));

    /// <summary>Lays out and paints until nothing waits.</summary>
    public void Settle()
    {
        for (int frames = 0; Frame(); frames++)
        {
            if (frames > 200)
            {
                throw new InvalidOperationException("Frames are asked for without end.");
            }
        }
    }

    public bool Frame()
    {
        bool waited = false;
        Do(() =>
        {
            for (int turn = 0; turn < 3; turn++)
            {
                Action[] now = [.. _posted];
                _posted.Clear();
                Array.ForEach(now, static action => action());
                ManualDispatch.Pump();
                ((IView)List.Content!).Arrange(new Rect(0, 0, Width, List.Extent));
                if (Output is { Height: > 0 } output)
                {
                    ((IView)output.Content!).Arrange(new Rect(0, 0, output.Width, output.Extent));
                }
            }

            waited = Harness.Keyboard.WaitsForPaint;
            Harness.Keyboard.Paint();
        });
        return waited;
    }

    /// <summary>Only paints: nothing is laid out again.</summary>
    public void Paint() => Do(Harness.Keyboard.Paint);

    public void ScrollTo(double y) => ((IScrollViewController)List).SetScrolledPosition(0, Math.Clamp(y, 0, Math.Max(0, List.Extent - List.Height)));

    public TranscriptRow Row(int index) => Thread.Rows[index];

    public View ViewOf(int index) => List.RealisedViewAt(index)!;

    /// <summary>Where a letter of a row's part is on the screen: the middle of its left edge.</summary>
    public Point PointOf(int row, int letter, int part = 0)
    {
        Point at = default;
        Do(() =>
        {
            TextOnScreen screen = new(List);
            ShownText text = screen.TextsOf((IDrawsSelection)ViewOf(row)).Single(text => text.Text.Part == part);
            Rect place = TextOnScreen.PlaceOf(text, letter)!.Value;
            at = new Point(place.Left, place.Center.Y);
        });
        return at;
    }

    public TextPress Press(Point at, int count = 1, bool shift = false)
    {
        TextPress press = default;
        Do(() => press = Pointer.Pressed(new PointerSpot(at.X, at.Y, at.Y, shift), count));
        return press;
    }

    /// <summary>The second button goes down; whether the list took it.</summary>
    public bool PressSecond(Point at)
    {
        bool taken = false;
        Do(() => taken = SecondPress.GetPressed(List)!(new PointerSpot(at.X, at.Y, at.Y, false)));
        return taken;
    }

    public ThreadTextMenu Menu => Thread.TextMenu;

    /// <summary>What the menu's entries are called.</summary>
    public string[] Entries => [.. Menu.Items.Select(item => item.Text)];

    public void Choose(string entry) => Do(() => Menu.Items.Single(item => item.Text == entry).Command.Execute(null));

    /// <summary>Chooses an entry that copies, and what it put on the clipboard.</summary>
    public async Task<string> ChooseCopyAsync(string entry)
    {
        int before = Harness.Copied.Count;
        Choose(entry);
        await Harness.Ui.Until(() => Harness.Copied.Count > before);
        return Harness.Copied[^1];
    }

    public bool Move(Point to)
    {
        bool selects = false;
        Do(() => selects = Pointer.Moved(new PointerSpot(to.X, to.Y, to.Y, false)));
        return selects;
    }

    /// <summary>The list shows another thread, or none.</summary>
    public void Leave() => Do(() => _selector.Follow(null));

    /// <summary>Gives the list this height, as when the terminal takes the room.</summary>
    public void Resize(double height, double width = Width) => Do(() => ((IView)List).Arrange(new Rect(0, 0, width, height)));

    public Task ReleaseAsync()
    {
        int said = Said.Count;
        bool says = Selection.Exists;
        Do(Pointer.Released);
        return says ? Harness.Ui.Until(() => Said.Count > said) : Task.CompletedTask;
    }

    public void Break() => Do(Pointer.Broken);

    public async Task DragAsync(Point from, Point to)
    {
        Press(from);
        Move(to);
        await ReleaseAsync();
    }

    public bool Key(KeyModifiers modifiers, string key)
    {
        bool used = false;
        Do(() => used = Harness.Keyboard.Press(new KeyChord(modifiers, key)));
        return used;
    }

    /// <summary>Ctrl+C, and what it put on the clipboard.</summary>
    public async Task<string> CopyAsync()
    {
        int before = Harness.Copied.Count;
        Key(KeyModifiers.Primary, "C");
        await Harness.Ui.Until(() => Harness.Copied.Count > before);
        return Harness.Copied[^1];
    }

    public void Dispose()
    {
        Do(() => _selector.Follow(null));
        Thread.Dispose();
        Harness.Dispose();
    }
}
