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

    /// <summary>Feature 0028, round 2: the design ids of a question card's title, sentence and shown fields, for the geometry guards.</summary>
    public const string QuestionTitleId = "span:question-title";
    public const string QuestionBodyId = "span:question-body";
    public const string QuestionFieldsId = "div:question-fields";

    /// <summary>The design ids of what a blocked agent said (LoopsAndStages, DQ-236): the label, and the box with the words.</summary>
    public const string SaidLabelId = "span:question-said";
    public const string SaidBoxId = "div:question-said";

    /// <summary>The design id of the rounds card's line after "Take over in the terminal" (TerminalMessages, DQ-411).</summary>
    public const string TakenOverId = "span:taken-over";

    /// <summary>
    /// The rounds card (WsRounds) and the sign-off card (ThreadCards, DQ-10), in the approval card's shape: an accent
    /// border, the diamond and title, what a blocked agent said, the sentence, the shown fields as the returned block draws them, then the buttons
    /// and, for the sign-off card, "The workflow is paused" at the right. A refused answer's reason sits on its own 12px
    /// line above the buttons. It never takes focus by itself; Tab reaches the card, then its buttons in the order drawn. Once answered,
    /// every button is disabled and the pressed one spins until the card goes.
    /// </summary>
    private sealed class QuestionCardView : ContentView, IWatchesTheView
    {
        private readonly Border _card;
        private readonly Label _title = new();
        private readonly Label _body = new();
        private readonly SelectableLabel _said = new() { LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] };
        private readonly VerticalStackLayout _saidPart;
        private readonly Border _fieldsBox;
        private readonly VerticalStackLayout _fields = new() { Spacing = 0 };
        private readonly Label _problem = new();
        private readonly Label _hint = new();
        private readonly StatusMark _mark;
        private readonly WrapRow _buttons;
        private readonly Label _takenOver = new();
        private readonly Grid _takenOverLine = new()
        {
            ColumnSpacing = Metrics.QuestionCard.TakenOverGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            IsVisible = false,
        };
        private readonly Label _filler = new() { HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        private readonly List<(QuestionButton Button, View View, ActivityIndicator Spinner)> _drawn = [];
        private readonly CardWatch _watch;
        private readonly HeldLine _held;
        private QuestionCardRow? _row;

        public QuestionCardView()
        {
            StatusMark mark = _mark = new() { Kind = StatusMarkKind.NeedsYou, Margin = Metrics.ApprovalCard.MarkMargin, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(mark, "Needs you");
            DesignId.SetId(mark, QuestionNeedsYouId);
            _title.SetDynamicResource(StyleProperty, TextStyles.FailureTitle);
            _title.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _title.VerticalOptions = LayoutOptions.Center;
            DesignId.SetId(_title, QuestionTitleId);

            // Review of stream B, Minor 5: the card is found by its title, a heading.
            SemanticProperties.SetHeadingLevel(_title, SemanticHeadingLevel.Level3);
            Grid heading = new()
            {
                ColumnSpacing = Metrics.ApprovalCard.TitleGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            heading.Add(mark, 0, 0);
            heading.Add(_title, 1, 0);

            _body.SetDynamicResource(StyleProperty, TextStyles.ThreadText);
            _body.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            DesignId.SetId(_body, QuestionBodyId);

            _saidPart = SaidPart(_said);
            _fieldsBox = new Border
            {
                StrokeThickness = Metrics.ReturnedBlock.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReturnedBlock.Radius },
                Padding = 0,
                Content = _fields,
            };
            _fieldsBox.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            _fieldsBox.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceAlt");
            DesignId.SetId(_fieldsBox, QuestionFieldsId);

            _problem.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            _problem.SetDynamicResource(Label.TextColorProperty, "Color.Danger");

            // ThreadCards: where Request changes goes, 12px secondary, under the fields.
            _hint.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            _hint.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");

            _filler.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _filler.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _buttons = new WrapRow { Spacing = Metrics.ApprovalCard.ButtonGap };

            _takenOver.SetDynamicResource(StyleProperty, TextStyles.SaidWrap);
            _takenOver.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            DesignId.SetId(_takenOver, TakenOverId);
            Microsoft.Maui.Controls.Shapes.Path info = TranscriptIcon(IconPaths.Info, Metrics.QuestionCard.TakenOverIconSize, Metrics.QuestionCard.TakenOverIconStroke, "Color.TextSecondary");
            info.VerticalOptions = LayoutOptions.Start;
            info.Margin = Metrics.QuestionCard.TakenOverIconMargin;
            _takenOverLine.Add(info, 0, 0);
            _takenOverLine.Add(_takenOver, 1, 0);

            View[] questioned = [_saidPart, _body, _fieldsBox, _hint];
            _watch = new CardWatch(this, () => questioned, _buttons);
            _card = new StopWithOthers();
            _held = new HeldLine(this, _watch, _card);
            _card.StrokeThickness = Metrics.ApprovalCard.Border;
            _card.StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.Radius };
            _card.Padding = Metrics.ApprovalCard.Padding;
            _card.Content = new VerticalStackLayout { Spacing = Metrics.ApprovalCard.Gap, Children = { heading, _saidPart, _body, _fieldsBox, _hint, _problem, _held, _buttons, _takenOverLine } };
            _card.SetDynamicResource(Border.StrokeProperty, "Color.Accent");
            _card.SetDynamicResource(BackgroundColorProperty, "Color.Surface");
            AutomationProperties.SetIsInAccessibleTree(_card, true);
            ApprovalCardView.TakeTheKeyboard(_card);
            Padding = Metrics.Transcript.RowPadding;
            Content = _card;
        }

        public void InView((double Top, double Bottom) view, bool scrolled, bool settling) => _watch.InView(view, scrolled, settling);

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
                _row.Sight.Changed -= OnSightChanged;
                _watch.Unfollow();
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

            // Infosec L-1: the card has just moved under the pointer; a press aimed at what was there is ignored for a while.
            row.Arm();
            row.Sight.Changed += OnSightChanged;
            _watch.Follow(row.Sight, holds: row.OutOfView is not null, row.Presses, row.Time, row.Restart);
            _title.Text = row.Title;
            SemanticProperties.SetDescription(_card, row.AccessibleName);
            _mark.Margin = row is GateCardRow ? Metrics.QuestionCard.GateMarkMargin : Metrics.ApprovalCard.MarkMargin;
            _hint.Text = (row as GateCardRow)?.Hint ?? string.Empty;
            _hint.IsVisible = row is GateCardRow { HasHint: true };
            MarkedText? said = (row as RoundsCardRow)?.Said;
            ReadBox.Fill(_said, said ?? MarkedText.Empty);
            _saidPart.IsVisible = said is not null;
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
                (ContentButton view, ActivityIndicator spinner) = Draw(button);
                view.AcceptsPointerPress = row.Allows(button) ? row.AllowsPointerPress : row.AcceptsPointerPress;
                view.AcceptsKeyPress = row.Allows(button) ? row.AllowsKeyPress : row.AcceptsKeyPress;
                if (QuestionCardRow.GoesOn(button))
                {
                    view.AcceptsKeyPress = _watch.InView(view, view.AcceptsKeyPress);
                    _watch.ShowsCard(view);
                }

                view.FocusGiven = row.Restart;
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
            ShowHeld(row);
            ShowTakenOver(row);
        }

        /// <summary>A blocked agent's own words under "What it said": in a box, in Geist Mono, so that they can't be taken for Saffron's (E-3). A card is passed over by the thread's selection; they select by themselves.</summary>
        private static VerticalStackLayout SaidPart(SelectableLabel said)
        {
            Label label = new() { Text = RunSentences.WhatItSaid };
            label.SetDynamicResource(StyleProperty, TextStyles.Mono11);
            label.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            DesignId.SetId(label, SaidLabelId);
            said.SetDynamicResource(StyleProperty, TextStyles.OutsideText);
            said.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            Border box = new()
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.CommandRadius },
                Padding = Metrics.QuestionCard.SaidPadding,
                Content = said,
            };
            box.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
            DesignId.SetId(box, SaidBoxId);
            return new VerticalStackLayout { Spacing = Metrics.QuestionCard.SaidGap, Children = { label, box } };
        }

        private void ShowTakenOver(QuestionCardRow row)
        {
            string? line = (row as RoundsCardRow)?.TakenOver;
            _takenOver.Text = line ?? string.Empty;
            _takenOverLine.IsVisible = line is not null;
        }

        // As the approval card does.
        private void ShowHeld(QuestionCardRow row)
        {
            string? outOfView = row.Sight.IsHeld ? row.OutOfView : null;
            _held.Show(outOfView, row.IsPending);
            foreach ((QuestionButton button, View view, _) in _drawn)
            {
                SayHeld((ContentButton)view, row.Allows(button) ? outOfView : null);
            }
        }

        private void OnSightChanged()
        {
            if (_row is not { } row)
            {
                return;
            }

            if (!row.Sight.IsHeld)
            {
                row.Restart();
            }

            ShowPending(row);
            ShowHeld(row);
            row.HeightChanged?.Invoke();
        }

        private static (ContentButton View, ActivityIndicator Spinner) Draw(QuestionButton button)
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
                view.IsEnabled = row.IsPending && !(row.Sight.IsHeld && row.Allows(button));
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
                ShowHeld(_row);
            }
            else if (_row is not null && args.PropertyName == nameof(RoundsCardRow.TakenOver))
            {
                ShowTakenOver(_row);
                _row.HeightChanged?.Invoke();
            }
        }
    }

    /// <summary>The design id of the folded rounds' row, compared with WsRounds' "Rounds 1 and 2" button.</summary>
    public const string RoundsFoldId = "button:rounds-fold";

    /// <summary>
    /// A loop's earlier rounds folded into one row (WsRounds): a bordered button with a chevron, "Rounds 1 and 2" and the
    /// count in Geist Mono 11 at the right. Pressed, the chevron points down and the rounds show under it.
    /// </summary>
    private sealed class RoundsFoldView : ContentView
    {
        private readonly ContentButton _button;
        private readonly Microsoft.Maui.Controls.Shapes.Path _chevron =
            TranscriptIcon(IconPaths.ChevronRight, Metrics.RoundsFold.ChevronSize, Metrics.RoundsFold.ChevronStroke, "Color.TextPrimary");
        private readonly Label _text = new() { VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        private readonly Label _count = new() { VerticalOptions = LayoutOptions.Center };
        private RoundsFoldRow? _row;

        public RoundsFoldView()
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.Body);
            _text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            _count.SetDynamicResource(StyleProperty, TextStyles.Mono11);
            _count.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Grid line = new()
            {
                ColumnSpacing = Metrics.RoundsFold.Gap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            };
            line.Add(_chevron, 0, 0);
            line.Add(_text, 1, 0);
            line.Add(_count, 2, 0);
            Border face = new()
            {
                StrokeThickness = Metrics.RoundsFold.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.RoundsFold.Radius },
                Padding = Metrics.RoundsFold.Padding,
                Content = line,
            };
            face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            _button = new ContentButton { Variant = ButtonVariant.FoldRow, Content = face };
            DesignId.SetId(_button, RoundsFoldId);
            Padding = Metrics.Transcript.RowPadding;
            Content = _button;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _row = BindingContext as RoundsFoldRow;
            if (_row is not null)
            {
                _row.PropertyChanged += OnRowChanged;
            }

            _button.Command = _row?.ToggleCommand;
            Show();
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args) => Show();

        private void Show()
        {
            _text.Text = _row?.Text ?? string.Empty;
            _count.Text = _row?.CountText ?? string.Empty;
            SemanticProperties.SetDescription(_button, _row?.AccessibleName);
            Icon.SetData(_chevron, _row?.IsExpanded == true ? IconPaths.Chevron : IconPaths.ChevronRight);
        }
    }
}
