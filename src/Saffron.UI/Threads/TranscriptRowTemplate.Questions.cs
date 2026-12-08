using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>The row view slice 4b adds: a workflow's question card (feature 0016, sections 4 and 5).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of a question card's needs-you diamond.</summary>
    public const string QuestionNeedsYouId = "span:question-needs-you";

    /// <summary>
    /// The rounds card (WsRounds) and the sign-off card (ThreadCards, DQ-10), in the approval card's shape: an accent
    /// border, the diamond and title, the sentence, the shown fields as the returned block draws them, then the buttons
    /// and, for the sign-off card, "The workflow is paused" at the right. A refused answer's reason sits on its own 12px
    /// line above the buttons. It never takes focus by itself; Tab reaches its buttons in the order drawn. Once answered,
    /// every button is disabled and the pressed one spins until the card goes.
    /// </summary>
    private sealed class QuestionCardView : ContentView
    {
        private readonly Border _card;
        private readonly Label _title = new();
        private readonly Label _body = new();
        private readonly Border _fieldsBox;
        private readonly VerticalStackLayout _fields = new() { Spacing = 0 };
        private readonly Label _problem = new();
        private readonly WrapRow _buttons;
        private readonly Label _filler = new() { HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        private readonly List<(QuestionButton Button, View View, ActivityIndicator Spinner)> _drawn = [];
        private QuestionCardRow? _row;

        public QuestionCardView()
        {
            StatusMark mark = new() { Kind = StatusMarkKind.NeedsYou, Margin = Metrics.ApprovalCard.MarkMargin, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(mark, "Needs you");
            DesignId.SetId(mark, QuestionNeedsYouId);
            _title.SetDynamicResource(StyleProperty, TextStyles.FailureTitle);
            _title.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _title.VerticalOptions = LayoutOptions.Center;
            Grid heading = new()
            {
                ColumnSpacing = Metrics.ApprovalCard.TitleGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            heading.Add(mark, 0, 0);
            heading.Add(_title, 1, 0);

            _body.SetDynamicResource(StyleProperty, TextStyles.ThreadText);
            _body.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");

            _fieldsBox = new Border
            {
                StrokeThickness = Metrics.ReturnedBlock.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReturnedBlock.Radius },
                Padding = 0,
                Content = _fields,
            };
            _fieldsBox.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            _fieldsBox.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceAlt");

            _problem.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            _problem.SetDynamicResource(Label.TextColorProperty, "Color.Danger");
            SemanticProperties.SetHeadingLevel(_problem, SemanticHeadingLevel.None);

            _filler.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _filler.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _buttons = new WrapRow { Spacing = Metrics.ApprovalCard.ButtonGap };

            _card = new Border
            {
                StrokeThickness = Metrics.ApprovalCard.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.Radius },
                Padding = Metrics.ApprovalCard.Padding,
                Content = new VerticalStackLayout { Spacing = Metrics.ApprovalCard.Gap, Children = { heading, _body, _fieldsBox, _problem, _buttons } },
            };
            _card.SetDynamicResource(Border.StrokeProperty, "Color.Accent");
            AutomationProperties.SetIsInAccessibleTree(_card, true);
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

            QuestionCardRow? row = _row = BindingContext as QuestionCardRow;
            _buttons.Children.Clear();
            _drawn.Clear();
            _fields.Children.Clear();
            if (row is null)
            {
                return;
            }

            row.PropertyChanged += OnRowChanged;
            _title.Text = row.Title;
            SemanticProperties.SetDescription(_card, row.AccessibleName);
            _body.Text = row.Body;
            _body.IsVisible = row.HasBody;
            for (int index = 0; index < row.Fields.Count; index++)
            {
                if (index > 0)
                {
                    BoxView rule = new() { HeightRequest = Metrics.ReturnedBlock.Rule, InputTransparent = true };
                    rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderLight");
                    _fields.Children.Add(rule);
                }

                _fields.Children.Add(ReturnedRowView.FieldView(row.Fields[index]));
            }

            _fieldsBox.IsVisible = row.Fields.Count > 0;
            foreach (QuestionButton button in row.Buttons)
            {
                (View view, ActivityIndicator spinner) = Draw(button);
                _drawn.Add((button, view, spinner));
                _buttons.Children.Add(view);
            }

            _filler.Text = row.FillerText;
            if (row.FillerText.Length > 0)
            {
                _buttons.FillerMinWidth = Metrics.ApprovalCard.PausedMinWidth;
                _buttons.Children.Add(_filler);
            }
            else
            {
                _buttons.FillerMinWidth = null;
            }

            ShowPending(row);
        }

        private static (View View, ActivityIndicator Spinner) Draw(QuestionButton button)
        {
            ActivityIndicator spinner = Spinner();
            ContentButton drawn = button.Look switch
            {
                QuestionButtonLook.Primary => PrimaryButton(button.Label, spinner),
                QuestionButtonLook.PrimaryBordered => BorderlessButton(button.Label, spinner, ButtonVariant.Primary, "Color.PrimaryFg", "Color.Primary"),

                // ThreadCards: Stop is a ghost, no fill and no border, in title ink.
                QuestionButtonLook.Ghost => BorderlessButton(button.Label, spinner, ButtonVariant.CardGhost, "Color.TitleInk", fill: null),
                _ => ApprovalCardView.RaisedButton(button.Label, spinner),
            };
            drawn.Command = button.Command;
            return (drawn, spinner);
        }

        /// <summary>
        /// Approve and Stop (ThreadCards): a 1px clear border (drawn as 1 more padding), padding 6 by 12, 13px medium, on
        /// <paramref name="fill"/> or none.
        /// </summary>
        private static ContentButton BorderlessButton(string text, ActivityIndicator spinner, ButtonVariant variant, string ink, string? fill)
        {
            Label label = new() { Text = text, VerticalOptions = LayoutOptions.Center };
            label.SetDynamicResource(StyleProperty, TextStyles.BodyMedium);
            label.SetDynamicResource(Label.TextColorProperty, ink);
            spinner.SetDynamicResource(ActivityIndicator.ColorProperty, ink);
            Border face = new()
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.RaisedRadius },
                Padding = Metrics.QuestionCard.BorderedPadding,
                Content = WithSpinner(spinner, label),
            };
            if (fill is not null)
            {
                face.SetDynamicResource(BackgroundColorProperty, fill);
            }

            ContentButton button = new() { Variant = variant, VerticalOptions = LayoutOptions.Center, Content = face };
            SemanticProperties.SetDescription(button, text);
            DesignId.SetId(button, $"button:{text}");
            return button;
        }

        private void ShowPending(QuestionCardRow row)
        {
            foreach ((QuestionButton button, View view, ActivityIndicator spinner) in _drawn)
            {
                view.IsEnabled = row.IsPending;
                bool pressed = row.Pressed == button.Word;
                spinner.IsVisible = pressed;
                spinner.IsRunning = pressed;
            }

            _problem.Text = row.Problem ?? string.Empty;
            _problem.IsVisible = row.HasProblem;
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is not null && args.PropertyName is nameof(QuestionCardRow.IsPending) or nameof(QuestionCardRow.Pressed) or nameof(QuestionCardRow.Problem))
            {
                ShowPending(_row);
            }
        }
    }
}
