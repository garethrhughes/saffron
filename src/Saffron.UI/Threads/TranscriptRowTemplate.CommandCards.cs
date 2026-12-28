using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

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
        private readonly Label _lead = Sentence();
        private readonly Label _hidden = Sentence();

        public NetworkReachPart()
        {
            Spacing = Metrics.ApprovalCard.ReachGap;
            DesignId.SetId(this, ReachId);
            Children.Add(_lead);
            Children.Add(_points);
            DesignId.SetId(_hidden, HiddenFoldersId);
            Children.Add(_hidden);
        }

        public void Show(ApprovalCardRow row)
        {
            _lead.Text = row.ReachesLead;
            _hidden.Text = row.ReachesEnd;
            _points.Children.Clear();
            foreach (string reach in row.Reaches)
            {
                Label text = new() { Text = reach };
                text.SetDynamicResource(StyleProperty, TextStyles.DialogPoint);
                text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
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
        }

        private static Label Sentence()
        {
            Label label = new();
            label.SetDynamicResource(StyleProperty, TextStyles.BodyLoose);
            label.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            return label;
        }
    }

    /// <summary>
    /// What the question's card shows of commands: the check that failed, its source, its line and its last lines in a box of their own (DQ-229), or the commands to accept under
    /// one source each (DQ-237). All of it is plain text that a repository, an agent or a command wrote, cleaned by Core (D-S29).
    /// </summary>
    private sealed class CommandsPart : VerticalStackLayout
    {
        public CommandsPart() => Spacing = Metrics.ApprovalCard.Gap;

        public void Show(GateCardRow row)
        {
            Children.Clear();
            if (row.CheckSource.Length > 0)
            {
                Children.Add(Source(row.CheckSource, CheckSourceId));
            }

            if (row.CheckLine.Length > 0)
            {
                Children.Add(Outside(row.CheckLine, "Color.TitleInk", RunSentences.CommandName(row.CheckLine), CheckLineId));
            }

            if (row.LastLines.Length > 0)
            {
                Label label = new() { Text = row.LastLinesTitle };
                label.SetDynamicResource(StyleProperty, TextStyles.Mono11);
                label.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
                Children.Add(new VerticalStackLayout
                {
                    Spacing = Metrics.QuestionCard.SaidGap,
                    Children = { label, Outside(row.LastLines, "Color.TextPrimary", row.LastLinesTitle, CheckOutputId) },
                });
            }

            foreach (CommandGroup group in row.Groups)
            {
                Children.Add(Source(group.Source, CommandGroupId));
                VerticalStackLayout rows = new() { Spacing = 0 };
                foreach (CommandToAcceptRow command in group.Commands)
                {
                    rows.Children.Add(Row(command));
                }

                Children.Add(rows);
            }
        }

        private static Label Source(string text, string id)
        {
            Label label = new() { Text = text };
            label.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            label.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            DesignId.SetId(label, id);
            return label;
        }

        private static Border Outside(string text, string ink, string name, string id)
        {
            SelectableLabel label = new() { Text = text, LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] };
            Border box = ApprovalCardView.OutsideText(label);
            label.SetDynamicResource(StyleProperty, TextStyles.OutsideText);
            label.SetDynamicResource(Label.TextColorProperty, ink);
            SemanticProperties.SetDescription(box, name);
            DesignId.SetId(box, id);
            return box;
        }

        private static VerticalStackLayout Row(CommandToAcceptRow command)
        {
            BoxView rule = new() { HeightRequest = Metrics.QuestionCard.CommandRule, InputTransparent = true };
            rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderLight");
            VerticalStackLayout says = new() { Spacing = 0, Children = { Mono(command.Line, "Color.TextPrimary") } };
            if (command.Note is string note)
            {
                says.Children.Add(Source(note, CommandGroupId + "-note"));
            }

            Grid cells = new()
            {
                Padding = Metrics.QuestionCard.CommandPadding,
                ColumnSpacing = Metrics.QuestionCard.CommandGap,
                ColumnDefinitions = [new ColumnDefinition(Metrics.QuestionCard.CommandNameWidth), new ColumnDefinition(GridLength.Star)],
            };
            cells.Add(Mono(command.Name, "Color.TitleInk"), 0);
            cells.Add(says, 1);
            VerticalStackLayout row = new() { Spacing = 0, Children = { rule, cells } };
            DesignId.SetId(row, AcceptRowId);
            return row;
        }

        private static Label Mono(string text, string ink)
        {
            Label label = new() { Text = text, LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens], VerticalOptions = LayoutOptions.Start };
            label.SetDynamicResource(StyleProperty, TextStyles.Mono12Wrap);
            label.SetDynamicResource(Label.TextColorProperty, ink);
            return label;
        }
    }
}
