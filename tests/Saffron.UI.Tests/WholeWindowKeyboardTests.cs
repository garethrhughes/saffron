using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0050, AC-6 and AC-6a, in the thread's own view: where the keyboard goes as the whole window comes back, and as the bar of the request goes with the keyboard on it.
/// The tests keep who has the keyboard, as a head does. On the desktop <c>check-scrolling.sh</c> does the same (scenario <c>request</c>).
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class WholeWindowKeyboardTests : IDisposable
{
    private static readonly ApprovalCard Card = new(5, 4, "run", ToolKind.Command, "npm install", null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, null, 0);

    private readonly Harness _harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
    private readonly ThreadViewModel _thread;
    private readonly List<(VisualElement? To, bool ShowsBar)> _moves = [];
    private VisualElement? _holder;
    private ThreadView _view = null!;

    static WholeWindowKeyboardTests() => PopoverHeightTests.Prepare();

    public WholeWindowKeyboardTests()
    {
        ManualDispatch.Begin();
        _harness.Keyboard.HoldsFrames = true;
        KeyboardStop.FocusRequested = view =>
        {
            MoveTo(view);
            return true;
        };
        KeyboardFocus.HolderInPlatform = () => _holder;
        KeyboardFocus.IsInPlatform = view => _holder is not null && IsIn(_holder, view);
        KeyboardFocus.LeaveInPlatform = () => MoveTo(null);
        _thread = new ThreadViewModel(_harness.Services, Fixtures.MainThread);
    }

    public void Dispose()
    {
        KeyboardFocus.HolderInPlatform = null;
        KeyboardFocus.IsInPlatform = null;
        KeyboardFocus.LeaveInPlatform = null;
        KeyboardStop.Reset();
        // On the UI's thread, as the app does it: work that is still to come there draws rows of the lists this clears.
        Do(_thread.Dispose);
        _harness.Dispose();
    }

    private View Slot => (View)((ChangesView)_view.FindByName("ChangesPanel")).FindByName("RequestSlot");

    private ContentButton ShowIt => Slot.GetVisualTreeDescendants().OfType<ContentButton>().Single();

    /// <summary>Infosec M-1: the whole window was opened from the message box. The next Enter there would be a Deny with the draft as its note.</summary>
    [Fact]
    public async Task Show_it_by_key_gives_the_keyboard_to_the_card_and_never_to_the_message_box_it_came_from()
    {
        await OpenedAsync(from: null);
        Do(() => MoveTo(ShowIt));
        _moves.Clear();

        Do(() =>
        {
            ShowIt.BeginKeyboardPress();
            ShowIt.ActivateFromKeyboard();
        });
        Frames();

        _harness.Ui.Run(() => _thread.IsWholeWindow).ShouldBeFalse();
        _moves[0].To.ShouldBeNull();
        VisualElement card = _moves[1..].ShouldHaveSingleItem().To.ShouldNotBeNull();
        KeyboardStop.GetIsRead(card).ShouldBeTrue();
    }

    /// <summary>Any other way back is to where the user was.</summary>
    [Fact]
    public async Task Its_own_key_gives_the_keyboard_back_to_the_message_box()
    {
        await OpenedAsync(from: null);
        Do(() => MoveTo(ShowIt));

        Do(() => _thread.ToggleWholeWindowCommand.Execute(null));
        Frames();

        IsIn(_holder!, (View)_view.FindByName("Composer")).ShouldBeTrue();
    }

    /// <summary>Infosec N-1: a request answered by something else takes its bar away. GTK gives the keyboard of what is hidden to the next button, so it goes first.</summary>
    [Fact]
    public async Task A_request_that_goes_takes_the_keyboard_from_show_it_to_the_files()
    {
        await OpenedAsync(from: null);
        Do(() => MoveTo(ShowIt));
        _moves.Clear();

        Do(() => _thread.Apply(new ThreadDeltaBatch([new ApprovalChanged(null)])));
        Frames();

        _harness.Ui.Run(() => (_thread.IsWholeWindow, Slot.IsVisible)).ShouldBe((true, false));
        _moves.ShouldBe([((VisualElement?)((ChangesView)_view.FindByName("ChangesPanel")).FindByName("FileStop"), true)]);
    }

    [Fact]
    public async Task A_request_that_goes_leaves_the_keyboard_where_else_it_is()
    {
        await OpenedAsync(from: null);
        _moves.Clear();

        Do(() => _thread.Apply(new ThreadDeltaBatch([new ApprovalChanged(null)])));
        Frames();

        _moves.ShouldBeEmpty();
    }

    /// <summary>Opened with the keyboard in the panel there is no place to go back to: it goes to nothing, not to the next button.</summary>
    [Fact]
    public async Task The_whole_window_left_with_the_keyboard_on_show_it_leaves_it_on_nothing()
    {
        await OpenedAsync(from: "FileStop");
        Do(() => MoveTo(ShowIt));
        _moves.Clear();

        Do(() => _thread.ToggleWholeWindowCommand.Execute(null));
        Frames();

        _harness.Ui.Run(() => _thread.IsWholeWindow).ShouldBeFalse();
        _moves.ShouldBe([(null, true)]);
    }

    /// <param name="from">What of the panel has the keyboard as the whole window opens; null for the message box.</param>
    private async Task OpenedAsync(string? from)
    {
        _harness.Ui.Post(() => _thread.Activate());
        await _harness.Ui.Until(() => _thread.Title.Length > 0);
        Do(() =>
        {
            _thread.Apply(new ThreadDeltaBatch([new ApprovalChanged(Card)]));
            _view = new ThreadView { BindingContext = _thread };
            VirtualList list = (VirtualList)_view.FindByName("Transcript");
            list.RowTemplate = new LaidOutRows();
            ((IScrollViewController)list).ScrollToRequested += (_, args) => ((IScrollViewController)list).SetScrolledPosition(0, args.ScrollY);
        });
        if (from is not null && !_harness.Ui.Run(() => _thread.IsChangesOpen))
        {
            Do(() => _thread.ToggleChangesCommand.Execute(null));
        }

        Frames();
        Do(() =>
        {
            if (from is null)
            {
                _view.FocusMessageBox();
            }
            else
            {
                MoveTo((View)((ChangesView)_view.FindByName("ChangesPanel")).FindByName(from));
            }

            _thread.ToggleWholeWindowCommand.Execute(null);
        });
        await _harness.Ui.Until(() => _thread.Changes.HasFiles);
        Frames();
        _harness.Ui.Run(() => Slot.IsVisible).ShouldBeTrue();
    }

    private void MoveTo(VisualElement? view)
    {
        if (_holder is View before)
        {
            KeyboardStop.SetFocused(before, false);
        }

        _holder = view;
        if (view is View now)
        {
            KeyboardStop.SetFocused(now, true);
        }

        _moves.Add((view, _view is not null && Slot.IsVisible));
    }

    private static bool IsIn(Element inner, Element outer)
    {
        for (Element? at = inner; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, outer))
            {
                return true;
            }
        }

        return false;
    }

    private void Do(Action act) => _harness.Ui.Run(() =>
    {
        act();
        return 0;
    });

    private void Frames()
    {
        for (int frame = 0; frame < 8; frame++)
        {
            Do(() =>
            {
                LaidOut.Attach(_view, focused: MoveTo);
                ((IView)_view).Measure(1384, 860);
                ((IView)_view).Arrange(new Rect(0, 0, 1384, 860));
                ManualDispatch.Pump();
                _harness.Keyboard.Paint();
            });
        }
    }
}
