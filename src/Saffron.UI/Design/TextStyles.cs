using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Saffron.UI.Design;

/// <summary>
/// One text style exactly as a frame draws it: font alias, size in px, the CSS line-height number and the
/// CSS letter-spacing in em. <paramref name="SingleLine"/> styles never wrap.
/// </summary>
public sealed record TextStyleSpec(string Key, string FontAlias, double Size, double CssLineHeight, double TrackingEm = 0, bool SingleLine = true);

/// <summary>
/// How a platform's text engine differs from CSS. Corrections live here once, per platform, never per
/// component (proposal 0001, section 5).
/// </summary>
/// <param name="LineHeightBasisEm">
/// What the platform's line-height factor multiplies, in em of the font size. CSS multiplies the font size (1).
/// </param>
/// <param name="ExplicitSingleLineBox">
/// True when the platform rounds a label's height to whole pixels, so a single-line label must be given the
/// CSS line box (size x line-height) as an explicit height for rows to stack at the frame's fractional heights.
/// </param>
/// <param name="BoldAttributeForBoldWeight">
/// True when the alias of a weight-700 static file resolves to the regular face unless bold is also asked for.
/// </param>
public sealed record TextRendering(double LineHeightBasisEm, bool ExplicitSingleLineBox, bool BoldAttributeForBoldWeight)
{
    /// <summary>
    /// No correction: the CSS numbers are handed to MAUI as they are. Windows and Mac Catalyst use this until
    /// their fidelity pass (slice 9) measures what DirectWrite and Core Text need.
    /// </summary>
    public static TextRendering Standard { get; } = new(1, ExplicitSingleLineBox: false, BoldAttributeForBoldWeight: false);

    /// <summary>
    /// The GTK4 backend (Pango), measured in spike S1. Three backend gaps, each to delete when upstream closes it:
    /// Pango's line-height factor multiplies the font's own line height, not the font size (gap 5);
    /// GTK allocates whole-pixel label heights (gap 3);
    /// the alias of Geist-Bold.ttf resolves to Regular because the family is taken from name id 1 with no weight (gap 8).
    /// </summary>
    public static TextRendering Gtk4Pango { get; } = new(Fonts.NaturalLineHeightEm, ExplicitSingleLineBox: true, BoldAttributeForBoldWeight: true);
}

/// <summary>What a label is actually given on one platform.</summary>
public sealed record ResolvedTextStyle(
    string FontFamily,
    double FontSize,
    double LineHeight,
    double CharacterSpacing,
    double? HeightRequest,
    bool Bold,
    bool SingleLine);

/// <summary>
/// The named text styles of the shell, read from docs/design/Main.dc.html and the top-bar delta. A component
/// refers to a style by key (<c>Style="{StaticResource Text.Body}"</c>) and never sets a font itself.
/// Colour is not part of a text style: it is bound to a generated role where the label is used.
/// </summary>
public static class TextStyles
{
    public const string Body = "Text.Body";
    public const string BodyMedium = "Text.BodyMedium";
    public const string BodySemibold = "Text.BodySemibold";
    public const string Caption = "Text.Caption";
    public const string CaptionMedium = "Text.CaptionMedium";

    /// <summary>A box's label and hint (SkillsDetails, DQ-109): Geist 11; wrapping at 1.4 for a refusal under it (DQ-140).</summary>
    public const string Hint = "Text.Hint";
    public const string HintWrap = "Text.HintWrap";

    /// <summary>A pill's word (CommandRows, DQ-231): Geist 11 at 1.5.</summary>
    public const string Pill = "Text.Pill";

    /// <summary>A note under boxes (SkillsDetails, DQ-116): Geist 11.5, wrapping.</summary>
    public const string NoteWrap = "Text.NoteWrap";

    /// <summary>A sentence on one line at 12.5 (SkillsDetails, DQ-119).</summary>
    public const string Sentence = "Text.Sentence";
    public const string SentenceWrap = "Text.SentenceWrap";
    public const string PanelTitle = "Text.PanelTitle";
    public const string Eyebrow = "Text.Eyebrow";

    /// <summary>After it, a project's name as it is written (DQ-412), and the dot between them.</summary>
    public const string HeadingName = "Text.HeadingName";

    /// <inheritdoc cref="HeadingName"/>
    public const string HeadingMark = "Text.HeadingMark";

    /// <summary>A side-panel section heading in sentence case (Agents and skills; delta 2026-12-07, added after review).</summary>
    public const string PanelHeading = "Text.PanelHeading";
    public const string SectionLabel = "Text.SectionLabel";

    /// <summary>A group's label on a settings page (ProvidersCard, "Tools Saffron runs"): 11 px, 600, tracked 0.07 em.</summary>
    public const string GroupLabel = "Text.GroupLabel";
    public const string ThreadTitle = "Text.ThreadTitle";
    public const string ThreadText = "Text.ThreadText";
    public const string ComposerInput = "Text.ComposerInput";
    public const string Mono11 = "Text.Mono11";
    public const string Mono12 = "Text.Mono12";

    /// <summary>Connections: the transport that is chosen, Geist Mono 12 at 600.</summary>
    public const string Mono12Semibold = "Text.Mono12Semibold";

    /// <summary>AgentsSheet: the names a finding opens to, Geist Mono 12 that wraps (DQ-87).</summary>
    public const string Mono12Wrap = "Text.Mono12Wrap";
    public const string MonoChip = "Text.MonoChip";
    public const string KeyCap = "Text.KeyCap";
    public const string TopBarName = "Text.TopBarName";
    public const string TopBarCommand = "Text.TopBarCommand";
    public const string TopBarShortcut = "Text.TopBarShortcut";
    public const string TopBarPill = "Text.TopBarPill";
    public const string EmptyState = "Text.EmptyState";
    public const string Bubble = "Text.Bubble";
    public const string ThreadHeading = "Text.ThreadHeading";

    /// <summary>A reply's headings of the first two levels (feature 0041; provisional, DQ-360); a deeper one is <see cref="ThreadHeading"/>.</summary>
    public const string ReplyHeading1 = "Text.ReplyHeading1";
    public const string ReplyHeading2 = "Text.ReplyHeading2";
    public const string Code = "Text.Code";
    public const string PageTitle = "Text.PageTitle";
    public const string CardTitle = "Text.CardTitle";
    public const string Badge = "Text.Badge";
    public const string BodyWrap = "Text.BodyWrap";
    public const string CaptionWrap = "Text.CaptionWrap";

    /// <summary>A refused start under the chips (WorkflowRows, "A start that is refused"): 12.5 px at the inherited 1.45, wrapped.</summary>
    public const string RefusalWrap = "Text.RefusalWrap";

    /// <summary>The git setting under a refusal's first part (CommitMessages, DQ-277): Geist Mono 11.5.</summary>
    public const string RefusalSetting = "Text.RefusalSetting";

    /// <summary>docs/design/ProvidersCard.dc.html: a 12px sentence at line-height 1.5 that wraps (the token hint, a row's why).</summary>
    public const string CaptionLoose = "Text.CaptionLoose";

    /// <summary>A sentence with a mark before it on the connections' pages (ConnectionsAdd): 12.5 px at 1.5, wrapped.</summary>
    public const string SaidWrap = "Text.SaidWrap";

    /// <summary>A sentence of a connections page or box that has a name or a path in it (ConnectionsAdd): 13 px at 1.5, wrapped.</summary>
    public const string BodyLoose = "Text.BodyLoose";

    /// <summary>One of several reasons in a dialog (TerminalMessages, DQ-405): 13 px at 1.55, wrapped.</summary>
    public const string DialogPoint = "Text.DialogPoint";

    /// <summary>A box's own title, which can have names in it and wraps (ConnectionsAdd): <see cref="BodyMedium"/>.</summary>
    public const string BodyMediumWrap = "Text.BodyMediumWrap";

    /// <summary>What the user has to do, one step on each line (ConnectionsAdd, ConnectionsUse): 12.5 px at 1.6, wrapped.</summary>
    public const string StepWrap = "Text.StepWrap";

    /// <summary>A sentence over points, which wraps: 13 px at weight 600.</summary>
    public const string BodySemiboldWrap = "Text.BodySemiboldWrap";

    /// <summary>What stands before a word of a command, and the word: 12 px at 1.6 (ConnectionsTrust, DQ-331, DQ-377).</summary>
    public const string WordLabel = "Text.WordLabel";
    public const string WordWrap = "Text.WordWrap";

    /// <summary>A connection's name over what is said of it, and an imported file's beside its title.</summary>
    public const string ConnectionName = "Text.ConnectionName";
    public const string ImportedFile = "Text.ImportedFile";
    public const string ChipLabel = "Text.ChipLabel";
    public const string ToolRow = "Text.ToolRow";

    /// <summary>A returned field's value (ThreadReturned, DQ-86): 13.5px at 1.5, wrapped, never cut.</summary>
    public const string ReturnedValue = "Text.ReturnedValue";

    /// <summary>A returned literal (a path, a number, a one_of value): Geist Mono 12.5 in the value's 1.5, wrapped.</summary>
    public const string ReturnedMono = "Text.ReturnedMono";

    /// <summary>The returned block's { } JSON toggle: 11px.</summary>
    public const string ReturnedToggle = "Text.ReturnedToggle";

    /// <summary>A tool row's status word (States, DQ-34): Geist Mono 11.5 in the row's 1.6.</summary>
    public const string ToolStatus = "Text.ToolStatus";

    /// <summary>A tool row's last lines (States, DQ-31/39): Geist Mono 11.5 in lines of 17 (DELTA-2026-12-27-tool-rows).</summary>
    public const string ToolTail = "Text.ToolTail";
    public const string FailureTitle = "Text.FailureTitle";

    /// <summary>The approval card's command (WsApproval line 96): Geist Mono 12.5 at the inherited line height, wrapped.</summary>
    public const string CommandBox = "Text.CommandBox";

    /// <summary>A text from outside on a connection's card (ConnectionsUse): as a command's, with lines 1.6 high.</summary>
    public const string OutsideText = "Text.OutsideText";

    /// <summary>A diff line (Main.dc.html line 202): Geist Mono 12 at line height 1.7, never wrapped.</summary>
    public const string DiffLine = "Text.DiffLine";

    /// <summary>A diff line in the whole window (ChangesWindow.dc.html): Geist Mono 12.5 at line height 1.7.</summary>
    public const string DiffLineWhole = "Text.DiffLineWhole";

    /// <summary>A file row's A, M or D (Main.dc.html lines 198 to 200): Geist Mono 12, weight 600.</summary>
    public const string DiffMark = "Text.DiffMark";

    /// <summary>A sentence in the diff (ChangesPanel, DQ-68): Geist 12, in the diff's 20.4 px row.</summary>
    public const string DiffNote = "Text.DiffNote";

    /// <summary>A later hunk's "Line 214" (DQ-69; ChangesWindow): Geist 11 at line height 1.7.</summary>
    public const string DiffDivider = "Text.DiffDivider";

    /// <summary>A hidden character's code point (DQ-74): Geist Mono 10 on a 15 px line.</summary>
    public const string DiffTag = "Text.DiffTag";

    /// <summary>The sentence where the diff would be (DQ-67): 12.5 px at 1.5, wrapping.</summary>
    public const string DiffSentence = "Text.DiffSentence";

    /// <summary>A dialog's title: 15px, 600 (docs/design/Dialogs.dc.html).</summary>
    public const string DialogTitle = "Text.DialogTitle";

    /// <summary>A popover row's second line (DQ-48): 12 px at 1.4, wrapping.</summary>
    public const string PopoverDetail = "Text.PopoverDetail";

    /// <summary>A tooltip's name (DQ-92, Details): 12 px at 1.35. Its keys are <see cref="Mono11"/>.</summary>
    public const string Tooltip = "Text.Tooltip";

    /// <summary>A link's site in a tooltip (ReplyMarkdown, DQ-369): Geist Mono 11.5 on the line of its 12 px box, wrapped.</summary>
    public const string TooltipSite = "Text.TooltipSite";

    /// <summary>The site in Open this link? (ReplyMarkdown, DQ-370): Geist Mono 13 at 600 on the row's 1.5 line, wrapped.</summary>
    public const string LinkSite = "Text.LinkSite";

    /// <summary>A note at a popover row's end, a branch's age (DQ-48): 11 px.</summary>
    public const string PopoverTrailing = "Text.PopoverTrailing";

    /// <summary>The first-run card's title (DQ-15, FirstRun.dc.html): 14 px semibold.</summary>
    public const string NoticeTitle = "Text.NoticeTitle";

    /// <summary>The workflow strip's current pill and a selected Stages tab: 12 px at 600 (Main, RunView).</summary>
    public const string CaptionSemibold = "Text.CaptionSemibold";

    /// <summary>The opened Stages row's name: 17 px at 600 in the inherited 1.45 (RunView's h2).</summary>
    public const string StageTitle = "Text.StageTitle";

    /// <summary>The same where it holds a project's name and may take lines (feature 0040, DQ-331).</summary>
    public const string StageTitleWrap = "Text.StageTitleWrap";

    /// <summary>A connection's name in the question about a project's file, where a 0 must not pass for an O (feature 0040, DQ-331): Geist Mono 13 at 500, wrapped.</summary>
    public const string ProposedName = "Text.ProposedName";

    /// <summary>The Stages detail's raw JSON: Geist Mono 12 at 1.65, wrapped (RunView).</summary>
    public const string StageJson = "Text.StageJson";

    /// <summary>What a step was given: Geist Mono 12 at 1.6, wrapped (StagesDetails, DQ-195).</summary>
    public const string StageGiven = "Text.StageGiven";

    /// <summary>A path a step returned, as a link (WorkflowCards, the plan row): Geist Mono 12.5 on the returned value's 1.5 line, one line.</summary>
    public const string PathLink = "Text.PathLink";

    /// <summary>The file view's title, a path (WorkflowCards; DQ-193, DQ-194): Geist Mono 13 at 500.</summary>
    public const string FileViewTitle = "Text.FileViewTitle";

    /// <summary>The number in General's stepper (SettingsGeneral): Geist Mono 13.</summary>
    public const string StepperValue = "Text.StepperValue";

    /// <summary>A file in the file view, and a Markdown one as its source: the Agents screen's Markdown view, Geist Mono 12.5 at 1.7, wrapped (DQ-198).</summary>
    public const string FileViewText = "Text.FileViewText";

    /// <summary>Style keys for stock controls that carry text: a text-only button, the token field, the composer's input.</summary>
    public const string TextButton = "Control.TextButton";
    public const string SmallTextButton = "Control.SmallTextButton";
    public const string Field = "Control.Field";
    public const string ComposerEditor = "Control.ComposerEditor";

    /// <summary>The Events view's filter field: Geist 12 (ThreadSingle), not the token field's mono.</summary>
    public const string FilterField = "Control.FilterField";

    /// <summary>The agent file's Markdown view: Geist Mono 12.5 at 1.7, the frame's instructions box (Agents.dc.html).</summary>
    public const string DefinitionEditor = "Control.DefinitionEditor";

    /// <summary>The Commit panel's message box (WsDone): Geist Mono 12.</summary>
    public const string CommitEditor = "Control.CommitEditor";

    /// <summary>The pull request's body (CommitPanel): Geist 12.</summary>
    public const string PullRequestEditor = "Control.PullRequestEditor";

    private const double ToolTailSize = 11.5;

    /// <summary>The Commit panel's message box's line height (WsDone: 1.6).</summary>
    public const double CommitEditorLineHeight = 1.6;

    /// <summary>A line of a connection's arguments (ConnectionsServers: 1.6).</summary>
    public const double ConnectionArgumentsLineHeight = Metrics.Connections.ArgumentLine / FieldSize;

    public const double DefinitionEditorSize = 12.5;
    public const double DefinitionEditorLineHeight = 1.7;

    /// <summary>The composer's 14px text, at each form's own line height in its frame (WsNew, Main).</summary>
    public const double ComposerInputSize = 14;
    public const double NewThreadInputLineHeight = 1.6;
    public const double ReplyInputLineHeight = InheritedLineHeight;
    public const double FieldSize = 12;
    public const double FilterFieldSize = 12;

    // The frames' root sets 13px / 1.45; a style that does not set its own line-height inherits 1.45.
    private const double InheritedLineHeight = 1.45;
    private const double KeyCapLineHeight = 1;
    private const double DiffLineHeight = 1.7;
    private const double LooseLineHeight = 1.5;
    private const double PopoverDetailLineHeight = 1.4;
    private const double TooltipLineHeight = 1.35;

    public static IReadOnlyList<TextStyleSpec> All { get; } =
    [
        new(Body, Fonts.Geist400, 13, InheritedLineHeight),
        new(BodyMedium, Fonts.Geist500, 13, InheritedLineHeight),
        new(BodySemibold, Fonts.Geist600, 13, InheritedLineHeight),
        new(Caption, Fonts.Geist400, 12, InheritedLineHeight),
        new(CaptionMedium, Fonts.Geist500, 12, InheritedLineHeight),
        new(Hint, Fonts.Geist400, 11, InheritedLineHeight),
        new(Pill, Fonts.Geist400, 11, LooseLineHeight),
        new(HintWrap, Fonts.Geist400, 11, PopoverDetailLineHeight, SingleLine: false),
        new(NoteWrap, Fonts.Geist400, 11.5, InheritedLineHeight, SingleLine: false),
        new(Sentence, Fonts.Geist400, 12.5, InheritedLineHeight),
        new(SentenceWrap, Fonts.Geist400, 12.5, InheritedLineHeight, SingleLine: false),
        new(PanelTitle, Fonts.Geist600, 12, InheritedLineHeight, TrackingEm: 0.07),
        new(Eyebrow, Fonts.Geist700, 10, InheritedLineHeight, TrackingEm: 0.08),
        new(HeadingName, Fonts.Geist600, 11, 13d / 11, SingleLine: false),
        new(HeadingMark, Fonts.Geist400, 10, InheritedLineHeight),
        new(PanelHeading, Fonts.Geist600, 12.5, InheritedLineHeight),
        new(SectionLabel, Fonts.Geist500, 11, InheritedLineHeight, TrackingEm: 0.07),
        new(GroupLabel, Fonts.Geist600, 11, InheritedLineHeight, TrackingEm: 0.07),
        new(ThreadTitle, Fonts.Geist600, 17, 1.3),
        new(ThreadText, Fonts.Geist400, 14, 1.6, SingleLine: false),
        new(ComposerInput, Fonts.Geist400, 14, InheritedLineHeight),
        new(Mono11, Fonts.GeistMono400, 11, InheritedLineHeight),
        new(StepperValue, Fonts.GeistMono400, 13, InheritedLineHeight),
        new(Mono12, Fonts.GeistMono400, 12, InheritedLineHeight),
        new(Mono12Semibold, Fonts.GeistMono600, 12, InheritedLineHeight),
        new(Mono12Wrap, Fonts.GeistMono400, 12, InheritedLineHeight, SingleLine: false),
        new(MonoChip, Fonts.GeistMono400, 12, InheritedLineHeight),
        new(KeyCap, Fonts.GeistMono400, 11, KeyCapLineHeight),
        new(TopBarName, Fonts.Geist600, 13, InheritedLineHeight, TrackingEm: -0.005),
        new(TopBarCommand, Fonts.Geist400, 12, InheritedLineHeight),
        new(TopBarShortcut, Fonts.GeistMono400, 11, KeyCapLineHeight),
        new(TopBarPill, Fonts.Geist400, 12, InheritedLineHeight),
        new(EmptyState, Fonts.Geist400, 14, InheritedLineHeight),
        new(Bubble, Fonts.Geist400, 14, 1.55, SingleLine: false),
        new(ThreadHeading, Fonts.Geist600, 14, 1.6, SingleLine: false),
        new(ReplyHeading1, Fonts.Geist600, 17, 1.4, SingleLine: false),
        new(ReplyHeading2, Fonts.Geist600, 15.5, 1.5, SingleLine: false),
        new(Code, Fonts.GeistMono400, 12.5, 1.6, SingleLine: false),
        new(PageTitle, Fonts.Geist600, 21, 1.3),
        new(CardTitle, Fonts.Geist600, 16, InheritedLineHeight),
        new(Badge, Fonts.Geist700, 10, KeyCapLineHeight, TrackingEm: 0.07),
        new(BodyWrap, Fonts.Geist400, 13, InheritedLineHeight, SingleLine: false),
        new(CaptionWrap, Fonts.Geist400, 12, InheritedLineHeight, SingleLine: false),
        new(RefusalWrap, Fonts.Geist400, 12.5, InheritedLineHeight, SingleLine: false),
        new(RefusalSetting, Fonts.GeistMono400, 11.5, InheritedLineHeight, SingleLine: false),
        new(CaptionLoose, Fonts.Geist400, 12, LooseLineHeight, SingleLine: false),
        new(SaidWrap, Fonts.Geist400, 12.5, LooseLineHeight, SingleLine: false),
        new(BodyLoose, Fonts.Geist400, 13, LooseLineHeight, SingleLine: false),
        new(DialogPoint, Fonts.Geist400, 13, 1.55, SingleLine: false),
        new(BodyMediumWrap, Fonts.Geist500, 13, InheritedLineHeight, SingleLine: false),
        new(StepWrap, Fonts.Geist400, 12.5, 1.6, SingleLine: false),
        new(BodySemiboldWrap, Fonts.Geist600, 13, InheritedLineHeight, SingleLine: false),
        new(WordLabel, Fonts.Geist400, 12, 1.6, SingleLine: false),
        new(WordWrap, Fonts.GeistMono400, 12, 1.6, SingleLine: false),
        new(ConnectionName, Fonts.GeistMono400, 13, InheritedLineHeight, SingleLine: false),
        new(ImportedFile, Fonts.GeistMono400, 15, InheritedLineHeight, SingleLine: false),
        new(ChipLabel, Fonts.Geist500, 12, InheritedLineHeight),
        new(ToolRow, Fonts.GeistMono400, 12.5, 1.6),
        new(ReturnedValue, Fonts.Geist400, 13.5, LooseLineHeight, SingleLine: false),
        new(ReturnedMono, Fonts.GeistMono400, 12.5, LooseLineHeight, SingleLine: false),
        new(ReturnedToggle, Fonts.Geist400, 11, InheritedLineHeight),
        new(ToolStatus, Fonts.GeistMono400, 11.5, 1.6),
        new(ToolTail, Fonts.GeistMono400, ToolTailSize, Metrics.ToolBox.TailLineHeight / ToolTailSize),
        new(FailureTitle, Fonts.Geist600, 14, InheritedLineHeight),
        new(CommandBox, Fonts.GeistMono400, 12.5, InheritedLineHeight, SingleLine: false),
        new(OutsideText, Fonts.GeistMono400, 12.5, 1.6, SingleLine: false),
        new(DiffLine, Fonts.GeistMono400, 12, DiffLineHeight),
        new(DiffLineWhole, Fonts.GeistMono400, 12.5, DiffLineHeight),
        new(DiffMark, Fonts.GeistMono600, 12, InheritedLineHeight),
        new(DiffNote, Fonts.Geist400, 12, DiffLineHeight),
        new(DiffDivider, Fonts.Geist400, 11, DiffLineHeight),
        new(DiffTag, Fonts.GeistMono400, 10, 1.5),
        new(DiffSentence, Fonts.Geist400, 12.5, LooseLineHeight, SingleLine: false),
        new(DialogTitle, Fonts.Geist600, 15, InheritedLineHeight),
        new(PopoverDetail, Fonts.Geist400, 12, PopoverDetailLineHeight, SingleLine: false),
        new(Tooltip, Fonts.Geist400, 12, TooltipLineHeight),
        new(TooltipSite, Fonts.GeistMono400, 11.5, InheritedLineHeight * 12 / 11.5, SingleLine: false),
        new(LinkSite, Fonts.GeistMono600, 13, LooseLineHeight, SingleLine: false),
        new(PopoverTrailing, Fonts.Geist400, 11, InheritedLineHeight),
        new(NoticeTitle, Fonts.Geist600, 14, InheritedLineHeight),
        new(CaptionSemibold, Fonts.Geist600, 12, InheritedLineHeight),
        new(StageTitle, Fonts.Geist600, 17, InheritedLineHeight),
        new(StageTitleWrap, Fonts.Geist600, 17, InheritedLineHeight, SingleLine: false),
        new(ProposedName, Fonts.GeistMono500, 13, InheritedLineHeight, SingleLine: false),
        new(StageJson, Fonts.GeistMono400, 12, 1.65, SingleLine: false),
        new(StageGiven, Fonts.GeistMono400, 12, 1.6, SingleLine: false),
        new(PathLink, Fonts.GeistMono400, 12.5, LooseLineHeight),
        new(FileViewTitle, Fonts.GeistMono500, 13, InheritedLineHeight),
        new(FileViewText, Fonts.GeistMono400, DefinitionEditorSize, DefinitionEditorLineHeight, SingleLine: false),
    ];

    /// <summary>The values a label gets for <paramref name="spec"/> on a platform that renders text as <paramref name="rendering"/>.</summary>
    public static ResolvedTextStyle Resolve(TextStyleSpec spec, TextRendering rendering) => new(
        FontFamily: spec.FontAlias,
        FontSize: spec.Size,
        LineHeight: spec.CssLineHeight / rendering.LineHeightBasisEm,
        CharacterSpacing: spec.TrackingEm * spec.Size,
        HeightRequest: rendering.ExplicitSingleLineBox && spec.SingleLine ? spec.Size * spec.CssLineHeight : null,
        Bold: rendering.BoldAttributeForBoldWeight && Fonts.Face(spec.FontAlias).Weight >= Fonts.BoldWeight,
        SingleLine: spec.SingleLine);

    /// <summary>Adds one <see cref="Style"/> per spec, keyed by its name, for labels.</summary>
    public static void AddTo(ResourceDictionary resources, TextRendering rendering)
    {
        foreach (TextStyleSpec spec in All)
        {
            resources[spec.Key] = ToStyle(Resolve(spec, rendering));
        }

        resources[TextButton] = ControlStyle(typeof(Button), Button.FontFamilyProperty, Fonts.Geist500, Button.FontSizeProperty, Metrics.TextButton.FontSize);
        resources[SmallTextButton] = ControlStyle(typeof(Button), Button.FontFamilyProperty, Fonts.Geist500, Button.FontSizeProperty, Metrics.TextButton.SmallFontSize);
        resources[Field] = ControlStyle(typeof(Entry), Entry.FontFamilyProperty, Fonts.GeistMono400, Entry.FontSizeProperty, FieldSize);
        resources[ComposerEditor] = ControlStyle(typeof(Editor), Editor.FontFamilyProperty, Fonts.Geist400, Editor.FontSizeProperty, ComposerInputSize);
        resources[FilterField] = ControlStyle(typeof(Entry), Entry.FontFamilyProperty, Fonts.Geist400, Entry.FontSizeProperty, FilterFieldSize);
        resources[DefinitionEditor] = ControlStyle(typeof(Editor), Editor.FontFamilyProperty, Fonts.GeistMono400, Editor.FontSizeProperty, DefinitionEditorSize);
        resources[PullRequestEditor] = ControlStyle(typeof(Editor), Editor.FontFamilyProperty, Fonts.Geist400, Editor.FontSizeProperty, FieldSize);
        resources[CommitEditor] = ControlStyle(typeof(Editor), Editor.FontFamilyProperty, Fonts.GeistMono400, Editor.FontSizeProperty, FieldSize);
    }

    /// <summary>The size of a style's letters.</summary>
    public static double SizeOf(string style) => All.First(text => text.Key == style).Size;

    /// <summary>The line-height factor a platform's text engine needs for a CSS line height (see <see cref="TextRendering"/>).</summary>
    public static double LineHeightFactor(double cssLineHeight, TextRendering rendering) => cssLineHeight / rendering.LineHeightBasisEm;

    private static Style ControlStyle(Type control, BindableProperty family, string alias, BindableProperty size, double pixels)
    {
        Style style = new(control);
        style.Setters.Add(new Setter { Property = family, Value = alias });
        style.Setters.Add(new Setter { Property = size, Value = pixels });
        return style;
    }

    private static Style ToStyle(ResolvedTextStyle text)
    {
        Style style = new(typeof(Label));
        style.Setters.Add(new Setter { Property = Label.FontFamilyProperty, Value = text.FontFamily });
        style.Setters.Add(new Setter { Property = Label.FontSizeProperty, Value = text.FontSize });
        style.Setters.Add(new Setter { Property = Label.LineHeightProperty, Value = text.LineHeight });
        if (text.CharacterSpacing != 0)
        {
            style.Setters.Add(new Setter { Property = Label.CharacterSpacingProperty, Value = text.CharacterSpacing });
        }

        if (text.SingleLine)
        {
            style.Setters.Add(new Setter { Property = Label.LineBreakModeProperty, Value = LineBreakMode.NoWrap });
        }

        if (text.HeightRequest is { } height)
        {
            style.Setters.Add(new Setter { Property = VisualElement.HeightRequestProperty, Value = height });
            style.Setters.Add(new Setter { Property = Label.VerticalTextAlignmentProperty, Value = TextAlignment.Center });
        }

        if (text.Bold)
        {
            style.Setters.Add(new Setter { Property = Label.FontAttributesProperty, Value = FontAttributes.Bold });
        }

        return style;
    }
}
