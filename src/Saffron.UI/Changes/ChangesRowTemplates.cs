using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Changes;

/// <summary>
/// One line of the diff (Main.dc.html lines 203 to 217): Geist Mono 12 in a 20.4px row, 16px each side, clipped and
/// never wrapped; a removed line on danger at 16%, an added one on ok at 16%; the "@@" lines and the notes in the
/// secondary ink. A view is pooled per look, so showing a row sets its text and its name and nothing else.
/// </summary>
public sealed class DiffLineRowTemplate : IVirtualRowTemplate
{
    private static readonly object Plain = new();
    private static readonly object Added = new();
    private static readonly object Removed = new();
    private static readonly object Secondary = new();

    public static DiffLineRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => ((DiffLineRow)row).Kind switch
    {
        DiffRowKind.Added => Added,
        DiffRowKind.Removed => Removed,
        DiffRowKind.Context => Plain,
        _ => Secondary,
    };

    public View Create(object key) => new RowView(
        ReferenceEquals(key, Added) ? "Color.DiffAddBg" : ReferenceEquals(key, Removed) ? "Color.DiffDelBg" : null,
        ReferenceEquals(key, Secondary) ? "Color.TextSecondary" : "Color.TextPrimary");

    private sealed class RowView : ContentView
    {
        // Filled both ways, so the row never depends on the label's measured size: the style centres the text in its
        // 20.4px line box, and a line wider than the panel is cut at the row's edge, as the frame's overflow does.
        private readonly Label _text = new() { Margin = Metrics.DiffPanel.DiffLineInset, VerticalOptions = LayoutOptions.Fill, HorizontalOptions = LayoutOptions.Fill };

        public RowView(string? fillRole, string inkRole)
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.DiffLine);
            _text.SetDynamicResource(Label.TextColorProperty, inkRole);
            HeightRequest = Metrics.DiffPanel.DiffLineHeight;
            IsClippedToBounds = true;
            if (fillRole is not null)
            {
                SetDynamicResource(BackgroundColorProperty, fillRole);
            }

            // A group the screen reader can name: "Added: provider: Provider," (section 10.4).
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Content = _text;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            DiffLineRow? row = BindingContext as DiffLineRow;
            _text.Text = row?.Text ?? string.Empty;
            SemanticProperties.SetDescription(this, row?.AccessibleName);
        }
    }
}

/// <summary>
/// One row of the file list (Main.dc.html lines 198 to 200): a 12px mark in weight 600, 8px, then the path, cut in its
/// middle when it is longer than the row (the frame cuts its end: DQ-78, built pending the designer); radius 7, padding 5 8; the selected row on surface-active in the title ink. A in ok; D in danger (PLACEHOLDER,
/// DQ-65); M in the row's own ink. The last row of a cut list is a count and not a button.
/// </summary>
public sealed class ChangedFileRowTemplate : IVirtualRowTemplate
{
    private static readonly object File = new();
    private static readonly object More = new();

    public static ChangedFileRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => ((ChangedFileRow)row).IsMore ? More : File;

    public View Create(object key) => ReferenceEquals(key, More) ? new MoreView() : new FileView();

    private static Label Cell(string style, string inkRole, LineBreakMode cut = LineBreakMode.TailTruncation)
    {
        Label label = new() { VerticalOptions = LayoutOptions.Center, LineBreakMode = cut };
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, inkRole);
        return label;
    }

    private sealed class FileView : ContentView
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

        private readonly Label _mark = Cell(TextStyles.DiffMark, "Color.TextPrimary");
        // Cut in its middle, so a long folder path does not hide which file the row is (infosec F-7). PLACEHOLDER: the
        // frame cuts the end (DQ-78).
        private readonly Label _path = Cell(TextStyles.Mono12, "Color.TextPrimary", LineBreakMode.MiddleTruncation);
        private ChangedFileRow? _row;

        public FileView()
        {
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
            if (_row is null)
            {
                _button.Command = null;
                return;
            }

            _row.PropertyChanged += OnRowChanged;
            _mark.Text = _row.Mark;
            _path.Text = _row.Text;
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
                _ => ink,
            });
            _selection.IsVisible = row.IsSelected;
        }
    }

    /// <summary>PLACEHOLDER (DQ-68): "and 312 more files", in the secondary ink, where a row's path would start.</summary>
    private sealed class MoreView : ContentView
    {
        private readonly Label _text = Cell(TextStyles.Mono12, "Color.TextSecondary");

        public MoreView()
        {
            HeightRequest = Metrics.DiffPanel.FileRowSlot;
            Padding = new Thickness(
                Metrics.DiffPanel.FileRowPaddingHorizontal + Metrics.DiffPanel.FileMarkWidth + Metrics.DiffPanel.FileRowGap,
                Metrics.DiffPanel.FileRowPaddingVertical,
                Metrics.DiffPanel.FileRowPaddingHorizontal,
                Metrics.DiffPanel.FileRowPaddingVertical + Metrics.DiffPanel.FileGap);
            Content = _text;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _text.Text = (BindingContext as ChangedFileRow)?.Text ?? string.Empty;
        }
    }
}
