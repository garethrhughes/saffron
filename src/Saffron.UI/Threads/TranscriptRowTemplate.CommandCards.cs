using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>What the cards about commands have of their own (CommandCards, feature 0047 round D).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design ids of the network card's list and each thing in it, the acceptance card's groups, and the check's question.</summary>
    public const string ReachId = "div:card-reach";
    public const string ReachPointId = "li:card-reach";
    public const string HiddenFoldersId = "p:card-hidden";
    public const string CommandGroupId = "span:commands-source";
    public const string AcceptRowId = "div:commands-row";
    public const string CheckSourceId = "span:check-source";
    public const string CheckLineId = "div:check-line";
    public const string CheckOutputId = "div:check-output";

    /// <summary>What the network reaches, one thing a line, and that the hidden folders stay hidden (DQ-232): 13 px, the points 18 in, 3 apart.</summary>
    private sealed class NetworkReachPart : VerticalStackLayout
    {
        private readonly VerticalStackLayout _points = new() { Spacing = 0 };
        private readonly Action<IReadOnlyList<SelectableLabel>> _drawn;

        /// <param name="drawn">Takes a label that shows a part of the card's text, and hands it back.</param>
        /// <param name="reaches">Takes the labels of what the network reaches, in order.</param>
        public NetworkReachPart(Func<int, SelectableLabel, SelectableLabel> drawn, Action<IReadOnlyList<SelectableLabel>> reaches)
        {
            _drawn = reaches;
            SelectableLabel hidden = drawn(CardTexts.ReachesEnd, Said(TextStyles.BodyLoose, "Color.TextPrimary"));
            Spacing = Metrics.ApprovalCard.ReachGap;
            DesignId.SetId(this, ReachId);
            Children.Add(drawn(CardTexts.ReachesLead, Said(TextStyles.BodyLoose, "Color.TextPrimary")));
            Children.Add(_points);
            DesignId.SetId(hidden, HiddenFoldersId);
            Children.Add(hidden);
        }

        public void Show(ApprovalCardRow row)
        {
            _points.Children.Clear();
            List<SelectableLabel> texts = [];
            foreach (string _ in row.Reaches)
            {
                SelectableLabel text = Said(TextStyles.DialogPoint, "Color.TextPrimary");
                texts.Add(text);
                DesignId.SetId(text, ReachPointId);
                BoxView dot = new()
                {
                    WidthRequest = Metrics.ApprovalCard.ReachDot,
                    HeightRequest = Metrics.ApprovalCard.ReachDot,
                    CornerRadius = Metrics.ApprovalCard.ReachDot / 2,
                    HorizontalOptions = LayoutOptions.Start,
                    VerticalOptions = LayoutOptions.Start,
                    Margin = Metrics.ApprovalCard.ReachDotMargin,
                    InputTransparent = true,
                };
                dot.SetDynamicResource(BoxView.ColorProperty, "Color.TextPrimary");
                Grid point = new() { ColumnSpacing = 0, ColumnDefinitions = [new ColumnDefinition(Metrics.ApprovalCard.ReachIndent), new ColumnDefinition(GridLength.Star)] };
                point.Add(dot, 0);
                point.Add(text, 1);
                _points.Children.Add(point);
            }

            _drawn(texts);
        }
    }

    /// <summary>
    /// Feature 0046: why the card is the user's in a thread where a model answers for them, in Saffron's words; then the model's, marked as its; then what it refused, each
    /// command in Geist Mono with why under it.
    /// </summary>
    private sealed class AnswerPart : VerticalStackLayout
    {
        private readonly VerticalStackLayout _refusals = new() { Spacing = Metrics.ApprovalCard.AnswerGap };
        private readonly SelectableLabel _reason;
        private readonly SelectableLabel _title;
        private readonly Action<IReadOnlyList<SelectableLabel>> _drawn;

        /// <param name="drawn">Takes a label that shows a part of the card's text, and hands it back.</param>
        /// <param name="refusals">Takes the labels of what was refused, in order.</param>
        public AnswerPart(Func<int, SelectableLabel, SelectableLabel> drawn, Action<IReadOnlyList<SelectableLabel>> refusals)
        {
            _drawn = refusals;
            Spacing = Metrics.ApprovalCard.AnswerGap;
            SelectableLabel sentence = drawn(CardTexts.Answer, Said(TextStyles.CaptionWrap, "Color.TextPrimary"));
            _reason = drawn(CardTexts.AnswerReason, Said(TextStyles.CaptionWrap, "Color.TextSecondary"));
            _title = drawn(CardTexts.RefusalsTitle, Said(TextStyles.CaptionWrap, "Color.TextPrimary"));
            DesignId.SetId(sentence, CardAnswerId);
            DesignId.SetId(_reason, CardAnswerReasonId);
            DesignId.SetId(_refusals, CardRefusalsId);
            Children.Add(sentence);
            Children.Add(_reason);
            Children.Add(_title);
            Children.Add(_refusals);
        }

        public void Show(ApprovalCardRow row)
        {
            _reason.IsVisible = row.AnswerReason.Length > 0;
            _title.IsVisible = _refusals.IsVisible = row.Refusals.Count > 0;
            _refusals.Children.Clear();
            List<SelectableLabel> texts = [];
            foreach ((string _, string reason) in row.Refusals)
            {
                SelectableLabel command = Said(TextStyles.Mono12Wrap, "Color.TextPrimary");
                command.LineBreakMode = LineBreakMode.CharacterWrap;
                command.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
                SelectableLabel why = Said(TextStyles.CaptionWrap, "Color.TextSecondary");
                VerticalStackLayout refused = new() { Spacing = 0, Children = { command, why } };
                texts.Add(command);
                texts.Add(why);
                _refusals.Children.Add(refused);
            }

            _drawn(texts);
        }
    }

    /// <summary>
    /// What the question's card shows of commands: the check that failed, its source, its line and its last lines in a box of their own (DQ-229), or the commands to accept under
    /// one source each (DQ-237). All of it is plain text that a repository, an agent or a command wrote, cleaned by Core (D-S29).
    /// </summary>
    private sealed class CommandsPart : VerticalStackLayout
    {
        private readonly Func<int, SelectableLabel, SelectableLabel> _drawn;

        /// <param name="drawn">Takes a label that shows a part of the card's text, and hands it back.</param>
        public CommandsPart(Func<int, SelectableLabel, SelectableLabel> drawn)
        {
            _drawn = drawn;
            Spacing = Metrics.ApprovalCard.Gap;
        }

        /// <param name="texts">Gets the labels of the commands to accept, in the order of their parts (<see cref="CommandTexts"/>).</param>
        public void Show(GateCardRow row, List<SelectableLabel> texts)
        {
            Children.Clear();
            if (row.CheckSource.Length > 0)
            {
                Children.Add(_drawn(CardTexts.CheckSource, Source(CheckSourceId)));
            }

            if (row.CheckLine.Length > 0)
            {
                Children.Add(Outside(CardTexts.CheckLine, "Color.TitleInk", RunSentences.CommandName(row.CheckLine), CheckLineId));
            }

            if (row.LastLines.Length > 0)
            {
                SelectableLabel label = _drawn(CardTexts.LastLinesTitle, Said(TextStyles.Mono11, "Color.TextSecondary"));
                Children.Add(new VerticalStackLayout
                {
                    Spacing = Metrics.QuestionCard.SaidGap,
                    Children = { label, Outside(CardTexts.LastLines, "Color.TextPrimary", row.LastLinesTitle, CheckOutputId) },
                });
            }

            foreach (CommandGroup group in row.Groups)
            {
                Children.Add(Next(Source(CommandGroupId)));
                VerticalStackLayout rows = new() { Spacing = 0 };
                foreach (CommandToAcceptRow command in group.Commands)
                {
                    rows.Children.Add(Row(command, Next));
                }

                Children.Add(rows);
            }

            SelectableLabel Next(SelectableLabel label)
            {
                texts.Add(label);
                return label;
            }
        }

        private static SelectableLabel Source(string id)
        {
            SelectableLabel label = Said(TextStyles.CaptionWrap, "Color.TextSecondary");
            DesignId.SetId(label, id);
            return label;
        }

        private Border Outside(int part, string ink, string name, string id)
        {
            SelectableLabel label = _drawn(part, new SelectableLabel { LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] });
            Border box = ApprovalCardView.OutsideText(label);
            label.SetDynamicResource(StyleProperty, TextStyles.OutsideText);
            label.SetDynamicResource(Label.TextColorProperty, ink);
            SemanticProperties.SetDescription(box, name);
            DesignId.SetId(box, id);
            return box;
        }

        private static VerticalStackLayout Row(CommandToAcceptRow command, Func<SelectableLabel, SelectableLabel> next)
        {
            BoxView rule = new() { HeightRequest = Metrics.QuestionCard.CommandRule, InputTransparent = true };
            rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderLight");
            SelectableLabel name = next(Mono("Color.TitleInk"));
            VerticalStackLayout says = new() { Spacing = 0, Children = { next(Mono("Color.TextPrimary")) } };
            if (command.Note is not null)
            {
                says.Children.Add(next(Source(CommandGroupId + "-note")));
            }

            Grid cells = new()
            {
                Padding = Metrics.QuestionCard.CommandPadding,
                ColumnSpacing = Metrics.QuestionCard.CommandGap,
                ColumnDefinitions = [new ColumnDefinition(Metrics.QuestionCard.CommandNameWidth), new ColumnDefinition(GridLength.Star)],
            };
            cells.Add(name, 0);
            cells.Add(says, 1);
            VerticalStackLayout row = new() { Spacing = 0, Children = { rule, cells } };
            DesignId.SetId(row, AcceptRowId);
            return row;
        }

        private static SelectableLabel Mono(string ink)
        {
            SelectableLabel label = Said(TextStyles.Mono12Wrap, ink);
            label.LineBreakMode = LineBreakMode.CharacterWrap;
            label.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
            label.VerticalOptions = LayoutOptions.Start;
            return label;
        }
    }
}
