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
    private readonly List<FindingRow> _findings = [];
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
        else if (args.PropertyName is nameof(DialogPresenter.FocusIndex) or nameof(DialogPresenter.FocusedFinding))
        {
            FocusButton();
        }
        else if (args.PropertyName == nameof(DialogPresenter.OpenFindings))
        {
            ShowOpenFindings();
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
                _findings.Clear();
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
        _findings.Clear();
        _box.WidthRequest = request.Width switch
        {
            DialogWidth.Wide => Metrics.Dialog.WideWidth,
            DialogWidth.Import => Metrics.ImportDialog.Width,
            _ => Metrics.Dialog.Width,
        };

        Label title = new() { Text = request.Title };
        title.SetDynamicResource(StyleProperty, TextStyles.DialogTitle);
        title.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        _parts.Add(title);
        _parts.Add(Paragraph(request.Body));

        foreach (IReadOnlyList<DialogRun> warning in request.Warnings)
        {
            _parts.Add(WarningRow(warning));
        }

        if (request.FindingRows.Count > 0)
        {
            VerticalStackLayout list = new() { Spacing = 0, Margin = request.Note is null ? default : Metrics.ImportDialog.ListMargin };
            for (int index = 0; index < request.FindingRows.Count; index++)
            {
                FindingRow finding = FindingFor(request.FindingRows[index], index);
                _findings.Add(finding);
                list.Add(finding.Button);
            }

            _parts.Add(list);
            ShowOpenFindings();
        }

        if (request.Note is { } note)
        {
            Label line = Paragraph(note);
            line.SetDynamicResource(StyleProperty, TextStyles.CaptionLoose);
            line.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            line.Margin = Metrics.ImportDialog.NoteMargin;
            _parts.Add(line);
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
            DialogButtonKind.Filled => TextButtonKind.Filled,
            _ => TextButtonKind.Plain,
        }));
        button.Clicked += (_, _) => Presenter?.Choose(index);
        button.Focused += (_, _) => Presenter?.FocusMoved(index);
        return button;
    }

    private void FocusButton()
    {
        if (Presenter is not { Current: not null } presenter)
        {
            return;
        }

        if (presenter.FocusedFinding >= 0 && presenter.FocusedFinding < _findings.Count)
        {
            _findings[presenter.FocusedFinding].Button.Focus();
        }
        else if (presenter.FocusIndex >= 0 && presenter.FocusIndex < _buttons.Count)
        {
            _buttons[presenter.FocusIndex].Focus();
        }
    }

    /// <summary>A finding's row as drawn: the button, its chevron and its names.</summary>
    private sealed record FindingRow(ContentButton Button, Microsoft.Maui.Controls.Shapes.Path Chevron, Label Names);

    private void ShowOpenFindings()
    {
        for (int index = 0; index < _findings.Count; index++)
        {
            bool open = Presenter?.IsOpen(index) == true;
            _findings[index].Names.IsVisible = open;
            Icon.SetData(_findings[index].Chevron, open ? IconPaths.Chevron : IconPaths.ChevronRight);
        }
    }

    /// <summary>
    /// A row of the import dialog (AgentsSheet, DQ-87): a 1px border-light rule above, 7 above and below; the 14px mark in a
    /// 16 column, the count in Geist Mono 12 right-aligned in at least 22, the words at 13, the 12px chevron; 10 apart.
    /// Open, the names in Geist Mono 12, secondary, 2 under it and 52 in.
    /// </summary>
    private FindingRow FindingFor(DialogFinding finding, int index)
    {
        (string Data, string Colour) mark = finding.Mark switch
        {
            DialogFindingMark.Ok => (IconPaths.Check, "Color.Ok"),
            DialogFindingMark.Left => (IconPaths.Cross, "Color.TextSecondary"),
            DialogFindingMark.Warn => (IconPaths.Warn, "Color.Warn"),
            _ => (IconPaths.Info, "Color.TextSecondary"),
        };
        Microsoft.Maui.Controls.Shapes.Path icon = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Icon.SetData(icon, mark.Data);
        Icon.SetSize(icon, Metrics.ImportDialog.MarkSize);
        Icon.SetStrokeWidth(icon, Metrics.ImportDialog.MarkStroke);
        icon.SetDynamicResource(Microsoft.Maui.Controls.Shapes.Shape.StrokeProperty, mark.Colour);
        AutomationProperties.SetIsInAccessibleTree(icon, false);

        Label count = new()
        {
            Text = finding.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            HorizontalTextAlignment = TextAlignment.End,
            VerticalOptions = LayoutOptions.Center,
            MinimumWidthRequest = Metrics.ImportDialog.CountWidth,
        };
        count.SetDynamicResource(StyleProperty, TextStyles.Mono12);
        count.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");

        Label words = new() { Text = finding.Text, VerticalOptions = LayoutOptions.Center };
        words.SetDynamicResource(StyleProperty, TextStyles.BodyWrap);
        words.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");

        Microsoft.Maui.Controls.Shapes.Path chevron = new() { VerticalOptions = LayoutOptions.Center };
        Icon.SetSize(chevron, Metrics.ImportDialog.ChevronSize);
        Icon.SetStrokeWidth(chevron, Metrics.ImportDialog.ChevronStroke);
        chevron.SetDynamicResource(Microsoft.Maui.Controls.Shapes.Shape.StrokeProperty, "Color.TextSecondary");
        AutomationProperties.SetIsInAccessibleTree(chevron, false);

        Grid line = new()
        {
            ColumnSpacing = Metrics.ImportDialog.RowGap,
            ColumnDefinitions =
            [
                new ColumnDefinition(Metrics.ImportDialog.MarkColumn),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            ],
        };
        line.Add(icon, 0, 0);
        line.Add(count, 1, 0);
        line.Add(words, 2, 0);
        line.Add(chevron, 3, 0);

        Label names = new() { Text = string.Join(", ", finding.Names), Margin = Metrics.ImportDialog.NamesMargin, IsVisible = false };
        names.SetDynamicResource(StyleProperty, TextStyles.Mono12Wrap);
        names.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");

        BoxView rule = new() { HeightRequest = Metrics.ImportDialog.RuleWidth, VerticalOptions = LayoutOptions.Start };
        rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderLight");
        VerticalStackLayout face = new() { Padding = Metrics.ImportDialog.RowPadding, Spacing = 0 };
        face.Add(line);
        face.Add(names);
        Grid body = [];
        body.Add(face);
        body.Add(rule);

        ContentButton button = new() { Variant = ButtonVariant.FileRow, Content = body };
        SemanticProperties.SetDescription(button, $"{finding.Count} {finding.Text}");
        button.Clicked += (_, _) =>
        {
            Presenter?.FindingFocusMoved(index);
            Presenter?.ToggleFinding(index);
        };
        button.Focused += (_, _) => Presenter?.FindingFocusMoved(index);
        return new FindingRow(button, chevron, names);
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
                case DialogRunStyle.Literal:
                    span.FontFamily = Fonts.GeistMono400;
                    span.FontSize = Metrics.ImportDialog.LiteralSize;
                    span.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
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
