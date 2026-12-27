using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// A page of fields that brings a form opened in it into view whole, its buttons too: the focus alone brings in no more than its field.
/// The Linux head finishes a scroll of it that GTK clamped short (<see cref="VirtualList.FinishesShortScrolls"/>), since a form that has
/// just opened makes the page longer than GTK knows.
/// </summary>
public class FormScroll : ScrollView
{
    private VisualElement? _opened;
    private View? _watched;
    private VisualElement? _placed;
    private double _gap;

    public FormScroll() => Scrolled += OnScrolled;

    /// <summary>A form was asked for that has no place yet.</summary>
    internal bool IsAwaitingPlace => _opened is not null;

    /// <summary>Done once the scroll for the form that got its place last is on its way.</summary>
    internal Task Placing { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Scrolls no more than is needed to show <paramref name="form"/>, with <paramref name="gap"/> around it: at once when it is open and has
    /// its place, otherwise when the content is laid out with it.
    /// </summary>
    /// <param name="form">Part of the content.</param>
    /// <param name="gap">The space to leave over and under it.</param>
    public void Bring(VisualElement form, double gap)
    {
        _gap = gap;
        if (ReferenceEquals(_placed, form))
        {
            // Nothing changes size for it: kept, it would take the page away at some later change.
            ScrollTo(form, gap);
            return;
        }

        _opened?.PropertyChanged -= OnFormChanged;
        _placed?.PropertyChanged -= OnFormChanged;
        _placed = null;
        _opened = form;
        form.PropertyChanged += OnFormChanged;
        if (!ReferenceEquals(_watched, Content))
        {
            _watched?.SizeChanged -= OnContentSizeChanged;
            _watched = Content;
            _watched?.SizeChanged += OnContentSizeChanged;
        }
    }

    /// <summary>Scrolls no more than is needed to show <paramref name="part"/>, which has its place, with <paramref name="gap"/> around it.</summary>
    public void Show(VisualElement part, double gap) => ScrollTo(part, gap);

    /// <summary>Where to scroll to so that what is from <paramref name="top"/> to <paramref name="bottom"/> shows; its top when it can't show whole.</summary>
    internal static double ScrollFor(double top, double bottom, double scrolled, double height) =>
        Math.Max(0, Math.Min(top, Math.Max(scrolled, bottom - height)));

    // The content has its new size, and is about to place what is in it: a post from another thread comes after that, where one from here
    // would run at once.
    private void OnContentSizeChanged(object? sender, EventArgs e)
    {
        if (_opened is { } form)
        {
            _opened = null;
            _placed = form;
            Placing = Task.Run(() => Dispatcher.Dispatch(() => ScrollTo(form, _gap)));
        }
    }

    // The user went elsewhere before the form had its place: they stay there.
    private void OnScrolled(object? sender, ScrolledEventArgs e)
    {
        if (_opened is { } form)
        {
            Forget(form);
        }
    }

    private void OnFormChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsVisible) && sender is VisualElement { IsVisible: false } form)
        {
            Forget(form);
        }
    }

    private void Forget(VisualElement form)
    {
        form.PropertyChanged -= OnFormChanged;
        (_opened, _placed) = (null, null);
    }

    private void ScrollTo(VisualElement form, double gap)
    {
        if (!form.IsVisible)
        {
            return;
        }

        double top = -gap;
        for (Element? part = form; part is VisualElement visual && !ReferenceEquals(part, this); part = part.Parent)
        {
            top += visual.Y;
        }

        double target = double.Round(ScrollFor(top, top + form.Height + (2 * gap), ScrollY, Height));
        if (target != ScrollY)
        {
            _ = ScrollToAsync(ScrollX, target, animated: false);
        }
    }
}
