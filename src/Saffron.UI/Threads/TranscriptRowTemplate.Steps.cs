using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of a step header's check (Handed off, Done).</summary>
    public const string StepCheckId = "path:step-check";

    /// <summary>The design id of a step header's cross (Failed).</summary>
    public const string StepCrossId = "path:step-cross";

    /// <summary>The design id of a step header's rule.</summary>
    public const string StepRuleId = "box:step-rule";

    /// <summary>
    /// A workflow step's header (Main.dc.html lines 133 to 139; feature 0013, section 6): "STEP 1" 10px 700 tracked 0.08em in
    /// <c>text-secondary</c>, the agent 13px 600 in <c>title-ink</c>, the model in Geist Mono 11 <c>text-secondary</c>, a 1px
    /// <c>border-color</c> rule, then the outcome in 12px: Handed off and Done in <c>ok</c> after the check, Failed in
    /// <c>danger</c> after the cross, nothing while the step runs. Parts 10 apart.
    /// </summary>
    private sealed class StepHeaderRowView : ContentView
    {
        private readonly Label _step = Words(TextStyles.Eyebrow, "Color.TextSecondary");
        private readonly Label _agent = Words(TextStyles.BodySemibold, "Color.TitleInk");
        private readonly Label _model = Words(TextStyles.Mono11, "Color.TextSecondary");
        private readonly Label _outcome = Words(TextStyles.Caption, "Color.Ok");
        private readonly Microsoft.Maui.Controls.Shapes.Path _check =
            TranscriptIcon(IconPaths.Check, Metrics.StepHeader.CheckSize, Metrics.StepHeader.CheckStroke, "Color.Ok");
        private readonly Microsoft.Maui.Controls.Shapes.Path _cross =
            TranscriptIcon(IconPaths.Cross, Metrics.StepHeader.CrossSize, Metrics.StepHeader.CrossStroke, "Color.Danger");
        private readonly HorizontalStackLayout _said;
        private StepHeaderRow? _row;

        public StepHeaderRowView()
        {
            DesignId.SetId(_check, StepCheckId);
            DesignId.SetId(_cross, StepCrossId);
            BoxView rule = new() { HeightRequest = Metrics.StepHeader.Rule, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
            rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            DesignId.SetId(rule, StepRuleId);
            _said = new HorizontalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { _check, _cross, _outcome } };

            Grid line = new()
            {
                ColumnSpacing = Metrics.StepHeader.Gap,
                ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                ],
            };
            line.Add(_step, 0, 0);
            line.Add(_agent, 1, 0);
            line.Add(_model, 2, 0);
            line.Add(rule, 3, 0);
            line.Add(_said, 4, 0);
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Content = line;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _row = BindingContext as StepHeaderRow;
            if (_row is not null)
            {
                _row.PropertyChanged += OnRowChanged;
            }

            _step.Text = _row?.StepLabel ?? string.Empty;
            _agent.Text = _row?.Agent ?? string.Empty;
            _model.Text = _row?.Model ?? string.Empty;
            _model.IsVisible = _row?.HasModel == true;
            ShowOutcome();
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(StepHeaderRow.Outcome))
            {
                ShowOutcome();
            }
        }

        private void ShowOutcome()
        {
            // Placeholder, designer question DQ-150: Done is drawn as Handed off, Failed as the frame's danger outcome.
            bool failed = _row?.IsFailed == true;
            _said.IsVisible = _row?.HasOutcome == true;
            _check.IsVisible = !failed;
            _cross.IsVisible = failed;
            _said.Spacing = failed ? Metrics.StepHeader.CrossGap : Metrics.StepHeader.CheckGap;
            _outcome.Text = _row?.OutcomeText ?? string.Empty;
            _outcome.SetDynamicResource(Label.TextColorProperty, failed ? "Color.Danger" : "Color.Ok");
            SemanticProperties.SetDescription(this, _row?.AccessibleName);
        }

        private static Label Words(string style, string colourRole)
        {
            Label label = new() { VerticalOptions = LayoutOptions.Center };
            label.SetDynamicResource(StyleProperty, style);
            label.SetDynamicResource(Label.TextColorProperty, colourRole);
            return label;
        }
    }
}
