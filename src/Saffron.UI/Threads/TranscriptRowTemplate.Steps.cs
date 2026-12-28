using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of a step header's check (Handed off, Done).</summary>
    public const string StepCheckId = "path:step-check";

    /// <summary>The design id of a step header's cross (Failed).</summary>
    public const string StepCrossId = "path:step-cross";

    /// <summary>The design id of a running step's dot.</summary>
    public const string StepWorkingDotId = "box:step-working";

    /// <summary>The design id of what stands under the line when a search for the project's commands found none (CommandRows, DQ-239).</summary>
    public const string StepNoteId = "p:step-note";

    /// <summary>The design id of a step header's rule.</summary>
    public const string StepRuleId = "box:step-rule";

    /// <summary>The design id of a step header's line, by its state: WorkflowRows draws one row per state (DQ-150).</summary>
    public static string StepLineId(StepHeaderRow? row) => row switch
    {
        { ShowsWorking: true } => "div:step-header-working",
        { Outcome: Contracts.Threads.StepOutcome.HandedOff } => "div:step-header-handed-off",
        { Outcome: Contracts.Threads.StepOutcome.Done } => "div:step-header-done",
        { Outcome: Contracts.Threads.StepOutcome.Failed } => "div:step-header-failed",
        _ => "div:step-header-none",
    };

    /// <summary>
    /// A workflow step's header (Main.dc.html lines 133 to 151; feature 0013, section 6): "STEP 1" 10px 700 tracked 0.08em in
    /// <c>text-secondary</c>, the agent 13px 600 in <c>title-ink</c>, the model in Geist Mono 11 <c>text-secondary</c>, a 1px
    /// <c>border-color</c> rule, then in 12px: Handed off and Done in <c>ok</c> after the check, Failed in <c>danger</c> after
    /// the cross, Working in <c>warn</c> after a 7px dot while the step runs, and nothing for a step with no outcome in a
    /// thread that is not working. Parts 10 apart. The step, agent and model are one stack, so a missing model leaves no gap.
    /// The row is a heading: a screen reader can move from step to step.
    /// </summary>
    private sealed class StepHeaderRowView : ContentView
    {
        private readonly Label _step = Words(TextStyles.Eyebrow, "Color.TextSecondary");
        private readonly Label _agent = Words(TextStyles.BodySemibold, "Color.TitleInk");
        private readonly Label _model = Words(TextStyles.Mono11, "Color.TextSecondary");
        private readonly Label _outcome = Words(TextStyles.Caption, "Color.Ok");
        private readonly Label _loopEnd = Words(TextStyles.Caption, "Color.TextSecondary");
        private readonly Label _working = Words(TextStyles.Caption, "Color.Warn");
        private readonly Microsoft.Maui.Controls.Shapes.Path _check =
            TranscriptIcon(IconPaths.Check, Metrics.StepHeader.CheckSize, Metrics.StepHeader.CheckStroke, "Color.Ok");
        private readonly Microsoft.Maui.Controls.Shapes.Path _cross =
            TranscriptIcon(IconPaths.Cross, Metrics.StepHeader.CrossSize, Metrics.StepHeader.CrossStroke, "Color.Danger");
        private readonly HorizontalStackLayout _said;
        private readonly HorizontalStackLayout _running;
        private readonly BoxView _rule;
        private readonly Grid _line;
        private readonly Label _note = Words(TextStyles.BodyLoose, "Color.TextPrimary");
        private StepHeaderRow? _row;
        private bool _listening;

        public StepHeaderRowView()
        {
            DesignId.SetId(_check, StepCheckId);
            DesignId.SetId(_cross, StepCrossId);
            _rule = new() { HeightRequest = Metrics.StepHeader.Rule, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
            _rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            DesignId.SetId(_rule, StepRuleId);
            _said = new HorizontalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { _check, _cross, _outcome, _loopEnd } };

            // A round Border, as the thread header's working dot: the GTK4 backend draws a BoxView's corner radius square.
            Border dot = new()
            {
                WidthRequest = Metrics.StepHeader.WorkingDot,
                HeightRequest = Metrics.StepHeader.WorkingDot,
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = Metrics.FullyRounded },
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true,
            };
            dot.SetDynamicResource(BackgroundColorProperty, "Color.Warn");
            DesignId.SetId(dot, StepWorkingDotId);
            AutomationProperties.SetIsInAccessibleTree(dot, false);
            _working.Text = RunSentences.Working;
            _running = new HorizontalStackLayout
            {
                Spacing = Metrics.StepHeader.WorkingGap,
                VerticalOptions = LayoutOptions.Center,
                Children = { dot, _working },
            };

            HorizontalStackLayout names = new() { Spacing = Metrics.StepHeader.Gap, VerticalOptions = LayoutOptions.Center, Children = { _step, _agent, _model } };
            Grid line = _line = new()
            {
                ColumnSpacing = Metrics.StepHeader.Gap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            };
            line.Add(names, 0, 0);
            line.Add(_rule, 1, 0);
            line.Add(_said, 2, 0);
            line.Add(_running, 2, 0);
            AutomationProperties.SetIsInAccessibleTree(this, true);
            SemanticProperties.SetHeadingLevel(this, SemanticHeadingLevel.Level2);
            Padding = Metrics.Transcript.RowPadding;
            DesignId.SetId(_note, StepNoteId);
            Content = new VerticalStackLayout { Spacing = Metrics.StepHeader.NoteGap, Children = { line, _note } };
        }

        /// <summary>
        /// Measured afresh at the width it is given, then arranged. The transcript measures a row once and arranges it again
        /// without measuring it when its outcome changes in place; the grid would then place the outcome by the sizes it had
        /// when it was hidden, past the column's right edge (the live check of 2026-12-07).
        /// </summary>
        protected override Size ArrangeOverride(Rect bounds)
        {
            ((IView)this).Measure(bounds.Width, bounds.Height);
            return base.ArrangeOverride(bounds);
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            Listen(false);
            _row = BindingContext as StepHeaderRow;
            Listen(true);
            _step.Text = _row?.StepLabel ?? string.Empty;
            _agent.Text = _row?.Agent ?? string.Empty;
            _model.Text = _row?.Model ?? string.Empty;
            _model.IsVisible = _row?.HasModel == true;
            ShowOutcome();
        }

        /// <summary>A pooled view that loses its handler stops listening to its row; one given a handler again listens again.</summary>
        protected override void OnHandlerChanged()
        {
            base.OnHandlerChanged();
            Listen(Handler is not null);
            ShowOutcome();
        }

        /// <summary>Subscribes to the bound row's changes, or lets go of them; at most once either way.</summary>
        private void Listen(bool on)
        {
            if (_row is null || on == _listening)
            {
                return;
            }

            if (on)
            {
                _row.PropertyChanged += OnRowChanged;
            }
            else
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _listening = on;
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(StepHeaderRow.Outcome) or nameof(StepHeaderRow.Note) or nameof(StepHeaderRow.LoopEnd) or nameof(StepHeaderRow.IsRunning))
            {
                ShowOutcome();
            }
        }

        private void ShowOutcome()
        {
            // DQ-150 (WorkflowRows): Done is Handed off's look with "Done"; Failed the 12 px cross and "Failed" in danger; no outcome, nothing after the rule.
            bool failed = _row?.IsFailed == true;
            bool working = _row?.ShowsWorking == true;
            _said.IsVisible = _row?.HasOutcome == true;
            _running.IsVisible = working;
            Grid.SetColumnSpan(_rule, _said.IsVisible || working ? 1 : 2);
            _check.IsVisible = !failed && _row?.HasMark == true;
            _cross.IsVisible = failed && _row?.HasMark == true;
            _note.Text = _row?.Note ?? string.Empty;
            _note.IsVisible = _note.Text.Length > 0;
            _said.Spacing = failed ? Metrics.StepHeader.CrossGap : Metrics.StepHeader.CheckGap;
            _loopEnd.Margin = new Thickness(Metrics.StepHeader.Gap - _said.Spacing, 0, 0, 0);
            _outcome.Text = _row?.OutcomeWord ?? string.Empty;
            _loopEnd.Text = _row?.LoopEndText ?? string.Empty;
            _loopEnd.IsVisible = _loopEnd.Text.Length > 0;
            _outcome.SetDynamicResource(Label.TextColorProperty, _row?.OutcomeColourRole ?? "Color.Ok");
            SemanticProperties.SetDescription(this, _row?.AccessibleName);
            DesignId.SetId(_line, StepLineId(_row));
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
