using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>The row views slice 2a adds: tool rows, the Retried row and the failure card (feature 0002, section 6.2).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of the card's cross mark, compared with the WsFailed frame's (section 6.3).</summary>
    public const string CardStoppedId = "svg:card-stopped";

    private static Label ToolText(string colourRole, LineBreakMode lineBreak)
    {
        Label label = new() { LineBreakMode = lineBreak, VerticalOptions = LayoutOptions.Start };
        label.SetDynamicResource(VisualElement.StyleProperty, TextStyles.ToolRow);
        label.SetDynamicResource(Label.TextColorProperty, colourRole);
        return label;
    }

    /// <summary>
    /// One tool call: its slice of the box its neighbours share (Main lines 163 to 169). The box is one bordered,
    /// filled shape per row: the first row rounds its top corners, the last its bottom, and a strip of the fill
    /// covers the border where a row meets the next, so the rows read as one box. Its height is the row's,
    /// fixed, never measured from the text.
    /// </summary>
    private sealed class ToolRowView : ContentView
    {
        private readonly Border _box = new() { StrokeThickness = Metrics.ToolBox.Border };
        private readonly BoxView _joinAbove = Join(LayoutOptions.Start);
        private readonly BoxView _joinBelow = Join(LayoutOptions.End);
        private readonly Grid _lines;
        private readonly Label _name = ToolText("Color.Ok", LineBreakMode.NoWrap);
        private readonly Label _target = ToolText("Color.TextPrimary", LineBreakMode.HeadTruncation);
        private readonly Label _status = ToolText("Color.TextSecondary", LineBreakMode.NoWrap);
        private readonly Label _tail = ToolText("Color.TextSecondary", LineBreakMode.TailTruncation);
        private ToolCallRow? _row;

        public ToolRowView()
        {
            // A named element of its own (AC-24): on GTK the platform layer makes it a group so the name is read.
            AutomationProperties.SetIsInAccessibleTree(this, true);
            _box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            _box.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
            _lines = new Grid
            {
                ColumnSpacing = Metrics.ToolBox.ColumnGap,
                RowSpacing = 0,
                ColumnDefinitions =
                [
                    new ColumnDefinition(Metrics.ToolBox.NameColumn),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                ],
                RowDefinitions = [new RowDefinition(Metrics.ToolBox.LineHeight), new RowDefinition(Metrics.ToolBox.LineHeight)],
            };
            _lines.Add(_name, 0, 0);
            _lines.Add(_target, 1, 0);
            _lines.Add(_status, 2, 0);
            _lines.Add(_tail, 1, 1);
            Grid.SetColumnSpan(_tail, 2);
            Content = new Grid { Children = { _box, _joinAbove, _joinBelow, _lines } };
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _row = BindingContext as ToolCallRow;
            if (_row is null)
            {
                return;
            }

            _row.PropertyChanged += OnRowChanged;
            _name.Text = _row.Tool;
            _name.SetDynamicResource(Label.TextColorProperty, _row.NameColourRole);
            _target.Text = _row.Target;
            ShowStatus(_row);
            ShowPosition(_row);
        }

        private static BoxView Join(LayoutOptions edge)
        {
            BoxView join = new()
            {
                HeightRequest = Metrics.ToolBox.Border,
                Margin = new Thickness(Metrics.ToolBox.Border, 0),
                VerticalOptions = edge,
                InputTransparent = true,
            };
            join.SetDynamicResource(BoxView.ColorProperty, "Color.TermBg");
            return join;
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is null)
            {
                return;
            }

            if (args.PropertyName is nameof(ToolCallRow.Status) or nameof(ToolCallRow.Tail))
            {
                ShowStatus(_row);
                ShowPosition(_row);
            }
            else if (args.PropertyName == nameof(ToolCallRow.Position))
            {
                ShowPosition(_row);
            }
        }

        private void ShowStatus(ToolCallRow row)
        {
            _status.Text = row.StatusText;
            if (row.StatusColourRole is { } role)
            {
                _status.SetDynamicResource(Label.TextColorProperty, role);
            }

            _tail.Text = row.TailText;
            _tail.IsVisible = row.HasTail;
            _lines.RowDefinitions[1].Height = row.HasTail ? Metrics.ToolBox.LineHeight : 0;
            SemanticProperties.SetDescription(this, row.AccessibleName);
        }

        // The whole height is the row's: the box's edge at the top of the first row, the lines, then the box's
        // edge and the transcript's gap under the last row, or the 3 between rows on any other.
        private void ShowPosition(ToolCallRow row)
        {
            bool top = row.Position is GroupPosition.Only or GroupPosition.First;
            bool bottom = row.Position is GroupPosition.Only or GroupPosition.Last;
            double topRadius = top ? Metrics.ToolBox.Radius : 0;
            double bottomRadius = bottom ? Metrics.ToolBox.Radius : 0;
            _box.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(topRadius, topRadius, bottomRadius, bottomRadius) };
            _joinAbove.IsVisible = !top;
            _joinBelow.IsVisible = !bottom;
            _lines.Padding = new Thickness(Metrics.ToolBox.SideInset, row.Top, Metrics.ToolBox.SideInset, 0);
            Padding = new Thickness(Metrics.Transcript.PaddingHorizontal, 0, Metrics.Transcript.PaddingHorizontal, bottom ? Metrics.Transcript.RowGap : 0);
            HeightRequest = row.Height;
        }
    }

    /// <summary>PLACEHOLDER (DQ-33): "Retried" in the caption's secondary ink, and the text that was sent.</summary>
    private sealed class RetriedRowView : ContentView
    {
        private readonly Label _label = new();
        private readonly Label _note = new();

        public RetriedRowView()
        {
            _label.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
            _label.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _note.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            _note.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            Grid grid = new()
            {
                Padding = Metrics.Transcript.RowPadding,
                ColumnSpacing = Metrics.RetriedRow.Gap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            grid.Add(_label, 0, 0);
            grid.Add(_note, 1, 0);
            Content = grid;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            RetriedRow? row = BindingContext as RetriedRow;
            _label.Text = row?.Label ?? string.Empty;
            _note.Text = row?.Note ?? string.Empty;
            SemanticProperties.SetDescription(this, row is null ? null : $"{row.Label}: {row.Note}");
        }
    }

    /// <summary>
    /// The failure card (WsFailed lines 91 to 99): the cross mark and title, the paragraph, and Retry from here
    /// (primary) or Open Providers, then Stop the thread (raised). Switch provider is not drawn: there is one
    /// adapter. Retry's hover, pressed, focus and disabled looks are the placeholders of DQ-7.
    /// </summary>
    private sealed class FailureCardView : ContentView
    {
        private readonly Border _card;
        private readonly Label _title = new();
        private readonly Label _body = new();
        private readonly ContentButton _retry;
        private readonly Button _providers = new() { Text = RunSentences.OpenProviders, VerticalOptions = LayoutOptions.Center };
        private readonly Button _stop = new() { Text = RunSentences.StopTheThread, VerticalOptions = LayoutOptions.Center };
        private FailureCardRow? _row;

        public FailureCardView()
        {
            StatusMark mark = new() { Kind = StatusMarkKind.Stopped, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(mark, "Stopped");
            DesignId.SetId(mark, CardStoppedId);
            _title.SetDynamicResource(StyleProperty, TextStyles.FailureTitle);
            _title.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _title.VerticalOptions = LayoutOptions.Center;
            _body.SetDynamicResource(StyleProperty, TextStyles.ThreadText);
            _body.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");

            Grid heading = new()
            {
                ColumnSpacing = Metrics.FailureCard.TitleGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            heading.Add(mark, 0, 0);
            heading.Add(_title, 1, 0);

            _retry = RetryButton();
            foreach (Button button in new[] { _providers, _stop })
            {
                button.SetDynamicResource(StyleProperty, TextStyles.TextButton);
                ControlClasses.SetClass(button, ControlClasses.TextRaised);
            }

            DesignId.SetId(_stop, $"button:{RunSentences.StopTheThread}");
            HorizontalStackLayout buttons = new() { Spacing = Metrics.FailureCard.ButtonGap, Children = { _retry, _providers, _stop } };

            _card = new Border
            {
                StrokeThickness = Metrics.FailureCard.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.FailureCard.Radius },
                Padding = Metrics.FailureCard.Padding,
                Content = new VerticalStackLayout { Spacing = Metrics.FailureCard.Gap, Children = { heading, _body, buttons } },
            };
            _card.SetDynamicResource(Border.StrokeProperty, "Color.Danger");
            AutomationProperties.SetIsInAccessibleTree(_card, true);
            SemanticProperties.SetDescription(_card, RunSentences.FailureTitle);
            Padding = Metrics.Transcript.RowPadding;
            Content = _card;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            FailureCardRow? row = _row = BindingContext as FailureCardRow;
            if (row is not null)
            {
                row.PropertyChanged += OnRowChanged;
            }

            _title.Text = row?.Title ?? string.Empty;
            _body.Text = row?.Body ?? string.Empty;
            SemanticProperties.SetDescription(_card, row?.AccessibleName ?? RunSentences.FailureTitle);
            _retry.IsVisible = row?.OffersRetry == true;
            _retry.IsEnabled = row?.IsRetryEnabled == true;
            _retry.Command = row?.RetryCommand;
            _providers.IsVisible = row?.OffersProviders == true;
            _providers.Command = row?.OpenProvidersCommand;
            _stop.Command = row?.StopCommand;
        }

        private static ContentButton RetryButton()
        {
            Label label = new() { Text = RunSentences.RetryFromHere };
            label.SetDynamicResource(StyleProperty, TextStyles.BodySemibold);
            label.SetDynamicResource(Label.TextColorProperty, "Color.PrimaryFg");
            Border face = new()
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.FailureCard.PrimaryRadius },
                Padding = Metrics.FailureCard.PrimaryPadding,
                Content = label,
            };
            face.SetDynamicResource(BackgroundColorProperty, "Color.Primary");
            ContentButton button = new() { Variant = ButtonVariant.Primary, VerticalOptions = LayoutOptions.Center, Content = face };
            SemanticProperties.SetDescription(button, RunSentences.RetryFromHere);
            DesignId.SetId(button, $"button:{RunSentences.RetryFromHere}");
            return button;
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is null)
            {
                return;
            }

            if (args.PropertyName == nameof(FailureCardRow.Body))
            {
                _body.Text = _row.Body;
            }
            else if (args.PropertyName == nameof(FailureCardRow.IsRetryEnabled))
            {
                _retry.IsEnabled = _row.IsRetryEnabled;
            }
        }
    }
}
