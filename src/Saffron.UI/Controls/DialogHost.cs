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
    private readonly List<View> _buttons = [];
    private readonly List<FindingRow> _findings = [];
    private CheckRow? _check;
    private Entry? _field;
    private VirtualList? _fileList;
    private View? _address;
    private Label? _addressCount;
    private double _addressMost;
    private double _addressLeast;

    // It has warnings that must stay in the window with its buttons, whatever their length.
    private bool _fitsWider;
    private Thickness _addressPadding;
    private Func<bool>? _restoreFocus;
    private KeyboardPlace? _focusPlace;

    // A dialog that Saffron opened by itself while the user typed in a shell: the shell keeps the keys until the user comes for them (feature 0045, AC-10a).
    private Terminal.ShellTerminal? _typing;

    // The text to read, and what it stands in.
    private VirtualList? _text;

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
        DesignId.SetId(_box, BoxId);
        _layer.Add(_box);
        Content = _layer;
        SizeChanged += (_, _) =>
        {
            FitFileText();
            FitAddress();
            FitText();
        };
    }

    /// <summary>
    /// How this platform remembers where keyboard focus is: returns how to put it back, which says whether it took, or null when nothing has focus.
    /// Set once by the head; without it focus goes back to nothing in particular when a dialog closes.
    /// </summary>
    public static Func<Func<bool>?>? CaptureFocus { get; set; }

    /// <summary>Where the focus goes when what had it is gone, or shows something else by the time the dialog closes: the message box. False where there is none.</summary>
    public Func<bool>? FocusElsewhere { get; set; }

    public DialogPresenter? Presenter
    {
        get => (DialogPresenter?)GetValue(PresenterProperty);
        set => SetValue(PresenterProperty, value);
    }

    /// <summary>The design id of the dialog's box.</summary>
    public const string BoxId = "div:dialog";

    /// <summary>The design id of a dialog's button: "button:dialog Close", apart from the window's own Close.</summary>
    public static string DesignIdOf(string button) => "button:dialog " + button;

    /// <summary>The design id of the file view's text box, the list of its lines.</summary>
    public const string FileTextId = "div:file text";

    /// <summary>What a long address scrolls in, while a link shows; for a test and the fidelity hooks.</summary>
    public ScrollView? AddressArea { get; private set; }

    /// <summary>The file view's list of lines, while a file shows; for a test and the fidelity hooks.</summary>
    public VirtualList? FileList => _fileList;

    /// <summary>The dialog's buttons as drawn, for a test and the fidelity hooks: text buttons, or the file view's Close.</summary>
    public IReadOnlyList<View> Buttons => _buttons;

    private void Follow(DialogPresenter? before, DialogPresenter? after)
    {
        if (before is not null)
        {
            before.PropertyChanged -= OnPresenterChanged;
            before.ScrollRequested -= ScrollFile;
            before.KeysAsked -= TakeKeys;
        }

        if (after is not null)
        {
            after.PropertyChanged += OnPresenterChanged;
            after.ScrollRequested += ScrollFile;
            after.KeysAsked += TakeKeys;
        }

        Show(after?.Current);
    }

    private void OnPresenterChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DialogPresenter.Current))
        {
            Show(Presenter?.Current);
        }
        else if (args.PropertyName is nameof(DialogPresenter.FocusIndex) or nameof(DialogPresenter.FocusedFinding) or nameof(DialogPresenter.CheckFocused)
            or nameof(DialogPresenter.FieldFocused))
        {
            FocusButton();
        }
        else if (args.PropertyName == nameof(DialogPresenter.OpenFindings))
        {
            ShowOpenFindings();
        }
        else if (args.PropertyName == nameof(DialogPresenter.IsChecked))
        {
            ShowCheck();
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
                _check = null;
                DropField();
                _fileList = null;
                _text = null;
                DropAddress();
                GiveFocusBack();
            }

            return;
        }

        // At once, before another key can come: what the user types from here on isn't for the shell. Where they go now is where they go back to: never into the shell.
        _typing = request.IsAskedFor ? null : Terminal.ShellTerminal.Typing;
        if (_typing is null)
        {
            Terminal.ShellTerminal.Typing?.GiveKeysAway();
            Remember();
        }

        Build(request);
        IsVisible = true;

        // GTK measures nothing in what is hidden.
        FitAddress();
        FitText();
        SemanticProperties.SetDescription(_box, request.Title);
        ScreenReader.Announce(request.Title);

        // The buttons have native widgets only once the dialog is shown.
        // The thread's own dispatcher: the window's, as Show runs on the UI thread. A test's thread has none, and the
        // dialog is still built and its keys still reach it (re-review of stream D, 1).
        Microsoft.Maui.Dispatching.Dispatcher.GetForCurrentThread()?.Dispatch(FocusButton);
    }

    private void Remember()
    {
        _restoreFocus = CaptureFocus?.Invoke();
        _focusPlace = KeyboardPlace.Around(this);
    }

    // The user came for a dialog that opened without the keys.
    private void TakeKeys()
    {
        if (_typing is { } typing)
        {
            _typing = null;
            typing.GiveKeysAway();
            Remember();
        }

        FocusButton();
    }

    private void GiveFocusBack()
    {
        if (_typing is { } typing)
        {
            _typing = null;
            if (!typing.HasKeys && typing.Aside is { } aside)
            {
                // Its button was pressed, which took them.
                KeyboardStop.Focus(aside);
            }

            return;
        }

        (Func<bool>? restore, KeyboardPlace? place) = (_restoreFocus, _focusPlace);
        (_restoreFocus, _focusPlace) = (null, null);
        if (restore is null || (place is not { IsStill: false } && restore()) || place?.Again()?.Focus() == true)
        {
            return;
        }

        if (FocusElsewhere?.Invoke() != true && place is { IsStill: false })
        {
            // Not what it was, but the nearest there is on a page with no message box.
            _ = restore();
        }
    }

    private void Build(DialogRequest request)
    {
        _parts.Clear();
        _buttons.Clear();
        _findings.Clear();
        _check = null;
        DropField();
        _fileList = null;
        _text = null;
        DropAddress();
        _box.WidthRequest = request.Width switch
        {
            DialogWidth.Wide => Metrics.Dialog.WideWidth,
            DialogWidth.Import => Metrics.ImportDialog.Width,
            DialogWidth.File => Metrics.FileView.Width,
            DialogWidth.Link => Metrics.LinkDialog.Width,
            DialogWidth.Medium => Metrics.Dialog.MediumWidth,
            DialogWidth.Review => Metrics.Dialog.ReviewWidth,
            _ => Metrics.Dialog.Width,
        };
        _fitsWider = request is { Width: DialogWidth.Wide, Details: not null };

        if (request.File is { } file)
        {
            BuildFile(request, file);
            return;
        }

        _box.Padding = Metrics.Dialog.Padding;
        _parts.Spacing = request.Link is null ? Metrics.Dialog.Gap : Metrics.LinkDialog.Gap;
        Label title = TitleFor(request);
        _parts.Add(title);
        if (request.Caption is { } caption)
        {
            _parts.Add(Quiet(caption, TextStyles.Mono11));
        }

        if (request.Link is { } link)
        {
            AddLink(request, link);
        }
        else
        {
            if (request.Body.Count > 0)
            {
                _parts.Add(request.IsWorking ? Working(Paragraph(request.Body)) : Paragraph(request.Body));
            }

            if (request.Points.Count > 0)
            {
                VerticalStackLayout points = new() { Spacing = 0 };
                DesignId.SetId(points, "ul:dialog points");
                foreach (string point in request.Points)
                {
                    points.Add(PointRow(point));
                }

                _parts.Add(points);
            }

            AddWarnings(request);
        }

        if (request.Details is { } details)
        {
            AddDetails(details);
        }

        if (request.Text is { } text)
        {
            AddText(text);
        }

        if (request.Facts is { } facts)
        {
            AddFacts(facts);
        }

        if (request.Closing is { } closing)
        {
            Label last = new() { Text = closing };
            last.SetDynamicResource(StyleProperty, TextStyles.BodyLoose);
            last.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            DesignId.SetId(last, "p:dialog closing");
            _parts.Add(last);
        }

        if (request.Reminder is { } reminder)
        {
            _parts.Add(Quiet(reminder, TextStyles.CaptionWrap));
        }

        if (request.Field is { } field)
        {
            _parts.Add(FieldFor(field));
        }

        if (request.FindingRows.Count > 0)
        {
            VerticalStackLayout list = new() { Spacing = 0, Margin = Metrics.ImportDialog.ListMargin };
            for (int index = 0; index < request.FindingRows.Count; index++)
            {
                FindingRow finding = FindingFor(request.FindingRows[index], index);
                _findings.Add(finding);
                list.Add(finding.Button);
            }

            _parts.Add(list);
            ShowOpenFindings();
        }

        if (request.Check is { } check)
        {
            _check = CheckFor(check);
            _parts.Add(_check.Button);
            ShowCheck();
        }

        if (request.Problem is { } problem)
        {
            _parts.Add(OfLink(ProblemRow(problem)));
        }

        // WorkflowCards' refusal (DQ-194) sets its buttons straight under the sentence, without the frame Dialogs' 6.
        HorizontalStackLayout row = new()
        {
            Spacing = Metrics.Dialog.ButtonGap,
            HorizontalOptions = LayoutOptions.End,
            Margin = request.LiteralTitle || request.Link is not null ? new Thickness(0) : Metrics.Dialog.ButtonsMargin,
        };
        for (int index = 0; index < request.Buttons.Count; index++)
        {
            Button button = ButtonFor(request.Buttons[index], index);
            _buttons.Add(button);
            row.Add(button);
        }

        _parts.Add(row);
    }

    private static Label Quiet(string words, string style)
    {
        Label label = new() { Text = words };
        label.SetDynamicResource(StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        return label;
    }

    private static Grid Working(Label words)
    {
        Microsoft.Maui.Controls.Shapes.Path spinner = new() { VerticalOptions = LayoutOptions.Center };
        Icon.SetViewBox(spinner, Metrics.Providers.CheckingSpinnerViewBox);
        Icon.SetSize(spinner, Metrics.Dialog.WorkingIconSize);
        Icon.SetStrokeWidth(spinner, Metrics.Providers.CheckingSpinnerStroke);
        Icon.SetData(spinner, IconPaths.CheckingSpinner);
        spinner.SetDynamicResource(Shape.StrokeProperty, "Color.TextPrimary");
        AutomationProperties.SetIsInAccessibleTree(spinner, false);
        Spinning.SetIsOn(spinner, true);
        words.VerticalOptions = LayoutOptions.Center;
        Grid row = new() { ColumnSpacing = Metrics.Dialog.WorkingGap, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
        row.Add(spinner);
        row.Add(words, 1);
        return row;
    }

    private static Grid PointRow(string words)
    {
        Label mark = Words("\u2022"), text = Words(words);
        mark.HorizontalOptions = LayoutOptions.End;
        mark.Margin = Metrics.Dialog.PointMarkMargin;
        AutomationProperties.SetIsInAccessibleTree(mark, false);
        Grid row = new() { ColumnSpacing = 0, ColumnDefinitions = [new ColumnDefinition(Metrics.Dialog.PointIndent), new ColumnDefinition(GridLength.Star)] };
        row.Add(mark);
        row.Add(text, 1);
        return row;

        static Label Words(string words)
        {
            Label label = new() { Text = words };
            label.SetDynamicResource(StyleProperty, TextStyles.DialogPoint);
            label.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            return label;
        }
    }

    private void AddWarnings(DialogRequest request)
    {
        foreach (IReadOnlyList<DialogRun> warning in request.Warnings)
        {
            _parts.Add(WarningRow(warning));
        }
    }

    /// <summary>
    /// A reply's link (feature 0041, AC-11): each thing the agent wrote stands under a caption of Saffron's, on lines of its own, so neither a colour nor a name that
    /// runs from right to left can make one look like another.
    /// </summary>
    private void AddLink(DialogRequest request, DialogLink link)
    {
        _parts.Add(Beside("Site", Literal(link.Host, TextStyles.LinkSite, "Color.TitleInk")));
        if (link.ReadableHost is { } readable)
        {
            _parts.Add(Beside("Reads as", Literal(readable, TextStyles.LinkSite, "Color.TitleInk")));
        }

        if (link.Note is { } note)
        {
            _parts.Add(Loose(Paragraph([new DialogRun(note)])));
        }

        foreach (IReadOnlyList<DialogRun> warning in request.Warnings)
        {
            _parts.Add(OfLink(WarningRow(warning)));
        }

        Border area = Scrolled(
            Literal(link.Address, TextStyles.OutsideText, "Color.TitleInk"), string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{link.Address.Length:N0} characters"), Metrics.LinkDialog.AddressMost, Metrics.LinkDialog.AddressPadding);
        // No edge (DQ-370). A thickness of 0 alone still draws one of 1 on GTK.
        area.RemoveDynamicResource(Border.StrokeProperty);
        (area.Stroke, area.StrokeThickness) = (null, 0);
        VerticalStackLayout address = Named("Address", area);
        address.Add(_addressCount);
        _parts.Add(address);
        _parts.Add(Loose(Paragraph(request.Body)));
        if (link.Text is { } text)
        {
            _parts.Add(BesideOneLine("Link text", text));
        }

        if (link.Title is { } title)
        {
            _parts.Add(BesideOneLine("Title", title));
        }
    }

    /// <summary>The sheet's sizes for a row with a mark (ReplyMarkdown): the mark 13 and 3 down, the words 12.5 with a line of 1.5.</summary>
    private static Grid OfLink(Grid row)
    {
        foreach (IView part in row.Children)
        {
            if (part is Label words)
            {
                words.SetDynamicResource(StyleProperty, TextStyles.SaidWrap);
            }
            else if (part is Microsoft.Maui.Controls.Shapes.Path mark)
            {
                Icon.SetSize(mark, Metrics.LinkDialog.MarkSize);
                mark.Margin = Metrics.LinkDialog.MarkMargin;
            }
        }

        return row;
    }

    private static Label Loose(Label words)
    {
        words.SetDynamicResource(StyleProperty, TextStyles.BodyLoose);
        return words;
    }

    /// <summary>The one part of the dialog that scrolls (<see cref="FitAddress"/>).</summary>
    /// <param name="beside">What is said under it while it scrolls.</param>
    /// <param name="most">The highest it gets.</param>
    /// <param name="padding">Round what scrolls.</param>
    private Border Scrolled(View content, string beside, double most, Thickness padding)
    {
        _address = content;
        _addressMost = most;
        _addressPadding = padding;
        AddressArea = new ScrollView { Orientation = ScrollOrientation.Vertical, Content = new Grid { Padding = padding, Children = { content } } };
        Border area = new() { StrokeThickness = Metrics.LinkDialog.AddressBorder, StrokeShape = new RoundRectangle { CornerRadius = Metrics.LinkDialog.AddressRadius }, Content = AddressArea };
        area.SetDynamicResource(Border.StrokeProperty, "Color.BorderLight");
        area.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
        _addressCount = Caption(beside);
        _addressCount.IsVisible = false;
        return area;
    }

    /// <summary>The design id of the area a dialog's details stand in.</summary>
    public const string DetailsId = "div:dialog details";

    /// <summary>What a dialog has to tell (feature 0043): each on lines of its own. A fact's value and a scope are from outside, and
    /// stand in Geist Mono. Two warnings name something from outside in their own words, as plain text: the service of last time, and the project.</summary>
    private void AddDetails(DialogDetails details)
    {
        VerticalStackLayout lines = new() { Spacing = Metrics.SignInDialog.LineGap };
        foreach (DialogDetail detail in details.Lines)
        {
            lines.Add(detail.Kind switch
            {
                DialogDetailKind.Text => Sentence(detail.Words, "Color.TextSecondary"),
                DialogDetailKind.Heading => Sentence(detail.Words, "Color.TitleInk"),
                DialogDetailKind.Warning => WarningRow(Sentence(detail.Words, "Color.TitleInk")),
                _ => LiteralRow(detail),
            });
        }

        Border area = Scrolled(lines, details.MoreBelow, Metrics.SignInDialog.DetailsMost, Metrics.SignInDialog.DetailsPadding);
        area.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        area.SetDynamicResource(BackgroundColorProperty, "Color.Surface");
        DesignId.SetId(area, DetailsId);
        VerticalStackLayout part = new() { Spacing = Metrics.LinkDialog.TextGap, Children = { area, _addressCount! } };
        _parts.Add(part);
    }

    private static Label Sentence(string words, string colour)
    {
        Label sentence = new() { Text = words, TextType = TextType.Text, LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] };
        sentence.SetDynamicResource(StyleProperty, TextStyles.CaptionLoose);
        sentence.SetDynamicResource(Label.TextColorProperty, colour);
        return sentence;
    }

    private static View LiteralRow(DialogDetail detail)
    {
        Label words = Literal(detail.Words, TextStyles.WordWrap, "Color.TitleInk");
        words.TextType = TextType.Text;
        if (detail.Label is { } label)
        {
            Label what = new() { Text = label };
            what.SetDynamicResource(StyleProperty, TextStyles.WordLabel);
            what.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Grid fact = new() { ColumnSpacing = Metrics.SignInDialog.FactGap, ColumnDefinitions = [new ColumnDefinition(Metrics.SignInDialog.FactLabelWidth), new ColumnDefinition(GridLength.Star)] };
            fact.Add(what, 0);
            fact.Add(words, 1);
            return fact;
        }

        return new WrapRow { Spacing = Metrics.Dialog.WarningGap, Children = { words, new TagPill { Text = detail.Tag ?? string.Empty } } };
    }

    private static VerticalStackLayout Named(string caption, View what)
    {
        VerticalStackLayout named = new() { Spacing = Metrics.LinkDialog.CaptionGap };
        named.Add(Caption(caption));
        named.Add(what);
        return named;
    }

    /// <summary>What matters least here has one line, with its caption on it: the longest address there is must leave the buttons in the smallest window.</summary>
    // One line of the sheet, which GTK would make a whole number of pixels.
    private static Grid BesideOneLine(string caption, string words)
    {
        Label text = Loose(Paragraph([new DialogRun(words)]));
        text.LineBreakMode = LineBreakMode.TailTruncation;
        Grid named = Beside(caption, text);
        named.RowDefinitions = [new RowDefinition(Metrics.LinkDialog.RowLine)];
        return named;
    }

    private static Grid Beside(string caption, Label words)
    {
        Grid named = new()
        {
            ColumnSpacing = Metrics.LinkDialog.CaptionColumnGap,
            ColumnDefinitions = [new ColumnDefinition(Metrics.LinkDialog.CaptionWidth), new ColumnDefinition(GridLength.Star)],
        };
        named.Add(Loose(Caption(caption)), 0);
        named.Add(words, 1);
        return named;
    }

    private static Label Caption(string text)
    {
        Label caption = new() { Text = text };
        caption.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
        caption.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        return caption;
    }

    /// <summary>Text that is copied and read letter by letter: Geist Mono, wrapped at any character, with no hyphen put in.</summary>
    private static Label Literal(string text, string style, string colour)
    {
        Label label = new() { Text = text, StyleClass = [ControlClasses.NoHyphens] };
        label.SetDynamicResource(StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, colour);
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        return label;
    }

    /// <summary>AC-11: the address gets the room the rest leaves, so the host, the sentence and the buttons stay in view; one that needs more scrolls, and says how long it is.</summary>
    private void FitAddress()
    {
        if (_address is null || AddressArea is not { } area || _addressCount is not { } count || Height <= 0)
        {
            return;
        }

        count.IsVisible = true;
        area.HeightRequest = 0;
        double frame = Metrics.Dialog.Padding.HorizontalThickness + (2 * Metrics.Dialog.Border);
        if (_fitsWider)
        {
            // What a dialog warns of is never scrolled to, and its buttons are always in the window: where the longest hosts leave no room for both, it is wider.
            _box.WidthRequest = Metrics.Dialog.WideWidth;
            if (RoomAt(Metrics.Dialog.WideWidth - frame) < _addressLeast)
            {
                _box.WidthRequest = Metrics.LinkDialog.Width;
            }
        }

        if (Presenter?.Current?.Link is not null)
        {
            // The longest hosts with all there is to warn of are higher than the smallest window: the parts stand closer, and then the dialog is wider. No word goes.
            foreach ((double width, double gap, double least) in Metrics.LinkDialog.Fits)
            {
                (_box.WidthRequest, _parts.Spacing, _addressLeast) = (width, gap, least);
                if (RoomAt(width - frame) >= least)
                {
                    break;
                }
            }
        }

        double inner = _box.WidthRequest - frame;
        double needed = HeightOf(_address, inner - _addressPadding.HorizontalThickness - (2 * ((Border)area.Parent).StrokeThickness)) + _addressPadding.VerticalThickness;
        double room = Math.Clamp(RoomAt(inner), _addressLeast, _addressMost);
        count.IsVisible = needed > room;
        area.HeightRequest = Math.Min(needed, room);

        double RoomAt(double width) => Height - (2 * Metrics.Dialog.WindowMargin) - Metrics.Dialog.Padding.VerticalThickness - (2 * Metrics.Dialog.Border)
            - _parts.Children.Sum(part => HeightOf(part, width)) - (_parts.Spacing * (_parts.Count - 1));

        static double HeightOf(IView part, double width) => Math.Ceiling(part.Measure(width, double.PositiveInfinity).Height);
    }

    /// <summary>The design id of the area a text to read stands in.</summary>
    public const string TextId = "div:dialog text";

    // One row per line in a list, as a file's: a paste can be a million characters long.
    private void AddText(DialogText text)
    {
        VirtualRows<FileLine> rows = new();
        rows.Reset(text.Rows);
        _text = new VirtualList
        {
            RowTemplate = FileLineRowTemplate.Instance,
            RowEstimate = Metrics.FileView.LineEstimate,
            TopInset = Metrics.TextDialog.TextInset,
            BottomInset = Metrics.TextDialog.TextInset,
            FollowsTail = false,
            Source = rows,
        };
        _text.RowMeasured += _ => FitText();
        Border area = new() { StrokeThickness = Metrics.LinkDialog.AddressBorder, StrokeShape = new RoundRectangle { CornerRadius = Metrics.LinkDialog.AddressRadius }, Content = _text };
        area.SetDynamicResource(Border.StrokeProperty, "Color.BorderLight");
        area.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
        DesignId.SetId(area, TextId);
        _parts.Add(area);
        FitText();
    }

    // The text gets what its lines need, within the room the rest leaves.
    private void FitText()
    {
        if (_text is not { } text || Height <= 0)
        {
            return;
        }

        double inner = _box.WidthRequest - Metrics.Dialog.Padding.HorizontalThickness - (2 * Metrics.Dialog.Border);
        double rest = _parts.Children.Where(part => !ReferenceEquals(part, text.Parent)).Sum(part => Math.Ceiling(part.Measure(inner, double.PositiveInfinity).Height))
            + (_parts.Spacing * (_parts.Count - 1)) + Metrics.Dialog.Padding.VerticalThickness + (2 * Metrics.Dialog.Border) + (2 * Metrics.LinkDialog.AddressBorder);
        double room = Math.Clamp(Height - (2 * Metrics.Dialog.WindowMargin) - rest, Metrics.LinkDialog.TextLeast, Metrics.TextDialog.TextMost);
        text.HeightRequest = Math.Min(text.Extent, room);
    }

    private void DropAddress()
    {
        _address = null;
        _addressCount = null;
        _addressLeast = Metrics.LinkDialog.TextLeast;
        AddressArea = null;
    }

    private static Label TitleFor(DialogRequest request)
    {
        Label title = new() { Text = request.Title };
        title.SetDynamicResource(StyleProperty, request.LiteralTitle ? TextStyles.FileViewTitle : TextStyles.DialogTitle);
        title.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        if (request.LiteralTitle)
        {
            // A path: one line, cut at its end when long, in the file view and its refusal alike (review of 4c stream D, 9).
            title.LineBreakMode = LineBreakMode.TailTruncation;
            DesignId.SetId(title, "h3:" + request.Title);
        }
        else if (request.Details is not null)
        {
            // A name in it can be long, and what the dialog has to tell needs the room.
            title.LineBreakMode = LineBreakMode.TailTruncation;
        }

        return title;
    }

    /// <summary>
    /// The file view (WorkflowCards; DQ-193): no padding round the box; a header row with the path, cut at its end when
    /// long, then the mark and Close as a 28 px cross; a rule; then the text, read-only and selectable, scrolling inside
    /// a box at most 80% of the window high. Close is the request's first button: Esc gives it and Tab stays on it.
    /// </summary>
    private void BuildFile(DialogRequest request, DialogFile file)
    {
        _box.Padding = 0;
        _parts.Spacing = 0;

        Label title = TitleFor(request);
        title.VerticalOptions = LayoutOptions.Center;
        Label mark = new() { Text = request.TitleMark ?? string.Empty, VerticalOptions = LayoutOptions.Center, IsVisible = request.TitleMark is not null };
        mark.SetDynamicResource(StyleProperty, TextStyles.Caption);
        mark.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");

        Grid header = new()
        {
            Padding = Metrics.FileView.HeaderPadding,
            ColumnSpacing = Metrics.FileView.HeaderGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
        };
        header.Add(title, 0, 0);
        header.Add(mark, 1, 0);
        if (request.Buttons.Count > 0)
        {
            ContentButton close = CloseFor(request.Buttons[0].Text);
            _buttons.Add(close);
            header.Add(close, 2, 0);
        }

        BoxView rule = new() { HeightRequest = Metrics.FileView.Rule, InputTransparent = true };
        rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");

        // One row per line in a virtual list (M-3), so only the lines in view have views. Its height is set, never left to
        // the stack: the content's height, at most 80% of the window less the header (the review's blocker: on GTK a
        // scroll view in a vertical stack was given one line).
        _fileList = new VirtualList
        {
            RowTemplate = FileLineRowTemplate.Instance,
            RowEstimate = Metrics.FileView.LineEstimate,
            TopInset = Metrics.FileView.TextTop,
            BottomInset = Metrics.FileView.TextBottom,
            FollowsTail = false,
            Source = LinesOf(file),
        };
        DesignId.SetId(_fileList, FileTextId);
        // The colour is on what the list stands in, never on the list: GTK would paint it over the text's first and last 40 px wherever there is more.
        Grid ground = new() { Children = { _fileList } };
        ground.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
        _fileList.RowMeasured += _ => FitFileText();

        _parts.Add(header);
        _parts.Add(rule);
        _parts.Add(ground);
        FitFileText();
    }

    private static VirtualRows<FileLine> LinesOf(DialogFile file)
    {
        VirtualRows<FileLine> rows = new();
        rows.Reset(file.Lines);
        return rows;
    }

    // DQ-193: the box is at most 80% of the window high; the text scrolls inside it.
    private void FitFileText()
    {
        if (_fileList is not null && Height > 0)
        {
            _fileList.HeightRequest = Metrics.FileView.TextHeight(_fileList.Extent, Height);
        }
    }

    // Review of 4c stream D, Major 3: Page Up, Page Down, Home, End and the arrows scroll the file.
    private void ScrollFile(ListKey move)
    {
        _ = _fileList?.HandleKey(move);
        _ = _text?.HandleKey(move);
        if (AddressArea is { } area)
        {
            double page = area.HeightRequest - Metrics.LinkDialog.AddressPageKeeps;
            double most = Math.Max(0, area.ContentSize.Height - area.Height);
            double to = move switch
            {
                ListKey.Home => 0,
                ListKey.End => most,
                ListKey.PageUp => area.ScrollY - page,
                ListKey.PageDown => area.ScrollY + page,
                ListKey.LineUp => area.ScrollY - Metrics.LinkDialog.AddressLine,
                _ => area.ScrollY + Metrics.LinkDialog.AddressLine,
            };
            _ = area.ScrollToAsync(0, Math.Clamp(to, 0, most), false);
        }
    }

    /// <summary>The file view's Close (WorkflowCards): 28 by 28, radius 6, a 13 px cross at stroke 2.2 in text-secondary.</summary>
    private ContentButton CloseFor(string name)
    {
        Microsoft.Maui.Controls.Shapes.Path cross = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Icon.SetData(cross, IconPaths.Cross);
        Icon.SetSize(cross, Metrics.FileView.CloseIconSize);
        Icon.SetStrokeWidth(cross, Metrics.FileView.CloseIconStroke);
        cross.SetDynamicResource(Microsoft.Maui.Controls.Shapes.Shape.StrokeProperty, "Color.TextSecondary");
        AutomationProperties.SetIsInAccessibleTree(cross, false);
        Grid face = new() { WidthRequest = Metrics.FileView.CloseSize, HeightRequest = Metrics.FileView.CloseSize };
        face.Add(cross);

        ContentButton close = new() { Variant = ButtonVariant.Segment, Content = face, VerticalOptions = LayoutOptions.Center };
        SemanticProperties.SetDescription(close, name);
        DesignId.SetId(close, DesignIdOf(name));
        close.Clicked += (_, _) => Presenter?.Choose(0);
        close.Focused += (_, _) => Presenter?.FocusMoved(0);
        return close;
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
        button.Clicked += (_, _) =>
        {
            if (Presenter?.Press(index) == false)
            {
                // The press gave the button the keyboard all the same: it goes back to where it was.
                FocusButton();
            }
        };
        button.Focused += (_, _) => Presenter?.FocusMoved(index);
        if (index != Presenter?.Current?.CancelButton)
        {
            PressStart.SetBegan(button, isPointer =>
            {
                if (Presenter?.PressBegan(index, isPointer) == false)
                {
                    // Not at the click, as a press can end elsewhere and bring none, and not at Focused, which GTK4's backend raises for no button. On the next
                    // turn, as the platform moves the focus only after this: GTK4's backend runs a plain Dispatch from the UI thread at once.
                    Dispatcher.DispatchDelayed(TimeSpan.Zero, () =>
                    {
                        FocusButton();
                        Presenter?.FocusIsBack();
                    });
                }
            });
        }

        DesignId.SetId(button, DesignIdOf(spec.Text));
        if (spec.Hint is { } hint)
        {
            SemanticProperties.SetHint(button, hint);
        }

        return button;
    }

    private void FocusButton()
    {
        if (Presenter is not { Current: not null } presenter || _typing is { HasKeys: true })
        {
            return;
        }

        if (presenter.FieldFocused && _field is not null)
        {
            _field.Focus();
        }
        else if (presenter.FocusedFinding >= 0 && presenter.FocusedFinding < _findings.Count)
        {
            _findings[presenter.FocusedFinding].Button.Focus();
        }
        else if (presenter.CheckFocused && _check is not null)
        {
            _check.Button.Focus();
        }
        else if (presenter.FocusIndex >= 0 && presenter.FocusIndex < _buttons.Count)
        {
            _buttons[presenter.FocusIndex].Focus();
        }
    }

    /// <summary>The design id of a dialog's field.</summary>
    public const string FieldId = "input:dialog field";

    /// <summary>The dialog's field while one shows, for the UI's tests only: nothing else may read what is typed in it.</summary>
    internal Entry? Field => _field;

    /// <summary>
    /// A dialog's field (feature 0036, the token dialog; DQ-253): its label in caption medium over the Providers page's field, a
    /// password field for a secret, which never shows what was typed. What is typed goes only to the presenter.
    /// </summary>
    private VerticalStackLayout FieldFor(DialogField spec)
    {
        Label label = new() { Text = spec.Label };
        label.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
        label.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Entry entry = new()
        {
            IsPassword = spec.IsPassword,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
        };
        entry.SetDynamicResource(StyleProperty, TextStyles.Field);
        entry.SetDynamicResource(Entry.TextColorProperty, "Color.TitleInk");
        ControlClasses.SetClass(entry, ControlClasses.Field);
        SemanticProperties.SetDescription(entry, spec.Label);
        if ($"{spec.Problem} {spec.Hint}".Trim() is { Length: > 0 } said)
        {
            SemanticProperties.SetHint(entry, said);
        }

        entry.TextChanged += (_, args) => Presenter?.SetFieldText(args.NewTextValue ?? string.Empty);
        entry.Focused += (_, _) => Presenter?.FieldFocusMoved();
        _field = entry;

        // The height is on a layout: the backend's entry reports its natural size whatever is asked of it (ProvidersView).
        Grid box = new() { HeightRequest = Metrics.Dialog.FieldHeight };
        box.Add(entry);
        DesignId.SetId(box, FieldId);
        VerticalStackLayout part = new() { Spacing = Metrics.Dialog.FieldGap };
        part.Add(label);
        part.Add(box);
        if (spec.Hint is { } hint)
        {
            part.Add(Sentence(hint, "Color.TextSecondary"));
        }

        if (spec.Problem is { } problem)
        {
            part.Add(ProblemRow(problem));
        }

        return part;
    }

    private static Grid ProblemRow(string problem)
    {
        Microsoft.Maui.Controls.Shapes.Path icon = new() { VerticalOptions = LayoutOptions.Start, Margin = Metrics.Dialog.WarningIconMargin };
        Icon.SetData(icon, IconPaths.Cross);
        Icon.SetSize(icon, Metrics.Dialog.ProblemIconSize);
        Icon.SetStrokeWidth(icon, Metrics.Dialog.ProblemIconStroke);
        icon.SetDynamicResource(Microsoft.Maui.Controls.Shapes.Shape.StrokeProperty, "Color.Danger");
        AutomationProperties.SetIsInAccessibleTree(icon, false);
        Label words = new() { Text = problem };
        words.SetDynamicResource(StyleProperty, TextStyles.RefusalWrap);
        words.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        Grid row = new()
        {
            ColumnSpacing = Metrics.Dialog.WarningGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
        };
        row.Add(icon, 0, 0);
        row.Add(words, 1, 0);
        return row;
    }

    private void AddFacts(DialogFacts facts)
    {
        VerticalStackLayout rows = new() { Spacing = Metrics.Dialog.FactsGap };
        foreach ((string what, string allows) in facts.Rows)
        {
            HorizontalStackLayout row = new() { Spacing = Metrics.Dialog.FactGap };
            row.Add(Word(what, "Color.TextPrimary"));
            row.Add(Word(allows, "Color.TextSecondary"));
            rows.Add(row);
        }

        Border box = new()
        {
            StrokeThickness = Metrics.Dialog.Border,
            Padding = Metrics.Dialog.FactsPadding,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Dialog.FactsRadius },
            Content = rows,
        };
        box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        box.SetDynamicResource(BackgroundColorProperty, "Color.Surface");
        _parts.Add(box);
        if (facts.Note is { } note)
        {
            _parts.Add(Sentence(note, "Color.TextSecondary"));
        }

        static Label Word(string text, string colour)
        {
            Label word = new() { Text = text };
            word.SetDynamicResource(StyleProperty, TextStyles.Sentence);
            word.SetDynamicResource(Label.TextColorProperty, colour);
            return word;
        }
    }

    /// <summary>The field goes with its dialog, emptied first, so nothing typed stays in a view.</summary>
    private void DropField()
    {
        if (_field is not null)
        {
            _field.Text = string.Empty;
            _field = null;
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

                // The frame's min-width 22: a fixed column, as GTK does not honour a label's minimum width inside an Auto
                // one; a count too wide for it (1,000 or more) takes the width it needs.
                new ColumnDefinition(finding.Count < Metrics.ImportDialog.CountFitsBelow ? new GridLength(Metrics.ImportDialog.CountWidth) : GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            ],
        };
        line.Add(icon, 0, 0);
        line.Add(count, 1, 0);
        line.Add(words, 2, 0);
        line.Add(chevron, 3, 0);

        Label names = new() { Text = string.Join(finding.OnePerLine ? "\n" : ", ", finding.Names), Margin = Metrics.ImportDialog.NamesMargin, IsVisible = false };
        // Names are literal, in Geist Mono; the lines of "left out or changed" are sentences, in Geist (ADR 0015).
        names.SetDynamicResource(StyleProperty, finding.OnePerLine ? TextStyles.CaptionWrap : TextStyles.Mono12Wrap);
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

    /// <summary>The checkbox as drawn: the button, its box and its tick.</summary>
    private sealed record CheckRow(ContentButton Button, Border Box, Microsoft.Maui.Controls.Shapes.Path Tick, string Words);

    private void ShowCheck()
    {
        if (_check is null)
        {
            return;
        }

        bool on = Presenter?.IsChecked == true;
        _check.Tick.IsVisible = on;
        _check.Box.StrokeThickness = on ? 0 : Metrics.ImportDialog.CheckEdge;
        if (on)
        {
            _check.Box.SetDynamicResource(BackgroundColorProperty, "Color.Primary");
        }
        else
        {
            _check.Box.SetDynamicResource(BackgroundColorProperty, "Color.PanelBg");
        }

        SemanticProperties.SetDescription(_check.Button, $"{_check.Words}, {(on ? "on" : "off")}");
    }

    /// <summary>
    /// The checkbox under the import's rows (AgentsSheet, DQ-87 simplified): the 16 px box, then its words in the title ink
    /// at 13 and the line under them in the secondary ink at 12. A click turns it and gives it focus.
    /// </summary>
    private CheckRow CheckFor(DialogCheck check)
    {
        Microsoft.Maui.Controls.Shapes.Path tick = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Icon.SetData(tick, IconPaths.Check);
        Icon.SetSize(tick, Metrics.ImportDialog.CheckTick);
        Icon.SetStrokeWidth(tick, Metrics.ImportDialog.CheckTickStroke);
        tick.SetDynamicResource(Microsoft.Maui.Controls.Shapes.Shape.StrokeProperty, "Color.PrimaryFg");
        AutomationProperties.SetIsInAccessibleTree(tick, false);

        Border box = new()
        {
            WidthRequest = Metrics.ImportDialog.CheckBox,
            HeightRequest = Metrics.ImportDialog.CheckBox,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.ImportDialog.CheckRadius },
            VerticalOptions = LayoutOptions.Start,
            Margin = Metrics.ImportDialog.CheckBoxMargin,
            Content = tick,
        };
        box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        AutomationProperties.SetIsInAccessibleTree(box, false);

        Label words = new() { Text = check.Text };
        words.SetDynamicResource(StyleProperty, TextStyles.BodyWrap);
        words.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Label detail = new() { Text = check.Detail };
        detail.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
        detail.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        VerticalStackLayout text = new() { Spacing = Metrics.ImportDialog.CheckLineGap };
        text.Add(words);
        text.Add(detail);

        Grid face = new()
        {
            ColumnSpacing = Metrics.ImportDialog.CheckGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
        };
        face.Add(box, 0, 0);
        face.Add(text, 1, 0);

        ContentButton button = new() { Variant = ButtonVariant.FileRow, Content = face, Margin = Metrics.ImportDialog.CheckMargin };
        button.Clicked += (_, _) =>
        {
            Presenter?.CheckFocusMoved();
            Presenter?.ToggleCheck();
        };
        button.Focused += (_, _) => Presenter?.CheckFocusMoved();
        return new CheckRow(button, box, tick, check.Text);
    }

    private static Grid WarningRow(IReadOnlyList<DialogRun> runs) => WarningRow(Paragraph(runs));

    private static Grid WarningRow(Label words)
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
        row.Add(words, 1, 0);
        return row;
    }

    private static Label Paragraph(IReadOnlyList<DialogRun> runs)
    {
        // A name longer than its line, an address's host or a title, goes on in the next one: it never runs out of the dialog.
        Label label = new() { StyleClass = [ControlClasses.NoHyphens] };
        label.SetDynamicResource(StyleProperty, TextStyles.BodyWrap);
        label.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        label.LineBreakMode = LineBreakMode.CharacterWrap;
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
                case DialogRunStyle.Warn:
                    span.SetDynamicResource(Span.TextColorProperty, "Color.Warn");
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
