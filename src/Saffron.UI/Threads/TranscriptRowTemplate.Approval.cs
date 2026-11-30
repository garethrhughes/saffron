using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>The row view slice 2b adds: the approval card (feature 0003, section 6.2).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of the card's needs-you diamond, compared with the WsApproval frame's fourth (section 6.2).</summary>
    public const string CardNeedsYouId = "span:card-needs-you";

    /// <summary>
    /// A primary button whose face is one label on the primary fill: Retry from here (WsFailed) and Allow once
    /// (WsApproval), both radius 8, padding 7 by 12, 13px semibold. Its hover, pressed, focus and disabled looks are the
    /// placeholders of DQ-7.
    /// </summary>
    private static ContentButton PrimaryButton(string text)
    {
        Label label = new() { Text = text };
        label.SetDynamicResource(VisualElement.StyleProperty, TextStyles.BodySemibold);
        label.SetDynamicResource(Label.TextColorProperty, "Color.PrimaryFg");
        Border face = new()
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.FailureCard.PrimaryRadius },
            Padding = Metrics.FailureCard.PrimaryPadding,
            Content = label,
        };
        face.SetDynamicResource(VisualElement.BackgroundColorProperty, "Color.Primary");
        ContentButton button = new() { Variant = ButtonVariant.Primary, VerticalOptions = LayoutOptions.Center, Content = face };
        SemanticProperties.SetDescription(button, text);
        DesignId.SetId(button, $"button:{text}");
        return button;
    }

    /// <summary>
    /// The approval card (WsApproval lines 94 to 103): the diamond and title, the command in its box, the agent's reason
    /// and the rule's sentence, then Allow once, Always allow (when offered), Deny and "The agent is paused", and under
    /// them how many more requests wait. It is a group named by its title. It never takes focus by itself (D-19): Tab
    /// reaches its buttons in the order drawn, and nothing answers from the keyboard but a focused button.
    /// </summary>
    private sealed class ApprovalCardView : ContentView
    {
        private readonly Border _card;
        private readonly Label _title = new();
        private readonly Border _commandBox;
        private readonly SelectableLabel _command = new() { LineBreakMode = LineBreakMode.CharacterWrap };
        private readonly Label _body = new();
        private readonly ContentButton _allowOnce = PrimaryButton(RunSentences.AllowOnce);
        private readonly Label _alwaysAllowText = new();
        private readonly ContentButton _alwaysAllow;
        private readonly ContentButton _deny;
        private readonly Label _paused = new() { HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        private readonly Label _moreWaiting = new();
        private ApprovalCardRow? _row;

        public ApprovalCardView()
        {
            StatusMark mark = new() { Kind = StatusMarkKind.NeedsYou, Margin = Metrics.ApprovalCard.MarkMargin, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(mark, "Needs you");
            DesignId.SetId(mark, CardNeedsYouId);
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

            _command.SetDynamicResource(StyleProperty, TextStyles.CommandBox);
            _command.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _commandBox = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.CommandRadius },
                Padding = Metrics.ApprovalCard.CommandPadding,
                Content = _command,
            };
            _commandBox.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
            AutomationProperties.SetIsInAccessibleTree(_commandBox, true);

            _body.SetDynamicResource(StyleProperty, TextStyles.ThreadText);
            _body.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");

            _alwaysAllowText.SetDynamicResource(StyleProperty, TextStyles.BodyMedium);
            _alwaysAllowText.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _alwaysAllow = RaisedButton(_alwaysAllowText);
            Label denyText = new() { Text = RunSentences.Deny };
            denyText.SetDynamicResource(StyleProperty, TextStyles.BodyMedium);
            denyText.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _deny = RaisedButton(denyText);
            SemanticProperties.SetDescription(_deny, RunSentences.Deny);
            DesignId.SetId(_deny, $"button:{RunSentences.Deny}");

            _paused.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _paused.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            WrapRow buttons = new()
            {
                Spacing = Metrics.ApprovalCard.ButtonGap,
                FillerMinWidth = Metrics.ApprovalCard.PausedMinWidth,
                Children = { _allowOnce, _alwaysAllow, _deny, _paused },
            };

            // PLACEHOLDER (DQ-38): the count of requests behind this one, under the buttons.
            _moreWaiting.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _moreWaiting.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");

            _card = new Border
            {
                StrokeThickness = Metrics.ApprovalCard.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.Radius },
                Padding = Metrics.ApprovalCard.Padding,
                Content = new VerticalStackLayout { Spacing = Metrics.ApprovalCard.Gap, Children = { heading, _commandBox, _body, buttons, _moreWaiting } },
            };
            _card.SetDynamicResource(Border.StrokeProperty, "Color.Accent");
            AutomationProperties.SetIsInAccessibleTree(_card, true);
            SemanticProperties.SetDescription(_card, RunSentences.ApprovalTitle);
            Padding = Metrics.Transcript.RowPadding;
            Content = _card;
        }

        /// <summary>Always allow and Deny (WsApproval line 100): 1px border, radius 8, the raised surface, padding 6 by 12.</summary>
        private static ContentButton RaisedButton(Label label)
        {
            Border face = new()
            {
                StrokeThickness = Metrics.ApprovalCard.RaisedBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.RaisedRadius },
                Padding = Metrics.ApprovalCard.RaisedPadding,
                Content = label,
            };
            face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            face.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
            return new ContentButton { Variant = ButtonVariant.Raised, VerticalOptions = LayoutOptions.Center, Content = face };
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            ApprovalCardRow? row = _row = BindingContext as ApprovalCardRow;
            if (row is null)
            {
                return;
            }

            row.PropertyChanged += OnRowChanged;
            _title.Text = row.Title;
            SemanticProperties.SetDescription(_card, row.AccessibleName);
            _command.Text = row.Command;
            SemanticProperties.SetDescription(_commandBox, row.CommandName);
            _body.Text = row.Body;
            ShowAlwaysAllow(row);
            _allowOnce.Command = row.AllowOnceCommand;
            _alwaysAllow.Command = row.AlwaysAllowCommand;
            _deny.Command = row.DenyCommand;
            _paused.Text = row.PausedText;
            _moreWaiting.Text = row.MoreWaitingText;
            _moreWaiting.IsVisible = row.HasMoreWaiting;
            ShowPending(row);
        }

        // "Always allow <words> in this thread", the words in Geist Mono 12 (a span: a label style cannot be given to one).
        private void ShowAlwaysAllow(ApprovalCardRow row)
        {
            _alwaysAllow.IsVisible = row.OffersAlwaysAllow;
            SemanticProperties.SetDescription(_alwaysAllow, row.AlwaysAllowLabel);
            DesignId.SetId(_alwaysAllow, $"button:{row.AlwaysAllowLabel}");
            if (row.AlwaysAllowWords is not { } words)
            {
                _alwaysAllowText.FormattedText = null;
                _alwaysAllowText.Text = row.AlwaysAllowLabel;
                return;
            }

            Span mono = new() { Text = words, FontFamily = Fonts.GeistMono400, FontSize = Metrics.ApprovalCard.OfferWordsSize };
            mono.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
            Span lead = new() { Text = row.AlwaysAllowLead };
            Span trail = new() { Text = row.AlwaysAllowTrail };
            foreach (Span sans in new[] { lead, trail })
            {
                sans.FontFamily = Fonts.Geist500;
                sans.FontSize = Metrics.TextButton.FontSize;
                sans.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
            }

            _alwaysAllowText.FormattedText = new FormattedString { Spans = { lead, mono, trail } };
        }

        private void ShowPending(ApprovalCardRow row)
        {
            _allowOnce.IsEnabled = row.IsPending;
            _alwaysAllow.IsEnabled = row.IsPending && row.OffersAlwaysAllow;
            _deny.IsEnabled = row.IsPending;
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is not null && args.PropertyName == nameof(ApprovalCardRow.IsPending))
            {
                ShowPending(_row);
            }
        }
    }
}
