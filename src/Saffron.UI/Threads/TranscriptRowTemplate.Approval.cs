using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;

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

    /// <summary>Feature 0031, round 2 (infosec L-4): the line naming the folder the command starts in.</summary>
    public const string CardStartFolderId = "span:card-start-folder";

    /// <summary>Feature 0039, AC-7: the connection and the tool the card asks about.</summary>
    public const string CardConnectionId = "span:card-connection";

    /// <summary>Feature 0039, security M-1: Saffron's line over the server's description, its box, and the line under one that was cut.</summary>
    public const string CardDescriptionLeadId = "span:card-description-lead";

    /// <inheritdoc cref="CardDescriptionLeadId"/>
    public const string CardDescriptionId = "div:card-description";

    /// <inheritdoc cref="CardDescriptionLeadId"/>
    public const string CardDescriptionCutId = "span:card-description-cut";

    /// <summary>Feature 0039, security M-1: Saffron's line over what the tool takes now, and its box.</summary>
    public const string CardTakesLeadId = "span:card-takes-lead";

    /// <inheritdoc cref="CardTakesLeadId"/>
    public const string CardTakesId = "div:card-takes";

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
    /// The approval card (ThreadCards and WsApproval): the diamond and title, the command in its box, the agent's reason,
    /// the rule on its own line with a shield (DQ-36), then Allow once, Always allow this exact command (when offered) or, for
    /// a command that asks for the network (feature 0024, AC-3), Allow with network, Run without network,
    /// Deny and, at the right, "The agent is paused" or how many more requests wait (DQ-38). It is a group named by its
    /// title. It never takes focus by itself (D-19): Tab reaches the card, then its buttons in the order drawn, and nothing answers from
    /// the keyboard but a focused button. Once answered, every button is disabled and the pressed one spins (DQ-46).
    /// </summary>
    private sealed class ApprovalCardView : ContentView, IWatchesTheView
    {
        private readonly Border _card;
        private readonly Label _title = new();
        private readonly Border _commandBox;
        private readonly SelectableLabel _command = new() { LineBreakMode = LineBreakMode.CharacterWrap };
        private readonly Label _source = new();
        private readonly Label _lead = new();
        private readonly Label _body = new();
        private readonly Label _rule = new() { VerticalOptions = LayoutOptions.Center };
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
        private readonly Label _allowanceNote = new();

        // Feature 0039, AC-7, AC-8 and AC-10 (PLACEHOLDER placement): what the card asks to use, over its input, and its two lasting answers.
        private readonly Label _connection = new() { TextType = TextType.Text };
        private readonly Label _descriptionLead = new();
        private readonly Border _descriptionBox;
        private readonly SelectableLabel _description = new() { LineBreakMode = LineBreakMode.CharacterWrap };
        private readonly Label _descriptionCut = new() { Text = RunSentences.DescriptionCut };
        private readonly Label _takesLead = new() { Text = RunSentences.ServerTakes };
        private readonly Border _takesBox;
        private readonly SelectableLabel _takes = new() { LineBreakMode = LineBreakMode.CharacterWrap };
        private readonly ActivityIndicator _acceptToolSpinner = Spinner();
        private readonly ContentButton _acceptTool;
        private readonly ActivityIndicator _toolInThreadSpinner = Spinner();
        private readonly ContentButton _toolInThread;

        // Feature 0031, round 2 (infosec L-4; PLACEHOLDER placement): where the command starts, under the command, when not the working folder.
        private readonly Label _startFolder = new();

        // Feature 0024, AC-3 (DQ-232): a network card's choices. "Allow with network" in the raised look, so it does not read as
        // the default; "Run without network" in the primary look, as Allow once; each answers as its words say.
        private readonly ActivityIndicator _withNetworkSpinner = Spinner();
        private readonly ContentButton _withNetwork;
        private readonly ActivityIndicator _withoutNetworkSpinner = Spinner();
        private readonly ContentButton _withoutNetwork;
        private readonly Label _filler = new() { HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        private readonly ContentButton[] _allowing;
        private readonly CardWatch _watch;
        private readonly HeldLine _held;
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

            _commandBox = OutsideText(_command);
            _descriptionBox = OutsideText(_description);
            DesignId.SetId(_descriptionBox, CardDescriptionId);
            _takesBox = OutsideText(_takes);
            DesignId.SetId(_takesBox, CardTakesId);
            foreach ((Label line, string id) in new[] { (_descriptionLead, CardDescriptionLeadId), (_descriptionCut, CardDescriptionCutId), (_takesLead, CardTakesLeadId) })
            {
                line.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
                line.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
                DesignId.SetId(line, id);
            }

            // Infosec L-1: a run step's source, in the rule line's caption style, under the command (PLACEHOLDER, DQ-187).
            _source.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            _source.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _source.IsVisible = false;
            DesignId.SetId(_source, CardSourceId);

            _body.SetDynamicResource(StyleProperty, TextStyles.ThreadText);
            _body.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            DesignId.SetId(_body, CardReasonId);

            // Feature 0024, infosec M-1 (PLACEHOLDER, DQ-232): Saffron's own sentence, in the card's heading weight, so the
            // agent's words under it never read as Saffron's.
            _lead.SetDynamicResource(StyleProperty, TextStyles.BodySemibold);
            _lead.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            _lead.IsVisible = false;
            DesignId.SetId(_lead, CardLeadId);

            // DQ-36: the rule on its own 12px line, after a 12px shield, in secondary ink.
            _rule.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            _rule.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Microsoft.Maui.Controls.Shapes.Path shield = TranscriptIcon(IconPaths.Shield, Metrics.ApprovalCard.RuleIconSize, Metrics.ApprovalCard.RuleIconStroke, "Color.TextSecondary");
            DesignId.SetId(shield, RuleShieldId);
            Grid ruleLine = new()
            {
                ColumnSpacing = Metrics.ApprovalCard.RuleGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            };
            ruleLine.Add(shield, 0, 0);
            ruleLine.Add(_rule, 1, 0);

            _allowOnce = PrimaryButton(RunSentences.AllowOnce, _allowOnceSpinner);
            _alwaysAllow = RaisedButton(RunSentences.AlwaysAllowExact, _alwaysAllowSpinner);
            _forThread = RaisedButton(RunSentences.AllowForThread, _forThreadSpinner);
            _allowance = RaisedButton(RunSentences.AllowForThread, _allowanceSpinner);

            // Feature 0031, AC-3: in the rule line's caption style, under it.
            _allowanceNote.SetDynamicResource(StyleProperty, TextStyles.CaptionWrap);
            _allowanceNote.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _allowanceNote.IsVisible = false;
            DesignId.SetId(_allowanceNote, CardAllowanceId);
            _startFolder.SetDynamicResource(StyleProperty, TextStyles.Mono12Wrap);
            _startFolder.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            _startFolder.IsVisible = false;
            DesignId.SetId(_startFolder, CardStartFolderId);
            _acceptTool = RaisedButton(RunSentences.AllowToolFromNowOn, _acceptToolSpinner);
            _toolInThread = RaisedButton(RunSentences.AllowToolInThread, _toolInThreadSpinner);
            _connection.SetDynamicResource(StyleProperty, TextStyles.Mono12Wrap);
            _connection.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
            _connection.IsVisible = false;
            DesignId.SetId(_connection, CardConnectionId);

            // Names and paths among them: a hyphen where one wraps would read as part of it.
            _connection.StyleClass = _allowanceNote.StyleClass = _startFolder.StyleClass = [ControlClasses.NoHyphens];
            _deny = RaisedButton(RunSentences.Deny, _denySpinner);
            _withNetwork = RaisedButton(RunSentences.AllowWithNetwork, _withNetworkSpinner);
            _withoutNetwork = PrimaryButton(RunSentences.RunWithoutNetwork, _withoutNetworkSpinner);

            _filler.SetDynamicResource(StyleProperty, TextStyles.Caption);
            _filler.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            WrapRow buttons = new()
            {
                Spacing = Metrics.ApprovalCard.ButtonGap,
                FillerMinWidth = Metrics.ApprovalCard.PausedMinWidth,
                Children = { _withNetwork, _allowOnce, _withoutNetwork, _alwaysAllow, _forThread, _acceptTool, _toolInThread, _allowance, _deny, _filler },
            };

            _allowing = [_allowOnce, _alwaysAllow, _forThread, _acceptTool, _toolInThread, _allowance, _withNetwork, _withoutNetwork];
            _watch = new CardWatch(this, [_connection, _commandBox, _descriptionLead, _descriptionBox, _descriptionCut, _takesLead, _takesBox, _startFolder, _source, _lead, _body, ruleLine, _allowanceNote], buttons);

            _card = new Border();
            _held = new HeldLine(this, _watch, _card);
            _card.StrokeThickness = Metrics.ApprovalCard.Border;
            _card.StrokeShape = new RoundRectangle { CornerRadius = Metrics.ApprovalCard.Radius };
            _card.Padding = Metrics.ApprovalCard.Padding;
            _card.Content = new VerticalStackLayout
            {
                Spacing = Metrics.ApprovalCard.Gap,
                Children = { heading, _connection, _commandBox, _descriptionLead, _descriptionBox, _descriptionCut, _takesLead, _takesBox, _startFolder, _source, _lead, _body, ruleLine, _allowanceNote, _held, buttons },
            };
            _card.SetDynamicResource(Border.StrokeProperty, "Color.Accent");
            AutomationProperties.SetIsInAccessibleTree(_card, true);
            SemanticProperties.SetDescription(_card, RunSentences.ApprovalTitle);
            TakeTheKeyboard(_card);
            Padding = Metrics.Transcript.RowPadding;
            Content = _card;
        }

        public void InView((double Top, double Bottom) view, bool scrolled, bool settling) => _watch.InView(view, scrolled, settling);

        /// <summary>
        /// The card takes the keyboard itself, before its buttons, and answers nothing with it: where "Waiting for you" sends it (feature 0044, AC-3). It has keys, though it
        /// uses none, so that the list keeps the row while it has the focus.
        /// </summary>
        public static void TakeTheKeyboard(Border card)
        {
            KeyboardStop.SetIsRead(card, true);
            KeyboardStop.SetKeys(card, static _ => false);
        }

        /// <summary>The most lines of a text that can be selected: with more, the window hangs for seconds when Tab reaches it.</summary>
        private const int SelectableLines = 2_000;

        private static void Show(SelectableLabel label, string text)
        {
            label.StyleClass = ApprovalCardRow.Lines(text) > SelectableLines ? [ControlClasses.NoHyphens, ControlClasses.NoSelection] : [ControlClasses.NoHyphens];
            label.Text = text;
            label.IsVisible = text.Length > 0;
        }

        /// <summary>The box a command, an input or a server's description is in: text that is not Saffron's.</summary>
        private static Border OutsideText(SelectableLabel text)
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
                _row.Sight.Changed -= OnSightChanged;
                _watch.Unfollow();
            }

            ApprovalCardRow? row = _row = BindingContext as ApprovalCardRow;
            if (row is null)
            {
                return;
            }

            row.Sight.Changed += OnSightChanged;

            row.PropertyChanged += OnRowChanged;

            // Infosec L-1: the card has just moved under the pointer; a press aimed at what was there is ignored for a while.
            row.Arm();
            _watch.Follow(row.Sight, holds: true, row.Presses, row.Time, row.Restart);
            foreach (ContentButton button in _allowing)
            {
                button.AcceptsPointerPress = row.AllowsPointerPress;
                button.AcceptsKeyPress = row.AllowsKeyPress;
                button.FocusGiven = row.Restart;
            }

            _deny.AcceptsPointerPress = row.AcceptsPointerPress;
            _deny.AcceptsKeyPress = row.AcceptsKeyPress;
            _deny.FocusGiven = row.Restart;

            _title.Text = row.Title;
            SemanticProperties.SetDescription(_card, row.AccessibleName);
            _connection.Text = row.ConnectionNames;
            _connection.IsVisible = row.ConnectionNames.Length > 0;
            Show(_command, row.Command);
            SemanticProperties.SetDescription(_commandBox, row.CommandName);
            _descriptionLead.Text = row.Description is { Length: 0 } ? RunSentences.ServerDescribesNothing : RunSentences.ServerDescribes;
            _descriptionLead.IsVisible = row.Description is not null;
            Show(_description, row.Description ?? string.Empty);
            _descriptionBox.IsVisible = row.Description is { Length: > 0 };
            SemanticProperties.SetDescription(_descriptionBox, RunSentences.DescriptionName(row.Description?.Length ?? 0));
            _descriptionCut.IsVisible = row.DescriptionIsCut;
            Show(_takes, row.Takes ?? string.Empty);
            _takesLead.IsVisible = _takesBox.IsVisible = row.Takes is not null;
            SemanticProperties.SetDescription(_takesBox, RunSentences.TakesName(row.Takes?.Length ?? 0));
            _source.Text = row.SourceSentence;
            _source.IsVisible = row.HasSource;
            _lead.Text = row.Lead;
            _lead.IsVisible = row.HasLead;
            _body.Text = row.Body;
            _body.IsVisible = row.HasBody;
            _rule.Text = row.RuleSentence;
            _alwaysAllow.IsVisible = row.OffersAlwaysAllow && !row.OffersForThread;
            _forThread.IsVisible = row.OffersForThread;
            _forThread.Command = row.AlwaysAllowCommand;
            _allowance.IsVisible = row.OffersAllowance;
            _allowance.Command = row.AllowForThreadCommand;
            _startFolder.Text = row.StartFolderLine;
            _startFolder.IsVisible = row.StartFolderLine.Length > 0;
            _allowanceNote.Text = row.Note;
            _allowanceNote.IsVisible = row.Note.Length > 0;
            _acceptTool.IsVisible = row.OffersAcceptTool;
            _acceptTool.Command = row.AlwaysAllowCommand;
            _toolInThread.IsVisible = row.OffersToolInThread;
            _toolInThread.Command = row.AllowForThreadCommand;
            _allowOnce.IsVisible = !row.OffersNetwork;
            _withNetwork.IsVisible = row.OffersNetwork;
            _withoutNetwork.IsVisible = row.OffersNetwork;
            _withNetwork.Command = row.AllowWithNetworkCommand;
            _withoutNetwork.Command = row.AllowOnceCommand;
            _allowOnce.Command = row.AllowOnceCommand;
            _alwaysAllow.Command = row.AlwaysAllowCommand;
            _deny.Command = row.DenyCommand;
            _filler.Text = row.FillerText;
            ShowPending(row);
            ShowHeld(row);
        }

        // What allows looks disabled and says why while a part of what it allows was never in view.
        private void ShowHeld(ApprovalCardRow row)
        {
            string? outOfView = row.Sight.IsHeld ? row.OutOfView : null;
            _held.Show(outOfView, row.IsPending);
            foreach (ContentButton button in _allowing)
            {
                SayHeld(button, outOfView, button == _acceptTool ? RunSentences.ToolFromNowOnGives : button == _toolInThread ? RunSentences.ToolInThreadGives : button == _allowance ? row.AllowanceSentence : null);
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
                // Seen whole: the wait begins now.
                row.Restart();
            }

            ShowPending(row);
            ShowHeld(row);
            row.HeightChanged?.Invoke();
        }

        private void ShowPending(ApprovalCardRow row)
        {
            bool allows = row.IsPending && !row.Sight.IsHeld;
            _allowOnce.IsEnabled = allows && !row.OffersNetwork;
            _alwaysAllow.IsEnabled = allows && row.OffersAlwaysAllow;
            _forThread.IsEnabled = allows && row.OffersForThread;
            _allowance.IsEnabled = allows && row.OffersAllowance;
            _acceptTool.IsEnabled = allows && row.OffersAcceptTool;
            _toolInThread.IsEnabled = allows && row.OffersToolInThread;
            _withNetwork.IsEnabled = allows && row.OffersNetwork;
            _withoutNetwork.IsEnabled = allows && row.OffersNetwork;
            _deny.IsEnabled = row.IsPending;
            Spin(_allowOnceSpinner, row.Pressed == ApprovalAnswer.AllowOnce && !row.OffersNetwork);
            Spin(_withoutNetworkSpinner, row.Pressed == ApprovalAnswer.AllowOnce && row.OffersNetwork);
            Spin(_withNetworkSpinner, row.Pressed == ApprovalAnswer.AllowWithNetwork);
            Spin(_alwaysAllowSpinner, row.Pressed == ApprovalAnswer.AlwaysAllow && !row.OffersForThread && !row.OffersAcceptTool);
            Spin(_acceptToolSpinner, row.Pressed == ApprovalAnswer.AlwaysAllow && row.OffersAcceptTool);
            Spin(_toolInThreadSpinner, row.Pressed == ApprovalAnswer.AllowForThread && row.OffersToolInThread);
            Spin(_forThreadSpinner, row.Pressed == ApprovalAnswer.AlwaysAllow && row.OffersForThread);
            Spin(_allowanceSpinner, row.Pressed == ApprovalAnswer.AllowForThread && !row.OffersToolInThread);
            Spin(_denySpinner, row.Pressed == ApprovalAnswer.Deny);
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
                ShowHeld(_row);
            }
        }
    }
}
