using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0044, AC-3 in the thread's own view: where the keyboard waits, and that the drawer gives a card the user asked for the height it needs, in the smallest window.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ThreadViewWaitingTests : IDisposable
{
    private static readonly ThreadId Id = new("waiting-view");
    private readonly Harness _harness = new();
    private readonly List<View> _focused = [];
    private readonly ThreadViewModel _thread;

    static ThreadViewWaitingTests() => PopoverHeightTests.Prepare();

    public ThreadViewWaitingTests()
    {
        ManualDispatch.Begin();
        _harness.Keyboard.HoldsFrames = true;
        KeyboardStop.FocusRequested = view =>
        {
            _focused.Add(view);
            KeyboardStop.SetFocused(view, true);
            return true;
        };
        _thread = new ThreadViewModel(_harness.Services, Id);
    }

    public void Dispose()
    {
        KeyboardStop.Reset();
        _thread.Dispose();
        _harness.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_keyboard_waits_in_the_drawer_and_goes_to_the_card_only_when_asked_by_key(bool byKey)
    {
        ThreadView view = Opened();
        ApprovalCardRow card = _harness.Ui.Run(() => _thread.Rows.Rows.OfType<ApprovalCardRow>().Single());

        _harness.Ui.Run(() => { _thread.Terminal.ShowWaiting(byKey); return 0; });
        _focused.OfType<Border>().ShouldBeEmpty();
        _focused.Count.ShouldBe(byKey ? 1 : 0);
        for (int frame = 0; frame < 8; frame++)
        {
            // Long after the drawer moved it: what a press waits from is when the card was seen.
            _harness.Time.Advance(CardPointerGuard.Length);
            int before = _focused.Count;
            Frame(view);
            if (_focused.Count > before)
            {
                card.AcceptsKeyPress().ShouldBeFalse();
            }
        }

        card.AcceptsKeyPress().ShouldBeTrue();
        _focused.OfType<ContentButton>().ShouldBeEmpty();
        _focused.Count(KeyboardStop.GetIsRead).ShouldBe(byKey ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_drawer_gives_the_card_its_height_until_it_goes_or_the_user_sets_the_drawers_own(bool byUser)
    {
        ThreadView view = Opened();
        _harness.Ui.Run(() => { _thread.Terminal.ShowWaiting(byKey: false); return 0; });
        _harness.Ui.Run(() => { Layout(view); return 0; });
        double first = Drawer(view);
        for (int frame = 0; frame < 8; frame++)
        {
            Frame(view);
        }

        Drawer(view).ShouldBeLessThan(first);
        VirtualList list = _harness.Ui.Run(() => (VirtualList)view.FindByName("Transcript"));
        _harness.Ui.Run(() => list.ShowsLastRowWhole).ShouldBeTrue();

        _harness.Ui.Run(() =>
        {
            if (byUser)
            {
                _thread.Terminal.Size.Move(first);
            }
            else
            {
                _thread.Apply(new ThreadDeltaBatch([new HeaderChanged(Header(ThreadState.Working))]));
            }

            return 0;
        });
        Drawer(view).ShouldBe(first);
    }

    private double Drawer(ThreadView view) => _harness.Ui.Run(() => ((RowDefinition)view.FindByName("TerminalRow")).Height.Value);

    private void Frame(ThreadView view) => _harness.Ui.Run(() =>
    {
        Layout(view);
        ManualDispatch.Pump();
        _harness.Keyboard.Paint();
        return 0;
    });

    private static void Layout(ThreadView view)
    {
        LaidOut.Attach(view);
        ((IView)view).Measure(656, 560);
        ((IView)view).Arrange(new Rect(0, 0, 656, 560));
    }

    private static ThreadHeader Header(ThreadState state) =>
        new(Id, "Long thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), state, ThreadStateReason.None, CanPause: true);

    private ThreadView Opened()
    {
        ThreadItem[] items = [.. Enumerable.Range(1, 60).Select(seq => new UserMessageItem(seq, "Note " + seq))];
        ApprovalCard card = new(90, 89, "Bash", ToolKind.Command, "npm install", "It adds a dependency.", "Every command asks first in this thread.", ApprovalOfferKind.Exact, null, 0);
        return _harness.Ui.Run(() =>
        {
            _thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Header(ThreadState.NeedsYou), items, 1, HasOlder: false, new ComposerState(SendBlock.ThreadBusy, []), Approval: card))]));
            _thread.Terminal.Open();
            _thread.Terminal.ToggleMaximise();
            ThreadView view = new() { BindingContext = _thread };
            VirtualList list = (VirtualList)view.FindByName("Transcript");
            list.RowTemplate = new LaidOutRows();
            ((IScrollViewController)list).ScrollToRequested += (_, args) => ((IScrollViewController)list).SetScrolledPosition(0, args.ScrollY);
            Layout(view);
            return view;
        });
    }
}
