using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Controls;

/// <summary>What a tooltip shows: the name, then its keys when it has any (DQ-92).</summary>
public sealed record TooltipContent(VisualElement Anchor, string Text, string Keys)
{
    public bool HasKeys => Keys.Length > 0;
}

/// <summary>
/// The window's one tooltip (DQ-92, frame Details): after 600 ms of hover, at once on keyboard focus; gone on leave, on
/// losing focus, on Esc and on click. A second control takes it over. Esc is listened for only while a tooltip shows, and
/// is left to the window (it may also close a panel). UI thread only.
/// </summary>
public sealed class TooltipPresenter(TimeProvider time, IUiDispatcher ui, IKeyboardService keyboard)
{
    public const int HoverDelayMilliseconds = 600;

    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);

    private ITimer? _pending;
    private VisualElement? _watched;
    private readonly List<Element> _chain = [];
    private IDisposable? _escape;
    private bool _byKeyboard;

    /// <summary>Raised on the UI thread whenever <see cref="Showing"/> changes.</summary>
    public event Action? Changed;

    /// <summary>The tooltip on screen; null when there is none.</summary>
    public TooltipContent? Showing { get; private set; }

    /// <summary>The pointer came over <paramref name="anchor"/> (<paramref name="over"/>) or left it.</summary>
    public void PointerOver(VisualElement anchor, bool over)
    {
        CancelPending();
        if (over)
        {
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

        _pending.Dispose();
        _pending = null;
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
        Showing = new TooltipContent(anchor, text, Tooltip.GetKeyShortcuts(anchor));
        WatchAnchor(anchor);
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
        WatchAnchor(null);
        if (Showing is null)
        {
            return;
        }

        Showing = null;
        Changed?.Invoke();
    }

    // While it shows, the visibility and parent of the anchor and of every element above it are followed: the anchor or a
    // panel it is in hidden, or taken away, the tooltip goes (review 0001, 3e n6).
    private void WatchAnchor(VisualElement? anchor)
    {
        foreach (Element element in _chain)
        {
            element.PropertyChanged -= OnChainChanged;
        }

        _chain.Clear();
        _watched = anchor;
        for (Element? current = anchor; current is not null; current = current.Parent)
        {
            current.PropertyChanged += OnChainChanged;
            _chain.Add(current);
        }
    }

    private void OnChainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(VisualElement.IsVisible) or nameof(Element.Parent) or nameof(VisualElement.Window)) || _watched is not { } anchor)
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
            WatchAnchor(anchor);
        }
    }

    private void CancelPending()
    {
        _pending?.Dispose();
        _pending = null;
    }
}
