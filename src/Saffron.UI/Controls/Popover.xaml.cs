using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// A popover list over its host, beside an anchor (DQ-48, DQ-61). The owner fills a <see cref="PopoverList"/>, sets
/// <see cref="Anchor"/> and <see cref="IsOpen"/>, and closes it on Escape, on a choice and on <see cref="DismissCommand"/>,
/// which a click outside the surface runs (the anchor again included, as the surface's scrim covers it). Opening moves
/// keyboard focus into it: the filter when it has one, otherwise the current choice or the first. Closing gives it back to the
/// anchor, when it is still in the list.
/// </summary>
public sealed partial class Popover : ContentView
{
    /// <summary>The first text line's height (13 px at 1.45): the check and icon are centred on it.</summary>
    public const double LineHeight = 18.85;

    public const string FilterName = "Filter";

    public static readonly Thickness LeadMargin = new(0, 0, Metrics.Popover.RowGapInside, 0);

    public static readonly Thickness TrailMargin = new(Metrics.Popover.RowGapInside, 0, 0, 0);

    public static readonly Thickness QuietWarnMargin = new(0, Metrics.Popover.WarnIconTop, Metrics.Popover.QuietDetailGap, 0);
    public static readonly Thickness WarnMargin = new(0, Metrics.Popover.WarnIconTop, Metrics.Popover.DetailGap, 0);

    public static readonly Point ShadowOffset = new(0, Metrics.Popover.ShadowOffsetY);

    /// <summary>The shadow's blur, as the float <c>Shadow.Radius</c> takes.</summary>
    public const float ShadowBlur = (float)Metrics.Popover.ShadowBlur;

    public static readonly BindableProperty ListProperty = BindableProperty.Create(
        nameof(List), typeof(PopoverList), typeof(Popover), null, propertyChanged: (popover, old, value) => ((Popover)popover).OnListChanged(old as PopoverList, value as PopoverList));

    public static readonly BindableProperty IsOpenProperty = BindableProperty.Create(
        nameof(IsOpen), typeof(bool), typeof(Popover), false, propertyChanged: (popover, _, _) => ((Popover)popover).OnIsOpenChanged());

    public static readonly BindableProperty AnchorProperty = BindableProperty.Create(
        nameof(Anchor), typeof(VisualElement), typeof(Popover), null, propertyChanged: (popover, _, _) => ((Popover)popover).Reposition());

    public static readonly BindableProperty SideProperty = BindableProperty.Create(
        nameof(Side), typeof(PopoverSide), typeof(Popover), PopoverSide.Above, propertyChanged: (popover, _, _) => ((Popover)popover).Reposition());

    public static readonly BindableProperty DismissCommandProperty = BindableProperty.Create(
        nameof(DismissCommand), typeof(ICommand), typeof(Popover));

    public Popover()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Reposition();
        // Each of these measures again; setting the height raises SizeChanged once more, and ApplyScrollHeight sets nothing
        // when the height is already right, which is what ends the cycle.
        Rows.SizeChanged += (_, _) => ApplyScrollHeight();
        Scroll.SizeChanged += (_, _) => ApplyScrollHeight();
        Rows.ChildAdded += (_, _) => QueueScrollHeight();
        Rows.ChildRemoved += (_, _) => QueueScrollHeight();
        ApplyScrollHeight();
    }

    /// <summary>The rows and the filter. The surface binds to it.</summary>
    public PopoverList? List
    {
        get => (PopoverList?)GetValue(ListProperty);
        set => SetValue(ListProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>The element the surface opens beside: a chip, a button. It must be inside this popover's host.</summary>
    public VisualElement? Anchor
    {
        get => (VisualElement?)GetValue(AnchorProperty);
        set => SetValue(AnchorProperty, value);
    }

    public PopoverSide Side
    {
        get => (PopoverSide)GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    /// <summary>Run when a click lands outside the surface. The owner closes the popover.</summary>
    public ICommand? DismissCommand
    {
        get => (ICommand?)GetValue(DismissCommandProperty);
        set => SetValue(DismissCommandProperty, value);
    }

    private void OnListChanged(PopoverList? old, PopoverList? list)
    {
        if (old is not null)
        {
            old.PropertyChanged -= OnListPropertyChanged;
            old.Shown.CollectionChanged -= OnShownChanged;
        }

        Surface.BindingContext = list;
        ApplyWidth();
        if (list is not null)
        {
            list.PropertyChanged += OnListPropertyChanged;
            list.Shown.CollectionChanged += OnShownChanged;
        }

        ApplyScrollHeight();
    }

    private void OnListPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PopoverList.ShowsFilter))
        {
            ApplyScrollHeight();
        }
        else if (args.PropertyName == nameof(PopoverList.Width))
        {
            ApplyWidth();
            ApplyScrollHeight();
        }
    }

    // A list with a width of its own (the agent chip's, WorkflowRows) is drawn at it; the width is on the layout inside,
    // as the minimum is: the backend's border sizes to its content (Saffron.Platform.Linux, gap 1).
    private void ApplyWidth()
    {
        double width = List?.Width is double surface ? surface - (2 * (Metrics.Popover.Border + Metrics.Popover.Padding)) : -1;
        if (Math.Abs(SurfaceContent.WidthRequest - width) > double.Epsilon)
        {
            SurfaceContent.WidthRequest = width;
        }
    }

    // The rows scroll inside the 360 px surface, under the filter when there is one. The scroll view is given the rows'
    // measured height up to that: the backend's scroll view asks for almost no height of its own, and the rows' arranged
    // height is the scroll view's.
    private void ApplyScrollHeight()
    {
        double width = Rows.Width > 0 ? Rows.Width : RowsWidthBeforeLayout();
        double content = Rows.Children.Count == 0 ? 0 : ((IView)Rows).Measure(width, double.PositiveInfinity).Height;
        double height = ScrollHeight(content, List?.ShowsFilter == true);
        if (Math.Abs(Scroll.HeightRequest - height) > double.Epsilon)
        {
            Scroll.HeightRequest = height;
        }
    }

    // Before the rows have a width (a closed popover is not laid out) they are measured at the width they will be drawn at:
    // the list's own, or the widest a surface goes. A wrapping row measured wider than that comes back too short.
    private double RowsWidthBeforeLayout()
    {
        double surface = List?.Width ?? Metrics.Popover.MaxWidth;
        return surface - (2 * (Metrics.Popover.Border + Metrics.Popover.Padding));
    }

    /// <summary>The scroll view's height for rows of the measured height: theirs up to the cap, or -1 (the default) with no rows.</summary>
    public static double ScrollHeight(double content, bool showsFilter)
    {
        double most = Metrics.Popover.ListMaxHeight - (showsFilter ? Metrics.Popover.FilterBlockHeight : 0);
        return content > 0 ? Math.Min(content, most) : -1;
    }

    // Filling N rows raises N child changes: one measure after them all, once the rows have been laid out.
    private bool _scrollHeightQueued;

    private void QueueScrollHeight()
    {
        if (_scrollHeightQueued)
        {
            return;
        }

        _scrollHeightQueued = true;
        Dispatcher.Dispatch(() =>
        {
            _scrollHeightQueued = false;
            ApplyScrollHeight();
        });
    }

    private void OnShownChanged(object? sender, NotifyCollectionChangedEventArgs args) => Dispatcher.Dispatch(ApplyScrollHeight);

    private void OnIsOpenChanged()
    {
        // Before it is hidden, when the platform moves the keyboard to what it finds next.
        bool hadKeyboard = !IsOpen && KeyboardFocus.IsIn(this);
        IsVisible = IsOpen;
        if (!IsOpen)
        {
            if (hadKeyboard)
            {
                GiveKeyboardBack();
            }

            _keyboardWas = null;
            return;
        }

        _keyboardWas = KeyboardPlace.Around(this);

        Reposition();
        QueueScrollHeight(); // after the layout pass that gives the rows their width, not at the fallback width
        Dispatcher.Dispatch(FocusInside);
    }

    private KeyboardPlace? _keyboardWas;

    /// <summary>To the button the list belongs to; else, where the anchor takes no keyboard or was made anew, to what had it as the list opened.</summary>
    private void GiveKeyboardBack()
    {
        if ((Anchor is ContentButton button && TooltipPresenter.IsShown(button) ? button : _keyboardWas?.Now) is View target)
        {
            KeyboardStop.Focus(target);
        }
    }

    private void FocusInside()
    {
        if (!IsOpen)
        {
            return;
        }

        if (List?.ShowsFilter == true)
        {
            Filter.Focus();
            return;
        }

        ContentButton[] rows = [.. Rows.Children.OfType<ContentButton>()];
        (rows.FirstOrDefault(row => row.BindingContext is PopoverItem { IsCurrent: true }) ?? rows.FirstOrDefault())?.Focus();
    }

    private void Reposition()
    {
        if (!IsOpen || Anchor is not { } anchor || Parent is not Element host || Width <= 0 || Height <= 0)
        {
            return;
        }

        if (PopoverPosition.BoxIn(anchor, host) is not Rect box)
        {
            return;
        }

        PopoverPosition position = PopoverPosition.Compute(box, new Size(Width, Height), Side, Metrics.Popover.AnchorGap, List?.Width ?? 0);
        Surface.VerticalOptions = position.Vertical;
        Surface.Margin = position.Margin;
    }

    private void OnScrimTapped(object? sender, TappedEventArgs args)
    {
        if (DismissCommand?.CanExecute(null) == true)
        {
            DismissCommand.Execute(null);
        }
    }
}

/// <summary>Picks a popover row's template by its kind.</summary>
public sealed class PopoverItemTemplates : DataTemplateSelector
{
    public DataTemplate? Option { get; set; }

    public DataTemplate? Section { get; set; }

    public DataTemplate? Separator { get; set; }

    public DataTemplate? Note { get; set; }

    public DataTemplate? Empty { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) => (item as PopoverItem)?.Kind switch
    {
        PopoverItemKind.Section => Section!,
        PopoverItemKind.Separator => Separator!,
        PopoverItemKind.Note => Note!,
        PopoverItemKind.Empty => Empty!,
        _ => Option!,
    };
}
