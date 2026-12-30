using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>The row views slice 2a adds: tool rows, the Retried row and the failure card (feature 0002, section 6.2).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of the card's cross mark, compared with the WsFailed frame's (section 6.3).</summary>
    public const string CardStoppedId = "svg:card-stopped";

    /// <summary>The design id of the Retried divider's rule (States, DQ-33).</summary>
    public const string RetriedRuleId = "box:retried-rule";

    /// <summary>The design id of a tool row's tail rule (States, DQ-31/39).</summary>
    public const string ToolTailRuleId = "box:tool-tail-rule";

    /// <summary>The design id of the part of the box that one row draws (DELTA-2026-12-27-tool-rows).</summary>
    public const string ToolBoxId = "div:tool-box";

    /// <summary>The design id of the fill in it.</summary>
    public const string ToolBoxFillId = "div:tool-box-fill";

    /// <summary>The design id of a command row's button, which opens its output (feature 0022, AC-3).</summary>
    public const string CommandRowId = "button:command-row";

    /// <summary>The design id of a command row's network label (feature 0024, AC-6; DQ-231).</summary>
    public const string ToolNetworkId = "span:tool-network";

    /// <summary>The design id of the pill it is in.</summary>
    public const string ToolNetworkPillId = "div:tool-network-pill";

    /// <summary>The design ids of what Saffron says of a command it didn't run (CommandRows, DQ-228): what is in the way, and what to do.</summary>
    public const string ToolWhyId = "div:tool-why";
    public const string ToolWhatToDoId = "div:tool-what-to-do";

    /// <summary>The design id of what Saffron adds under a command's own last lines (feature 0051, AC-26).</summary>
    public const string ToolNoteId = "div:tool-note";

    /// <summary>What a check of several projects covered, and what it didn't (feature 0051, AC-20; RunAnswers, DQ-552).</summary>
    public const string ToolCoveredId = "div:tool-covered";
    public const string ToolNotCoveredId = "div:tool-not-covered";

    /// <summary>The design ids of what was allowed or refused for the user, and the sites (feature 0046, AC-13).</summary>
    public const string ToolAnswerId = "div:tool-answer";
    public const string ToolAnswerSitesId = "div:tool-answer-sites";

    /// <summary>The design ids of the opened output's box, its foot (DQ-226), and all of what Saffron said in its place.</summary>
    public const string ToolOutputId = "div:tool-output";
    public const string ToolOutputFootId = "div:tool-output-foot";
    public const string ToolReasonId = "div:tool-reason";

    /// <summary>What of the refusal the agent wasn't told, apart from what it was (DQ-534).</summary>
    public const string ToolReasonApartId = "div:tool-reason-apart";

    /// <summary>Feature 0025, AC-10 (DQ-233): each "Reached" and "Refused" line under a command row.</summary>
    public const string ToolReachedId = "span:tool-reached";

    /// <summary>Feature 0034, AC-9 (DQ-238): the line under a workflow's run of a project command saying where it came from.</summary>
    public const string ToolSourceId = "span:tool-source";

    /// <summary>In an opened row of a connection's call: who allowed it (feature 0047; infosec L-1).</summary>
    public const string ToolAllowedById = "p:tool-allowed-by";

    /// <summary>Feature 0047, item 7: an opened call of a connection's tool.</summary>
    public const string ToolInputId = "div:tool-input";

    /// <inheritdoc cref="ToolInputId"/>
    public const string ToolResultId = "div:tool-result";

    /// <summary>The design id of a command row's line naming the hosts its proxy refused (feature 0025, AC-10).</summary>
    public const string ToolRefusedId = "span:tool-refused";

    /// <summary>The design id of a command row's "open in terminal" (feature 0044, AC-7).</summary>
    public const string OpenInTerminalId = "button:open in terminal";

    private static SelectableLabel ToolText(string colourRole, LineBreakMode lineBreak, string style = TextStyles.ToolRow)
    {
        // No stop: the row is, or its button. In a stage's detail it isn't selectable, as before feature 0048.
        SelectableLabel label = new()
        {
            LineBreakMode = lineBreak,
            VerticalOptions = LayoutOptions.Center,
            StyleClass = [ControlClasses.NoStop],
        };
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, colourRole);
        return label;
    }

    /// <summary>
    /// One tool call: its own part of the box its neighbours share (Main lines 163 to 169; DELTA-2026-12-27-tool-rows), all of
    /// the row high: the border's colour, and the fill on it, which leaves the border at the sides and only where the box ends
    /// at the top and the bottom, with its corners. Nothing is drawn between two rows to be covered again. Its height is the row's,
    /// fixed, never measured from the text. Under the line, the tail (States, DQ-31/39): Geist Mono 11.5 behind a
    /// 2px border-color rule, indented to the target. A command's line and tail are a button that opens its output under
    /// them (feature 0022, AC-3): a bordered box indented to the target, its lines a virtual list of their own.
    /// </summary>
    private sealed class ToolRowView : ContentView, IDrawsSelection, ISelectionBox
    {
        private readonly Border _box = Part(ToolBoxId, "Color.BorderColor");
        private readonly Border _fill = Part(ToolBoxFillId, "Color.TermBg");
        private readonly Grid _body;
        private readonly Grid _lines;
        private readonly ContentButton? _button;
        private ContentButton? _terminal;
        private Grid? _terminalFace;
        private readonly HorizontalStackLayout _outcome;
        private readonly Border _outputBox;
        private readonly VirtualList _output = new()
        {
            FixedRowHeight = Metrics.ToolBox.TailLineHeight,
            ScrollsSideways = true,
        };
        private readonly Grid _tailBlock;
        private readonly SelectableLabel _name;
        private readonly SelectableLabel _target;

        // Feature 0024, AC-6 (CommandRows, DQ-231): a pill in Geist, so that it can't be read as part of the command.
        private readonly SelectableLabel _network;
        private readonly Border _networkPill;
        private readonly Grid _targetCell = new()
        {
            ColumnSpacing = 0,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(0)],
        };
        private readonly SelectableLabel _status;
        private readonly BoxView _workingDot = StatusShape(Metrics.ToolBox.WorkingDot, Metrics.ToolBox.WorkingDot / 2, 0);
        private readonly BoxView _waitingDiamond = StatusShape(Metrics.ToolBox.WaitingDiamond, Metrics.ToolBox.WaitingDiamondRadius, 45);
        private readonly SelectableLabel _tail;
        private readonly SelectableLabel _tail2;

        // CommandRows, DQ-228: what Saffron says of a command it didn't run, in Geist, in the tail's place.
        private readonly SelectableLabel _whyFirst;
        private readonly SelectableLabel _whySecond;
        private readonly SelectableLabel _note;
        private readonly SelectableLabel _covered;
        private readonly SelectableLabel _notCovered;
        private readonly VerticalStackLayout _noteBlock;
        private readonly VerticalStackLayout _whyBlock;

        // Feature 0046: what was allowed or refused for the user, in the same style, under the command's line.
        private readonly SelectableLabel _answer;
        private readonly SelectableLabel _answerSites;
        private readonly VerticalStackLayout _answerBlock;

        // Feature 0025, AC-10 (DQ-233): the registry lines, in the tail's style, after the tail; feature 0034,
        // AC-9 (DQ-238): the project command's source first, in the same style.
        private readonly SelectableLabel _source;
        private readonly SelectableLabel _reached;
        private readonly SelectableLabel _refused;
        private readonly Grid _registryBlock = new()
        {
            RowSpacing = 0,
            Margin = new Thickness(Metrics.ToolBox.TailIndent, Metrics.ToolBox.Gap, 0, 0),
            RowDefinitions = [new RowDefinition(0), new RowDefinition(Metrics.ToolBox.TailLineHeight), new RowDefinition(Metrics.ToolBox.TailLineHeight)],
            IsVisible = false,
        };
        private readonly Grid _outputParts;
        private readonly Border _foot;
        private readonly SelectableLabel _footWords;
        private readonly SelectableLabel _reason;
        private readonly SelectableLabel _reasonApart;
        private readonly VerticalStackLayout _reasonBlock;
        private VerticalStackLayout? _boxes;
        private SelectableLabel? _allowedBy;
        private ReadBox? _input;
        private ReadBox? _result;
        private ToolCallRow? _row;

        public ToolRowView(bool opens)
        {
            _name = ToolText("Color.Ok", LineBreakMode.TailTruncation);
            _target = ToolText("Color.TextPrimary", LineBreakMode.HeadTruncation);
            _network = ToolText("Color.TextSecondary", LineBreakMode.NoWrap, TextStyles.Pill);
            _whyFirst = ToolText("Color.TextPrimary", LineBreakMode.WordWrap, TextStyles.SaidWrap);
            _whySecond = ToolText("Color.TextSecondary", LineBreakMode.WordWrap, TextStyles.SaidWrap);
            _note = ToolText("Color.TextPrimary", LineBreakMode.WordWrap, TextStyles.SaidWrap);
            _covered = ToolText("Color.TextPrimary", LineBreakMode.WordWrap, TextStyles.SaidWrap);
            _notCovered = ToolText("Color.Warn", LineBreakMode.WordWrap, TextStyles.SaidWrap);
            // Folders' names among them: a hyphen where one wraps would read as part of it.
            _covered.StyleClass = _notCovered.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
            _answer = ToolText("Color.TextPrimary", LineBreakMode.WordWrap, TextStyles.SaidWrap);
            _answerSites = ToolText("Color.TextSecondary", LineBreakMode.WordWrap, TextStyles.SaidWrap);
            _reason = ToolText("Color.TextPrimary", LineBreakMode.WordWrap, TextStyles.StepWrap);
            _reasonApart = ToolText("Color.TextPrimary", LineBreakMode.WordWrap, TextStyles.StepWrap);
            _footWords = ToolText("Color.TextSecondary", LineBreakMode.TailTruncation, TextStyles.WordLabel);
            _status = ToolText("Color.TextSecondary", LineBreakMode.NoWrap, TextStyles.ToolStatus);
            _tail = ToolText("Color.TextSecondary", LineBreakMode.TailTruncation, TextStyles.ToolTail);
            _tail2 = ToolText("Color.TextSecondary", LineBreakMode.TailTruncation, TextStyles.ToolTail);
            _source = ToolText("Color.TextSecondary", LineBreakMode.TailTruncation, TextStyles.ToolTail);
            _reached = ToolText("Color.TextSecondary", LineBreakMode.TailTruncation, TextStyles.ToolTail);
            _refused = ToolText("Color.TextSecondary", LineBreakMode.TailTruncation, TextStyles.ToolTail);
            _output.RowTemplate = OutputLineRowTemplate.Instance;
            _output.RowsPlaced += DrawLines;
            // A named element of its own (AC-24): on GTK the platform layer makes it a group so the name is read.
            AutomationProperties.SetIsInAccessibleTree(this, true);
            BoxView rule = new() { WidthRequest = Metrics.ToolBox.TailRule, InputTransparent = true };
            rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            DesignId.SetId(rule, ToolTailRuleId);
            _tailBlock = new Grid
            {
                ColumnSpacing = Metrics.ToolBox.TailRuleGap,
                RowSpacing = 0,
                Margin = new Thickness(Metrics.ToolBox.TailIndent, Metrics.ToolBox.Gap + Metrics.ToolBox.TailMarginTop, 0, Metrics.ToolBox.TailMarginBottom),
                ColumnDefinitions = [new ColumnDefinition(Metrics.ToolBox.TailRule), new ColumnDefinition(GridLength.Star)],
                RowDefinitions = [new RowDefinition(Metrics.ToolBox.TailLineHeight), new RowDefinition(Metrics.ToolBox.TailLineHeight)],
            };
            _tailBlock.Add(rule, 0, 0);
            Grid.SetRowSpan(rule, 2);
            _tailBlock.Add(_tail, 1, 0);
            _tailBlock.Add(_tail2, 1, 1);
            _lines = new Grid
            {
                ColumnSpacing = Metrics.ToolBox.ColumnGap,
                RowSpacing = 0,
                ColumnDefinitions =
                [
                    new ColumnDefinition(Metrics.ToolBox.NameColumn),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                ],
                RowDefinitions =
                [
                    new RowDefinition(Metrics.ToolBox.LineHeight),
                    new RowDefinition(0),
                    new RowDefinition(0),
                    new RowDefinition(0),
                    new RowDefinition(0),
                ],
            };
            _lines.Add(_name, 0, 0);
            _network.Text = RunSentences.NetworkLabel;
            _network.HorizontalTextAlignment = TextAlignment.Center;
            DesignId.SetId(_network, ToolNetworkId);
            AutomationProperties.SetIsInAccessibleTree(_network, false);
            _networkPill = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.FullyRounded },
                Padding = new Thickness(0, Metrics.ToolBox.PillPaddingVertical),
                Margin = new Thickness(Metrics.ToolBox.ColumnGap, 0, 0, 0),
                WidthRequest = Metrics.ToolBox.PillWidth,
                VerticalOptions = LayoutOptions.Center,
                IsVisible = false,
                Content = _network,
            };
            _networkPill.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
            DesignId.SetId(_networkPill, ToolNetworkPillId);
            _targetCell.Add(_target, 0, 0);
            _targetCell.Add(_networkPill, 1, 0);
            _lines.Add(_targetCell, 1, 0);
            _outcome = new HorizontalStackLayout { Spacing = Metrics.ToolBox.StatusMarkGap, TranslationY = Metrics.ToolBox.StatusDrop, Children = { _workingDot, _waitingDiamond, _status } };
            _lines.Add(_outcome, 2, 0);
            (_name.InItsLine, _target.InItsLine, _network.InItsLine, _status.InItsLine) = ([_name, _target], [_name, _target], [_name, _target], [_name, _target]);
            _lines.Add(_tailBlock, 0, 2);
            Grid.SetColumnSpan(_tailBlock, 3);
            DesignId.SetId(_whyFirst, ToolWhyId);
            DesignId.SetId(_whySecond, ToolWhatToDoId);
            _whyBlock = new VerticalStackLayout { Margin = new Thickness(Metrics.ToolBox.TailIndent, Metrics.ToolBox.Gap, 0, 0), IsVisible = false, Children = { _whyFirst, _whySecond } };
            DesignId.SetId(_answer, ToolAnswerId);
            DesignId.SetId(_answerSites, ToolAnswerSitesId);
            _answerBlock = new VerticalStackLayout { Margin = _whyBlock.Margin, IsVisible = false, Children = { _answer, _answerSites } };
            _lines.Add(_answerBlock, 0, 1);
            Grid.SetColumnSpan(_answerBlock, 3);
            _lines.Add(_whyBlock, 0, 2);
            Grid.SetColumnSpan(_whyBlock, 3);
            DesignId.SetId(_note, ToolNoteId);
            DesignId.SetId(_covered, ToolCoveredId);
            DesignId.SetId(_notCovered, ToolNotCoveredId);
            _note.IsVisible = _covered.IsVisible = _notCovered.IsVisible = false;
            _noteBlock = new VerticalStackLayout { Margin = _whyBlock.Margin, IsVisible = false, Children = { _note, _covered, _notCovered } };
            _lines.Add(_noteBlock, 0, 3);
            Grid.SetColumnSpan(_noteBlock, 3);
            DesignId.SetId(_reached, ToolReachedId);
            DesignId.SetId(_refused, ToolRefusedId);
            DesignId.SetId(_source, ToolSourceId);
            foreach (Label line in (Label[])[_source, _reached, _refused])
            {
                line.IsVisible = false;
            }

            _registryBlock.Add(_source, 0, 0);
            _registryBlock.Add(_reached, 0, 1);
            _registryBlock.Add(_refused, 0, 2);
            _lines.Add(_registryBlock, 0, 4);
            Grid.SetColumnSpan(_registryBlock, 3);
            SizeChanged += (_, _) => ShowTexts();

            // AC-4: the opened output is one text region in the accessible tree, named for its command.
            AutomationProperties.SetIsInAccessibleTree(_output, true);
            _output.Margin = new Thickness(Metrics.ToolBox.OutputPaddingHorizontal, Metrics.ToolBox.OutputPaddingVertical);
            _reasonBlock = new VerticalStackLayout { Spacing = Metrics.ToolBox.ReasonGap, Margin = _output.Margin, IsVisible = false, Children = { _reason, _reasonApart } };
            DesignId.SetId(_reason, ToolReasonId);
            DesignId.SetId(_reasonApart, ToolReasonApartId);
            _footWords.Text = RunSentences.OutputCut;
            _footWords.HeightRequest = Metrics.ToolBox.OutputFootLine;
            BoxView footRule = new() { HeightRequest = Metrics.ToolBox.OutputBorder, VerticalOptions = LayoutOptions.Start, InputTransparent = true };
            footRule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            _foot = new Border { StrokeThickness = 0, IsVisible = false, Content = new Grid { Children = { footRule, _footWords } } };
            _footWords.Margin = new Thickness(Metrics.ToolBox.OutputPaddingHorizontal, Metrics.ToolBox.OutputBorder + Metrics.ToolBox.OutputFootPadding, Metrics.ToolBox.OutputPaddingHorizontal, Metrics.ToolBox.OutputFootPadding);
            DesignId.SetId(_foot, ToolOutputFootId);
            _outputParts = new Grid { RowSpacing = 0, RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(0)] };
            _outputParts.Add(_output, 0, 0);
            _outputParts.Add(_reasonBlock, 0, 0);
            _outputParts.Add(_foot, 0, 1);
            _outputBox = new Border
            {
                StrokeThickness = Metrics.ToolBox.OutputBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ToolBox.OutputRadius },
                Margin = new Thickness(Metrics.ToolBox.TailIndent, Metrics.ToolBox.Gap + Metrics.ToolBox.OutputMarginTop, 0, Metrics.ToolBox.OutputMarginBottom),
                IsVisible = false,
                Content = _outputParts,
            };
            DesignId.SetId(_outputBox, ToolOutputId);
            _outputBox.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            _outputBox.SetDynamicResource(BackgroundColorProperty, "Color.Surface");
            _body = new Grid
            {
                RowSpacing = 0,
                RowDefinitions = [new RowDefinition(Metrics.ToolBox.LineHeight), new RowDefinition(0)],
            };
            if (opens)
            {
                _button = new ContentButton { Variant = ButtonVariant.CommandRow, Content = _lines };
                DesignId.SetId(_button, CommandRowId);
                _body.Add(_button, 0, 0);
            }
            else
            {
                _body.Add(_lines, 0, 0);
            }

            _body.Add(_outputBox, 0, 1);
            Content = new Grid { Children = { _box, _fill, _body } };
        }

        /// <summary>
        /// Measured afresh at the width it is given, then arranged (feature 0022, AC-7). The transcript measures a row once and
        /// arranges it again without measuring it when its status changes in place; the grid would then lay the status out at
        /// the width the old word had, and cut the new one ("waiting for yo"), as the step header's outcome was (2026-12-07).
        /// </summary>
        protected override Size ArrangeOverride(Rect bounds)
        {
            ((IView)this).Measure(bounds.Width, bounds.Height);
            return base.ArrangeOverride(bounds);
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            _row = BindingContext as ToolCallRow;
            if (_row is null)
            {
                return;
            }

            _row.PropertyChanged += OnRowChanged;
            if (_button is not null)
            {
                _button.Command = _row.ToggleCommand;
            }

            _name.Text = CallTexts.NameOf(_row);
            _lines.ColumnDefinitions[0].Width = _row.NameWidth;
            // Whole here whenever it may be cut: by the row, or by the label for characters wider than Geist Mono's.
            if (_row.ShownTool == _row.Tool && System.Text.Ascii.IsValid(_row.Tool))
            {
                _name.ClearValue(ToolTipProperties.TextProperty);
            }
            else
            {
                ToolTipProperties.SetText(_name, _row.Tool);
            }

            _name.SetDynamicResource(Label.TextColorProperty, _row.NameColourRole);

            // DQ-30: a path keeps its file name when even its shortest cut is too long; a command is cut at its end.
            _target.LineBreakMode = CallTexts.IsPath(_row) ? LineBreakMode.HeadTruncation : LineBreakMode.TailTruncation;
            ToolTipProperties.SetText(_target, _row.Target);
            ShowTexts();
            ShowStatus(_row);
            ShowOutput(_row);
            ShowPosition(_row);
            this.Draw(_row.Selected);
        }

        public ContentButton? RowButton => _button;

        public IEnumerable<PartLabel> Texts => _row is null ? [] :
        [
            .. new (int Part, SelectableLabel? Label)[]
            {
                (CallTexts.Name, _name), (CallTexts.Target, _target), (CallTexts.Network, _network), (CallTexts.Status, _status), (CallTexts.Answer, _answerBlock.IsVisible ? _answer : null), (CallTexts.AnswerSites, _answerBlock.IsVisible ? _answerSites : null), (CallTexts.Tail, _tail), (CallTexts.Tail + 1, _tail2),
                (CallTexts.Tail, _whyBlock.IsVisible ? _whyFirst : null), (CallTexts.Tail + 1, _whyBlock.IsVisible ? _whySecond : null),
                (CallTexts.Note, _note), (CallTexts.Covered, _covered), (CallTexts.NotCovered, _notCovered), (CallTexts.Source, _source), (CallTexts.Registries, _reached), (CallTexts.Registries + 1, _refused), (CallTexts.AllowedBy, _row.HasBoxes ? _allowedBy : null), (CallTexts.Reason, _row.OpenReason is null ? null : _reason), (CallTexts.ReasonApart, _row.OpenApart is null ? null : _reasonApart),
            }.Where(text => text.Label is { IsVisible: true } && IsShown(text.Label)).Select(text => PartLabel.Of(text.Part, text.Label!)),
            .. !_row.HasBoxes ? Lines : _input is null || _result is null ? [] : _input.Texts.Concat(_result.Texts),
            .. _row.HasFoot ? [PartLabel.Of(CallTexts.Foot, _footWords)] : Array.Empty<PartLabel>(),
        ];

        // The network's word is in its pill, which is what is shown or not.
        private bool IsShown(SelectableLabel label) => !ReferenceEquals(label, _network) || _networkPill.IsVisible;

        public IEnumerable<ISelectionBox> Boxes => _row is { HasBoxes: true } && _input is not null && _result is not null ? [_input, _result] : _output.IsVisible ? [this] : [];

        View ISelectionBox.Pane => _output;

        bool ISelectionBox.Scrolls => _output.Extent > _output.Height + 1 || _output.IsCutAtRight || _output.ScrollX > 0;

        IEnumerable<PartLabel> ISelectionBox.Texts => Lines;

        (int First, int Last) ISelectionBox.Parts => _row is { } row ? (row.FirstLinePart, row.FirstLinePart + row.OutputRows.Count - 1) : default;

        bool ISelectionBox.ScrollBy(double x, double y)
        {
            bool down = y != 0 && _output.ScrollBySelection(y);
            return (x != 0 && _output.ScrollSideways(x)) || down;
        }

        void ISelectionBox.SetSelecting(bool isSelecting) => _output.IsSelecting = isSelecting;

        // A view that was another row's still has that one's lines until it is given its own.
        private IEnumerable<PartLabel> Lines => _row is not { } row || !_output.IsVisible || !ReferenceEquals(_output.Source, row.OutputRows) ? []
            : _output.RealisedRows.Select(line => new PartLabel(row.FirstLinePart + line.Index, OutputLineRowTemplate.LabelOf(line.View), row.OutputRows[line.Index].Text.Length));

        private void DrawLines() => SelectionViews.Draw(Lines, _row?.Selected);

        /// <summary>States: the mark before a running or waiting row's word, in warn; hidden on any other row.</summary>
        private static BoxView StatusShape(double size, double radius, double rotation)
        {
            BoxView shape = new()
            {
                WidthRequest = size,
                HeightRequest = size,
                CornerRadius = radius,
                Rotation = rotation,
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true,
                IsVisible = false,
            };
            shape.SetDynamicResource(BoxView.ColorProperty, "Color.Warn");
            AutomationProperties.SetIsInAccessibleTree(shape, false);
            return shape;
        }

        private static Border Part(string id, string colourRole)
        {
            Border part = new() { StrokeThickness = 0, InputTransparent = true };
            part.SetDynamicResource(BackgroundColorProperty, colourRole);
            DesignId.SetId(part, id);
            return part;
        }

        private static RoundRectangle Corners(double top, double bottom) => new() { CornerRadius = new CornerRadius(top, top, bottom, bottom) };

        /// <summary>
        /// What is cut to the room it has (DQ-30), reckoned from the row's width as for a row without a view (feature 0048, AC-4), so that the labels cut nothing themselves;
        /// whole until the row has a width.
        /// </summary>
        private void ShowTexts()
        {
            if (_row is not { } row)
            {
                return;
            }

            (string target, int searchedAt) = CallTexts.TargetAndWhere(row, Width);
            ShowInTwoInks(_target, target, searchedAt, null, "Color.TextSecondary");
            (_whyFirst.Text, _whySecond.Text) = (row.WhyFirst, row.WhySecond);
            _note.Text = row.Note ?? string.Empty;
            (_covered.Text, _notCovered.Text) = (row.CoveredText, row.NotCoveredText);
            (_answer.Text, _answerSites.Text) = (row.AnswerLine, row.AnswerSites);
            Show(_source, row.SourceLine, CallTexts.UnderOf);
            IReadOnlyList<string> tail = row.TailLines;
            Show(_tail, tail.Count > 0 ? tail[0] : string.Empty, CallTexts.TailOf);
            Show(_tail2, tail.Count > 1 ? tail[1] : string.Empty, CallTexts.TailOf);
            IReadOnlyList<string> registries = row.RegistryLines;
            ShowHosts(_reached, registries.Count > 0 ? registries[0] : string.Empty);
            ShowHosts(_refused, registries.Count > 1 ? registries[1] : string.Empty);
            this.Draw(row.Selected);

            void Show(Label label, string line, Func<string, double, string> cut) => label.Text = Width > 0 ? cut(line, Width) : line;

            // DQ-233: "Refused:" in warn, its names not; the first line is that one when nothing was reached.
            void ShowHosts(Label label, string line) => ShowInTwoInks(
                label, Width > 0 ? CallTexts.UnderOf(line, Width) : line, line.StartsWith(RunSentences.RegistriesRefused, StringComparison.Ordinal) ? RunSentences.RegistriesRefused.TrimEnd().Length : 0, "Color.Warn", null);
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is null)
            {
                return;
            }

            switch (args.PropertyName)
            {
                case nameof(ToolCallRow.Status) or nameof(ToolCallRow.Tail) or nameof(ToolCallRow.Why) or nameof(ToolCallRow.Note) or nameof(ToolCallRow.Covered) or nameof(ToolCallRow.Answer) or nameof(ToolCallRow.Decision) or nameof(ToolCallRow.TailLines) or nameof(ToolCallRow.Network)
                    or nameof(ToolCallRow.Registries) or nameof(ToolCallRow.OffersTerminal) or nameof(ToolCallRow.CallEnd):
                    ShowStatus(_row);
                    ShowOutput(_row);
                    ShowPosition(_row);
                    break;
                case nameof(ToolCallRow.IsOpen) or nameof(ToolCallRow.Boxes) or nameof(ToolCallRow.OutputHeight) or nameof(ToolCallRow.OutputContentWidth):
                    ShowStatus(_row);
                    ShowOutput(_row);
                    ShowPosition(_row);
                    break;
                case nameof(TranscriptRow.Selected):
                    this.Draw(_row.Selected);
                    break;
                case nameof(ToolCallRow.Position):
                    ShowPosition(_row);
                    break;
                default:
                    break;
            }
        }

        private void ShowStatus(ToolCallRow row)
        {
            // Feature 0022, AC-7: the column is as wide as the word, set each time the word changes, so the target gives way
            // and the word is never cut, whether the row's status changed in place or a recycled view was given this row.
            double link = row.KeepsTerminal ? row.TerminalWidth + Metrics.ToolBox.ColumnGap : 0;
            _lines.ColumnDefinitions[2].Width = link + row.StatusWidth;
            _outcome.Margin = new Thickness(link, 0, 0, 0);
            ShowTerminal(row);
            _targetCell.ColumnDefinitions[1].Width = row.NetworkWidth;
            _networkPill.IsVisible = row.Network;
            _status.Text = row.StatusText;
            _status.SetDynamicResource(Label.TextColorProperty, row.StatusColourRole);
            _workingDot.IsVisible = row.StatusMark == ToolStatusMark.Working;
            _waitingDiamond.IsVisible = row.StatusMark == ToolStatusMark.NeedsYou;

            // A file call's tail is one line; a command's is its last two (D-17).
            IReadOnlyList<string> tail = row.TailLines;
            Label[] tailLabels = [_tail, _tail2];
            for (int index = 0; index < tailLabels.Length; index++)
            {
                bool shown = index < tail.Count;
                tailLabels[index].IsVisible = shown;
                tailLabels[index].SetDynamicResource(Label.TextColorProperty, row.TailColourRole);
                _tailBlock.RowDefinitions[index].Height = shown ? Metrics.ToolBox.TailLineHeight : 0;
            }

            _tailBlock.IsVisible = tail.Count > 0;
            _whyBlock.IsVisible = row.WhyFirst.Length > 0;
            _whySecond.IsVisible = row.WhySecond.Length > 0;
            _lines.RowDefinitions[2].Height = row.WhyFirst.Length > 0 ? GridLength.Auto : row.TailHeight;
            _note.IsVisible = row.Note is not null;
            _covered.IsVisible = row.CoveredText.Length > 0;
            _notCovered.IsVisible = row.NotCoveredText.Length > 0;
            bool noted = row.Note is not null || row.CoveredHeight > 0;
            _noteBlock.IsVisible = noted;
            _lines.RowDefinitions[3].Height = noted ? GridLength.Auto : 0;
            bool answered = row.AnswerLine.Length > 0;
            _answerBlock.IsVisible = answered;
            _answerSites.IsVisible = row.AnswerSites.Length > 0;
            _lines.RowDefinitions[1].Height = answered ? GridLength.Auto : 0;

            bool sourced = row.SourceLine.Length > 0;
            _source.IsVisible = sourced;
            _registryBlock.RowDefinitions[0].Height = sourced ? Metrics.ToolBox.TailLineHeight : 0;
            IReadOnlyList<string> registries = row.RegistryLines;
            Label[] registryLabels = [_reached, _refused];
            for (int index = 0; index < registryLabels.Length; index++)
            {
                bool shown = index < registries.Count;
                registryLabels[index].IsVisible = shown;
                _registryBlock.RowDefinitions[index + 1].Height = shown ? Metrics.ToolBox.TailLineHeight : 0;
            }

            _registryBlock.IsVisible = sourced || registries.Count > 0;
            _lines.RowDefinitions[4].Height = row.UnderHeight;
            ShowTexts();
            _body.RowDefinitions[0].Height = answered || noted || row.WhyFirst.Length > 0 ? GridLength.Auto : Metrics.ToolBox.LineHeight + row.TailHeight + row.UnderHeight;
            SemanticProperties.SetDescription(this, row.AccessibleName);
            if (_button is not null)
            {
                SemanticProperties.SetDescription(_button, row.AccessibleName);
                _button.IsEnabled = row.CanOpen;
            }
        }

        // Feature 0044, AC-7 (ToolRows, DQ-394): beside the row's own button, never in it, as it is a button of its own. Made for the first command that has it.
        private void ShowTerminal(ToolCallRow row)
        {
            if (_terminal is null)
            {
                if (_button is null || !row.OffersTerminal)
                {
                    return;
                }

                // A button's words, and no text of the thread to select.
                Label words = new()
                {
                    Text = ToolCallRow.TerminalText,
                    LineBreakMode = LineBreakMode.NoWrap,
                    VerticalOptions = LayoutOptions.Center,
                    TextDecorations = TextDecorations.Underline,
                    TranslationY = Metrics.ToolBox.StatusDrop,
                };
                words.SetDynamicResource(StyleProperty, TextStyles.ToolStatus);
                words.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
                _terminal = new ContentButton
                {
                    Variant = ButtonVariant.CommandRow,
                    HorizontalOptions = LayoutOptions.End,
                    VerticalOptions = LayoutOptions.Start,
                    HeightRequest = Metrics.ToolBox.LineHeight,
                    Content = _terminalFace = new Grid { Children = { words } },
                };
                DesignId.SetId(_terminal, OpenInTerminalId);
                _terminal.PropertyChanged += OnPointedAt;
                _button.PropertyChanged += OnPointedAt;
                _body.Add(_terminal, 0, 0);
            }

            _terminal.Command = row.OpenInTerminalCommand;
            _terminal.IsVisible = row.OffersTerminal;

            // Over the command's end it has a space before it, and is in front of what it covers; the network's label isn't covered.
            double space = row.KeepsTerminal ? 0 : Metrics.ToolBox.ColumnGap;
            _terminal.WidthRequest = space + row.TerminalWidth;
            _terminal.Margin = new Thickness(0, 0, row.StatusWidth + Metrics.ToolBox.ColumnGap + (row.KeepsTerminal ? 0 : row.NetworkWidth), 0);
            _terminalFace!.Padding = new Thickness(space, 0, 0, 0);
            if (row.KeepsTerminal)
            {
                _terminalFace.RemoveDynamicResource(BackgroundColorProperty);
                _terminalFace.ClearValue(BackgroundColorProperty);
            }
            else
            {
                _terminalFace.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
            }

            SemanticProperties.SetDescription(_terminal, row.TerminalName);
            ShowPointed();
        }

        private void OnPointedAt(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(ContentButton.PointerState) or nameof(ContentButton.KeyboardFocusVisible))
            {
                ShowPointed();
            }
        }

        // Never taken away, only not drawn: a screen reader and the Tab key have it always, and it can't go from under a pointer that moves onto it.
        private void ShowPointed() => _terminal?.Opacity = _row?.KeepsTerminal == true || IsPointedAt(_button) || IsPointedAt(_terminal) ? 1 : 0;

        private static bool IsPointedAt(ContentButton? button) => button is { KeyboardFocusVisible: true } or { PointerState: not ButtonPointerState.Rest };

        /// <summary>The opened output (feature 0022, AC-3): shown while the row is open, its end kept in view while it runs.</summary>
        private void ShowOutput(ToolCallRow row)
        {
            ShowBoxes(row);
            bool open = row.ShowsLines;
            string? reason = row.OpenReason;
            _outputBox.IsVisible = open || reason is not null;
            _output.IsVisible = open;
            _reasonBlock.IsVisible = _reason.IsVisible = reason is not null;
            _reason.Text = reason ?? string.Empty;
            _reasonApart.IsVisible = row.OpenApart is not null;
            _reasonApart.Text = row.OpenApart ?? string.Empty;
            SemanticProperties.SetDescription(_reason, reason is null ? null : $"{row.OutputDescription}: {reason}");
            _foot.IsVisible = row.HasFoot;
            _outputParts.RowDefinitions[0].Height = open ? GridLength.Star : GridLength.Auto;
            _outputParts.RowDefinitions[1].Height = row.HasFoot ? Metrics.ToolBox.OutputFootHeight : 0;
            _body.RowDefinitions[1].Height = row.HasBoxes || reason is not null ? GridLength.Auto : row.OutputHeight;
            if (!open)
            {
                _output.Source = null;
                return;
            }

            _output.FollowsTail = row.FollowsOutputEnd;
            _output.ContentWidth = row.OutputContentWidth;
            if (!ReferenceEquals(_output.Source, row.OutputRows))
            {
                _output.Source = row.OutputRows;
            }

            SemanticProperties.SetDescription(_output, row.OutputDescription);
        }

        // Feature 0047, item 7: a connection's input and result, as the approval card draws them.
        private void ShowBoxes(ToolCallRow row)
        {
            if (_boxes is null)
            {
                if (!row.HasBoxes)
                {
                    return;
                }

                (_input, _result) = (new ReadBox(ToolInputId, CallTexts.Input), new ReadBox(ToolResultId, CallTexts.Result));
                _allowedBy = new SelectableLabel { TextType = TextType.Text, StyleClass = [ControlClasses.NoStop] };
                _allowedBy.SetDynamicResource(StyleProperty, TextStyles.CaptionLoose);
                _allowedBy.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
                DesignId.SetId(_allowedBy, ToolAllowedById);
                _boxes = new VerticalStackLayout
                {
                    Spacing = Metrics.ToolBox.BoxGap,
                    Margin = new Thickness(Metrics.ToolBox.TailIndent, Metrics.ToolBox.Gap, 0, 0),
                    Children = { _allowedBy, _input, _result },
                };
                _body.Add(_boxes, 0, 1);
            }

            _boxes.IsVisible = row.HasBoxes;
            _allowedBy!.Text = row.AllowedBy;
            _allowedBy.IsVisible = row.AllowedBy.Length > 0;
            (MarkedText input, MarkedText result) = row.HasBoxes && row.Boxes is { Input: { } given, Result: { } got } ? (given, got) : (MarkedText.Empty, MarkedText.Empty);
            _input!.Show(RunSentences.InputHeading, input, RunSentences.InputName(input.Text.Length), RunSentences.CopyInput, row.CopyText);
            _result!.Show(RunSentences.ResultHeading, result, RunSentences.ResultName(result.Text.Length), RunSentences.CopyResult, row.CopyText);
            this.Draw(row.Selected);
        }

        // The whole height is the row's: the box's edge at the top of the first row, the lines, then the box's
        // edge and the gap under the last row, or the 3 between rows on any other.
        private void ShowPosition(ToolCallRow row)
        {
            bool top = row.Position is GroupPosition.Only or GroupPosition.First;
            bool bottom = row.Position is GroupPosition.Only or GroupPosition.Last;
            const double inner = Metrics.ToolBox.Radius - Metrics.ToolBox.Border;
            _box.StrokeShape = Corners(top ? Metrics.ToolBox.Radius : 0, bottom ? Metrics.ToolBox.Radius : 0);
            _box.Margin = new Thickness(0, top ? 0 : -Metrics.ToolBox.Overlap, 0, 0);
            _fill.StrokeShape = Corners(top ? inner : 0, bottom ? inner : 0);
            _fill.Margin = new Thickness(Metrics.ToolBox.Border, top ? Metrics.ToolBox.Border : -Metrics.ToolBox.FillOverlap, Metrics.ToolBox.Border, bottom ? Metrics.ToolBox.Border : 0);
            _body.Padding = new Thickness(Metrics.ToolBox.SideInset, row.Top, Metrics.ToolBox.SideInset, !row.IsMeasured ? 0 : bottom ? row.Bottom - Metrics.ToolBox.GapUnder : row.HasBoxes ? Metrics.ToolBox.GapUnderBoxes : row.Bottom);
            Padding = new Thickness(Metrics.Transcript.PaddingHorizontal, 0, Metrics.Transcript.PaddingHorizontal, bottom ? Metrics.ToolBox.GapUnder : 0);
            HeightRequest = row.IsMeasured ? -1 : row.Height;
        }
    }

    /// <summary>A stroked icon from the frames' 24-unit set, in a colour role.</summary>
    private static Microsoft.Maui.Controls.Shapes.Path TranscriptIcon(string data, double size, double stroke, string role)
    {
        Microsoft.Maui.Controls.Shapes.Path path = new() { VerticalOptions = LayoutOptions.Center, InputTransparent = true };
        Icon.SetSize(path, size);
        Icon.SetStrokeWidth(path, stroke);
        Icon.SetData(path, data);
        path.SetDynamicResource(Shape.StrokeProperty, role);
        AutomationProperties.SetIsInAccessibleTree(path, false);
        return path;
    }

    /// <summary>
    /// The Retried divider (States and ThreadSingle, DQ-33): the retry icon, "Retried" 12px, a 1px border-color rule,
    /// the time in Geist Mono 11 at the right, all in secondary ink, 8 apart; the note under it, 13px primary, indented 20.
    /// </summary>
    private sealed class RetriedRowView : SaidView
    {
        private readonly Terminal.SentAttachmentsView _attached = new() { Margin = new Thickness(Metrics.RetriedRow.NoteIndent, 0, 0, 0) };

        public RetriedRowView()
        {
            SelectableLabel note = Part(DividerTexts.Note, Said(TextStyles.BodyWrap, "Color.TextPrimary"));
            note.Margin = new Thickness(Metrics.RetriedRow.NoteIndent, 0, 0, 0);
            Grid line = DividerLine(
                TranscriptIcon(IconPaths.Retry, Metrics.RetriedRow.IconSize, Metrics.RetriedRow.IconStroke, "Color.TextSecondary"), [Part(DividerTexts.Words, DividerWords("Color.TextSecondary"))], Part(DividerTexts.Time, Said()), RetriedRuleId);
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Content = new VerticalStackLayout { Spacing = Metrics.RetriedRow.NoteGap, Children = { line, note, _attached } };
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            RetriedRow? row = BindingContext as RetriedRow;
            _attached.Show(row?.Attachments);
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            Say(row);
        }
    }

    /// <summary>
    /// The failure card (WsFailed lines 91 to 99): the cross mark and title, the paragraph, and Retry
    /// (primary) or Open Providers, then Open the agent for a reply that missed twice (AgentsSheet, DQ-86), then Stop the
    /// thread (raised, 33 px as ThreadCards draws it since 2026-12-07). Switch provider is not drawn: there is one
    /// adapter. Retry's hover, pressed, focus and disabled looks are the placeholders of DQ-7.
    /// </summary>
    private sealed class FailureCardView : SaidView
    {
        private readonly Border _card;
        private readonly ContentButton _retry;
        private readonly Button _providers = new() { Text = RunSentences.OpenProviders, VerticalOptions = LayoutOptions.Center };
        private readonly Button _agent = new() { Text = RunSentences.OpenTheAgent, VerticalOptions = LayoutOptions.Center };
        private readonly Button _stop = new() { Text = RunSentences.StopTheThread, VerticalOptions = LayoutOptions.Center };
        private FailureCardRow? _row;

        public FailureCardView()
        {
            // ThreadCards: the cross is named "Failed", as the States legend names it (DQ-34).
            StatusMark mark = new() { Kind = StatusMarkKind.Stopped, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(mark, "Failed");
            DesignId.SetId(mark, CardStoppedId);
            SelectableLabel title = Part(CardTexts.Title, Said(TextStyles.FailureTitle, "Color.TitleInk"));
            title.VerticalOptions = LayoutOptions.Center;
            SelectableLabel body = Part(CardTexts.Body, Said(TextStyles.ThreadText, "Color.TextPrimary"));

            Grid heading = new()
            {
                ColumnSpacing = Metrics.FailureCard.TitleGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            heading.Add(mark, 0, 0);
            heading.Add(title, 1, 0);

            _retry = PrimaryButton(RunSentences.Retry);
            foreach (Button button in new[] { _providers, _agent, _stop })
            {
                button.SetDynamicResource(StyleProperty, TextStyles.TextButton);
                ControlClasses.SetClass(button, ControlClasses.TextRaised);
            }

            DesignId.SetId(_stop, $"button:{RunSentences.StopTheThread}");
            DesignId.SetId(_agent, $"button:{RunSentences.OpenTheAgent}");
            HorizontalStackLayout buttons = new() { Spacing = Metrics.FailureCard.ButtonGap, Children = { _retry, _providers, _agent, _stop } };

            _card = new Border
            {
                StrokeThickness = Metrics.FailureCard.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.FailureCard.Radius },
                Padding = Metrics.FailureCard.Padding,
                Content = new VerticalStackLayout { Spacing = Metrics.FailureCard.Gap, Children = { heading, body, buttons } },
            };
            _card.SetDynamicResource(Border.StrokeProperty, "Color.Danger");
            AutomationProperties.SetIsInAccessibleTree(_card, true);
            SemanticProperties.SetDescription(_card, RunSentences.FailureTitle);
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

            FailureCardRow? row = _row = BindingContext as FailureCardRow;
            if (row is not null)
            {
                row.PropertyChanged += OnRowChanged;
            }

            SemanticProperties.SetDescription(_card, row?.AccessibleName ?? RunSentences.FailureTitle);
            _retry.IsVisible = row?.OffersRetry == true;
            _retry.IsEnabled = row?.IsRetryEnabled == true;
            _retry.Command = row?.RetryCommand;
            _providers.IsVisible = row?.OffersProviders == true;
            _providers.Command = row?.OpenProvidersCommand;
            _agent.IsVisible = row?.OffersAgent == true;
            _agent.Command = row?.OpenAgentCommand;
            _stop.Command = row?.StopCommand;
            Say(row);
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is not null && args.PropertyName == nameof(FailureCardRow.IsRetryEnabled))
            {
                _retry.IsEnabled = _row.IsRetryEnabled;
            }
        }
    }
}
