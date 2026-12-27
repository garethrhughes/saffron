using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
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
        private readonly Label _project = Said(CardProjectId);
        private readonly Label _tool = new() { LineBreakMode = LineBreakMode.CharacterWrap, TextType = TextType.Text };
        private readonly MarkedLine _cutOff = Warning(CardCutOffId);
        private readonly MarkedLine _changed = Warning(CardChangedId);
        private readonly ReadBox _description = new(CardDescriptionId);
        private readonly Label _noDescription = Said(CardNoDescriptionId, RunSentences.ServerDescribesNothing);
        private readonly Label _descriptionCut = Said(CardDescriptionCutId, RunSentences.DescriptionCut);
        private readonly ReadBox _takes = new(CardTakesId);
        private readonly SelectableLabel _plainInput = new() { LineBreakMode = LineBreakMode.CharacterWrap };
        private readonly Border _plainInputBox;
        private readonly ReadBox _input = new(CardInputId);
        private readonly MarkedLine _inputLength = Warning(CardInputLengthId);
        private readonly MarkedLine _serverLength = Warning(CardServerLengthId);
        private readonly Label _why = Said(CardWhyId);
        private readonly Label _acceptGives = Gives(CardAcceptGivesId, RunSentences.AllowToolFromNowOn, RunSentences.ToolFromNowOnGives);
        private readonly Label _threadGives = Gives(CardThreadGivesId, RunSentences.AllowToolInThread, RunSentences.ToolInThreadGives);
        private ApprovalCardRow? _row;

        // The input whose length was said once its box was laid out: it goes on being said of that one.
        private string? _scrolls;

        public ConnectionAskPart()
        {
            Spacing = Metrics.ApprovalCard.Gap;
            _plainInputBox = ApprovalCardView.OutsideText(_plainInput);
            _plainInputBox.Padding = Metrics.ApprovalCard.InputPadding;
            _plainInput.SetDynamicResource(StyleProperty, TextStyles.OutsideText);
            DesignId.SetId(_plainInputBox, CardPlainInputId);
            Label tool = new() { Text = RunSentences.ToolLabel };
            tool.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
            tool.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            _tool.SetDynamicResource(StyleProperty, TextStyles.CommandBox);
            _tool.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            DesignId.SetId(_tool, CardToolId);
            Grid toolLine = new()
            {
                ColumnSpacing = Metrics.ApprovalCard.ToolGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            toolLine.Add(tool, 0);
            toolLine.Add(_tool, 1);
            _tool.StyleClass = [ControlClasses.NoHyphens];
            _input.Moved += LookAtLength;
            foreach (View part in (View[])[_project, toolLine, _cutOff, _changed, _description, _noDescription, _descriptionCut, _takes, _plainInputBox, _input, _inputLength, _serverLength, _why, _acceptGives, _threadGives])
            {
                Add(part);
            }
        }

        /// <summary>The boxes that scroll by themselves, in the order they are drawn.</summary>
        public IReadOnlyList<ReadBox> Boxes => [_description, _takes, _input];

        public void Show(ApprovalCardRow row)
        {
            _row = row;
            _scrolls = _scrolls == row.Command ? _scrolls : null;
            _project.Text = row.WholeProject;
            _project.IsVisible = row.WholeProject.Length > 0;
            _tool.Text = row.ToolName;
            Say(_cutOff, row.Warnings.FirstOrDefault(line => line == RunSentences.ToolCutOff));
            Say(_changed, row.Warnings.FirstOrDefault(line => line != RunSentences.ToolCutOff));
            ShowBox(_description, RunSentences.ServerDescribes, row.Description, RunSentences.DescriptionName, RunSentences.CopyDescription, row.CopyText);
            _noDescription.IsVisible = row.Description is { Text.Length: 0 };
            _descriptionCut.IsVisible = row.DescriptionIsCut;
            ShowBox(_takes, RunSentences.ServerTakes, row.Takes, RunSentences.TakesName, RunSentences.CopyTakes, row.CopyText);
            ShowBox(_input, RunSentences.InputHeading, row.HasBoxes ? row.Input : null, RunSentences.InputName, RunSentences.CopyInput, row.CopyText);
            _plainInputBox.IsVisible = row.Card.Connection is not null && row.IsPlain;
            ReadBox.Fill(_plainInput, _plainInputBox.IsVisible ? row.Input : MarkedText.Empty);
            _plainInput.StyleClass = [ControlClasses.NoHyphens];
            SemanticProperties.SetDescription(_plainInputBox, RunSentences.InputName(row.Command.Length));
            Say(_inputLength, row.InputLength ?? (row.HasBoxes && _scrolls is not null ? row.LengthOfInput : null));
            Say(_serverLength, row.ServerLength);
            _why.Text = row.Why;
            _why.IsVisible = row.Why.Length > 0;
            _acceptGives.IsVisible = row.OffersAcceptTool;
            _threadGives.IsVisible = row.OffersToolInThread;
        }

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
            if (_row is { HasBoxes: true } row && _scrolls is null && !_inputLength.IsVisible && _input.IsScrolling)
            {
                _scrolls = row.Command;
                row.Presses.AfterPaint(() =>
                {
                    if (_row is { } now && _scrolls == now.Command)
                    {
                        Say(_inputLength, now.LengthOfInput);
                        now.HeightChanged?.Invoke();
                    }
                });
            }
        }

        private static void ShowBox(ReadBox box, string heading, MarkedText? text, Func<int, string> name, string copyName, Action<string>? copy)
        {
            box.IsVisible = text is { Text.Length: > 0 };
            box.Show(heading, text ?? MarkedText.Empty, name(text?.Text.Length ?? 0), copyName, copy);
        }

        // Saffron's own words on a connection's card, 12 at 1.5 in the secondary ink.
        private static Label Said(string id, string text = "")
        {
            Label line = new() { Text = text, LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens], TextType = TextType.Text, IsVisible = false };
            line.SetDynamicResource(StyleProperty, TextStyles.CaptionLoose);
            line.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            DesignId.SetId(line, id);
            return line;
        }

        /// <summary>What a button gives, after its name in the heading's ink (DQ-304, DQ-305).</summary>
        private static Label Gives(string id, string button, string gives)
        {
            Label line = Said(id);
            line.LineBreakMode = LineBreakMode.WordWrap;
            Span name = new() { Text = button, FontFamily = Fonts.Geist500 };
            name.SetDynamicResource(Span.TextColorProperty, "Color.TitleInk");
            line.FormattedText = new FormattedString { Spans = { name, new Span { Text = " " + gives } } };
            SemanticProperties.SetDescription(line, $"{button} {gives}");
            return line;
        }

        private static MarkedLine Warning(string id)
        {
            MarkedLine line = new() { IsVisible = false };
            DesignId.SetId(line, id);
            return line;
        }
    }
}
