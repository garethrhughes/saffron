using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>Feature 0008's rows: the returned block and the line where Saffron asked again. PLACEHOLDERS (DQ-86).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>
    /// The returned block, after WsDone's step card: the "Returned" eyebrow, then each field's name in Geist Mono 11,
    /// secondary ink, and its value: text wrapped in primary ink, a number or true/false in Geist Mono 12, a one_of value
    /// in WsDone's pill, paths in Geist Mono 12 one per line, a list one item per line, objects one line each.
    /// </summary>
    private sealed class ReturnedRowView : ContentView
    {
        private readonly Label _title = new();
        private readonly VerticalStackLayout _fields = new() { Spacing = Metrics.ReturnedBlock.FieldGap };

        public ReturnedRowView()
        {
            _title.SetDynamicResource(StyleProperty, TextStyles.Eyebrow);
            _title.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Border box = new()
            {
                StrokeThickness = Metrics.ReturnedBlock.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReturnedBlock.Radius },
                Padding = Metrics.ReturnedBlock.Padding,
                Content = new VerticalStackLayout { Spacing = Metrics.ReturnedBlock.FieldGap, Children = { _title, _fields } },
            };
            box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Content = box;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            ReturnedRow? row = BindingContext as ReturnedRow;
            _title.Text = row?.Title.ToUpperInvariant() ?? string.Empty;
            _fields.Children.Clear();
            foreach (ReturnedFieldRow field in row?.Fields ?? [])
            {
                _fields.Children.Add(FieldView(field));
            }

            SemanticProperties.SetDescription(this, row?.AccessibleName);
        }

        private static Grid FieldView(ReturnedFieldRow field)
        {
            Label name = new() { Text = field.Name };
            name.SetDynamicResource(StyleProperty, TextStyles.Mono11);
            name.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            VerticalStackLayout value = new() { Spacing = Metrics.ReturnedBlock.LineGap };
            foreach (string line in field.Lines)
            {
                value.Children.Add(field.Kind == ReturnedValueKind.Status ? Pill(line) : Line(field.Kind, line));
            }

            Grid grid = new()
            {
                ColumnSpacing = Metrics.ReturnedBlock.NameGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            grid.Add(name, 0, 0);
            grid.Add(value, 1, 0);
            return grid;
        }

        private static SelectableLabel Line(ReturnedValueKind kind, string text)
        {
            bool literal = kind is ReturnedValueKind.Value or ReturnedValueKind.Paths;
            SelectableLabel label = Text(literal ? TextStyles.Mono12 : TextStyles.BodyWrap, literal ? "Color.TitleInk" : "Color.TextPrimary");
            label.Text = text;
            return label;
        }

        private static Border Pill(string text)
        {
            Label label = new() { Text = text };
            label.SetDynamicResource(StyleProperty, TextStyles.Caption);
            label.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            Border pill = new()
            {
                StrokeThickness = Metrics.ReturnedBlock.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReturnedBlock.PillRadius },
                Padding = Metrics.ReturnedBlock.PillPadding,
                HorizontalOptions = LayoutOptions.Start,
                Content = label,
            };
            pill.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            return pill;
        }
    }

    /// <summary>Asked again: the retry icon, then the line in 12px secondary ink, as the Retried divider's label.</summary>
    private sealed class AskedAgainRowView : ContentView
    {
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Center };

        public AskedAgainRowView()
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Content = new HorizontalStackLayout
            {
                Spacing = Metrics.RetriedRow.Gap,
                HorizontalOptions = LayoutOptions.Start,
                Children = { TranscriptIcon(IconPaths.Retry, Metrics.RetriedRow.IconSize, Metrics.RetriedRow.IconStroke, "Color.TextSecondary"), _text },
            };
            Padding = Metrics.Transcript.RowPadding;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            _text.Text = (BindingContext as AskedAgainRow)?.Text ?? string.Empty;
        }
    }
}
