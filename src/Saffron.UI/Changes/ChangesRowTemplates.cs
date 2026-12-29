using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Threads;

namespace Saffron.UI.Changes;

/// <summary>
/// How the diff is drawn in one of its two places: the panel (Main, ChangesPanel) or the whole window (ChangesWindow), whose letters and sides are larger. It also says what
/// of the diff is seen sideways, so that a header, a gap's words and Try again stay in view while the lines go by under them.
/// </summary>
internal sealed class DiffLook(bool isWhole)
{
    public bool IsWhole { get; } = isWhole;

    public double Side => IsWhole ? Metrics.ChangesWindow.DiffLinePaddingHorizontal : Metrics.DiffPanel.DiffLinePaddingHorizontal;

    public double LineHeight => IsWhole ? Metrics.ChangesWindow.DiffLineHeight : Metrics.DiffPanel.DiffLineHeight;

    public string LineStyle => IsWhole ? TextStyles.DiffLineWhole : TextStyles.DiffLine;

    /// <summary>What is seen of the diff: how wide, and how much of it is past the left edge.</summary>
    public (double Width, double X) Seen
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                SeenChanged?.Invoke();
            }
        }
    }

    public event Action? SeenChanged;

    /// <summary>Every row's height is known without a measure. The first header is a pixel up, as the frame has it.</summary>
    public double HeightOf(object row) => row is not DiffLineRow line ? LineHeight : line.Kind switch
    {
        DiffRowKind.FileHeader => line is DiffFileRow { First: 0 } ? Metrics.ChangesWindow.FileHeaderHeight - Metrics.DiffPanel.BorderWidth : Metrics.ChangesWindow.FileHeaderHeight,
        DiffRowKind.Hunk => Metrics.ChangesWindow.GapHeight,
        DiffRowKind.Space => Metrics.ChangesWindow.FileSpace,
        DiffRowKind.Pending => (2 * Metrics.ChangesWindow.FileSpace) + (Math.Max(1, line.Lines) * LineHeight),
        DiffRowKind.Failed => Metrics.ChangesWindow.FailedHeight,
        _ => LineHeight,
    };
}

/// <summary>
/// One row of the diff (Main.dc.html lines 203 to 217; ChangesPanel; ChangesWindow): Geist Mono 12 in a 20.4px row, 16px each side, or 12.5 in 21.25 with 20 in the whole window,
/// never wrapped: the diff scrolls sideways, all its lines together (DQ-70). A removed line on danger at 16%, an added
/// one on ok at 16%; a file's header; a later hunk a dashed "Line 214" divider (DQ-69); a
/// sentence in Geist 12, secondary (DQ-68); a hidden character a warn tag with its code point (DQ-74). A view is
/// pooled per look, so showing a row sets its text and its name and nothing else.
/// </summary>
internal sealed class DiffLineRowTemplate(DiffLook look) : IVirtualRowTemplate
{
    public object KeyOf(object row) => ((DiffLineRow)row).Kind;

    public View Create(object key) => (DiffRowKind)key switch
    {
        DiffRowKind.FileHeader => new FileHeaderView(look, stays: false),
        DiffRowKind.Hunk => new DividerView(look),
        DiffRowKind.Space => new SpaceView(),
        DiffRowKind.Pending => new PendingView(look),
        DiffRowKind.Failed => new FailedView(look),
        DiffRowKind.Note => new RowView(look, null, "Color.TextSecondary", TextStyles.DiffNote),
        DiffRowKind.Added => new RowView(look, "Color.DiffAddBg", "Color.TextPrimary", look.LineStyle),
        DiffRowKind.Removed => new RowView(look, "Color.DiffDelBg", "Color.TextPrimary", look.LineStyle),
        _ => new RowView(look, null, "Color.TextPrimary", look.LineStyle),
    };

    private static void Name(View view, DiffLineRow? row)
    {
        // A group the screen reader can name: "Added: provider: Provider," (section 10.4).
        AutomationProperties.SetIsInAccessibleTree(view, true);
        SemanticProperties.SetDescription(view, row?.AccessibleName);
    }

    private sealed class RowView : LineView
    {
        // Filled both ways, so the row never depends on the label's measured size: the style centres the text in its
        // 20.4px line box. The row is as wide as the diff's widest line, and the list scrolls it sideways.
        private readonly SelectableLabel _text = Said();
        private readonly HorizontalStackLayout _runs = new() { IsVisible = false };
        private readonly string _style;
        private readonly string _inkRole;

        public RowView(DiffLook look, string? fillRole, string inkRole, string style)
        {
            _style = style;
            _inkRole = inkRole;
            _text.Margin = _runs.Margin = new Thickness(look.Side, 0, 0, 0);
            (_text.VerticalOptions, _text.HorizontalOptions) = (LayoutOptions.Fill, LayoutOptions.Fill);
            _text.SetDynamicResource(StyleProperty, style);
            _text.SetDynamicResource(Label.TextColorProperty, inkRole);
            HeightRequest = look.LineHeight;
            IsClippedToBounds = true;
            if (fillRole is not null)
            {
                SetDynamicResource(BackgroundColorProperty, fillRole);
            }

            Content = new Grid { Children = { _text, _runs } };
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            DiffLineRow? row = BindingContext as DiffLineRow;
            Name(this, row);
            _runs.Clear();
            if (row?.Runs is not { } runs)
            {
                _text.FormattedText = null;
                _text.Text = row?.Text ?? string.Empty;
                (_text.IsVisible, _runs.IsVisible) = (true, false);
                Shows(row, row is null ? [] : [new PartLabel(0, _text, row.Text.Length - row.Marker, row.Marker)]);
                return;
            }

            if (runs.Any(static run => run.Kind == DiffRunKind.Tag))
            {
                _text.Text = string.Empty;
                List<PartLabel> pieces = [];
                foreach (DiffRun run in runs)
                {
                    SelectableLabel label = run.Kind == DiffRunKind.Tag ? TagText(run.Text) : Piece(run.Text);
                    int marker = pieces.Count == 0 ? row.Marker : 0;
                    pieces.Add(new PartLabel(pieces.Count, label, run.Text.Length - marker, marker));
                    _runs.Add(run.Kind == DiffRunKind.Tag ? Tag(label) : label);
                }

                Shows(row, pieces);
                (_text.IsVisible, _runs.IsVisible) = (false, true);
                return;
            }

            // A sentence with a literal in it: the literal in Geist Mono (DQ-68).
            FormattedString formatted = new();
            foreach (DiffRun run in runs)
            {
                Span span = new() { Text = run.Text };
                if (run.Kind == DiffRunKind.Code)
                {
                    span.FontFamily = Fonts.GeistMono400;
                }

                formatted.Spans.Add(span);
            }

            _text.FormattedText = formatted;
            (_text.IsVisible, _runs.IsVisible) = (true, false);
            Shows(row, new PartLabel(0, _text, row.Text.Length));
        }

        private SelectableLabel Piece(string text)
        {
            SelectableLabel label = Said();
            (label.Text, label.VerticalOptions) = (text, LayoutOptions.Fill);
            label.SetDynamicResource(StyleProperty, _style);
            label.SetDynamicResource(Label.TextColorProperty, _inkRole);
            return label;
        }

        // DQ-74: Geist Mono 10 on a 15px line, padding 0 3, margin 0 1, radius 3, warn on warn at 16%.
        private static SelectableLabel TagText(string codePoint)
        {
            SelectableLabel label = Said();
            label.Text = codePoint;
            label.SetDynamicResource(StyleProperty, TextStyles.DiffTag);
            label.SetDynamicResource(Label.TextColorProperty, "Color.Warn");
            return label;
        }

        private static Border Tag(SelectableLabel label)
        {
            Border tag = new()
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.DiffPanel.TagRadius },
                Padding = Metrics.DiffPanel.TagPadding,
                Margin = Metrics.DiffPanel.TagMargin,
                HeightRequest = Metrics.DiffPanel.TagLineHeight,
                VerticalOptions = LayoutOptions.Center,
                Content = label,
            };
            tag.SetDynamicResource(BackgroundColorProperty, "Color.WarnTag");
            return tag;
        }
    }

    /// <summary>What stays where it is seen while the lines go sideways: as wide as what is seen of them.</summary>
    internal abstract class SeenView : LineView
    {
        private readonly DiffLook _look;
        private readonly Grid _place = new() { HorizontalOptions = LayoutOptions.Start };

        protected SeenView(DiffLook look)
        {
            _look = look;
            IsClippedToBounds = true;
            Content = _place;
        }

        protected View Seen
        {
            set
            {
                _place.Children.Add(value);
                Stand();
            }
        }

        // Only while it is on the screen: a look outlives none of its views, but a pooled one has nothing to follow.
        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _look.SeenChanged -= Stand;
            if (BindingContext is not null)
            {
                _look.SeenChanged += Stand;
                Stand();
            }
        }

        protected virtual void Stand()
        {
            (double width, double x) = _look.Seen;
            if (width > 0 && (_place.WidthRequest != width || _place.Margin.Left != x))
            {
                _place.WidthRequest = width;
                _place.Margin = new Thickness(x, 0, 0, 0);

                // The list knows its rows' heights and measures one again only when the row's own width changes: it would be laid out at the width it had.
                if (Width > 0)
                {
                    ((IView)this).Measure(Width, Height);
                }
            }
        }
    }

    private sealed class SpaceView : ContentView
    {
        public SpaceView()
        {
            HeightRequest = Metrics.ChangesWindow.FileSpace;
            AutomationProperties.SetIsInAccessibleTree(this, false);
        }
    }

    /// <summary>A gap between two hunks (ChangesWindow; DQ-69): a dashed line, 10, "Line 214" in Geist 11, 10, a dashed line.</summary>
    private sealed class DividerView : SeenView
    {
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Fill };

        public DividerView(DiffLook look)
            : base(look)
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.DiffDivider);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Grid grid = new()
            {
                Padding = new Thickness(look.Side, 0),
                ColumnSpacing = Metrics.ChangesWindow.GapSpace,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            grid.Add(Dashed(), 0, 0);
            grid.Add(_text, 1, 0);
            grid.Add(Dashed(), 2, 0);
            HeightRequest = Metrics.ChangesWindow.GapHeight;
            Seen = grid;
        }

        private static Line Dashed()
        {
            Line line = new()
            {
                X1 = 0,
                Y1 = Metrics.DiffPanel.DividerStroke / 2,
                Y2 = Metrics.DiffPanel.DividerStroke / 2,
                HeightRequest = Metrics.DiffPanel.DividerStroke,

                // On a whole pixel: in the middle of an even height it would lie half on two, and be seen as neither.
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(0, Math.Floor((Metrics.ChangesWindow.GapHeight - Metrics.DiffPanel.DividerStroke) / 2), 0, 0),
                HorizontalOptions = LayoutOptions.Fill,
                StrokeThickness = Metrics.DiffPanel.DividerStroke,
                StrokeDashArray = [Metrics.DiffPanel.DividerDash, Metrics.DiffPanel.DividerDash],
            };
            line.SetDynamicResource(Shape.StrokeProperty, "Color.BorderColor");
            line.SizeChanged += (_, _) => line.X2 = line.Width;
            return line;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            DiffLineRow? row = BindingContext as DiffLineRow;
            _text.Text = row?.Text ?? string.Empty;
            DesignId.SetId(this, row is null ? null : "gap:" + row.Text);
            Name(this, row);
        }
    }

    /// <summary>In place of a file's lines while they aren't there: it says so, and that they are being read.</summary>
    private sealed class PendingView : SeenView
    {
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Start };
        private DiffFileRow? _file;

        public PendingView(DiffLook look)
            : base(look)
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.DiffNote);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _text.Margin = new Thickness(look.Side, Metrics.ChangesWindow.FileSpace, 0, 0);
            Seen = _text;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_file is not null)
            {
                _file.PropertyChanged -= OnFileChanged;
            }

            _file = (BindingContext as DiffLineRow)?.File;
            if (_file is not null)
            {
                _file.PropertyChanged += OnFileChanged;
            }

            Say();
        }

        private void OnFileChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(DiffFileRow.State))
            {
                Say();
            }
        }

        private void Say()
        {
            DiffLineRow? row = BindingContext as DiffLineRow;
            _text.Text = row?.Text ?? string.Empty;
            Name(this, row);
        }
    }

    /// <summary>In place of the lines of a file that couldn't be read: that, and Try again.</summary>
    private sealed class FailedView : SeenView
    {
        private readonly ContentButton _again;

        public FailedView(DiffLook look)
            : base(look)
        {
            Label text = new() { Text = ChangesSentences.Unreadable, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
            text.SetDynamicResource(StyleProperty, TextStyles.DiffNote);
            text.SetDynamicResource(Label.TextColorProperty, "Color.Danger");
            Label again = new() { Text = ChangesSentences.TryAgain, VerticalOptions = LayoutOptions.Center };
            again.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
            again.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            Border face = new()
            {
                StrokeThickness = Metrics.ApprovalCard.RaisedBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.RaisedRadius },
                Padding = Metrics.DiffPanel.SmallButtonPadding,
                Content = again,
            };
            face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            _again = new ContentButton { Variant = ButtonVariant.Raised, VerticalOptions = LayoutOptions.Center, Content = face };
            Grid grid = new()
            {
                Padding = new Thickness(look.Side, 0),
                ColumnSpacing = Metrics.ChangesWindow.FileHeaderGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            };
            grid.Add(text, 0, 0);
            grid.Add(_again, 1, 0);
            HeightRequest = Metrics.ChangesWindow.FailedHeight;
            Seen = grid;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            DiffLineRow? row = BindingContext as DiffLineRow;
            _again.Command = row?.File?.RetryCommand;
            SemanticProperties.SetDescription(_again, row?.File is { } file ? ChangesSentences.TryAgainFor(file.Path) : null);
            Name(this, row);
        }
    }

    /// <summary>
    /// A file's header (ChangesWindow): a chevron, the letter of what happened, the path, and what isn't shown under it, on surface between two lines. All of it is the button
    /// that folds the file. One is a row; another stands over the diff's top edge while its file is there.
    /// </summary>
    /// <param name="stays">It is that other one: it doesn't go sideways, and a selection doesn't go through it.</param>
    internal sealed class FileHeaderView : SeenView
    {
        // Geist at 12 px: a letter is about so wide. It only says how much of a long path there is room for.
        private const double CaptionAdvance = 6.4;

        private readonly DiffLook _look;
        private readonly bool _stays;
        private readonly ContentButton _button = new() { Variant = ButtonVariant.DiffFileHeader };
        private readonly Microsoft.Maui.Controls.Shapes.Path _chevron = new() { VerticalOptions = LayoutOptions.Center };
        private readonly Label _mark = new() { VerticalOptions = LayoutOptions.Center };
        private readonly SelectableLabel _path = Said();
        private readonly Label _says = new() { VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        private DiffFileRow? _file;

        public FileHeaderView(DiffLook look, bool stays)
            : base(look)
        {
            (_look, _stays) = (look, stays);
            Icon.SetSize(_chevron, Metrics.ChangesWindow.FileHeaderChevron);
            Icon.SetStrokeWidth(_chevron, Metrics.ChangesWindow.FileHeaderChevronStroke);
            _chevron.SetDynamicResource(Shape.StrokeProperty, "Color.TextPrimary");
            _mark.SetDynamicResource(StyleProperty, TextStyles.DiffMark);
            _path.VerticalOptions = LayoutOptions.Center;
            _path.InputTransparent = true;
            _path.SetDynamicResource(StyleProperty, TextStyles.Mono12);
            _path.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _says.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _says.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Grid parts = new()
            {
                Padding = new Thickness(look.Side, 0),
                ColumnSpacing = Metrics.ChangesWindow.FileHeaderGap,
                HeightRequest = Metrics.ChangesWindow.FileHeaderHeight - Metrics.DiffPanel.BorderWidth,
                ColumnDefinitions =
                [
                    new ColumnDefinition(Metrics.ChangesWindow.FileHeaderChevron), new ColumnDefinition(Metrics.ChangesWindow.FileHeaderMark),
                    new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star),
                ],
            };
            parts.Add(_chevron, 0);
            parts.Add(_mark, 1);
            parts.Add(_path, 2);
            parts.Add(_says, 3);
            _button.Content = parts;
            Seen = new Grid { Children = { _button, Edge(LayoutOptions.Start), Edge(LayoutOptions.End) } };
            SetDynamicResource(BackgroundColorProperty, "Color.Surface");
            AutomationProperties.SetIsInAccessibleTree(this, false);
        }

        private static BoxView Edge(LayoutOptions at)
        {
            BoxView edge = new() { HeightRequest = Metrics.DiffPanel.BorderWidth, VerticalOptions = at, InputTransparent = true };
            edge.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            return edge;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_file is not null)
            {
                _file.PropertyChanged -= OnFileChanged;
            }

            _file = BindingContext as DiffFileRow;
            _button.Command = _file?.ToggleCommand;
            DesignId.SetId(_button, _file is null || _stays ? null : "header:" + _file.Path);
            if (_file is null)
            {
                Shows(null, []);
                return;
            }

            _file.PropertyChanged += OnFileChanged;
            _mark.Text = _file.Mark;
            _mark.SetDynamicResource(Label.TextColorProperty, _file.Change switch
            {
                ChangeKind.Added => "Color.Ok",
                ChangeKind.Deleted => "Color.Danger",
                ChangeKind.Renamed => "Color.Accent",
                _ => "Color.TitleInk",
            });
            Say();
        }

        private void OnFileChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(DiffFileRow.AccessibleName) or nameof(DiffFileRow.Says))
            {
                Say();
            }
        }

        protected override void Stand()
        {
            base.Stand();
            if (_file is not null)
            {
                Say();
            }
        }

        private void Say()
        {
            DiffFileRow file = _file!;
            SemanticProperties.SetDescription(_button, file.AccessibleName);
            Icon.SetData(_chevron, file.IsFolded ? IconPaths.ChevronRight : IconPaths.Chevron);
            _says.Text = file.Says;
            string path = file.Shown;
            if (_look.Seen.Width > 0)
            {
                double room = _look.Seen.Width - (2 * _look.Side) - Metrics.ChangesWindow.FileHeaderChevron - Metrics.ChangesWindow.FileHeaderMark
                    - (2 * Metrics.ChangesWindow.FileHeaderGap) - (file.Says.Length == 0 ? 0 : (file.Says.Length * CaptionAdvance) + Metrics.ChangesWindow.FileHeaderGap);
                path = DrawnCells.CutMiddle(path, ToolTargets.CharactersThatFit(Math.Max(1, room), Metrics.ChangesWindow.FileHeaderPathSize));
            }

            _path.Text = path;

            // What is copied is the whole path, so a cut one can't draw which letters of it are chosen.
            Shows(file, _stays || path != file.Path ? [] : [new PartLabel(DiffFileRow.PathPart, _path, path.Length)]);
        }
    }
}

/// <summary>
/// One row of the file list (Main.dc.html lines 198 to 200): a 12px mark in weight 600, 8px, then the path, cut in its
/// middle when it is longer than the row (the frame cuts its end: DQ-78, built pending the designer); radius 7, padding 5 8; the selected row on surface-active in the title ink. A in ok, D in danger,
/// R in accent, M in the row's own ink (DQ-65). The last row of a cut list is a count and not a button (DQ-66).
/// </summary>
public sealed class ChangedFileRowTemplate : IVirtualRowTemplate
{
    private static readonly object File = new();
    private static readonly object More = new();

    public static ChangedFileRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => ((ChangedFileRow)row).IsMore ? More : File;

    public View Create(object key) => ReferenceEquals(key, More) ? new MoreView() : new FileView();

    private static SelectableLabel Cell(string style, string inkRole, LineBreakMode cut = LineBreakMode.TailTruncation)
    {
        SelectableLabel label = new() { StyleClass = [ControlClasses.NoStop], VerticalOptions = LayoutOptions.Center, LineBreakMode = cut };
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, inkRole);
        return label;
    }

    /// <summary>What the two share: their labels say what the row gives to a selection.</summary>
    private abstract class CellsView : ContentView, IDrawsSelection
    {
        private readonly SaidLabels _said;

        protected CellsView()
        {
            _said = new SaidLabels(() => Width);
            SizeChanged += (_, _) => _said.Say();
        }

        public IEnumerable<PartLabel> Texts => _said.Texts;

        protected SelectableLabel Part(int id, SelectableLabel label) => _said.Part(id, label);

        protected void Say(ChangedFileRow? row) => _said.Say(row);

        protected override void OnHandlerChanged()
        {
            base.OnHandlerChanged();
            _said.Listen(Handler is not null);
            _said.Say();
        }
    }

    private sealed class FileView : CellsView
    {
        private readonly ContentButton _button = new() { Variant = ButtonVariant.FileRow, Margin = Metrics.DiffPanel.FileRowMargin };
        // The selected row's fill is a layer of its own that is shown and hidden: a background taken off a border
        // is not always redrawn by the backend, and a pooled view must never keep the last row's look.
        private readonly Border _selection = new()
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.DiffPanel.FileRowRadius },
            IsVisible = false,
            InputTransparent = true,
        };

        private readonly SelectableLabel _mark;
        // Cut in its middle, so a long folder path does not hide which file the row is (infosec F-7). PLACEHOLDER: the
        // frame cuts the end (DQ-78). The row cuts it (AC-18); the label would only where a font is wider than it counts.
        private readonly SelectableLabel _path;
        private ChangedFileRow? _row;

        public FileView()
        {
            _mark = Part(ChangedFileRow.MarkPart, Cell(TextStyles.DiffMark, "Color.TextPrimary"));
            _path = Part(ChangedFileRow.PathPart, Cell(TextStyles.Mono12, "Color.TextPrimary", LineBreakMode.MiddleTruncation));
            Grid grid = new()
            {
                ColumnSpacing = Metrics.DiffPanel.FileRowGap,
                ColumnDefinitions = [new ColumnDefinition(Metrics.DiffPanel.FileMarkWidth), new ColumnDefinition(GridLength.Star)],
            };
            grid.Add(_mark, 0, 0);
            grid.Add(_path, 1, 0);
            grid.Padding = Metrics.DiffPanel.FileRowPadding;
            _selection.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceActive");
            _button.Content = new Grid { HeightRequest = Metrics.DiffPanel.FileRowHeight, Children = { _selection, grid } };
            HeightRequest = Metrics.DiffPanel.FileRowSlot;
            Content = _button;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _row = BindingContext as ChangedFileRow;
            Say(_row);
            if (_row is null)
            {
                _button.Command = null;
                return;
            }

            _row.PropertyChanged += OnRowChanged;
            _button.Command = _row.SelectCommand;
            SemanticProperties.SetDescription(_button, _row.AccessibleName);
            ShowSelection(_row);
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(ChangedFileRow.IsSelected) && _row is { } row)
            {
                ShowSelection(row);
            }
        }

        private void ShowSelection(ChangedFileRow row)
        {
            string ink = row.IsSelected ? "Color.TitleInk" : "Color.TextPrimary";
            _path.SetDynamicResource(Label.TextColorProperty, ink);
            _mark.SetDynamicResource(Label.TextColorProperty, row.Kind switch
            {
                ChangeKind.Added => "Color.Ok",
                ChangeKind.Deleted => "Color.Danger",
                ChangeKind.Renamed => "Color.Accent",
                _ => ink,
            });
            _selection.IsVisible = row.IsSelected;
        }
    }

    /// <summary>DQ-66: "and 312 more files" in Geist 12, the secondary ink, where a row's path would start (padding 5 8 0 28).</summary>
    private sealed class MoreView : CellsView
    {
        public MoreView()
        {
            HeightRequest = Metrics.DiffPanel.FileRowSlot;
            Padding = new Thickness(
                Metrics.DiffPanel.FileRowPaddingHorizontal + Metrics.DiffPanel.FileMarkWidth + Metrics.DiffPanel.FileRowGap,
                Metrics.DiffPanel.FileRowPaddingVertical,
                Metrics.DiffPanel.FileRowPaddingHorizontal,
                Metrics.DiffPanel.FileRowPaddingVertical + Metrics.DiffPanel.FileGap);
            Content = Part(ChangedFileRow.PathPart, Cell(TextStyles.Caption, "Color.TextSecondary"));
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            Say(BindingContext as ChangedFileRow);
        }
    }
}
