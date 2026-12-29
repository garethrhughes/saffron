using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Windowing;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Selecting;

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
    // The file that shows, as its source and drawn as a reply is (feature 0050, AC-11): each list is made when it is first shown, and the one that shows is _fileList.
    private VirtualList? _fileList;
    private VirtualList? _fileSource;
    private VirtualList? _fileFormatted;
    private DialogFile? _file;
    private FileSwitch? _fileSwitch;
    private Grid? _fileGround;
    private Label? _fileWhy;
    private View? _address;
    private Label? _addressCount;
    private Label? _titleCut;
    private double _addressMost;
    private double _addressLeast;

    // It has warnings that must stay in the window with its buttons, whatever their length.
    private bool _fitsWider;
    private Thickness _addressPadding;
    private Func<bool>? _restoreFocus;
    private bool _isBehindOut;
    private KeyboardPlace? _focusPlace;

    // A dialog that Saffron opened by itself while the user typed in a shell: the shell keeps the keys until the user comes for them (feature 0045, AC-10a).
    private Terminal.ShellTerminal? _typing;

    // The text to read, and what it stands in.
    private VirtualList? _text;

    // What is said above the list, if there is one, and under it (feature 0048, AC-21): what is put in while the dialog is built, and nothing else.
    private DialogWords _above = new();
    private DialogWords _under = new();
    private DialogWords _said;
    private readonly TextSurface _surface;
    private readonly ThreadSelector _selector;
    private readonly ThreadTextMenu _menu = new();
    private readonly PopupMenuView _menuView = new() { IsVisible = false, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start };
    private readonly Grid _menuCover = new() { IsVisible = false };
    private readonly CopyNotice _notice = new();
    private SelectablePlace? _place;
    private Action? _dropRows;

    public DialogHost()
    {
        IsVisible = false;
        _said = _above;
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

        // At the foot it would lie over the buttons of a tall dialog (DQ-494).
        (_notice.VerticalOptions, _notice.Margin) = (LayoutOptions.Start, Metrics.TextSelection.NoticeOverDialogMargin);
        _layer.Add(_notice);
        _layer.Add(_menuCover);
        _layer.Add(_menuView);
        Content = _layer;

        // On the box, which is always there: the parts come and go with each dialog.
        _surface = new TextSurface(_box, []);
        _selector = new ThreadSelector(_surface);
        TellOfPresses();
        DesignId.SetId(_menuView, "menu:Dialog text");
        _menuView.AcceptsKeyPress = () => Presenter?.Keyboard.IsRepeat != true;
        TapGestureRecognizer beside = new();
        beside.Tapped += (_, _) => _menu.Close();
        _menuCover.GestureRecognizers.Add(beside);
        SecondPress.SetPressed(_menuCover, _ =>
        {
            _menu.Close();
            return true;
        });
        _menu.HasKeys = () => KeyboardFocus.IsIn(_menuView);
        _menu.Announced += ScreenReader.Announce;
        _menu.PropertyChanged += OnMenuChanged;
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

    /// <summary>The design id of the same file, drawn as a reply is.</summary>
    public const string FileFormattedId = "div:file formatted";

    /// <summary>What a long address scrolls in, while a link shows; for a test and the fidelity hooks.</summary>
    public ScrollView? AddressArea { get; private set; }

    /// <summary>The file view's list of lines, while a file shows; for a test and the fidelity hooks.</summary>
    public VirtualList? FileList => _fileList;

    /// <summary>What of the dialog can be selected, as it is drawn; for a test and the fidelity hooks.</summary>
    internal TextSurface TextSurface => _surface;

    /// <summary>The selection of the dialog that shows; for a test and the fidelity hooks.</summary>
    internal ThreadSelection? Selection => _place?.Selection;

    /// <summary>The menu of the dialog's text; for a test and the fidelity hooks.</summary>
    internal ThreadTextMenu TextMenu => _menu;

    /// <summary>The dialog's buttons as drawn, for a test and the fidelity hooks: text buttons, or the file view's Close.</summary>
    public IReadOnlyList<View> Buttons => _buttons;

    private void Follow(DialogPresenter? before, DialogPresenter? after)
    {
        if (before is not null)
        {
            before.PropertyChanged -= OnPresenterChanged;
            before.ScrollRequested -= ScrollFile;
            before.KeysAsked -= TakeKeys;
            before.HasMenu = null;
            before.FocusAsked = null;
            before.StepInText = null;
            before.MovedByKey = null;
        }

        if (after is not null)
        {
            after.PropertyChanged += OnPresenterChanged;
            after.ScrollRequested += ScrollFile;
            after.KeysAsked += TakeKeys;
            after.HasMenu = () => _menu.IsOpen;
            after.FocusAsked = SayWhatHasTheKeyboard;
            after.StepInText = StepInText;
            after.MovedByKey = static () => KeyboardFocus.KeepShownInPlatform?.Invoke(true);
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
            ShowFile();
        }
    }

    private void Show(DialogRequest? request)
    {
        if (request is null)
        {
            // Also for one that was never drawn: the page must have its keyboard back.
            KeepBehindOut(false);
            KeyboardFocus.KeepShownInPlatform?.Invoke(false);
            if (IsVisible)
            {
                // Before it is hidden: GTK gives the keyboard of what is hidden to the window's first stop once it has drawn, also when it was taken away since (infosec L-7).
                bool wasTheShells = _typing is not null;
                if (_typing is { } typing)
                {
                    GiveBackTheShells(typing);
                }

                LeaveText();
                IsVisible = false;
                _parts.Clear();
                _buttons.Clear();
                _findings.Clear();
                _check = null;
                DropField();
                DropFile();
                _text = null;
                DropAddress();
                if (!wasTheShells)
                {
                    GiveFocusBack();
                }
            }
            else if (_typing is { } typing)
            {
                LeaveShell(typing);
            }

            return;
        }

        // At once, before another key can come: what the user types from here on isn't for the shell. Where they go now is where they go back to: never into the shell.
        // Also with the window at the back: the user comes back to what had the keyboard, and types on there (infosec L-6).
        _typing = request.IsAskedFor ? null : Terminal.ShellTerminal.Holder;
        if (_typing is null)
        {
            Terminal.ShellTerminal.Holder?.GiveKeysAway();
            Remember();
            KeepBehindOut(true);
        }
        else
        {
            _typing.KeysChanged += OnShellKeysChanged;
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

    // ---- Its text (feature 0048, part 3) ----

    private void BeginText()
    {
        LeaveText();
        _said = _above = new DialogWords();
        _under = new DialogWords();
    }

    private void LeaveText()
    {
        _selector.Follow(null);
        _notice.Selection = null;
        _place?.Selection.Dispose();
        _place = null;
        _dropRows?.Invoke();
        _dropRows = null;
        _surface.Show([]);
    }

    // The dialog is built: what it says is a place of its own, with a selection and a menu.
    private void FollowText()
    {
        _above.Tell();
        _under.Tell();
        VirtualList? list = _fileList ?? _text;
        PageArea above = new(_parts, _above.Labels), under = new(_parts, _under.Labels);
        above.Show(_above.Row);
        under.Show(_under.Row);
        if (Presenter is not { Selecting: { } services } presenter)
        {
            return;
        }

        IVirtualListSource[] read = list?.Source is { } lines ? [WordsRow.Only(_above.Row), lines, WordsRow.Only(_under.Row)] : [WordsRow.Only(_above.Row), WordsRow.Only(_under.Row)];
        JoinedRows rows = new(read);
        _dropRows = rows.Dispose;
        ThreadSelection selection = new(rows, services.Ui, services.Time, services.Clipboard, services.Primary) { Failed = services.Failed, Places = presenter.Places, AllIs = _fileList is { Source: { } file } ? () => rows.RangeOf(file) : null };
        selection.Announced += ScreenReader.Announce;
        _place = new SelectablePlace(selection, _menu, presenter.Keyboard, presenter.Places)
        {
            Time = services.Time,
            Markdown = services.Markdown,

            // It is on top of all there is.
            IsUnderAnother = static () => false,
            Held = Hold,
            TabFrom = TabFrom,
            GivesKeysBack = () =>
            {
                FocusButton();
                return true;
            },
        };
        _surface.Show(list is null ? [above, under] : [above, new ListArea(list), under]);
        _selector.Follow(_place);
        _notice.Selection = selection;
    }

    // The selection is told of each press in the dialog before what is pressed, and so is this.
    private void TellOfPresses()
    {
        TextDrag drag = TextDrag.GetDrag(_box)!;
        TextDrag.SetDrag(_box, new TextDrag
        {
            Pressed = (spot, count) =>
            {
                Come();
                return drag.Pressed(spot, count);
            },
            Moved = drag.Moved,
            Released = drag.Released,
            Broken = drag.Broken,
        });
        Func<PointerSpot, bool> second = SecondPress.GetPressed(_box)!;
        SecondPress.SetPressed(_box, spot =>
        {
            Come();
            return second(spot);
        });
    }

    // Whoever presses the dialog has come for it, wherever on it: what is pasted next is no command for the shell. The press can take the keys from the shell too, which would
    // look like the shell's end.
    private void Come()
    {
        if (_typing is not null)
        {
            TakeKeys();
        }
    }

    private void Hold(bool on)
    {
        // Whoever selects in it has come to it: Ctrl+C is not for the shell that still had the keys.
        if (on)
        {
            Come();
        }

        Presenter?.Hold(on);
    }

    private void OnMenuChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ThreadTextMenu.IsOpen))
        {
            return;
        }

        _menuView.Items = _menu.Items;
        _menuCover.IsVisible = _menuView.IsVisible = _menu.IsOpen;
        if (_menu.IsOpen && Presenter is { } presenter)
        {
            // Before the menu takes the keyboard: it is given back to where it is here.
            _ = SayWhatHasTheKeyboard();
            TextMenuCorner.Show(_menu, _menuView, this, _box, presenter.Keyboard);
        }
    }

    /// <summary>A text of the dialog, with the label that shows it.</summary>
    /// <param name="isOutside">Not Saffron's words: what looks like a code in it can be one that Saffron put there.</param>
    private SelectableLabel Said(SelectableLabel label, string text, string before = DialogWords.Alone, bool isOutside = false) =>
        _said.Say(label, new RowPart(0, text, before) { MayHoldCodes = isOutside });

    private void Remember()
    {
        _restoreFocus = CaptureFocus?.Invoke();
        _focusPlace = KeyboardPlace.Around(this);
    }

    // The shell lost them by itself: it ended, or its own key left it. After this turn (GTK4's backend runs a plain Dispatch
    // from the UI thread at once), as the platform says what has the keyboard only then: a window at the back takes them for a while only.
    private void OnShellKeysChanged() => Dispatcher.DispatchDelayed(TimeSpan.Zero, () =>
    {
        if (_typing is { HoldsKeys: false } typing && Presenter is { Current: { } request } presenter)
        {
            // Once: where the keyboard goes from now on is the user's.
            typing.KeysChanged -= OnShellKeysChanged;

            // What is typed on was for the shell: not into a field, where Enter would save it, and no yes for a moment (infosec L-3).
            presenter.Hold(false);
            KeepBehindOut(true);
            GiveToTheNo(presenter, request);
        }
    });

    private void LeaveShell(Terminal.ShellTerminal typing)
    {
        typing.KeysChanged -= OnShellKeysChanged;
        _typing = null;
    }

    // The user came for a dialog that opened without the keys.
    private void TakeKeys()
    {
        if (_typing is { } typing)
        {
            LeaveShell(typing);
            if (typing.HoldsKeys)
            {
                typing.GiveKeysAway();
                Remember();
            }
            else
            {
                // It is gone, and what has the keyboard now is the dialog's: then its bar, or what a page gives it to.
                (_restoreFocus, _focusPlace) = (() => FocusBarOf(typing), null);
            }

            KeepBehindOut(true);
        }

        FocusButton();
    }

    // GTK takes a hidden bar for one that can have the keyboard too.
    private static bool FocusBarOf(Terminal.ShellTerminal typing) => typing.Aside is { } aside && TooltipPresenter.IsShown(aside) && KeyboardStop.Focus(aside);

    private void GiveBackTheShells(Terminal.ShellTerminal typing)
    {
        LeaveShell(typing);
        if (!typing.HoldsKeys && !FocusBarOf(typing))
        {
            // The shell is gone with its bar, and the user pressed nothing here: what is typed on was for the shell. Not in the message, where Enter would send it, which can be
            // a password (infosec L-5), and not to what the platform finds next, which a key would press. Tab goes on from nowhere.
            KeyboardFocus.LeaveInPlatform?.Invoke();
        }
    }

    private void GiveFocusBack()
    {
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
        BeginText();
        _parts.Clear();
        _buttons.Clear();
        _findings.Clear();
        _check = null;
        DropField();
        DropFile();
        _text = null;
        DropAddress();
        _box.WidthRequest = request.Width switch
        {
            DialogWidth.Wide => Metrics.Dialog.WideWidth,
            DialogWidth.Import => Metrics.ImportDialog.Width,
            DialogWidth.File => Width > 0 ? Metrics.FileView.WidthIn(Width) : Metrics.FileView.LeastWidth,
            DialogWidth.Link => Metrics.LinkDialog.Width,
            DialogWidth.Medium => Metrics.Dialog.MediumWidth,
            DialogWidth.Review => Metrics.Dialog.ReviewWidth,
            _ => Metrics.Dialog.Width,
        };
        _fitsWider = request is { Width: DialogWidth.Wide, Details: not null };

        if (request.File is { } file)
        {
            BuildFile(request, file);
            FollowText();
            return;
        }

        _box.Padding = Metrics.Dialog.Padding;
        _parts.Spacing = request.Link is null ? Metrics.Dialog.Gap : Metrics.LinkDialog.Gap;
        Label title = TitleFor(request);
        _parts.Add(title);
        if (request.Caption is { } caption)
        {
            _parts.Add(Quiet(caption, TextStyles.Mono11, DialogWords.Under));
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
                for (int index = 0; index < request.Points.Count; index++)
                {
                    points.Add(PointRow(request.Points[index], index == 0 ? DialogWords.Alone : DialogWords.Under));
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
            SelectableLabel last = Said(new SelectableLabel(), closing);
            last.SetDynamicResource(StyleProperty, TextStyles.BodyLoose);
            last.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            DesignId.SetId(last, "p:dialog closing");
            _parts.Add(last);
        }

        if (request.Reminder is { } reminder)
        {
            _parts.Add(Quiet(reminder, TextStyles.CaptionWrap, DialogWords.Alone));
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

        if (request is { Check: { } check, File: null })
        {
            _check = CheckFor(check);
            _parts.Add(_check.Button);
            ShowCheck();
        }

        if (request.Problem is { } problem)
        {
            _parts.Add(OfLink(ProblemRow(problem, DialogWords.Alone)));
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
        FollowText();
    }

    private SelectableLabel Quiet(string words, string style, string before)
    {
        SelectableLabel label = Said(new SelectableLabel(), words, before, isOutside: true);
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

    private Grid PointRow(string words, string before)
    {
        Label mark = Words("\u2022", before, copiedAs: "-"), text = Words(words, " ");
        mark.HorizontalOptions = LayoutOptions.End;
        mark.Margin = Metrics.Dialog.PointMarkMargin;
        AutomationProperties.SetIsInAccessibleTree(mark, false);
        Grid row = new() { ColumnSpacing = 0, ColumnDefinitions = [new ColumnDefinition(Metrics.Dialog.PointIndent), new ColumnDefinition(GridLength.Star)] };
        row.Add(mark);
        row.Add(text, 1);
        return row;

        Label Words(string words, string before, string? copiedAs = null)
        {
            SelectableLabel label = _said.Say(new SelectableLabel(), new RowPart(0, words, before) { IsOfLine = true, MayHoldCodes = true, CopiedAs = copiedAs });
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
        _parts.Add(Beside("Site", () => Literal(link.Host, TextStyles.LinkSite, "Color.TitleInk", SaidParts.Beside, isOfLine: true)));
        if (link.ReadableHost is { } readable)
        {
            _parts.Add(Beside("Reads as", () => Literal(readable, TextStyles.LinkSite, "Color.TitleInk", SaidParts.Beside, isOutside: true, isOfLine: true)));
        }

        if (link.Note is { } note)
        {
            _parts.Add(Loose(Paragraph([new DialogRun(note)])));
        }

        foreach (IReadOnlyList<DialogRun> warning in request.Warnings)
        {
            _parts.Add(OfLink(WarningRow(warning)));
        }

        VerticalStackLayout address = Named("Address", () =>
        {
            Border area = Scrolled(
                () => Literal(link.Address, TextStyles.OutsideText, "Color.TitleInk"), string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{link.Address.Length:N0} characters"), Metrics.LinkDialog.AddressMost, Metrics.LinkDialog.AddressPadding);
            // No edge (DQ-370). A thickness of 0 alone still draws one of 1 on GTK.
            area.RemoveDynamicResource(Border.StrokeProperty);
            (area.Stroke, area.StrokeThickness) = (null, 0);
            return area;
        });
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
            if (link.WhenTitleIsCut is { } cut)
            {
                _titleCut = Captioned(new Label { Text = cut });
                _parts.Add(_titleCut);
            }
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
    /// <param name="make">Makes what is in it, whose texts are the ones that scroll.</param>
    /// <param name="beside">What is said under it while it scrolls.</param>
    /// <param name="most">The highest it gets.</param>
    /// <param name="padding">Round what scrolls.</param>
    private Border Scrolled(Func<View> make, string beside, double most, Thickness padding)
    {
        int first = _said.Count;
        View content = make();
        _address = content;
        _addressMost = most;
        _addressPadding = padding;
        AddressArea = new ScrollView { Orientation = ScrollOrientation.Vertical, Content = new Grid { Padding = padding, Children = { content } } };
        SaidLabels labels = _said.Labels;
        labels.Scrolled = [new ScrolledWords(AddressArea, first, _said.Count - 1, () => labels.Texts)];
        Border area = new() { StrokeThickness = Metrics.LinkDialog.AddressBorder, StrokeShape = new RoundRectangle { CornerRadius = Metrics.LinkDialog.AddressRadius }, Content = AddressArea };
        area.SetDynamicResource(Border.StrokeProperty, "Color.BorderLight");
        area.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
        _addressCount = Captioned(new Label { Text = beside });
        _addressCount.IsVisible = false;
        return area;
    }

    /// <summary>The design id of the area a dialog's details stand in.</summary>
    public const string DetailsId = "div:dialog details";

    /// <summary>What a dialog has to tell (feature 0043): each on lines of its own. A fact's value and a scope are from outside, and
    /// stand in Geist Mono. Two warnings name something from outside in their own words, as plain text: the service of last time, and the project.</summary>
    private void AddDetails(DialogDetails details)
    {
        Border area = Scrolled(Lines, details.MoreBelow, Metrics.SignInDialog.DetailsMost, Metrics.SignInDialog.DetailsPadding);
        area.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        area.SetDynamicResource(BackgroundColorProperty, "Color.Surface");
        DesignId.SetId(area, DetailsId);
        VerticalStackLayout part = new() { Spacing = Metrics.LinkDialog.TextGap, Children = { area, _addressCount! } };
        _parts.Add(part);

        VerticalStackLayout Lines()
        {
            VerticalStackLayout lines = new() { Spacing = Metrics.SignInDialog.LineGap };
            foreach (DialogDetail detail in details.Lines)
            {
                string before = lines.Count == 0 ? DialogWords.Alone : DialogWords.Under;
                lines.Add(detail.Kind switch
                {
                    DialogDetailKind.Text => Sentence(detail.Words, "Color.TextSecondary", before),
                    DialogDetailKind.Heading => Sentence(detail.Words, "Color.TitleInk", DialogWords.Alone),
                    DialogDetailKind.Warning => WarningRow(Sentence(detail.Words, "Color.TitleInk", before)),
                    _ => LiteralRow(detail, before),
                });
            }

            return lines;
        }
    }

    private SelectableLabel Sentence(string words, string colour, string before = DialogWords.Alone)
    {
        SelectableLabel sentence = new() { TextType = TextType.Text, LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] };
        sentence.SetDynamicResource(StyleProperty, TextStyles.CaptionLoose);
        sentence.SetDynamicResource(Label.TextColorProperty, colour);
        return Said(sentence, words, before, isOutside: true);
    }

    private View LiteralRow(DialogDetail detail, string before)
    {
        if (detail.Label is { } label)
        {
            SelectableLabel what = _said.Say(new SelectableLabel(), new RowPart(0, label, before) { IsOfLine = true });
            what.SetDynamicResource(StyleProperty, TextStyles.WordLabel);
            what.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            SelectableLabel value = Literal(detail.Words, TextStyles.WordWrap, "Color.TitleInk", SaidParts.Beside, isOutside: true, isOfLine: true);
            Grid fact = new() { ColumnSpacing = Metrics.SignInDialog.FactGap, ColumnDefinitions = [new ColumnDefinition(Metrics.SignInDialog.FactLabelWidth), new ColumnDefinition(GridLength.Star)] };
            fact.Add(what, 0);
            fact.Add(value, 1);
            return fact;
        }

        return new WrapRow { Spacing = Metrics.Dialog.WarningGap, Children = { Literal(detail.Words, TextStyles.WordWrap, "Color.TitleInk", before, isOutside: true), new TagPill { Text = detail.Tag ?? string.Empty } } };
    }

    private VerticalStackLayout Named(string caption, Func<View> what)
    {
        VerticalStackLayout named = new() { Spacing = Metrics.LinkDialog.CaptionGap };
        named.Add(Caption(caption, DialogWords.Alone));
        named.Add(what());
        return named;
    }

    /// <summary>What matters least here has one line, with its caption on it: the longest address there is must leave the buttons in the smallest window.</summary>
    // One line of the sheet, which GTK would make a whole number of pixels.
    private Grid BesideOneLine(string caption, string words)
    {
        Grid named = Beside(caption, () =>
        {
            SelectableLabel text = _said.Say(
                new SelectableLabel { StyleClass = [ControlClasses.NoHyphens] }, new RowPart(0, words, SaidParts.Beside) { IsOfLine = true, MayHoldCodes = true },
                static (words, width) => DrawnLetters.CutEnd(words, width, TextStyles.SizeOf(TextStyles.BodyLoose)));
            text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            text.LineBreakMode = LineBreakMode.TailTruncation;
            return Loose(text);
        });
        named.RowDefinitions = [new RowDefinition(Metrics.LinkDialog.RowLine)];
        return named;
    }

    private Grid Beside(string caption, Func<Label> words)
    {
        Grid named = new()
        {
            ColumnSpacing = Metrics.LinkDialog.CaptionColumnGap,
            ColumnDefinitions = [new ColumnDefinition(Metrics.LinkDialog.CaptionWidth), new ColumnDefinition(GridLength.Star)],
        };
        // In the order it is read: the caption is said first.
        named.Add(Loose(Captioned(_said.Say(new SelectableLabel(), new RowPart(0, caption, DialogWords.Alone) { IsOfLine = true }))), 0);
        named.Add(words(), 1);
        return named;
    }

    private SelectableLabel Caption(string text, string before) => (SelectableLabel)Captioned(Said(new SelectableLabel(), text, before));

    private static Label Captioned(Label caption)
    {
        caption.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
        caption.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        return caption;
    }

    /// <summary>Text that is copied and read letter by letter: Geist Mono, wrapped at any character, with no hyphen put in.</summary>
    private SelectableLabel Literal(string text, string style, string colour, string before = DialogWords.Under, bool isOutside = false, bool isOfLine = false)
    {
        SelectableLabel label = _said.Say(
            new SelectableLabel { StyleClass = [ControlClasses.NoHyphens] },
            new RowPart(0, text, before) { IsLiteral = true, IsCode = true, MayHoldCodes = isOutside, IsOfLine = isOfLine });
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

        if (Presenter?.Current?.Link is { } link)
        {
            // The longest hosts with all there is to warn of are higher than the smallest window: the parts stand closer, and then the dialog is wider. No word goes.
            foreach ((double width, double gap, double least) in Metrics.LinkDialog.Fits)
            {
                (_box.WidthRequest, _parts.Spacing, _addressLeast) = (width, gap, least);
                SayTitleIsCut(link, width - frame);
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

    private void SayTitleIsCut(DialogLink link, double inner)
    {
        if (_titleCut is { } words && link.Title is { } title)
        {
            double room = inner - Metrics.LinkDialog.CaptionWidth - Metrics.LinkDialog.CaptionColumnGap;
            words.IsVisible = link.IsTitleCut || DrawnLetters.CutEnd(title, room, TextStyles.SizeOf(TextStyles.BodyLoose)) != title;
        }
    }

    /// <summary>The design id of the area a text to read stands in.</summary>
    public const string TextId = "div:dialog text";

    // One row per line in a list, as a file's: a paste can be a million characters long.
    private void AddText(DialogText text)
    {
        _text = new VirtualList
        {
            RowTemplate = FileLineRowTemplate.Instance,
            RowEstimate = Metrics.FileView.LineEstimate,
            TopInset = Metrics.TextDialog.TextInset,
            BottomInset = Metrics.TextDialog.TextInset,
            FollowsTail = false,
            Source = FileLineRow.RowsOf(text.Rows),
        };
        _text.RowMeasured += _ => FitText();
        Border area = new() { StrokeThickness = Metrics.LinkDialog.AddressBorder, StrokeShape = new RoundRectangle { CornerRadius = Metrics.LinkDialog.AddressRadius }, Content = _text };
        area.SetDynamicResource(Border.StrokeProperty, "Color.BorderLight");
        area.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
        DesignId.SetId(area, TextId);
        _parts.Add(area);
        _said = _under;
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
        _titleCut = null;
        _addressLeast = Metrics.LinkDialog.TextLeast;
        AddressArea = null;
    }

    private SelectableLabel TitleFor(DialogRequest request)
    {
        string style = request.LiteralTitle ? TextStyles.FileViewTitle : TextStyles.DialogTitle;
        Func<string, double, string>? cut = request.LiteralTitle ? (text, width) => DrawnCells.CutEnd(text, Threads.ToolTargets.CharactersThatFit(width, TextStyles.SizeOf(style)))
            : request.Details is not null ? (text, width) => DrawnLetters.CutEnd(text, width, TextStyles.SizeOf(style), isBold: true) : null;
        SelectableLabel title = _said.Say(new SelectableLabel(), new RowPart(0, request.Title) { IsLiteral = request.LiteralTitle, IsCode = request.LiteralTitle, MayHoldCodes = true }, cut);
        title.SetDynamicResource(StyleProperty, style);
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
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
        };
        header.Add(title, 0, 0);
        header.Add(mark, 1, 0);
        if (request.Buttons.Count > 0)
        {
            ContentButton close = CloseFor(request.Buttons[0].Text);
            _buttons.Add(close);
            header.Add(close, 3, 0);
        }

        if (request.Check is not null || file.WhyNotFormatted is not null)
        {
            _fileSwitch = new FileSwitch(request.Check is null ? null : ChooseForm);
            header.Add(_fileSwitch, 2, 0);
        }

        BoxView rule = new() { HeightRequest = Metrics.FileView.Rule, InputTransparent = true };
        rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");

        // The colour is on what the lists stand in, never on a list: GTK would paint it over the text's first and last 40 px wherever there is more.
        _file = file;
        _fileGround = [];
        _parts.Add(header);
        if (file.WhyNotFormatted is { } why)
        {
            _fileWhy = Quiet(why, TextStyles.CaptionWrap, DialogWords.Under);
            _fileWhy.Margin = Metrics.FileView.WhyMargin;
            _parts.Add(_fileWhy);
        }

        _parts.Add(rule);
        _parts.Add(_fileGround);
        ShowFile();
    }

    private void ChooseForm(bool isFormatted)
    {
        // The word that was pressed took the keyboard: the switch is one stop.
        if (_fileSwitch is { } group)
        {
            KeyboardStop.Focus(group);
        }

        Presenter?.CheckFocusMoved();
        Presenter?.TurnCheck(isFormatted);
    }

    // The form that is chosen: the other keeps its place while it is hidden.
    private void ShowFile()
    {
        if (_file is not { } file || _fileGround is not { } ground)
        {
            return;
        }

        bool isFormatted = file.Blocks.Count > 0 && Presenter?.IsChecked == true;
        VirtualList list = isFormatted ? _fileFormatted ??= Placed(FormattedList(file), file.Place.Formatted) : _fileSource ??= Placed(SourceList(file), file.Place.Source);
        _fileSwitch?.Show(isFormatted);
        if (ReferenceEquals(list, _fileList))
        {
            return;
        }

        bool isTurned = _fileList is not null;
        _fileList?.IsVisible = false;
        _fileList = list;
        list.IsVisible = true;
        if (list.Parent is null)
        {
            ground.Add(list);
        }

        // Drawn, it is on what a reply is on: code in it has the ground of its own.
        ground.SetDynamicResource(BackgroundColorProperty, isFormatted ? "Color.Surface" : "Color.TermBg");
        FitFileText();
        if (isTurned)
        {
            LeaveText();
            FollowText();
        }
    }

    // One row per line in a virtual list (M-3), so only the lines in view have views. Its height is set, never left to
    // the stack: the content's height, at most 80% of the window less the header (the review's blocker: on GTK a
    // scroll view in a vertical stack was given one line).
    private static VirtualList SourceList(DialogFile file)
    {
        VirtualList list = new()
        {
            RowTemplate = FileLineRowTemplate.Instance,
            RowEstimate = Metrics.FileView.LineEstimate,
            TopInset = Metrics.FileView.TextTop,
            BottomInset = Metrics.FileView.TextBottom,
            FollowsTail = false,
            Source = FileLineRow.RowsOf(file.Lines),
        };
        DesignId.SetId(list, FileTextId);
        return list;
    }

    // The replies' own rows and views: nothing in them is Saffron's look (feature 0041, AC-9a).
    private static VirtualList FormattedList(DialogFile file)
    {
        VirtualRows<Threads.AgentBlockRow> rows = new();
        rows.Reset(Threads.AgentBlockRow.Of(file.Blocks, file.OpenLink));
        VirtualList list = new()
        {
            RowTemplate = Threads.TranscriptRowTemplate.Instance,
            MostRowWidth = Metrics.FileView.FormattedRowWidth,
            TopInset = Metrics.Transcript.PaddingTop,
            BottomInset = Metrics.FileView.FormattedBottom - Metrics.Transcript.RowGap,
            FollowsTail = false,
            Source = rows,
        };
        DesignId.SetId(list, FileFormattedId);
        return list;
    }

    // Shown again as it was left: once it has a height, and after that layout, before which GTK's scroll view goes nowhere.
    private VirtualList Placed(VirtualList list, (int Row, double Over) place)
    {
        list.RowMeasured += _ => FitFileText();
        if (place != default)
        {
            list.SizeChanged += OnSized;
        }

        return list;

        void OnSized(object? sender, EventArgs args)
        {
            if (list.Height > 0 && list.Source is { } rows)
            {
                list.SizeChanged -= OnSized;
                Dispatcher.DispatchDelayed(TimeSpan.Zero, () => list.ShowFrom(rows.RowAt(Math.Min(place.Row, rows.Count - 1)), place.Over));
            }
        }
    }

    private void DropFile()
    {
        if (_file is { } file)
        {
            file.Place.Formatted = PlaceOf(_fileFormatted) ?? file.Place.Formatted;
            file.Place.Source = PlaceOf(_fileSource) ?? file.Place.Source;
        }

        (_file, _fileGround, _fileSwitch, _fileWhy) = (null, null, null, null);
        _fileList = _fileSource = _fileFormatted = null;

        static (int Row, double Over)? PlaceOf(VirtualList? list) => list is { Height: > 0 } && list.IndexAt(0) is >= 0 and int row ? (row, -list.ShownTopOf(row)) : null;
    }

    // DQ-193: the box is at most 80% of the window high; the text scrolls inside it. AC-10: as wide as the window lets it be.
    private void FitFileText()
    {
        if (_fileList is null || Height <= 0 || Width <= 0)
        {
            return;
        }

        _box.WidthRequest = Metrics.FileView.WidthIn(Width);
        double why = _fileWhy is null ? 0 : Math.Ceiling(((IView)_fileWhy).Measure(_box.WidthRequest - (2 * Metrics.Dialog.Border), double.PositiveInfinity).Height);
        _fileList.HeightRequest = Metrics.FileView.TextHeight(_fileList.Extent, Height, why);
    }

    // The links of a drawn file that are in view, from the top: Tab goes from one to the next, and the scroll keys bring more of them.
    private static IEnumerable<(ContentButton Stop, double Middle)> LinksOf(VirtualList list) => list.RealisedRows.SelectMany(row => row.View.GetVisualTreeDescendants().OfType<ContentButton>()
        .Where(static stop => stop is { IsLink: true, IsVisible: true, Parent: View { IsVisible: true } })
        .Select(stop => (stop, list.ShownTopOf(row.Index) + TopIn(stop, row.View) + (stop.Height / 2))));

    private static double TopIn(View view, View row)
    {
        double top = 0;
        for (Element? at = view; at is View part && !ReferenceEquals(at, row); at = at.Parent)
        {
            top += part.Y;
        }

        return top;
    }

    /// <summary>
    /// Tab goes on from a text of the dialog that was pressed, as in a thread (DQ-539): to the first stop that stands after it as it is read, or the last before it, and round. The
    /// links of a drawn file are among them, those in view.
    /// </summary>
    private bool TabFrom(SelectableLabel pressed, bool isBack)
    {
        if (Presenter is not { Current: { } request } presenter)
        {
            return false;
        }

        int findings = request.Field is null ? 0 : 1, check = findings + request.FindingRows.Count, buttons = check + (request.Check is null ? 0 : 1);
        List<(VisualElement View, int Stop)> stops = [.. _findings.Select((finding, index) => ((VisualElement)finding.Button, findings + index)), .. _buttons.Select((button, index) => ((VisualElement)button, buttons + index))];
        if (_field is not null)
        {
            stops.Add((_field, 0));
        }

        if (((VisualElement?)_check?.Button ?? _fileSwitch) is { } turned)
        {
            stops.Add((turned, check));
        }

        if (_fileFormatted is { IsVisible: true } list)
        {
            stops.AddRange(LinksOf(list).Where(link => link.Middle >= 0 && link.Middle <= list.Height).Select(static link => ((VisualElement)link.Stop, -1)));
        }

        Rect from = _surface.BoundsOf(pressed);
        (VisualElement View, int Stop)[] inOrder = [.. stops.Select(stop => (stop.View, stop.Stop, Bounds: _surface.BoundsOf(stop.View))).OrderBy(static stop => stop.Bounds.Center.Y).ThenBy(static stop => stop.Bounds.Left).Select(static stop => (stop.View, stop.Stop))];
        if (inOrder.Length == 0)
        {
            return false;
        }

        int after = Array.FindIndex(inOrder, stop => IsAfter(_surface.BoundsOf(stop.View), from));
        int to = isBack ? (after < 0 ? inOrder.Length : after) - 1 : after;
        (VisualElement view, int at) = inOrder[to < 0 ? isBack ? inOrder.Length - 1 : 0 : to];
        if (!presenter.GoFromText(at))
        {
            return false;
        }

        if (at < 0)
        {
            view.Focus();
        }

        return true;

        // Beside it on its line, or under it.
        static bool IsAfter(Rect stop, Rect text) => stop.Top < text.Bottom && stop.Bottom > text.Top ? stop.Left >= text.Left : stop.Center.Y > text.Center.Y;
    }

    private bool StepInText(int step)
    {
        if (_fileFormatted is not { IsVisible: true } list)
        {
            return false;
        }

        // The one that has the keyboard can be scrolled out of view: the next is the first in view after it.
        (ContentButton Stop, double Middle)[] links = [.. LinksOf(list).OrderBy(static link => link.Middle)];
        int at = Array.FindIndex(links, static link => KeyboardFocus.IsIn(link.Stop));
        if (at < 0 && Presenter?.IsInText == true)
        {
            return false;
        }

        int to = at >= 0 ? at + step : step > 0 ? 0 : links.Length - 1;
        while (to >= 0 && to < links.Length && (links[to].Middle < 0 || links[to].Middle > list.Height))
        {
            to += step;
        }

        if (to < 0 || to >= links.Length)
        {
            return false;
        }

        links[to].Stop.Focus();
        return true;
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
                bool wasShown = KeyboardFocus.IsShownInPlatform?.Invoke() == true;
                Presenter?.PressBegan(index, isPointer);
                if (isPointer)
                {
                    // Not at the click, as a press can end elsewhere and bring none, and not at Focused, which GTK4's backend raises for no button. On the next
                    // turn, as the platform moves the focus only after this: GTK4's backend runs a plain Dispatch from the UI thread at once.
                    Dispatcher.DispatchDelayed(TimeSpan.Zero, () =>
                    {
                        FocusButton();
                        Presenter?.FocusIsBack();
                        if (wasShown)
                        {
                            // The press took the ring away, and Enter answers with this button.
                            KeyboardFocus.KeepShownInPlatform?.Invoke(true);
                        }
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

    // False when the keyboard is on none of the stops; it is then given to the button that says no. A shell that still has the keys (DialogRequest.IsAskedFor) keeps them,
    // and a platform that doesn't say what has the keyboard tells of each move instead.
    private bool SayWhatHasTheKeyboard()
    {
        if (Presenter is not { Current: { } request } presenter || _typing is { HoldsKeys: true })
        {
            return true;
        }

        if (_field is not null && KeyboardFocus.IsIn(_field))
        {
            presenter.FieldFocusMoved();
        }
        else if (_check is not null && KeyboardFocus.IsIn(_check.Button))
        {
            presenter.CheckFocusMoved();
        }
        else if (_fileSwitch is { IsEnabled: true } && KeyboardFocus.IsIn(_fileSwitch))
        {
            presenter.CheckFocusMoved();
        }
        else if (_fileFormatted is { IsVisible: true } && LinksOf(_fileFormatted).Any(static link => KeyboardFocus.IsIn(link.Stop)))
        {
            presenter.TextFocusMoved();
        }
        else if (_findings.FindIndex(static finding => KeyboardFocus.IsIn(finding.Button)) is >= 0 and int finding)
        {
            presenter.FindingFocusMoved(finding);
        }
        else if (_buttons.FindIndex(KeyboardFocus.IsIn) is >= 0 and int button)
        {
            presenter.FocusMoved(button);
        }
        else if (KeyboardFocus.IsInPlatform is not null)
        {
            GiveToTheNo(presenter, request);
            return false;
        }

        return true;
    }

    private void GiveToTheNo(DialogPresenter presenter, DialogRequest request)
    {
        presenter.FocusMoved(request.CancelButton);
        FocusButton();
        KeyboardFocus.KeepShownInPlatform?.Invoke(true);
    }

    // Behind the dialog nothing can have the keyboard: not by an arrow, by Ctrl+Tab, or by a page that gives it to its message box meanwhile.
    private void KeepBehindOut(bool isOut)
    {
        if (isOut == _isBehindOut || KeyboardFocus.KeepOutInPlatform is not { } keep || Parent is not Layout window)
        {
            return;
        }

        _isBehindOut = isOut;
        foreach (VisualElement behind in window.Children.OfType<VisualElement>().Where(view => !ReferenceEquals(view, this)))
        {
            keep(behind, isOut);
        }
    }

    private void FocusButton()
    {
        if (Presenter is not { Current: not null } presenter || _typing is { HoldsKeys: true })
        {
            return;
        }

        if (presenter.FieldFocused && _field is not null)
        {
            if (KeyboardFocus.GiveToFieldInPlatform?.Invoke(_field) != true)
            {
                _field.Focus();
            }
        }
        else if (presenter.FocusedFinding >= 0 && presenter.FocusedFinding < _findings.Count)
        {
            _findings[presenter.FocusedFinding].Button.Focus();
        }
        else if (presenter.CheckFocused && _check is not null)
        {
            _check.Button.Focus();
        }
        else if (presenter.CheckFocused && _fileSwitch is not null)
        {
            KeyboardStop.Focus(_fileSwitch);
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
        // Never what is typed, nor what stands in its place (feature 0048, AC-21).
        SelectableLabel label = Said(new SelectableLabel(), spec.Label);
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
            part.Add(Sentence(hint, "Color.TextSecondary", DialogWords.Under));
        }

        if (spec.Problem is { } problem)
        {
            part.Add(ProblemRow(problem));
        }

        return part;
    }

    private Grid ProblemRow(string problem, string before = DialogWords.Under)
    {
        Microsoft.Maui.Controls.Shapes.Path icon = new() { VerticalOptions = LayoutOptions.Start, Margin = Metrics.Dialog.WarningIconMargin };
        Icon.SetData(icon, IconPaths.Cross);
        Icon.SetSize(icon, Metrics.Dialog.ProblemIconSize);
        Icon.SetStrokeWidth(icon, Metrics.Dialog.ProblemIconStroke);
        icon.SetDynamicResource(Microsoft.Maui.Controls.Shapes.Shape.StrokeProperty, "Color.Danger");
        AutomationProperties.SetIsInAccessibleTree(icon, false);
        SelectableLabel words = Said(new SelectableLabel(), problem, before);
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
            row.Add(Word(what, "Color.TextPrimary", rows.Count == 0 ? DialogWords.Alone : DialogWords.Under));
            row.Add(Word(allows, "Color.TextSecondary", SaidParts.Beside));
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

        Label Word(string text, string colour, string before)
        {
            SelectableLabel word = _said.Say(new SelectableLabel(), new RowPart(0, text, before) { IsOfLine = true });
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

    private Grid WarningRow(IReadOnlyList<DialogRun> runs) => WarningRow(Paragraph(runs));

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

    private SelectableLabel Paragraph(IReadOnlyList<DialogRun> runs)
    {
        // A name longer than its line, an address's host or a title, goes on in the next one: it never runs out of the dialog.
        SelectableLabel label = new() { StyleClass = [ControlClasses.NoHyphens] };
        label.SetDynamicResource(StyleProperty, TextStyles.BodyWrap);
        label.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        label.LineBreakMode = LineBreakMode.CharacterWrap;
        FormattedString text = new();
        List<TextPart> literals = [];
        int at = 0;
        foreach (DialogRun run in runs)
        {
            if (run.Style is DialogRunStyle.Mono or DialogRunStyle.Literal && run.Text.Length > 0)
            {
                literals.Add(new TextPart(at, run.Text.Length));
            }

            at += run.Text.Length;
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
        return _said.Say(label, new RowPart(0, string.Concat(runs.Select(static run => run.Text)), DialogWords.Alone) { Literals = literals, MayHoldCodes = true });
    }
}
