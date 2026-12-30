using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Controls;

/// <summary>What a tooltip shows: the name, then its keys when it has any (DQ-92).</summary>
public sealed record TooltipContent(VisualElement Anchor, string Text, string Keys, bool IsLiteral = false)
{
    public bool HasKeys => Keys.Length > 0;

    /// <summary>Its name alone: the text can be of a reply, and a log or an exception must never hold it (feature 0047, G-S12).</summary>
    public override string ToString() => nameof(TooltipContent);
}

/// <summary>
/// The window's one tooltip (DQ-92, frame Details): after 600 ms of hover, at once on keyboard focus; gone on leave, on
/// losing focus, on Esc and on click. A second control takes it over. Esc is listened for only while a tooltip shows, and
/// is left to the window (it may also close a panel). When its control moves, scrolled or by what comes above it, one the keyboard
/// brought goes with it. One the pointer brought goes, and is waited for again: a control the pointer has left says so. UI thread only.
/// </summary>
public sealed class TooltipPresenter(TimeProvider time, IUiDispatcher ui, IKeyboardService keyboard)
{
    public const int HoverDelayMilliseconds = 600;

    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private ITimer? _pending;
    private readonly Chain _shown = new();
    private readonly Chain _awaited = new();
    private VisualElement? _movedFrom;
    private IDisposable? _escape;
    private bool _byKeyboard;
    private bool _tellsLeaving;

    /// <summary>Raised on the UI thread whenever <see cref="Showing"/> changes.</summary>
    public event Action? Changed;

    /// <summary>The tooltip on screen; null when there is none.</summary>
    public TooltipContent? Showing { get; private set; }

    /// <summary>The pointer came over <paramref name="anchor"/> (<paramref name="over"/>) or left it.</summary>
    /// <param name="tellsLeaving">False for a part of a text: when it moves from under a pointer that is still, nothing says that the pointer isn't on it.</param>
    public void PointerOver(VisualElement anchor, bool over, bool tellsLeaving = true)
    {
        // One control's "left" can come after the next one's "over": it ends its own wait only.
        if (over || ReferenceEquals(_awaited.Anchor, anchor))
        {
            CancelPending();
        }

        if (over || HasMoved(anchor))
        {
            _movedFrom = null;
        }

        if (over)
        {
            _tellsLeaving = tellsLeaving;
            _awaited.Follow(anchor, OnAwaitedChanged);
            ITimer? pending = null;
            pending = time.CreateTimer(_ => ui.Post(() => ShowAfterHover(anchor, pending)), null, TimeSpan.FromMilliseconds(HoverDelayMilliseconds), Timeout.InfiniteTimeSpan);
            _pending = pending;
        }
        else if (Showing?.Anchor == anchor && !_byKeyboard)
        {
            Hide();
        }
    }

    /// <summary>Keyboard focus reached <paramref name="anchor"/> and shows (<paramref name="shown"/>), or left it.</summary>
    public void KeyboardFocus(VisualElement anchor, bool shown)
    {
        if (shown)
        {
            CancelPending();
            Show(anchor, byKeyboard: true);
        }
        else if (Showing?.Anchor == anchor)
        {
            Hide();
        }
    }

    /// <summary>Esc or a click: the tooltip goes, and a hover under way never shows one.</summary>
    public void Dismiss()
    {
        CancelPending();
        Hide();
    }

    /// <summary>What <paramref name="anchor"/> stands for is another thing now: its tooltip goes, and one on its way never comes (feature 0047, G-S11).</summary>
    public void Forget(VisualElement anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        if (ReferenceEquals(_awaited.Anchor, anchor))
        {
            CancelPending();
        }

        AnchorLost(anchor);
    }

    /// <summary>Its tooltip went because it moved from under the pointer. The pointer coming over it again is a new hover, though it never left.</summary>
    public bool HasMoved(VisualElement anchor) => ReferenceEquals(_movedFrom, anchor);

    /// <summary>Follows <paramref name="element"/>'s pointer, keyboard focus and clicks into this presenter.</summary>
    public void Watch(VisualElement element) => Wire(element, () => this);

    /// <summary>
    /// A content button reports hover, visible keyboard focus and clicks itself; any other element is given a pointer
    /// recognizer. The presenter is asked for at each event.
    /// </summary>
    internal static void Wire(VisualElement element, Func<TooltipPresenter?> presenter)
    {
        if (element is ContentButton button)
        {
            // Only coming over the button and leaving it count: pressing and releasing under the pointer is neither, so
            // a tooltip a click dismissed does not come back while the pointer stays.
            bool over = button.PointerState != ButtonPointerState.Rest;
            button.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ContentButton.PointerState) && (button.PointerState != ButtonPointerState.Rest) != over)
                {
                    over = !over;
                    presenter()?.PointerOver(button, over);
                }
                else if (args.PropertyName == nameof(ContentButton.KeyboardFocusVisible))
                {
                    presenter()?.KeyboardFocus(button, button.KeyboardFocusVisible);
                }
            };
            button.Clicked += (_, _) => presenter()?.Dismiss();
            return;
        }

        PointerGestureRecognizer pointer = new();
        pointer.PointerEntered += (_, _) => presenter()?.PointerOver(element, true);
        pointer.PointerExited += (_, _) => presenter()?.PointerOver(element, false);
        pointer.PointerPressed += (_, _) => presenter()?.Dismiss();
        if (element is View view)
        {
            view.GestureRecognizers.Add(pointer);
        }
    }

    // A show the timer posted runs only while its hover is still the current one: a leave, a click or another hover since
    // cancelled it, and a post already queued must not bring it back (infosec review of the third round, L-2).
    private void ShowAfterHover(VisualElement anchor, ITimer? pending)
    {
        if (pending is null || !ReferenceEquals(_pending, pending))
        {
            return;
        }

        CancelPending();
        Show(anchor, byKeyboard: false);
    }

    /// <summary>
    /// The control is in a window and drawn: it has a parent, and it and every element above it are visible. A control
    /// hidden or taken away (a thread switch, a panel closed) has no tooltip (L-2).
    /// </summary>
    public static bool IsShown(VisualElement anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        if (anchor.Parent is null)
        {
            return false;
        }

        for (Element? current = anchor; current is not null; current = current.Parent)
        {
            if (current is VisualElement { IsVisible: false })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The drawn tooltip cannot be placed by its control (L-2): it goes.</summary>
    public void AnchorLost(VisualElement anchor)
    {
        if (ReferenceEquals(Showing?.Anchor, anchor))
        {
            Hide();
        }
    }

    private void Show(VisualElement anchor, bool byKeyboard)
    {
        if (Tooltip.GetText(anchor) is not { Length: > 0 } text || !IsShown(anchor))
        {
            return;
        }

        _byKeyboard = byKeyboard;
        Showing = new TooltipContent(anchor, text, Tooltip.GetKeyShortcuts(anchor), Tooltip.GetIsLiteral(anchor));
        _shown.Follow(anchor, OnChainChanged);
        _escape ??= keyboard.Register(Escape, () =>
        {
            Dismiss();
            return false;
        });
        Changed?.Invoke();
    }

    private void Hide()
    {
        _escape?.Dispose();
        _escape = null;
        _shown.Drop();
        if (Showing is null)
        {
            return;
        }

        Showing = null;
        Changed?.Invoke();
    }

    // While it shows, the visibility and parent of the anchor and of every element above it are followed: the anchor or a
    // panel it is in hidden, or taken away, the tooltip goes (review 0001, 3e n6).
    private void OnChainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (_shown.Anchor is not { } anchor)
        {
            return;
        }

        if (IsMove(args.PropertyName))
        {
            if (_byKeyboard)
            {
                Changed?.Invoke();
                return;
            }

            Hide();
            Moved(anchor);
            return;
        }

        if (args.PropertyName is not (nameof(VisualElement.IsVisible) or nameof(Element.Parent) or nameof(VisualElement.Window)))
        {
            return;
        }

        if (!IsShown(anchor))
        {
            AnchorLost(anchor);
        }
        else if (args.PropertyName == nameof(Element.Parent))
        {
            // Moved to another parent and still shown: follow the new chain.
            _shown.Follow(anchor, OnChainChanged);
        }
    }

    private void OnAwaitedChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (IsMove(args.PropertyName) && _awaited.Anchor is { } anchor)
        {
            Moved(anchor);
        }
    }

    private void Moved(VisualElement anchor)
    {
        if (_tellsLeaving)
        {
            PointerOver(anchor, true);
            return;
        }

        CancelPending();
        _movedFrom = anchor;
    }

    private static bool IsMove(string? property) => property is nameof(ScrollView.ScrollX) or nameof(ScrollView.ScrollY) or nameof(VisualElement.X) or nameof(VisualElement.Y)
        || property == Tooltip.UnderProperty.PropertyName;

    private void CancelPending()
    {
        _pending?.Dispose();
        _pending = null;
        _awaited.Drop();
    }

    /// <summary>An anchor and every element above it, whose changes are listened to.</summary>
    private sealed class Chain
    {
        private readonly List<Element> _elements = [];
        private System.ComponentModel.PropertyChangedEventHandler? _changed;

        public VisualElement? Anchor { get; private set; }

        public void Follow(VisualElement anchor, System.ComponentModel.PropertyChangedEventHandler changed)
        {
            Drop();
            (Anchor, _changed) = (anchor, changed);
            for (Element? current = anchor; current is not null; current = current.Parent)
            {
                current.PropertyChanged += changed;
                _elements.Add(current);
            }
        }

        public void Drop()
        {
            foreach (Element element in _elements)
            {
                element.PropertyChanged -= _changed;
            }

            _elements.Clear();
            (Anchor, _changed) = (null, null);
        }
    }
}
