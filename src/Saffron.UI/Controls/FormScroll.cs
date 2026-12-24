using Microsoft.Maui.Controls;

namespace Saffron.UI.Controls;

/// <summary>
/// A page of fields that brings a form opened in it into view whole, its buttons too: the focus alone brings in no more than its field.
/// The Linux head finishes a scroll of it that GTK clamped short (<see cref="VirtualList.FinishesShortScrolls"/>), since a form that has
/// just opened makes the page longer than GTK knows.
/// </summary>
public sealed class FormScroll : ScrollView
{
    private VisualElement? _opened;
    private View? _watched;
    private double _gap;

    /// <summary>Scrolls no more than is needed to show <paramref name="form"/>, with <paramref name="gap"/> around it, once it has its place.</summary>
    /// <param name="form">Part of the content; it has just been shown, so the content is about to be laid out anew.</param>
    /// <param name="gap">The space to leave over and under it.</param>
    public void Bring(VisualElement form, double gap)
    {
        _opened = form;
        _gap = gap;
        if (!ReferenceEquals(_watched, Content))
        {
            _watched?.SizeChanged -= OnContentSizeChanged;
            _watched = Content;
            _watched?.SizeChanged += OnContentSizeChanged;
        }
    }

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
            _ = Task.Run(() => Dispatcher.Dispatch(() => ScrollTo(form)));
        }
    }

    private void ScrollTo(VisualElement form)
    {
        if (!form.IsVisible)
        {
            return;
        }

        double top = -_gap;
        for (Element? part = form; part is VisualElement visual && !ReferenceEquals(part, this); part = part.Parent)
        {
            top += visual.Y;
        }

        double target = double.Round(ScrollFor(top, top + form.Height + (2 * _gap), ScrollY, Height));
        if (target != ScrollY)
        {
            _ = ScrollToAsync(ScrollX, target, animated: false);
        }
    }
}
