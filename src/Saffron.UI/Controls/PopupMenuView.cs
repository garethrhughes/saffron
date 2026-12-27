using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// A small menu drawn inside the window (docs/design/Dialogs.dc.html, the ⋯ menu): rows of <see cref="PopupMenuItem"/>
/// on panel-bg with the pop shadow. Its host places it and opens and closes it; a row's command runs on click, or on
/// Enter or Space with the row focused. Kept minimal on purpose: another popover for the composer's chips is being
/// built at the same time, and the two are to be made one.
/// </summary>
public sealed class PopupMenuView : ContentView
{
    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(
        nameof(Items), typeof(IReadOnlyList<PopupMenuItem>), typeof(PopupMenuView),
        propertyChanged: (menu, _, _) => ((PopupMenuView)menu).Build());

    /// <summary>240 (frames Dialogs and Details).</summary>
    public static readonly BindableProperty MenuWidthProperty = BindableProperty.Create(
        nameof(MenuWidth), typeof(double), typeof(PopupMenuView), Metrics.PopupMenu.Width,
        propertyChanged: (menu, _, width) => ((PopupMenuView)menu)._box.WidthRequest = (double)width);

    private readonly Border _box;

    private readonly VerticalStackLayout _rows = new() { Spacing = Metrics.PopupMenu.RowGap };
    private readonly List<ContentButton> _buttons = [];

    public PopupMenuView()
    {
        Border box = _box = new()
        {
            WidthRequest = Metrics.PopupMenu.Width,
            StrokeThickness = Metrics.PopupMenu.Border,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.PopupMenu.Radius },
            Padding = Metrics.PopupMenu.Padding,
            Content = _rows,
        };
        box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        box.SetDynamicResource(BackgroundColorProperty, "Color.PanelBg");
        Shadow shadow = new() { Offset = new Microsoft.Maui.Graphics.Point(0, Metrics.Dialog.ShadowOffsetY), Radius = (float)Metrics.Dialog.ShadowBlur, Opacity = 1 };
        shadow.SetDynamicResource(Shadow.BrushProperty, "Color.PopShadow");
        box.Shadow = shadow;
        Content = box;
    }

    public IReadOnlyList<PopupMenuItem>? Items
    {
        get => (IReadOnlyList<PopupMenuItem>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public double MenuWidth
    {
        get => (double)GetValue(MenuWidthProperty);
        set => SetValue(MenuWidthProperty, value);
    }

    /// <summary>Puts keyboard focus on the first row: where it goes when the menu opens.</summary>
    public bool FocusFirst() => _buttons.Count > 0 && _buttons[0].Focus();

    private void Build()
    {
        _rows.Clear();
        _buttons.Clear();
        foreach (PopupMenuItem item in Items ?? [])
        {
            if (item.StartsGroup && _rows.Count > 0)
            {
                BoxView line = new() { HeightRequest = Metrics.PopupMenu.SeparatorHeight, Margin = Metrics.PopupMenu.SeparatorMargin, InputTransparent = true };
                line.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
                AutomationProperties.SetIsInAccessibleTree(line, false);
                _rows.Add(line);
            }

            ContentButton button = Row(item);
            _buttons.Add(button);
            _rows.Add(button);
        }
    }

    private static ContentButton Row(PopupMenuItem item)
    {
        string ink = item.IsDanger ? "Color.Danger" : "Color.TitleInk";
        Grid grid = new()
        {
            ColumnSpacing = Metrics.PopupMenu.RowItemGap,
            ColumnDefinitions =
            [
                new ColumnDefinition(Metrics.PopupMenu.CheckColumn),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            ],
        };
        if (item.IconData is { } data)
        {
            Microsoft.Maui.Controls.Shapes.Path icon = new() { VerticalOptions = LayoutOptions.Center };
            Icon.SetData(icon, data);
            Icon.SetSize(icon, Metrics.PopupMenu.IconSize);
            Icon.SetStrokeWidth(icon, Metrics.PopupMenu.IconStroke);
            icon.SetDynamicResource(Shape.StrokeProperty, ink);
            AutomationProperties.SetIsInAccessibleTree(icon, false);
            grid.Add(icon, 1, 0);
        }

        Label text = new() { Text = item.Text, VerticalOptions = LayoutOptions.Center };
        text.SetDynamicResource(StyleProperty, TextStyles.Body);
        text.SetDynamicResource(Label.TextColorProperty, ink);
        if (item.DimmedBecause is { } reason)
        {
            // On one line: a label that wraps is measured far too high before it has its width, and the menu is placed by that.
            Label why = new() { Text = reason, LineBreakMode = LineBreakMode.TailTruncation };
            why.SetDynamicResource(StyleProperty, TextStyles.Caption);
            why.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            text.Opacity = ButtonStates.DisabledOpacity;
            grid.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { text, why } }, 2, 0);
        }
        else
        {
            grid.Add(text, 2, 0);
        }

        if (item.KeyCap is { } keyCap)
        {
            Label cap = new() { Text = keyCap };
            cap.SetDynamicResource(StyleProperty, TextStyles.KeyCap);
            cap.SetDynamicResource(Label.TextColorProperty, "Color.KbdInk");
            Border box = new()
            {
                VerticalOptions = LayoutOptions.Center,
                StrokeThickness = Metrics.ThreadHeader.KeyCapBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ThreadHeader.KeyCapRadius },
                Padding = Metrics.ThreadHeader.KeyCapPadding,
                Content = cap,
            };
            box.SetDynamicResource(Border.StrokeProperty, "Color.KbdBorder");
            box.SetDynamicResource(BackgroundColorProperty, "Color.KbdBg");
            AutomationProperties.SetIsInAccessibleTree(box, false);
            grid.Add(box, 3, 0);
        }

        Border face = new()
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.PopupMenu.RowRadius },
            Padding = Metrics.PopupMenu.RowPadding,
            Content = grid,
        };
        ContentButton button = new() { Variant = ButtonVariant.MenuRow, Command = item.Command, Content = face };
        SemanticProperties.SetDescription(button, item.DimmedBecause is null ? item.Text : $"{item.Text}, {item.DimmedBecause}");
        return button;
    }
}
