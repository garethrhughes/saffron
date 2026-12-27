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

    /// <summary>A menu of words and keys alone (TerminalDrawer, DQ-400): no room for marks and icons at the left.</summary>
    public static readonly BindableProperty IsPlainProperty = BindableProperty.Create(
        nameof(IsPlain), typeof(bool), typeof(PopupMenuView), false, propertyChanged: (menu, _, plain) =>
        {
            PopupMenuView view = (PopupMenuView)menu;
            view._box.Padding = (bool)plain ? Metrics.PopupMenu.PlainPadding : Metrics.PopupMenu.Padding;
            view.Build();
        });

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

    public bool IsPlain
    {
        get => (bool)GetValue(IsPlainProperty);
        set => SetValue(IsPlainProperty, value);
    }

    /// <summary>Asked as Space or Enter goes down on a row; false ignores the press. Null takes every one.</summary>
    public Func<bool>? AcceptsKeyPress { get; set; }

    public double MenuWidth
    {
        get => (double)GetValue(MenuWidthProperty);
        set => SetValue(MenuWidthProperty, value);
    }

    /// <summary>Puts keyboard focus on the first row that can be chosen: where it goes when the menu opens.</summary>
    public bool FocusFirst() => _buttons.Find(button => button.IsEnabled)?.Focus() == true;

    private void Build()
    {
        _rows.Clear();
        _buttons.Clear();
        foreach (PopupMenuItem item in Items ?? [])
        {
            if (item.StartsGroup && _rows.Count > 0)
            {
                BoxView line = new() { HeightRequest = Metrics.PopupMenu.SeparatorHeight, Margin = IsPlain ? Metrics.PopupMenu.PlainSeparatorMargin : Metrics.PopupMenu.SeparatorMargin, InputTransparent = true };
                line.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
                AutomationProperties.SetIsInAccessibleTree(line, false);
                _rows.Add(line);
            }

            ContentButton button = Row(item);
            _buttons.Add(button);
            _rows.Add(button);
        }
    }

    private ContentButton Row(PopupMenuItem item)
    {
        string ink = item.IsDanger ? "Color.Danger" : "Color.TitleInk";
        Grid grid = new()
        {
            ColumnSpacing = IsPlain ? 0 : Metrics.PopupMenu.RowItemGap,
            ColumnDefinitions =
            [
                new ColumnDefinition(IsPlain ? 0 : Metrics.PopupMenu.CheckColumn),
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
        grid.Add(text, 2, 0);
        if (item.DimmedBecause is { } reason)
        {
            Label why = new() { Text = reason, LineBreakMode = LineBreakMode.TailTruncation };
            why.SetDynamicResource(StyleProperty, TextStyles.Caption);
            why.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            text.Opacity = ButtonStates.DisabledOpacity;
            grid.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
            grid.Add(why, 2, 1);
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

        if (item.Keys is { } keys)
        {
            Label named = new() { Text = keys, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(Metrics.PopupMenu.PlainGap, 0, 0, 0) };
            named.SetDynamicResource(StyleProperty, TextStyles.Mono11);
            named.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            AutomationProperties.SetIsInAccessibleTree(named, false);
            grid.Add(named, 3, 0);
        }

        Border face = new()
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.PopupMenu.RowRadius },
            Padding = IsPlain ? Metrics.PopupMenu.PlainRowPadding : Metrics.PopupMenu.RowPadding,
            Content = grid,
        };
        ContentButton button = new() { Variant = ButtonVariant.MenuRow, Command = item.Command, IsEnabled = item.IsEnabled, Content = face };
        button.AcceptsKeyPress = () => AcceptsKeyPress?.Invoke() != false;
        if (item.Keys is { } spelled)
        {
            Tooltip.SetKeyShortcuts(button, spelled);
        }

        SemanticProperties.SetDescription(button, item.DimmedBecause is null ? item.Text : $"{item.Text}, {item.DimmedBecause}");
        return button;
    }
}
