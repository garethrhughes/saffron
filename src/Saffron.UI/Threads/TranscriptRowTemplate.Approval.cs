using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>The row view slice 2b adds: the approval card (feature 0003, section 6.2).</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of the card's needs-you diamond, compared with the WsApproval frame's fourth (section 6.2).</summary>
    public const string CardNeedsYouId = "span:card-needs-you";

    /// <summary>The design id of the rule line's shield (ThreadCards, DQ-36).</summary>
    public const string RuleShieldId = "svg:rule-shield";

    /// <summary>The line under a run step's command that says where it came from (infosec L-1; PLACEHOLDER, DQ-187).</summary>
    public const string CardSourceId = "span:card-source";

    /// <summary>Feature 0024, infosec M-1: Saffron's own lead sentence on a network card.</summary>
    public const string CardLeadId = "span:card-lead";

    /// <summary>Feature 0024, infosec M-1: the agent's words on the card.</summary>
    public const string CardReasonId = "span:card-reason";

    /// <summary>Feature 0031, AC-3: the line saying which thread allowance "Allow for this thread" gives.</summary>
    public const string CardAllowanceId = "span:card-allowance";

    /// <summary>The design ids of why the card is the user's where a model answers for them, its words, and what it refused (feature 0046).</summary>
    public const string CardAnswerId = "span:card-answer";
    public const string CardAnswerReasonId = "span:card-answer-reason";
    public const string CardRefusalsId = "div:card-refusals";

    /// <summary>Feature 0031, round 2 (infosec L-4): the line naming the folder the command starts in.</summary>
    public const string CardStartFolderId = "span:card-start-folder";
    public const string CardUnderCommandId = "div:card-under-command";
    public const string CardCommitNoteId = "span:card-commit-note";

    /// <summary>
    /// A primary button whose face is one label on the primary fill: Retry (ThreadCards) and Allow once
    /// (WsApproval), both radius 8, padding 7 by 12, 13px semibold. With a spinner, it sits hidden before the label
    /// until the button is the one pressed (DQ-46).
    /// </summary>
    private static ContentButton PrimaryButton(string text, ActivityIndicator? spinner = null)
    {
        Label label = new() { Text = text, VerticalOptions = LayoutOptions.Center };
        label.SetDynamicResource(VisualElement.StyleProperty, TextStyles.BodySemibold);
        label.SetDynamicResource(Label.TextColorProperty, "Color.PrimaryFg");
        spinner?.SetDynamicResource(ActivityIndicator.ColorProperty, "Color.PrimaryFg");
        Border face = new()
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.FailureCard.PrimaryRadius },
            Padding = Metrics.FailureCard.PrimaryPadding,
            Content = spinner is null ? label : WithSpinner(spinner, label),
        };
        face.SetDynamicResource(VisualElement.BackgroundColorProperty, "Color.Primary");
        ContentButton button = new() { Variant = ButtonVariant.Primary, VerticalOptions = LayoutOptions.Center, Content = face };
        SemanticProperties.SetDescription(button, text);
        DesignId.SetId(button, $"button:{text}");
        return button;
    }

    /// <summary>The 12px spinner a pressed button shows before its label (ThreadCards, DQ-46); hidden until then.</summary>
    private static ActivityIndicator Spinner() => new()
    {
        WidthRequest = Metrics.ApprovalCard.SpinnerSize,
        HeightRequest = Metrics.ApprovalCard.SpinnerSize,
        VerticalOptions = LayoutOptions.Center,
        IsVisible = false,
        IsRunning = false,
        InputTransparent = true,
    };

    private static HorizontalStackLayout WithSpinner(ActivityIndicator spinner, Label label) =>
        new() { Spacing = Metrics.ApprovalCard.SpinnerGap, Children = { spinner, label } };

    /// <summary>
    /// Approve and Stop (ThreadCards): a 1px clear border (drawn as 1 more padding), padding 6 by 12, 13px medium, on
    /// <paramref name="fill"/> or none.
    /// </summary>
    private static ContentButton BorderlessButton(string text, ActivityIndicator spinner, ButtonVariant variant, string ink, string? fill)
    {
        Label label = new() { Text = text, VerticalOptions = LayoutOptions.Center };
        label.SetDynamicResource(VisualElement.StyleProperty, TextStyles.BodyMedium);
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
            face.SetDynamicResource(VisualElement.BackgroundColorProperty, fill);
        }

        ContentButton button = new() { Variant = variant, VerticalOptions = LayoutOptions.Center, Content = face };
        SemanticProperties.SetDescription(button, text);
        DesignId.SetId(button, $"button:{text}");
        return button;
    }

    /// <summary>A text whose first letters, up to <paramref name="at"/>, have one ink and the rest another; null is the label's own.</summary>
    private static void ShowInTwoInks(Label label, string text, int at, string? first, string? rest)
    {
        if (at <= 0 || at >= text.Length)
        {
            label.FormattedText = null;
            label.Text = text;
            return;
        }

        FormattedString words = new();
        foreach ((string part, string? ink) in ((string, string?)[])[(text[..at], first), (text[at..], rest)])
        {
            Span span = new() { Text = part };
            if (ink is not null)
            {
                span.SetDynamicResource(Span.TextColorProperty, ink);
            }

            words.Spans.Add(span);
        }

        label.FormattedText = words;
    }

    /// <summary>
    /// The approval card (ThreadCards and WsApproval): the diamond and title, the command in its box, the agent's reason,
    /// the rule on its own line with a shield (DQ-36), then Allow once, Always allow this exact command (when offered) or, for
    /// a command that asks for the network (feature 0024, AC-3; DQ-232), Run without network, Allow with network,
    /// Deny and, at the right, "The agent is paused" or how many more requests wait (DQ-38). It is a group named by its
    /// title. It never takes focus by itself (D-19): Tab reaches the card, then its buttons in the order drawn, and nothing answers from
    /// the keyboard but a focused button. Once answered, every button is disabled and the pressed one spins (DQ-46).
    /// </summary>
    private sealed class ApprovalCardView : SaidView, IWatchesTheView, IFitsTheView
    {
        private readonly Border _card;
        private readonly Border _commandBox;
        private readonly ActivityIndicator _allowOnceSpinner = Spinner();
        private readonly ActivityIndicator _alwaysAllowSpinner = Spinner();
        private readonly ActivityIndicator _denySpinner = Spinner();
        private readonly ContentButton _allowOnce;
        private readonly ContentButton _alwaysAllow;

        // Feature 0023, AC-11 (DQ-230): the same answer, named for a project's command, in the same look.
        private readonly ActivityIndicator _forThreadSpinner = Spinner();
        private readonly ContentButton _forThread;
        private readonly ContentButton _deny;

        // Feature 0031, AC-3 (PLACEHOLDER placement): a thread allowance, in the look of Always allow, with the line naming it.
        private readonly ActivityIndicator _allowanceSpinner = Spinner();
        private readonly ContentButton _allowance;

        // Feature 0047, items 5 and 6: what a connection's card asks to use, and its two lasting answers. Made for the first such card.
        private ConnectionAskPart? _connection;
        private readonly ContentView _connectionPlace = new() { IsVisible = false };
        private readonly Grid _ruleLine;

        // Where the command starts and, on a network card, the note on the last commit (DQ-513).
        private readonly SelectableLabel _startFolder;
        private readonly WrapRow _underCommand;

        // Allow once beside anything to read first: never filled (review 0003, answer 2). Made for the first card that has it.
        private readonly ActivityIndicator _unfilledSpinner = Spinner();
        private ContentButton? _unfilledAllowOnce;
        private readonly ActivityIndicator _acceptToolSpinner = Spinner();
        private readonly ContentButton _acceptTool;
        private readonly ActivityIndicator _toolInThreadSpinner = Spinner();
        private readonly ContentButton _toolInThread;

        // DQ-232 (CommandCards): a network card's choices: no button is filled, the safer comes first, and its Deny is a ghost.
        private readonly ActivityIndicator _withNetworkSpinner = Spinner();
        private readonly ContentButton _withNetwork;
        private readonly ActivityIndicator _withoutNetworkSpinner = Spinner();
        private readonly ContentButton _withoutNetwork;
        private readonly ActivityIndicator _denyNetworkSpinner = Spinner();
        private ContentButton? _denyNetwork;

        // The agent's words, behind a rule on a network card; and what the network reaches. Made, with its Deny, for the first such card.
        private readonly Grid _said;
        private readonly SelectableLabel _body;
        private readonly BoxView _saidRule = new() { InputTransparent = true, IsVisible = false };
        private readonly ContentView _reachPlace = new() { IsVisible = false };
        private NetworkReachPart? _reach;
        private readonly ContentView _linesPlace = new() { IsVisible = false };
        private CheckLinesPart? _checkLines;
        private readonly ContentView _answerPlace = new() { IsVisible = false };
        private AnswerPart? _answer;
        private readonly List<ContentButton> _allowing;
        private readonly WrapRow _buttons;
        private readonly CardWatch _watch;
        private readonly LengthLines _length;
        private ApprovalCardRow? _row;

        public ApprovalCardView()
        {
            StatusMark mark = new() { Kind = StatusMarkKind.NeedsYou, Margin = Metrics.ApprovalCard.MarkMargin, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(mark, "Needs you");
            DesignId.SetId(mark, CardNeedsYouId);
            SelectableLabel title = Part(CardTexts.Title, Said(TextStyles.FailureTitle, "Color.TitleInk"));
            title.VerticalOptions = LayoutOptions.Center;
            title.LineBreakMode = LineBreakMode.CharacterWrap;
            title.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
            DesignId.SetId(title, CardTitleId);
            Grid heading = new()
            {
                ColumnSpacing = Metrics.ApprovalCard.TitleGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            heading.Add(mark, 0, 0);
            heading.Add(title, 1, 0);

            _commandBox = OutsideText(Drawn(CardTexts.Command, new SelectableLabel { LineBreakMode = LineBreakMode.CharacterWrap, StyleClass = [ControlClasses.NoHyphens] }));
            // Infosec L-1: a run step's source, in the rule line's caption style, over the command (CommandCards, DQ-238).
            SelectableLabel source = Part(CardTexts.Source, Said(TextStyles.CaptionWrap, "Color.TextSecondary"));
            DesignId.SetId(source, CardSourceId);

            _body = Part(CardTexts.Reason, Said(TextStyles.ThreadText, "Color.TextPrimary"));
            DesignId.SetId(_body, CardReasonId);
            _saidRule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
            _said = new Grid { ColumnSpacing = 0, ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)] };
            _saidRule.WidthRequest = Metrics.ApprovalCard.SaidRule;
            _saidRule.Margin = new Thickness(0, 0, Metrics.ApprovalCard.SaidGap, 0);
            _said.Add(_saidRule, 0, 0);
            _said.Add(_body, 1, 0);

            // Feature 0024, infosec M-1 (DQ-232): Saffron's own sentence, in the card's heading weight, so the
            // agent's words under it never read as Saffron's.
            SelectableLabel lead = Part(CardTexts.Lead, Said(TextStyles.BodySemiboldWrap, "Color.TitleInk"));
            DesignId.SetId(lead, CardLeadId);

            // DQ-36: the rule on its own 12px line, after a 12px shield, in secondary ink.
            SelectableLabel rule = Drawn(CardTexts.Rule, Said(TextStyles.CaptionWrap, "Color.TextSecondary"));
            rule.VerticalOptions = LayoutOptions.Center;
            Microsoft.Maui.Controls.Shapes.Path shield = TranscriptIcon(IconPaths.Shield, Metrics.ApprovalCard.RuleIconSize, Metrics.ApprovalCard.RuleIconStroke, "Color.TextSecondary");
            DesignId.SetId(shield, RuleShieldId);
            _ruleLine = new Grid
            {
                ColumnSpacing = Metrics.ApprovalCard.RuleGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            _ruleLine.Add(shield, 0, 0);
            _ruleLine.Add(rule, 1, 0);

            _allowOnce = PrimaryButton(RunSentences.AllowOnce, _allowOnceSpinner);
            _alwaysAllow = RaisedButton(RunSentences.AlwaysAllowExact, _alwaysAllowSpinner);
            _forThread = RaisedButton(RunSentences.AllowForThread, _forThreadSpinner);
            _allowance = RaisedButton(RunSentences.AllowForThread, _allowanceSpinner);

            // Feature 0031, AC-3: in the rule line's caption style, under it.
            SelectableLabel allowanceNote = Part(CardTexts.Allowance, Said(TextStyles.CaptionWrap, "Color.TextSecondary"));
            DesignId.SetId(allowanceNote, CardAllowanceId);

            // Feature 0031, round 2 (infosec L-4; PLACEHOLDER placement): where the command starts, under the command, when not the working folder.
            _startFolder = Drawn(CardTexts.StartFolder, Said(TextStyles.CaptionWrap, "Color.TextSecondary"));
            DesignId.SetId(_startFolder, CardStartFolderId);
            SelectableLabel commitNote = Part(CardTexts.CommitNote, Said(TextStyles.CaptionWrap, "Color.TextSecondary"));
            DesignId.SetId(commitNote, CardCommitNoteId);
            _underCommand = new WrapRow { Spacing = Metrics.ApprovalCard.UnderCommandGap, Children = { _startFolder, commitNote } };
            DesignId.SetId(_underCommand, CardUnderCommandId);
            _acceptTool = RaisedButton(RunSentences.AllowToolFromNowOn, _acceptToolSpinner);
            _toolInThread = RaisedButton(RunSentences.AllowToolInThread, _toolInThreadSpinner);
            SemanticProperties.SetHint(_acceptTool, $"{RunSentences.AllowToolFromNowOn} {RunSentences.ToolFromNowOnGives}");
            SemanticProperties.SetHint(_toolInThread, $"{RunSentences.AllowToolInThread} {RunSentences.ToolInThreadGives}");

            // Names and paths among them: a hyphen where one wraps would read as part of it.
            allowanceNote.StyleClass = _startFolder.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
            _deny = RaisedButton(RunSentences.Deny, _denySpinner);
            _withNetwork = RaisedButton(RunSentences.AllowWithNetwork, _withNetworkSpinner);
            _withoutNetwork = RaisedButton(RunSentences.RunWithoutNetwork, _withoutNetworkSpinner);

            SelectableLabel filler = Drawn(CardTexts.Paused, Said(TextStyles.Caption, "Color.TextSecondary"));
            filler.HorizontalTextAlignment = TextAlignment.End;
            filler.VerticalOptions = LayoutOptions.Center;
            _buttons = new()
            {
                Spacing = Metrics.ApprovalCard.ButtonGap,
                FillerMinWidth = Metrics.ApprovalCard.PausedMinWidth,
                Children = { _allowOnce, _withoutNetwork, _withNetwork, _alwaysAllow, _forThread, _acceptTool, _toolInThread, _allowance, _deny, filler },
            };

            _allowing = [_allowOnce, _alwaysAllow, _forThread, _acceptTool, _toolInThread, _allowance, _withNetwork, _withoutNetwork];

            _watch = new CardWatch(this, _buttons);
            _allowing.ForEach(_watch.ShowsCard);

            _card = new StopWithOthers();
            _length = new LengthLines(Drawn);
            _card.StrokeThickness = Metrics.ApprovalCard.Border;
            _card.StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.Radius };
            _card.Padding = Metrics.ApprovalCard.Padding;
            VerticalStackLayout parts = new() { Spacing = Metrics.ApprovalCard.Gap };
            foreach (View part in (View[])[heading, _connectionPlace, source, _commandBox, _linesPlace, _underCommand, lead, _said, _reachPlace, _ruleLine, allowanceNote, _answerPlace, _length, _buttons])
            {
                parts.Add(part);
            }

            _card.Content = parts;
            _card.SetDynamicResource(Border.StrokeProperty, "Color.Accent");
            AutomationProperties.SetIsInAccessibleTree(_card, true);
            SemanticProperties.SetDescription(_card, RunSentences.ApprovalTitle);
            TakeTheKeyboard(_card);
            Padding = Metrics.Transcript.RowPadding;
            Content = _card;
        }

        public void InView((double Top, double Bottom) view, bool scrolled, bool settling)
        {
            _watch.InView(view, scrolled, settling);
            if (_row is { } row && VirtualList.Around(this) is { Height: > 0 } list && _length.MayNotFit(list.Height) != row.MayNotFit)
            {
                row.HeightChanged?.Invoke();
            }
        }

        public void Fit(double width, double listHeight)
        {
            if (_row is { } row)
            {
                row.MayNotFit = _length.MayNotFit(this, row.LengthOfText, row.ServerLength, width, listHeight, Boxes.OfType<ReadBox>());
            }
        }

        /// <summary>
        /// The card takes the keyboard itself, before its buttons, and answers nothing with it: where "Waiting for you" sends it (feature 0044, AC-3). It has keys, though it
        /// uses none, so that the list keeps the row while it has the focus.
        /// </summary>
        public static void TakeTheKeyboard(Border card)
        {
            KeyboardStop.SetIsRead(card, true);
            KeyboardStop.SetKeys(card, static _ => false);
        }

        public override IEnumerable<ISelectionBox> Boxes => _connection is { } connection && _row is { Card.Connection: not null } ? connection.Boxes.Where(box => box.IsVisible) : [];

        /// <summary>The box a command, an input or a server's description is in: text that is not Saffron's.</summary>
        public static Border OutsideText(SelectableLabel text)
        {
            text.SetDynamicResource(StyleProperty, TextStyles.CommandBox);
            text.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            Border box = new()
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.CommandRadius },
                Padding = Metrics.ApprovalCard.CommandPadding,
                Content = text,
            };
            box.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
            AutomationProperties.SetIsInAccessibleTree(box, true);
            return box;
        }

        /// <summary>Always allow and Deny (WsApproval line 100): 1px border, radius 8, the raised surface, padding 6 by 12.</summary>
        public static ContentButton RaisedButton(string text, ActivityIndicator spinner)
        {
            Label label = new() { Text = text, VerticalOptions = LayoutOptions.Center };
            label.SetDynamicResource(StyleProperty, TextStyles.BodyMedium);
            label.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
            spinner.SetDynamicResource(ActivityIndicator.ColorProperty, "Color.TitleInk");
            Border face = new()
            {
                StrokeThickness = Metrics.ApprovalCard.RaisedBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.RaisedRadius },
                Padding = Metrics.ApprovalCard.RaisedPadding,
                Content = WithSpinner(spinner, label),
            };
            face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            face.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
            ContentButton button = new() { Variant = ButtonVariant.Raised, VerticalOptions = LayoutOptions.Center, Content = face };
            SemanticProperties.SetDescription(button, text);
            DesignId.SetId(button, $"button:{text}");
            return button;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
                _watch.Unfollow();
            }

            ApprovalCardRow? row = _row = BindingContext as ApprovalCardRow;
            if (row is null)
            {
                Say(null);
                return;
            }

            row.PropertyChanged += OnRowChanged;

            // Infosec L-1: the card has just moved under the pointer; a press aimed at what was there is ignored for a while.
            row.Arm();
            Prepare(row);
            _watch.Follow(row.Sight, row.Presses, row.Restart);
            foreach (ContentButton button in _allowing)
            {
                button.AcceptsPointerPress = row.AcceptsPointerPress;
                button.AcceptsKeyPress = _watch.InView(button, row.AcceptsKeyPress);
                button.FocusGiven = row.Restart;
            }

            foreach (ContentButton deny in new[] { _deny, _denyNetwork }.OfType<ContentButton>())
            {
                deny.AcceptsPointerPress = row.AcceptsPointerPress;
                deny.AcceptsKeyPress = row.AcceptsKeyPress;
                deny.FocusGiven = row.Restart;
                deny.Command = row.DenyCommand;
            }

            _deny.IsVisible = !row.OffersNetwork;
            _denyNetwork?.IsVisible = row.OffersNetwork;

            SemanticProperties.SetDescription(_card, row.AccessibleName);
            _connection?.Show(row);
            _reach?.Show(row);
            _answer?.Show(row);
            _answerPlace.IsVisible = row.AnswerSentence.Length > 0;
            _connectionPlace.IsVisible = row.Card.Connection is not null;
            _commandBox.IsVisible = row.Card.Connection is null && !row.HasLines;
            _linesPlace.IsVisible = row.HasLines;
            _checkLines?.Show(row);
            SemanticProperties.SetDescription(_commandBox, row.CommandName);
            _body.SetDynamicResource(StyleProperty, row.OffersNetwork ? TextStyles.BodyWrap : TextStyles.ThreadText);
            ShowInTwoInks(_body, row.Body, row.OffersNetwork && row.HasBody ? RunSentences.AgentSays.TrimEnd().Length : 0, "Color.TextSecondary", null);
            _startFolder.SetDynamicResource(StyleProperty, row.OffersNetwork ? TextStyles.CaptionWrap : TextStyles.Mono12Wrap);
            ShowInTwoInks(_startFolder, row.StartFolderLine, row.OffersNetwork ? RunSentences.In.Length : 0, null, null);
            if (row.OffersNetwork && _startFolder.FormattedText is { } starts)
            {
                starts.Spans[^1].FontFamily = Fonts.GeistMono400;
            }

            _startFolder.IsVisible = row.StartFolderLine.Length > 0;
            _underCommand.IsVisible = row.StartFolderLine.Length > 0 || row.CommitNote.Length > 0;
            _saidRule.IsVisible = row.OffersNetwork;
            _said.IsVisible = row.HasBody;
            _reachPlace.IsVisible = row.OffersNetwork;
            _ruleLine.IsVisible = row.RuleSentence.Length > 0;
            _alwaysAllow.IsVisible = row.OffersAlwaysAllow && !row.OffersForThread;
            _forThread.IsVisible = row.OffersForThread;
            _forThread.Command = row.AlwaysAllowCommand;
            _allowance.IsVisible = row.OffersAllowance;
            _allowance.Command = row.AllowForThreadCommand;
            _acceptTool.IsVisible = row.OffersAcceptTool;
            _acceptTool.Command = row.AlwaysAllowCommand;
            _toolInThread.IsVisible = row.OffersToolInThread;
            _toolInThread.Command = row.AllowForThreadCommand;
            _allowOnce.IsVisible = !row.OffersNetwork && row.IsPlain;
            if (_unfilledAllowOnce is not null)
            {
                _unfilledAllowOnce.IsVisible = !row.IsPlain;
                _unfilledAllowOnce.Command = row.AllowOnceCommand;
            }

            _withNetwork.IsVisible = row.OffersNetwork;
            _withoutNetwork.IsVisible = row.OffersNetwork;
            _withNetwork.Command = row.AllowWithNetworkCommand;
            _withoutNetwork.Command = row.AllowOnceCommand;
            _allowOnce.Command = row.AllowOnceCommand;
            _alwaysAllow.Command = row.AlwaysAllowCommand;
            ShowPending(row);
            SemanticProperties.SetHint(_allowance, row.AllowanceSentence);
            _length.Show(row.Length, row.ServerLength);
            Say(row);
        }

        // What only a connection's card has, before it is followed or drawn.
        private void Prepare(ApprovalCardRow row)
        {
            if (row.Card.Connection is not null && _connection is null)
            {
                _connectionPlace.Content = _connection = new ConnectionAskPart(Part, Drawn);
            }

            if (row.OffersNetwork && _reach is null)
            {
                _reachPlace.Content = _reach = new NetworkReachPart(Drawn, DrawnReaches);
                _denyNetwork = BorderlessButton(RunSentences.Deny, _denyNetworkSpinner, ButtonVariant.CardGhost, "Color.TitleInk", fill: null);
                _buttons.Insert(_buttons.IndexOf(_deny) + 1, _denyNetwork);
            }

            if (row.HasLines && _checkLines is null)
            {
                _linesPlace.Content = _checkLines = new CheckLinesPart(Drawn, DrawnLines);
            }

            if (row.AnswerSentence.Length > 0 && _answer is null)
            {
                _answerPlace.Content = _answer = new AnswerPart(Drawn, DrawnRefusals);
            }

            if (!row.IsPlain && _unfilledAllowOnce is null)
            {
                _unfilledAllowOnce = RaisedButton(RunSentences.AllowOnce, _unfilledSpinner);
                _buttons.Insert(_buttons.IndexOf(_allowOnce) + 1, _unfilledAllowOnce);
                _allowing.Add(_unfilledAllowOnce);
                _watch.ShowsCard(_unfilledAllowOnce);
            }
        }

        private void ShowPending(ApprovalCardRow row)
        {
            bool allows = row.IsPending;
            _allowOnce.IsEnabled = allows && !row.OffersNetwork;
            _unfilledAllowOnce?.IsEnabled = allows;
            _alwaysAllow.IsEnabled = allows && row.OffersAlwaysAllow;
            _forThread.IsEnabled = allows && row.OffersForThread;
            _allowance.IsEnabled = allows && row.OffersAllowance;
            _acceptTool.IsEnabled = allows && row.OffersAcceptTool;
            _toolInThread.IsEnabled = allows && row.OffersToolInThread;
            _withNetwork.IsEnabled = allows && row.OffersNetwork;
            _withoutNetwork.IsEnabled = allows && row.OffersNetwork;
            _deny.IsEnabled = row.IsPending;
            _denyNetwork?.IsEnabled = row.IsPending;
            Spin(_allowOnceSpinner, row.Pressed == ApprovalAnswer.AllowOnce && !row.OffersNetwork && row.IsPlain);
            Spin(_unfilledSpinner, row.Pressed == ApprovalAnswer.AllowOnce && !row.OffersNetwork && !row.IsPlain);
            Spin(_withoutNetworkSpinner, row.Pressed == ApprovalAnswer.AllowOnce && row.OffersNetwork);
            Spin(_withNetworkSpinner, row.Pressed == ApprovalAnswer.AllowWithNetwork);
            Spin(_alwaysAllowSpinner, row.Pressed == ApprovalAnswer.AlwaysAllow && !row.OffersForThread && !row.OffersAcceptTool);
            Spin(_acceptToolSpinner, row.Pressed == ApprovalAnswer.AlwaysAllow && row.OffersAcceptTool);
            Spin(_toolInThreadSpinner, row.Pressed == ApprovalAnswer.AllowForThread && row.OffersToolInThread);
            Spin(_forThreadSpinner, row.Pressed == ApprovalAnswer.AlwaysAllow && row.OffersForThread);
            Spin(_allowanceSpinner, row.Pressed == ApprovalAnswer.AllowForThread && !row.OffersToolInThread);
            Spin(_denySpinner, row.Pressed == ApprovalAnswer.Deny && !row.OffersNetwork);
            Spin(_denyNetworkSpinner, row.Pressed == ApprovalAnswer.Deny && row.OffersNetwork);
        }

        private static void Spin(ActivityIndicator spinner, bool pressed)
        {
            spinner.IsVisible = pressed;
            spinner.IsRunning = pressed;
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_row is not null && args.PropertyName is nameof(ApprovalCardRow.IsPending) or nameof(ApprovalCardRow.Pressed))
            {
                ShowPending(_row);
            }
            else if (_row is not null && args.PropertyName == nameof(ApprovalCardRow.ShowsAllowedBefore))
            {
                _checkLines?.Show(_row);
                Say(_row);

                // The buttons have moved: a press meant for what was there is not theirs.
                _row.Restart();
                _row.HeightChanged?.Invoke();
            }
        }
    }
}
