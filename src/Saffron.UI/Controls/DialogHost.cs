using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Controls;

/// <summary>
/// Draws the window's dialog (<see cref="DialogPresenter.Current"/>) inside the window, over everything, on a scrim
/// (docs/design/Dialogs.dc.html): no native window is opened. Placed once, last, over the page's whole grid. The scrim
/// takes every click, so nothing behind the dialog can be used while it shows. Keyboard focus moves to the presenter's
/// focused button when the dialog opens and as Tab moves it, and returns where it was when the dialog closes.
/// </summary>
public sealed class DialogHost : ContentView
{
    public static readonly BindableProperty PresenterProperty = BindableProperty.Create(
        nameof(Presenter), typeof(DialogPresenter), typeof(DialogHost),
        propertyChanged: (host, before, after) => ((DialogHost)host).Follow((DialogPresenter?)before, (DialogPresenter?)after));

    private readonly Grid _layer = [];
    private readonly Border _box;
    private readonly VerticalStackLayout _parts;
    private readonly List<Button> _buttons = [];
    private Action? _restoreFocus;

    public DialogHost()
    {
        IsVisible = false;
        BoxView scrim = new();
        scrim.SetDynamicResource(BoxView.ColorProperty, "Color.Scrim");
        _layer.Add(scrim);

        _parts = new VerticalStackLayout { Spacing = Metrics.Dialog.Gap };
        _box = new Border
        {
            StrokeThickness = Metrics.Dialog.Border,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Dialog.Radius },
            Padding = Metrics.Dialog.Padding,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = _parts,
        };
        _box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        _box.SetDynamicResource(BackgroundColorProperty, "Color.PanelBg");
        Shadow shadow = new() { Offset = new Microsoft.Maui.Graphics.Point(0, Metrics.Dialog.ShadowOffsetY), Radius = (float)Metrics.Dialog.ShadowBlur, Opacity = 1 };
        shadow.SetDynamicResource(Shadow.BrushProperty, "Color.PopShadow");
        _box.Shadow = shadow;
        AutomationProperties.SetIsInAccessibleTree(_box, true);
        _layer.Add(_box);
        Content = _layer;
    }

    /// <summary>
    /// How this platform remembers where keyboard focus is: returns how to put it back, or null when nothing has focus.
    /// Set once by the head; without it focus goes back to nothing in particular when a dialog closes.
    /// </summary>
    public static Func<Action?>? CaptureFocus { get; set; }

    public DialogPresenter? Presenter
    {
        get => (DialogPresenter?)GetValue(PresenterProperty);
        set => SetValue(PresenterProperty, value);
    }

    /// <summary>The dialog's buttons as drawn, for a test and the fidelity hooks.</summary>
    public IReadOnlyList<Button> Buttons => _buttons;

    private void Follow(DialogPresenter? before, DialogPresenter? after)
    {
        if (before is not null)
        {
            before.PropertyChanged -= OnPresenterChanged;
        }

        if (after is not null)
        {
            after.PropertyChanged += OnPresenterChanged;
        }

        Show(after?.Current);
    }

    private void OnPresenterChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DialogPresenter.Current))
        {
            Show(Presenter?.Current);
        }
        else if (args.PropertyName == nameof(DialogPresenter.FocusIndex))
        {
            FocusButton();
        }
    }

    private void Show(DialogRequest? request)
    {
        if (request is null)
        {
            if (IsVisible)
            {
                IsVisible = false;
                _parts.Clear();
                _buttons.Clear();
                Action? restore = _restoreFocus;
                _restoreFocus = null;
                restore?.Invoke();
            }

            return;
        }

        _restoreFocus = CaptureFocus?.Invoke();
        Build(request);
        IsVisible = true;
        SemanticProperties.SetDescription(_box, request.Title);
        ScreenReader.Announce(request.Title);

        // The buttons have native widgets only once the dialog is shown.
        Dispatcher.Dispatch(FocusButton);
    }

    private void Build(DialogRequest request)
    {
        _parts.Clear();
        _buttons.Clear();
        _box.WidthRequest = request.Width == DialogWidth.Wide ? Metrics.Dialog.WideWidth : Metrics.Dialog.Width;

        Label title = new() { Text = request.Title };
        title.SetDynamicResource(StyleProperty, TextStyles.DialogTitle);
        title.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        _parts.Add(title);
        _parts.Add(Paragraph(request.Body));

        foreach (IReadOnlyList<DialogRun> warning in request.Warnings)
        {
            _parts.Add(WarningRow(warning));
        }

        HorizontalStackLayout row = new()
        {
            Spacing = Metrics.Dialog.ButtonGap,
            HorizontalOptions = LayoutOptions.End,
            Margin = Metrics.Dialog.ButtonsMargin,
        };
        for (int index = 0; index < request.Buttons.Count; index++)
        {
            Button button = ButtonFor(request.Buttons[index], index);
            _buttons.Add(button);
            row.Add(button);
        }

        _parts.Add(row);
    }

    private Button ButtonFor(DialogButton spec, int index)
    {
        Button button = new() { Text = spec.Text, VerticalOptions = LayoutOptions.Center };
        button.SetDynamicResource(StyleProperty, TextStyles.TextButton);
        ControlClasses.SetClass(button, ButtonStates.ClassOf(spec.Kind switch
        {
            DialogButtonKind.Raised => TextButtonKind.Raised,
            DialogButtonKind.Danger => TextButtonKind.Danger,
            _ => TextButtonKind.Plain,
        }));
        button.Clicked += (_, _) => Presenter?.Choose(index);
        button.Focused += (_, _) => Presenter?.FocusMoved(index);
        return button;
    }

    private void FocusButton()
    {
        if (Presenter is { Current: not null } presenter && presenter.FocusIndex >= 0 && presenter.FocusIndex < _buttons.Count)
        {
            _buttons[presenter.FocusIndex].Focus();
        }
    }

    private static Grid WarningRow(IReadOnlyList<DialogRun> runs)
    {
        Microsoft.Maui.Controls.Shapes.Path icon = new() { VerticalOptions = LayoutOptions.Start, Margin = Metrics.Dialog.WarningIconMargin };
        Icon.SetData(icon, IconPaths.Warn);
        Icon.SetSize(icon, Metrics.Dialog.WarningIconSize);
        Icon.SetStrokeWidth(icon, Metrics.Dialog.WarningIconStroke);
        icon.SetDynamicResource(Microsoft.Maui.Controls.Shapes.Shape.StrokeProperty, "Color.Warn");
        AutomationProperties.SetIsInAccessibleTree(icon, false);
        Grid row = new()
        {
            ColumnSpacing = Metrics.Dialog.WarningGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
        };
        row.Add(icon, 0, 0);
        row.Add(Paragraph(runs), 1, 0);
        return row;
    }

    private static Label Paragraph(IReadOnlyList<DialogRun> runs)
    {
        Label label = new();
        label.SetDynamicResource(StyleProperty, TextStyles.BodyWrap);
        label.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        FormattedString text = new();
        foreach (DialogRun run in runs)
        {
            Span span = new() { Text = run.Text };
            switch (run.Style)
            {
                case DialogRunStyle.Strong:
                    span.FontFamily = Fonts.Geist600;
                    span.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
                    break;
                case DialogRunStyle.Mono:
                    span.FontFamily = Fonts.GeistMono400;
                    span.FontSize = Metrics.Dialog.MonoSize;
                    break;
                default:
                    break;
            }

            text.Spans.Add(span);
        }

        label.FormattedText = text;
        return label;
    }
}
