using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Settings;

namespace Saffron.UI.Threads;

/// <summary>What the approval card of a connection's tool has in place of a command (ConnectionsUse.dc.html; feature 0047, items 5 and 6).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>Feature 0047, item 5: the card's title; for a connection's tool also the project's whole name, and the tool, under it.</summary>
    public const string CardTitleId = "span:card-title";

    /// <inheritdoc cref="CardTitleId"/>
    public const string CardProjectId = "span:card-project";

    /// <inheritdoc cref="CardTitleId"/>
    public const string CardToolId = "span:card-tool";

    /// <summary>What to read first: an earlier call that was cut off, and how the tool changed.</summary>
    public const string CardCutOffId = "p:card-cut-off";

    /// <inheritdoc cref="CardCutOffId"/>
    public const string CardChangedId = "p:card-changed";

    /// <summary>Feature 0039, security M-1: the box of the server's description, the line in place of one, and the line under one that was cut.</summary>
    public const string CardDescriptionId = "div:card-description";

    /// <inheritdoc cref="CardDescriptionId"/>
    public const string CardNoDescriptionId = "p:card-no-description";

    /// <inheritdoc cref="CardDescriptionId"/>
    public const string CardDescriptionCutId = "span:card-description-cut";

    /// <summary>Feature 0039, security M-1: the box of what the tool takes now.</summary>
    public const string CardTakesId = "div:card-takes";

    /// <summary>A connection's input: on a plain card, and in a box with a heading beside anything to read.</summary>
    public const string CardPlainInputId = "div:card-plain-input";

    /// <summary>"Input" and Copy, over the plain card's box (DQ-421).</summary>
    public const string CardPlainInputHeadingId = "div:card-plain-input-heading";

    /// <inheritdoc cref="CardPlainInputId"/>
    public const string CardInputId = "div:card-input";

    /// <summary>How long the input and the server's text are.</summary>
    public const string CardInputLengthId = "p:card-input-length";

    /// <inheritdoc cref="CardInputLengthId"/>
    public const string CardServerLengthId = "p:card-server-length";

    /// <summary>Why a connection's card is there, and what each lasting answer gives.</summary>
    public const string CardWhyId = "p:card-why";

    /// <inheritdoc cref="CardWhyId"/>
    public const string CardAcceptGivesId = "p:card-accept-gives";

    /// <inheritdoc cref="CardWhyId"/>
    public const string CardThreadGivesId = "p:card-thread-gives";

    /// <summary>
    /// From the tool to what the wider answers give: Saffron's words, and each text from outside in a box. Everything to read first has the warn mark, and is said before the
    /// first paint, as it is known from the request alone.
    /// </summary>
    private sealed class ConnectionAskPart : VerticalStackLayout
    {
        private readonly MarkedLine _cutOff;
        private readonly MarkedLine _changed;
        private readonly ReadBox _description = new(CardDescriptionId, CardTexts.Description);
        private readonly ReadBox _takes = new(CardTakesId, CardTexts.Takes);
        private readonly SelectableLabel _plainInput = new() { LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] };
        private readonly Border _plainInputBox;
        private readonly VerticalStackLayout _plain;
        private readonly ContentButton _copyPlain;
        private readonly ReadBox _input = new(CardInputId, CardTexts.Input);
        private readonly MarkedLine _inputLength;
        private readonly MarkedLine _serverLength;
        private ApprovalCardRow? _row;

        /// <param name="part">Takes a label that shows a part of the card's text, and hands it back.</param>
        /// <param name="drawn">The same, for one that is shown or not with what it is in.</param>
        public ConnectionAskPart(Func<int, SelectableLabel, SelectableLabel> part, Func<int, SelectableLabel, SelectableLabel> drawn)
        {
            Spacing = Metrics.ApprovalCard.Gap;
            Label project = part(CardTexts.Project, Said(CardProjectId));
            _cutOff = Warning(CardCutOffId, CardTexts.CutOff);
            _changed = Warning(CardChangedId, CardTexts.Changed);
            _inputLength = Warning(CardInputLengthId, CardTexts.InputLength);
            _serverLength = Warning(CardServerLengthId, CardTexts.ServerLength);
            Label noDescription = part(CardTexts.NoDescription, Said(CardNoDescriptionId));
            Label descriptionCut = part(CardTexts.DescriptionCut, Said(CardDescriptionCutId));
            Label why = part(CardTexts.Why, Said(CardWhyId));
            Label acceptGives = part(CardTexts.AcceptGives, Gives(CardAcceptGivesId, RunSentences.AllowToolFromNowOn, RunSentences.ToolFromNowOnGives));
            Label threadGives = part(CardTexts.ThreadGives, Gives(CardThreadGivesId, RunSentences.AllowToolInThread, RunSentences.ToolInThreadGives));
            foreach ((int heading, ReadBox box) in new[] { (CardTexts.DescriptionHeading, _description), (CardTexts.TakesHeading, _takes), (CardTexts.InputHeading, _input) })
            {
                drawn(heading, box.Heading);
                drawn(heading + 1, box.Body);
            }

            drawn(CardTexts.PlainInput, _plainInput);
            _plainInputBox = ApprovalCardView.OutsideText(_plainInput);
            _plainInputBox.Padding = Metrics.ApprovalCard.InputPadding;
            _plainInput.SetDynamicResource(StyleProperty, TextStyles.OutsideText);
            DesignId.SetId(_plainInputBox, CardPlainInputId);
            Grid plainHeading = PlainHeading(drawn(CardTexts.PlainInputHeading, new SelectableLabel { StyleClass = [ControlClasses.NoStop] }), out _copyPlain);
            _copyPlain.Clicked += (_, _) => _row?.CopyText?.Invoke(_row.Input.Text);
            _plain = new VerticalStackLayout { Spacing = Metrics.ApprovalCard.InputHeadingGap, Children = { plainHeading, _plainInputBox } };
            SelectableLabel tool = TranscriptRowTemplate.Said(TextStyles.CommandBox, "Color.TitleInk");
            tool.LineBreakMode = LineBreakMode.CharacterWrap;
            tool.TextType = TextType.Text;
            tool.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
            DesignId.SetId(tool, CardToolId);
            Grid toolLine = new()
            {
                ColumnSpacing = Metrics.ApprovalCard.ToolGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            toolLine.Add(drawn(CardTexts.ToolLabel, TranscriptRowTemplate.Said(TextStyles.CaptionMedium, "Color.TitleInk")), 0);
            toolLine.Add(drawn(CardTexts.Tool, tool), 1);
            _input.Moved += LookAtLength;
            foreach (View view in (View[])[project, toolLine, _cutOff, _changed, _description, noDescription, descriptionCut, _takes, _plain, _input, _inputLength, _serverLength, why, acceptGives, threadGives])
            {
                Add(view);
            }

            MarkedLine Warning(string id, int text)
            {
                MarkedLine line = new(drawn(text, new SelectableLabel { StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop] })) { IsVisible = false };
                DesignId.SetId(line, id);
                return line;
            }
        }

        /// <summary>The boxes that scroll by themselves, in the order they are drawn.</summary>
        public IReadOnlyList<ReadBox> Boxes => [_description, _takes, _input];

        public void Show(ApprovalCardRow row)
        {
            // Made again for the same request, its box isn't laid out anew, and scrolls as it did.
            row.InputScrolls |= _row is { InputScrolls: true } before && before.Command == row.Command;
            _row = row;
            Say(_cutOff, row.Warnings.FirstOrDefault(line => line == RunSentences.ToolCutOff));
            Say(_changed, row.Warnings.FirstOrDefault(line => line != RunSentences.ToolCutOff));
            ShowBox(_description, RunSentences.ServerDescribes, row.Description, RunSentences.DescriptionName, RunSentences.CopyDescription, row.CopyText);
            ShowBox(_takes, RunSentences.ServerTakes, row.Takes, RunSentences.TakesName, RunSentences.CopyTakes, row.CopyText);
            ShowBox(_input, RunSentences.InputHeading, row.HasBoxes ? row.Input : null, RunSentences.InputName, RunSentences.CopyInput, row.CopyText);
            _plain.IsVisible = row.Card.Connection is not null && row.IsPlain;
            _copyPlain.IsVisible = row.CopyText is not null && row.Input.Text.Length > 0;
            ReadBox.Fill(_plainInput, _plain.IsVisible ? row.Input : MarkedText.Empty);
            SemanticProperties.SetDescription(_plainInputBox, RunSentences.InputName(row.Command.Length));
            ShowLength(row);
            Say(_serverLength, row.ServerLength);
        }

        // DQ-421: as over any other box from outside, on the card's own ground.
        private static Grid PlainHeading(SelectableLabel heading, out ContentButton copy)
        {
            (heading.Text, heading.VerticalOptions) = (RunSentences.InputHeading, LayoutOptions.Center);
            Label word = new() { Text = RunSentences.CopyBox, TextDecorations = TextDecorations.Underline, VerticalOptions = LayoutOptions.Center };
            foreach (Label label in (Label[])[heading, word])
            {
                label.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
                label.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            }

            copy = new ContentButton { Variant = ButtonVariant.Link, VerticalOptions = LayoutOptions.Center, Content = word };
            SemanticProperties.SetDescription(copy, RunSentences.CopyInput);
            Grid top = new() { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
            top.Add(heading, 0);
            top.Add(copy, 1);
            DesignId.SetId(top, CardPlainInputHeadingId);
            return top;
        }

        /// <summary>How long the input is, which can turn out only once its box is laid out.</summary>
        public void ShowLength(ApprovalCardRow row) => Say(_inputLength, row.InputLength);

        private static void Say(MarkedLine line, string? sentence)
        {
            line.Text = sentence ?? string.Empty;
            line.IsVisible = sentence is not null;
        }

        /// <summary>
        /// Infosec L-3: the length is reckoned before anything is laid out, and a narrower thread or larger letters can make a box scroll that wasn't reckoned to. Said with the
        /// next frame, not in the middle of a layout; the card is higher by it, so all of it is to be in view anew before anything allows.
        /// </summary>
        private void LookAtLength()
        {
            if (_row is { HasBoxes: true, InputLength: null } row && _input.IsScrolling)
            {
                row.Presses.AfterPaint(() => row.InputScrolls = true);
            }
        }

        private static void ShowBox(ReadBox box, string heading, MarkedText? text, Func<int, string> name, string copyName, Action<string>? copy)
        {
            box.IsVisible = text is { Text.Length: > 0 };
            box.Show(heading, text ?? MarkedText.Empty, name(text?.Text.Length ?? 0), copyName, copy);
        }

        // Saffron's own words on a connection's card, 12 at 1.5 in the secondary ink.
        private static SelectableLabel Said(string id)
        {
            SelectableLabel line = TranscriptRowTemplate.Said(TextStyles.CaptionLoose, "Color.TextSecondary");
            (line.LineBreakMode, line.TextType, line.StyleClass, line.IsVisible) = (LineBreakMode.CharacterWrap, TextType.Text, [ControlClasses.NoHyphens, ControlClasses.NoStop], false);
            DesignId.SetId(line, id);
            return line;
        }

        /// <summary>What a button gives, after its name in the heading's ink (DQ-304, DQ-305).</summary>
        private static SelectableLabel Gives(string id, string button, string gives)
        {
            SelectableLabel line = Said(id);
            line.LineBreakMode = LineBreakMode.WordWrap;
            Span name = new() { Text = button, FontFamily = Fonts.Geist500 };
            name.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
            line.FormattedText = new FormattedString { Spans = { name, new Span { Text = " " + gives } } };
            SemanticProperties.SetDescription(line, $"{button} {gives}");
            return line;
        }
    }
}
