using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Changes;

/// <summary>
/// One line of the diff (Main.dc.html lines 203 to 217; ChangesPanel): Geist Mono 12 in a 20.4px row, 16px each side,
/// never wrapped: the diff scrolls sideways, all its lines together (DQ-70). A removed line on danger at 16%, an added
/// one on ok at 16%; the "@@ path" line in the secondary ink; a later hunk a dashed "Line 214" divider (DQ-69); a
/// sentence in Geist 12, secondary (DQ-68); a hidden character a warn tag with its code point (DQ-74). A view is
/// pooled per look, so showing a row sets its text and its name and nothing else.
/// </summary>
public sealed class DiffLineRowTemplate : IVirtualRowTemplate
{
    private static readonly object Plain = new();
    private static readonly object Added = new();
    private static readonly object Removed = new();
    private static readonly object Header = new();
    private static readonly object Divider = new();
    private static readonly object Sentence = new();

    public static DiffLineRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => ((DiffLineRow)row).Kind switch
    {
        DiffRowKind.Added => Added,
        DiffRowKind.Removed => Removed,
        DiffRowKind.Context => Plain,
        DiffRowKind.FileHeader => Header,
        DiffRowKind.Hunk => Divider,
        _ => Sentence,
    };

    public View Create(object key) =>
        ReferenceEquals(key, Divider) ? new DividerView()
        : ReferenceEquals(key, Sentence) ? new RowView(null, "Color.TextSecondary", TextStyles.DiffNote)
        : new RowView(
            ReferenceEquals(key, Added) ? "Color.DiffAddBg" : ReferenceEquals(key, Removed) ? "Color.DiffDelBg" : null,
            ReferenceEquals(key, Header) ? "Color.TextSecondary" : "Color.TextPrimary",
            TextStyles.DiffLine);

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
        private readonly HorizontalStackLayout _runs = new() { Margin = Metrics.DiffPanel.DiffLineInset, IsVisible = false };
        private readonly string _style;
        private readonly string _inkRole;

        public RowView(string? fillRole, string inkRole, string style)
        {
            _style = style;
            _inkRole = inkRole;
            _text.Margin = Metrics.DiffPanel.DiffLineInset;
            (_text.VerticalOptions, _text.HorizontalOptions) = (LayoutOptions.Fill, LayoutOptions.Fill);
            _text.SetDynamicResource(StyleProperty, style);
            _text.SetDynamicResource(Label.TextColorProperty, inkRole);
            HeightRequest = Metrics.DiffPanel.DiffLineHeight;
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

    /// <summary>DQ-69: a 10px dashed stub, 8, "Line 214" in Geist Mono 11, 8, then a dashed line to the row's end.</summary>
    private sealed class DividerView : ContentView
    {
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Fill };
        private readonly Line _rest = Dashed();

        public DividerView()
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.DiffDivider);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Line stub = Dashed();
            stub.X2 = Metrics.DiffPanel.DividerStub;
            Grid grid = new()
            {
                Padding = new Thickness(Metrics.DiffPanel.DiffLinePaddingHorizontal, 0),
                ColumnSpacing = Metrics.DiffPanel.DividerGap,
                ColumnDefinitions = [new ColumnDefinition(Metrics.DiffPanel.DividerStub), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            grid.Add(stub, 0, 0);
            grid.Add(_text, 1, 0);
            grid.Add(_rest, 2, 0);
            _rest.SizeChanged += (_, _) => _rest.X2 = _rest.Width;
            HeightRequest = Metrics.DiffPanel.DiffLineHeight;
            IsClippedToBounds = true;
            Content = grid;
        }

        private static Line Dashed()
        {
            Line line = new()
            {
                X1 = 0,
                Y1 = Metrics.DiffPanel.DividerStroke / 2,
                Y2 = Metrics.DiffPanel.DividerStroke / 2,
                HeightRequest = Metrics.DiffPanel.DividerStroke,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Fill,
                StrokeThickness = Metrics.DiffPanel.DividerStroke,
                StrokeDashArray = [Metrics.DiffPanel.DividerDash, Metrics.DiffPanel.DividerDash],
            };
            line.SetDynamicResource(Shape.StrokeProperty, "Color.BorderColor");
            return line;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            DiffLineRow? row = BindingContext as DiffLineRow;
            _text.Text = row?.Text ?? string.Empty;
            Name(this, row);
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
        SelectableLabel label = new() { IsPartOfSelection = true, StyleClass = [ControlClasses.NoStop], VerticalOptions = LayoutOptions.Center, LineBreakMode = cut };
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
