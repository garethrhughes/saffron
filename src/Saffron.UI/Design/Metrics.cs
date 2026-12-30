using Microsoft.Maui;

namespace Saffron.UI.Design;

/// <summary>The right panel's width, and whether it lies over the thread rather than beside it (DQ-71, DQ-81).</summary>
public sealed record RightPanelPlacement(double Width, bool Overlays);

/// <summary>
/// Every dimension the shell uses, copied from the frames' inline styles and never typed into a component
/// (ADR 0015). Units are CSS pixels, which are MAUI units at 100% scale. Fractional values stay fractional.
/// Sources: docs/design/Main.dc.html and docs/design/DELTA-2026-11-30-top-bar.md.
/// </summary>
public static class Metrics
{
    /// <summary>Opacity of a status or decorative mark that is fully drawn.</summary>
    public const double Opaque = 1;

    /// <summary>CSS <c>border-radius: 999px</c>: fully rounded ends, whatever the element's size.</summary>
    public const double FullyRounded = 999;

    public static class Window
    {
        /// <summary>The design size of every frame.</summary>
        public const double DesignWidth = 1440;
        public const double DesignHeight = 900;

        /// <summary>
        /// Corner radius of the window's own frame where the app draws it (Linux). The delta leaves "whether
        /// the window has rounded corners" undecided, so this one value is provisional: an open design
        /// question. A maximised or tiled window is always square.
        /// </summary>
        public const double CornerRadius = 10;
    }

    /// <summary>The 44px bar across the top of every screen (delta, sections 1 to 3).</summary>
    public static class TopBar
    {
        public const double Height = 44;
        public const double PaddingHorizontal = 12;
        public const double ItemGap = 12;

        public const double ToggleSize = 28;
        public const double ToggleRadius = 6;
        public const double ToggleIconSize = 15;
        public const double ToggleIconStroke = 2;
        public const double IconOpacity = 0.75;

        /// <summary>The app mark keeps the old pane glyph's box, so the measured positions still hold.</summary>
        public const double MarkSize = 19;

        /// <summary>The mark's geometry (delta, section 8) is on a 64 by 64 grid.</summary>
        public const double MarkViewBox = 64;

        /// <summary>The side petals are the centre petal turned this far each way about the pivot.</summary>
        public const double MarkSidePetalRotation = 30;
        public const double MarkPivotX = 32;
        public const double MarkPivotY = 56;

        /// <summary>The threads' stroke, in grid units.</summary>
        public const double MarkThreadStroke = 3.5;
        public const double MarkNameGap = 8;

        public const double CommandFieldHeight = 28;
        public const double CommandFieldMaxWidth = 440;
        public const double CommandFieldRadius = 8;
        public const double CommandFieldBorder = 1;
        public const double CommandFieldPaddingHorizontal = 10;
        public const double CommandFieldGap = 8;
        public const double SearchIconSize = 14;
        public const double SearchIconStroke = 2.4;
        public const double CommandLabelOpacity = 0.8;
        public const double ShortcutOpacity = 0.7;

        public const double PillPaddingHorizontal = 10;
        public const double PillPaddingVertical = 4;
        public const double PillGap = 6;
        public const double PillDiamondSize = 7;
        public const double PillDiamondRadius = 1;
        public const double PillDiamondRotation = 45;

        /// <summary>The fixture banner (frame States): 1px warn border, padding 3 by 9.</summary>
        public const double FixtureBannerBorder = 1;
        public const double FixtureBannerPaddingVertical = 3;
        public const double FixtureBannerPaddingHorizontal = 9;

        public static readonly Thickness FixtureBannerPadding = new(FixtureBannerPaddingHorizontal, FixtureBannerPaddingVertical);

        /// <summary>Linux (GTK style): three round buttons at the far right.</summary>
        public const double WindowButtonSize = 24;
        public const double WindowButtonGap = 8;
        public const double WindowButtonGlyphSize = 10;
        public const double WindowButtonGlyphStroke = 1;
        public const double WindowButtonGlyphViewBox = 10;
        public const double WindowControlsLeadingMargin = 6;

        /// <summary>
        /// macOS: the traffic lights are drawn by the system, 60px wide from 12px in; the bar keeps them and one
        /// item gap clear, so the side-panel toggle starts at 84 (delta, sections 3 and 4).
        /// </summary>
        public const double MacWindowControlsWidth = 60;
        public const double MacWindowControlsLeft = 12;
        public const double MacWindowControlsClearance = MacWindowControlsWidth + ItemGap;

        public static readonly Thickness Padding = new(PaddingHorizontal, 0);
        public static readonly Thickness CommandFieldPadding = new(CommandFieldPaddingHorizontal, 0);
        public static readonly Thickness PillPadding = new(PillPaddingHorizontal, PillPaddingVertical);
        public static readonly Thickness WindowControlsMargin = new(WindowControlsLeadingMargin, 0, 0, 0);
    }

    public static class Rail
    {
        public const double Width = 56;
        public const double PaddingVertical = 12;
        public const double ItemGap = 4;
        public const double ButtonSize = 38;
        public const double ButtonRadius = 10;
        public const double IconSize = 18;
        public const double IconStroke = 2;
        public const double NewThreadIconStroke = 2.5;
        public const double NewThreadBottomMargin = 8;

        /// <summary>The selected destination's bar: 3 by 20 at the rail's left edge, 9 below the button's top.</summary>
        public const double IndicatorWidth = 3;
        public const double IndicatorHeight = 20;
        public const double IndicatorRadius = 3;
        public const double IndicatorTop = 9;

        public static readonly Thickness Padding = new(0, PaddingVertical);
        public static readonly Thickness NewThreadMargin = new(0, 0, 0, NewThreadBottomMargin);
        public static readonly Thickness IndicatorMargin = new(0, IndicatorTop, 0, 0);
        public static readonly CornerRadius IndicatorCorners = new(0, IndicatorRadius, 0, IndicatorRadius);
    }

    public static class SidePanel
    {
        public const double Width = 248;
        public const double BorderWidth = 1;
        public const double TitlePaddingHorizontal = 16;
        public const double TitlePaddingTop = 16;
        public const double TitlePaddingBottom = 10;
        public const double ListPaddingHorizontal = 8;
        public const double ListPaddingBottom = 12;
        public const double ListGap = 2;
        public const double RowRadius = 7;
        public const double RowPaddingHorizontal = 9;
        public const double RowPaddingVertical = 6;
        public const double RowGap = 8;
        public const double ChildRowIndent = 31;
        public const double RowIconSize = 14;
        public const double RowIconStroke = 2;
        public const double FirstSectionLabelMarginTop = 6;
        public const double SectionLabelMarginTop = 14;
        public const double SectionLabelMarginBottom = 4;
        public const double FooterPaddingVertical = 10;
        public const double FooterPaddingHorizontal = 16;
        public const double StatusDotSize = 8;
        public const double NeedsYouDiamondSize = 7;
        public const double WaitingRingStroke = 1.5;
        public const double DoneTickSize = 12;
        public const double DoneTickStroke = 3;

        /// <summary>No side margin: Main draws the marks flush, and WsNew was redrawn to match (delta 2026-12-01, status marks).</summary>
        public const double MarkSideMargin = 0;

        /// <summary>The needs-you diamond is a 7px square turned 45 degrees: its drawn box is its diagonal.</summary>
        public const double DiamondBox = 10;

        public static readonly Thickness TitleMargin = new(TitlePaddingHorizontal, TitlePaddingTop, TitlePaddingHorizontal, TitlePaddingBottom);
        public static readonly Thickness ListPadding = new(ListPaddingHorizontal, 0, ListPaddingHorizontal, ListPaddingBottom);
        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness ChildRowPadding = new(ChildRowIndent, RowPaddingVertical, RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness FirstSectionLabelMargin = new(RowPaddingHorizontal, FirstSectionLabelMarginTop, RowPaddingHorizontal, SectionLabelMarginBottom);
        public static readonly Thickness SectionLabelMargin = new(RowPaddingHorizontal, SectionLabelMarginTop, RowPaddingHorizontal, SectionLabelMarginBottom);
        public static readonly Thickness FooterPadding = new(FooterPaddingHorizontal, FooterPaddingVertical);
        public static readonly Thickness MarkMargin = new(MarkSideMargin, 0);

        /// <summary>
        /// The needs-you diamond: the frames give the 7px square a 7px slot and turn it, so its 10px drawn box overhangs
        /// the slot by 1.5px each side (Main and WsNew agree at 277.5, delta 2026-12-01).
        /// </summary>
        public const double DiamondOverhang = (DiamondBox - Marks.Diamond) / 2;

        public static readonly Thickness DiamondMargin = new(0, 0, -DiamondOverhang, 0);

        /// <summary>"No threads yet" (frame FirstRun): padding 4 by 9 above, 2 below.</summary>
        public static readonly Thickness EmptyNotePadding = new(RowPaddingHorizontal, EmptyNotePaddingTop, RowPaddingHorizontal, EmptyNotePaddingBottom);
        public const double EmptyNotePaddingTop = 4;
        public const double EmptyNotePaddingBottom = 2;
    }

    /// <summary>
    /// Settings, General (SettingsGeneral; feature 0037, AC-16). The page is the Providers page's own; a section is its label and,
    /// 8 px under it, its card. The stepper is two 30 px buttons with 34 px between them in one border, the switch the skills' 36 by 20.
    /// </summary>
    public static class General
    {
        public const double SectionGap = 22;
        public const double LabelGap = 8;
        public const double RowGap = 16;
        public const double TextGap = 2;
        public const double StepperBorder = 1;
        public const double StepperRadius = 8;
        public const double StepperButton = 30;
        public const double StepperValue = 34;

        public static readonly Thickness RowPadding = new(16, 12);
    }

    /// <summary>Settings, Sandbox (SettingsSandbox; feature 0047, round D): General's sections, with rows 12 by 16 for the switch and 8 by 16 for the rest.</summary>
    public static class SandboxPage
    {
        public const double SectionGap = 22;
        public const double LabelGap = 8;
        public const double TextGap = 2;
        public const double RowGap = 12;
        public const double Rule = 1;
        public const double FieldHeight = 30;

        /// <summary>A 12 px line of 17.5 in padding 4 and the border.</summary>
        public const double ButtonHeight = 27.5;

        /// <summary>A registry's name while the switch is off (DELTA-2026-12-27).</summary>
        public const double OffStrength = 0.5;

        public static readonly Thickness HeadPadding = new(16, 12);
        public static readonly Thickness RowPadding = new(16, 8);
    }

    /// <summary>
    /// Settings, Projects (SettingsProjectCommands; feature 0047, round D). A project's row is 12 by 16; the opened project stands on <c>surface-alt</c> with 12, 16, 6 and
    /// 46 around it and its blocks 10 apart; a command's row has 8 over and under it, its name 52 wide.
    /// </summary>
    public static class ProjectsPage
    {
        public const double SectionGap = 22;
        public const double LabelGap = 8;
        public const double RowGap = 12;
        public const double TextGap = 2;
        public const double LineGap = 1;
        public const double EditorGap = 4;
        public const double Rule = 1;
        public const double ChevronSize = 12;
        public const double ChevronStroke = 2.4;
        public const double FolderSize = 15;
        public const double FolderStroke = 2;
        public const double PlaceLabelWidth = 110;
        public const double PlaceGap = 6;
        public const double PlaceChevronSize = 10;
        public const double PlaceChevronStroke = 3;
        public const double ButtonBorder = 1;
        public const double ButtonRadius = 8;

        /// <summary>The place of a project whose folder is missing can't be chosen.</summary>
        public const double CannotOpacity = 0.5;

        /// <summary>A 12 px line of 17.4 in padding 4 and the border.</summary>
        public const double PlaceHeight = 27.5;

        /// <summary>A 12 px line of 15.6 (line height 1.3) in padding 4 and the border.</summary>
        public const double RemoveHeight = 25.5;
        public const double OpenedGap = 10;
        public const double CommandsHeadGap = 8;
        public const double NameWidth = 52;
        public const double FieldHeight = 30;
        public const double OpenFolderIcon = 13;
        public const double OpenFolderStroke = 2;

        /// <summary>A 13 px line of 16.9 (line height 1.3) in padding 6 and the border.</summary>
        public const double OpenFolderHeight = 31;

        /// <summary>A control that waits: the frame's 0.5.</summary>
        public const double OffStrength = 0.5;

        public static readonly Thickness RowPadding = new(16, 12);
        public static readonly Thickness OpenedPadding = new(46, 12, 16, 6);
        public static readonly Thickness CommandPadding = new(0, 8);
        public static readonly Thickness CommandsHeadPadding = new(0, OpenedGap, 0, CommandsHeadGap);

        /// <summary>A folder's heading over its commands (RunAnswers, DQ-552): 16 under what is over it, whose own padding is 8, and 10 over its first command's line.</summary>
        public static readonly Thickness FolderPadding = new(0, 8, 0, 10);
        public const double FolderGap = 8;
        public static readonly Thickness SmallButtonPadding = new(9, 0);
        public static readonly Thickness OpenFolderPadding = new(12, 0);
    }

    /// <summary>
    /// Settings, Connections (Connections; feature 0040). The header is the Providers page's with a button at its right; the list is 320 wide with
    /// its 1 px right border inside; the connection beside it has 20 by 24 around it and its blocks 18 apart.
    /// </summary>
    public static class Connections
    {
        public const double HeaderGap = 12;
        public const double HeaderIconSize = 13;
        public const double HeaderIconStroke = 2.4;
        public const double HeaderButtonGap = 6;
        public const double HeaderButtonRadius = 8;

        public const double ListWidth = 320;
        public const double ListBorder = 1;
        public const double ListPaddingVertical = 12;
        public const double ListPaddingHorizontal = 10;
        public const double ListGap = 2;
        public const double HeadingMarginTop = 6;
        public const double HeadingMarginBottom = 4;

        /// <summary>Between "PROJECT", the dot and the name (DQ-412).</summary>
        public const double HeadingGap = 6;

        public const double RowGap = 10;
        public const double RowRadius = 7;
        public const double RowPaddingVertical = 7;
        public const double RowPaddingHorizontal = 10;

        /// <summary>A row's mark stands in the middle of its first line, its transport at the end of it.</summary>
        public const double RowMarkWidth = 10;
        public const double RowMarkHeight = 19;
        public const double RowMarkSize = 10;
        public const double LeftOverIconSize = 13;
        public const double LeftOverIconStroke = 2;
        public const double ReasonGap = 2;
        public const double FooterPadding = 10;

        /// <summary>The frame's space over a second heading in the list.</summary>
        public const double LeftoversMarginTop = 14;

        /// <summary>The page's title: 21 px at 1.3 is 27.3, whole here, so that all that is under the header stands on whole pixels (the Linux platform's gap 31).</summary>
        public const double TitleHeight = 27;
        public const double DetailPaddingVertical = 20;
        public const double DetailPaddingHorizontal = 24;
        public const double DetailGap = 20;
        public const double DetailHeaderGap = 12;
        public const double StateGap = 6;
        public const double StateTickSize = 11;

        /// <summary>The frame's 640 for the fields, the values and the tools.</summary>
        public const double ColumnMaxWidth = 640;
        public const double FieldGap = 12;
        public const double FieldMinWidth = 200;

        /// <summary>Command, beside Arguments, which have what is left.</summary>
        public const double CommandWidth = 200;
        public const double FieldLabelGap = 6;
        public const double FieldRadius = 8;
        public const double FieldBorder = 1;
        public const double FieldPaddingVertical = 8;
        public const double FieldPaddingHorizontal = 10;

        /// <summary>The Providers page's fields, drawn the same: a 16 px line in 8 and the border above and below, 34.</summary>
        public const double FieldLine = 16;
        public const double FieldHeight = FieldLine + (2 * (FieldPaddingVertical + FieldBorder));

        /// <summary>The arguments' field grows a line at a time up to this many, then scrolls.</summary>
        public const int ArgumentLinesMost = 12;

        /// <summary>One argument: 12 px at 1.6.</summary>
        public const double ArgumentLine = 19.2;
        public const double AddArgumentsHeight = 3 * ArgumentLine;

        /// <summary>A variable's name wraps past this, so that its buttons stay on the row.</summary>
        public const double ValueNameMaxWidth = 260;

        public const double ValueRowGap = 10;
        public const double ValueRowsGap = 6;
        public const double SectionLabelGap = 8;
        public const double ToolRowGap = 12;
        public const double ToolRowPaddingVertical = 8;
        public const double ToolRule = 1;

        /// <summary>The frame's 2, less what a line that can wrap is higher than the frame's: whole pixels.</summary>
        public const double ToolTextGap = 1;

        /// <summary>The frame's line for the button under a cut description, 1 more than its text above and below.</summary>
        public static readonly Thickness ToolFoldMargin = new(0, 1);

        /// <summary>The frame's space round what holds for all the tools.</summary>
        public const double ToolsTextTop = 3;
        public const double ToolsTextBottom = 8;
        public const double SwitchGap = 2;
        public const double SwitchPadding = 2;
        public const double SwitchRadius = 8;
        public const double SwitchButtonRadius = 6;
        public const double SwitchButtonPaddingVertical = 3;
        public const double SwitchButtonPaddingHorizontal = 9;

        /// <summary>The frame's stdio and http, larger than a tool's switch.</summary>
        public const double TransportPaddingVertical = 5;
        public const double TransportPaddingHorizontal = 12;

        public const double ChipContentGap = 6;
        public const double ChipIconSize = 10;
        public const double ChipIconStroke = 2.5;
        public const double AgentMenuWidth = 340;

        public const double NoticeGap = 8;
        public const double NoticePadding = 12;
        public const double NoticeRadius = 8;
        public const double NoticeBorder = 1;
        public const double ButtonsGap = 8;

        /// <summary>Add a connection (ConnectionsAdd): its fields are nearer to each other than the page's parts.</summary>
        public const double FormGap = 14;
        public const double PartGap = 10;
        public const double PartRadius = 10;
        public const double PartPaddingVertical = 12;
        public const double PartPaddingHorizontal = 14;
        public const double PartRuleGap = 10;

        /// <summary>A sentence with a mark before it, and one fact on each line.</summary>
        public const double LineMarkGap = 8;
        public const double LineMarkTop = 3;
        public const double LineMarkSize = 13;
        public const double LineMarkStroke = 2.2;

        /// <summary>The column of a step's number and its full stop, for one digit.</summary>
        public const double StepNumberWidth = 13;

        /// <summary>To the step's words, which begin 18 in.</summary>
        public const double StepNumberGap = 5;
        public const double LiteralSize = 12;
        public const double PointGap = 3;

        /// <summary>A setting's key before its name.</summary>
        public const double SettingIconSize = 13;
        public const double SettingIconStroke = 2;

        /// <summary>The link at the end of a row of fields stands in the middle of their boxes.</summary>
        public const double FieldLinkBottom = 8;

        /// <summary>The question about a project's file (DQ-331): what a text is stands in front of it, in a column of its own.</summary>
        public const double WordLabelWidth = 74;
        public const double WordGap = 12;
        public const double WordLineGap = 4;

        /// <summary>The same column where there are only Before and Now (DQ-374).</summary>
        public const double KeptLabelWidth = 60;

        /// <summary>New, Changed, gone: a word in a pill after what it is about.</summary>
        public const double TagRadius = 9;
        public const double TagGap = 8;
        public const double RiskPointGap = 1;

        /// <summary>A server of an imported file (DQ-377): a block under a rule, with its tick at the left.</summary>
        public const double ImportRowGap = 12;
        public const double ImportLinesGap = 9;
        public const double ImportNameMaxWidth = 260;
        public const double HiddenRadius = 6;
        public const double HiddenGap = 6;
        public const double CannotOpacity = 0.4;
        public const double LineTickEdge = 1.5;

        public static readonly Thickness LineMarkMargin = new(0, LineMarkTop, 0, 0);
        public static readonly Thickness PartPadding = new(PartPaddingHorizontal, PartPaddingVertical);
        public static readonly Thickness PartRuleMargin = new(0, 0, 0, PartRuleGap);
        public static readonly Thickness TagPadding = new(7, 1);
        public static readonly Thickness HiddenPadding = new(8, 1);
        public static readonly Microsoft.Maui.Controls.DoubleCollection HiddenDashes = [3, 3];
        public static readonly Thickness KeptMargin = new(0, PartGap - SectionLabelGap, 0, 0);
        public static readonly Thickness WordLineMargin = new(0, WordLineGap, 0, 0);
        public static readonly Thickness QuestionLineMargin = new(0, PartGap, 0, 0);
        public static readonly Thickness HeaderButtonPadding = new(12, 7);
        /// <summary>The frame's 320 holds its border: 1 more at the right.</summary>
        public static readonly Thickness ListPadding = new(ListPaddingHorizontal, ListPaddingVertical, ListPaddingHorizontal + ListBorder, ListPaddingVertical);
        public static readonly Thickness ListInset = new(RowPaddingHorizontal, 0);
        public static readonly Thickness ToolsTextMargin = new(0, ToolsTextTop, 0, ToolsTextBottom);

        /// <summary>Left over, under the list and over the footer.</summary>
        public static readonly Thickness LeftOverMargin = new(ListPaddingHorizontal, 0, ListPaddingHorizontal + ListBorder, ListGap);
        public static readonly Thickness HeadingMargin = new(RowPaddingHorizontal, HeadingMarginTop, RowPaddingHorizontal, HeadingMarginBottom);

        /// <summary>A project's name over its connections, with the frame's space over a second heading.</summary>
        public static readonly Thickness ProjectHeadingMargin = new(RowPaddingHorizontal, LeftoversMarginTop, RowPaddingHorizontal, HeadingMarginBottom);
        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness FooterMargin = new(FooterPadding, FooterPadding, FooterPadding, 0);
        public static readonly Thickness FooterPlace = new(ListPaddingHorizontal, 0, ListPaddingHorizontal + ListBorder, ListPaddingVertical);
        public static readonly Thickness DetailPadding = new(DetailPaddingHorizontal, DetailPaddingVertical);
        public static readonly Thickness NoticesMargin = new(DetailPaddingHorizontal, DetailPaddingVertical, DetailPaddingHorizontal, 0);
        public static readonly Thickness FieldPadding = new(FieldPaddingHorizontal, FieldPaddingVertical);
        public static readonly Thickness SectionLabelMargin = new(0, 0, 0, SectionLabelGap);
        public static readonly Thickness ToolRowPadding = new(0, ToolRowPaddingVertical);
        public static readonly Thickness SwitchGroupPadding = new(SwitchPadding);
        public static readonly Thickness SwitchButtonPadding = new(SwitchButtonPaddingHorizontal, SwitchButtonPaddingVertical);
        public static readonly Thickness TransportPadding = new(TransportPaddingHorizontal, TransportPaddingVertical);
        public static readonly Thickness NoticeInset = new(NoticePadding);
        public static readonly Thickness NoticeMarkMargin = new(0, 5, 0, 0);
    }

    /// <summary>
    /// All threads (WsAll; feature 0037, AC-12). The list is 1040 wide at most inside its 12 px sides; a row is a 1 px line, then
    /// 10 px, its 27.4 px button and 10 px; its title, project and sentence share the width 2 : 1 : 2 over their own bases.
    /// </summary>
    public static class AllThreads
    {
        public const double TitleMinWidth = 160;
        public const double HeaderGap = 12;
        public const double FilterGap = 2;
        public const double FilterRadius = 8;
        public const double FilterButtonRadius = 6;
        public const double NewThreadRadius = 8;

        /// <summary>13 px text at 1.45 in 7 px above and below: 32.85, whole here, as GTK gives a label whole pixels.</summary>
        public const double NewThreadHeight = 33;

        public const double ListPaddingVertical = 20;
        public const double ListPaddingHorizontal = 12;
        public const double ListMaxWidth = 1040;
        public const double GroupGap = 24;
        public const double HeadingLineHeight = 14.5;
        public const double HeadingGap = 6;
        public const double HeadingHeight = HeadingLineHeight + HeadingGap;

        public const double RowRule = 1;
        public const double RowPaddingVertical = 10;
        public const double RowPaddingHorizontal = 12;
        public const double RowGap = 12;
        public const double ActionPaddingVertical = 4;
        public const double ActionPaddingHorizontal = 10;
        public const double ActionBorder = 1;
        public const double ActionRadius = 8;

        /// <summary>One line of 12 px text at 1.45 inside the button's padding and border.</summary>
        public const double ActionHeight = 17.4 + (2 * ActionPaddingVertical) + (2 * ActionBorder);
        public const double RowHeight = RowRule + (2 * RowPaddingVertical) + ActionHeight;

        /// <summary>The mark's slot: 7 px with 2 px each side for the diamond, 12 for every other (WsAll).</summary>
        public const double MarkSlot = 12;
        public const double DiamondSlot = 11;

        public const double TitleBasis = 220;
        public const double ProjectBasis = 120;
        public const double SentenceBasis = 200;
        public const double WideShare = 2;
        public const double NarrowShare = 1;

        public const double FooterPaddingVertical = 10;
        public const double FooterPaddingHorizontal = 24;

        public static readonly Thickness FilterPadding = new(2);
        public static readonly Thickness FilterButtonPadding = new(10, 4);
        public static readonly Thickness NewThreadPadding = new(12, 7);
        public static readonly Thickness HeadingPadding = new(RowPaddingHorizontal, 0);
        public static readonly Thickness ActionPadding = new(ActionPaddingHorizontal, ActionPaddingVertical);
        public static readonly Thickness FooterPadding = new(FooterPaddingHorizontal, FooterPaddingVertical);

        /// <summary>The empty filter's sentence sits where the first heading would (DQ-262).</summary>
        public static readonly Thickness EmptyMargin = new(ListPaddingHorizontal + RowPaddingHorizontal, ListPaddingVertical);
    }

    public static class ThreadHeader
    {
        public const double PaddingVertical = 12;
        public const double PaddingHorizontal = 20;
        public const double Gap = 12;
        public const double BorderWidth = 1;
        public const double BranchPillPaddingVertical = 3;
        public const double BranchPillPaddingHorizontal = 9;
        public const double BranchPillGap = 6;
        public const double BranchIconSize = 11;
        public const double BranchIconStroke = 2.5;

        /// <summary>The folder icon on a My checkout thread's chip (DQ-63; States.dc.html).</summary>
        public const double CheckoutIconSize = 12;
        public const double CheckoutIconStroke = 2.2;
        public const double ButtonRadius = 8;
        public const double ButtonBorder = 1;
        public const double PauseButtonPaddingVertical = 6;
        public const double PauseButtonPaddingHorizontal = 12;
        public const double ToggleButtonPaddingVertical = 5;
        public const double ToggleButtonPaddingHorizontal = 10;
        public const double ToggleButtonGap = 8;
        public const double KeyCapPaddingVertical = 3;
        public const double KeyCapPaddingHorizontal = 5;
        public const double KeyCapRadius = 4;
        public const double KeyCapBorder = 1;

        /// <summary>
        /// The ⋯ button (ThreadHeader, Main): 30 by 31, radius 8, the 16px dots at stroke 2.4. ThreadSingle draws it 30
        /// square; the frames answering the header (ThreadHeader, Main, WsNew) draw 31.
        /// </summary>
        public const double MoreButtonSize = 30;
        public const double MoreButtonHeight = 31;
        public const double MoreIconSize = 16;
        public const double MoreIconStroke = 2.4;

        /// <summary>DQ-80: the title is cut at its end down to this before anything else gives way.</summary>
        public const double TitleMinWidth = 120;

        /// <summary>DQ-80: the spacer between the left-hand parts and the buttons is never narrower (flex: 1 0 8px).</summary>
        public const double SpacerMinWidth = 8;

        /// <summary>DQ-80 (ThreadHeader, 656 px): the location chip as its icon, a 24 by 22 pill with a 12 px icon at stroke 2.2.</summary>
        public const double ChipIconWidth = 24;
        public const double ChipIconHeight = 22;
        public const double ChipIconSize = 12;
        public const double ChipIconStroke = 2.2;

        /// <summary>DQ-80 (ThreadHeader, 520 px): Changes as the panel icon, 33 by 31 in its 1px border, the icon 15 at stroke 2.</summary>
        public const double ChangesIconButtonWidth = 33;
        public const double ChangesIconSize = 15;
        public const double ChangesIconStroke = 2;

        /// <summary>
        /// DQ-72 (ThreadHeader): the not-recorded dot, 8 px of warn reaching 3 px past the button's top right corner
        /// (right -3, top -3), ringed by 2 px of the header's surface.
        /// </summary>
        public const double NotRecordedDot = 8;
        public const double NotRecordedRing = 2;
        public const double NotRecordedOffset = 3;

        /// <summary>The ring and the dot as one 12 px circle; its box reaches past the button's corner by this.</summary>
        public const double NotRecordedRingSize = NotRecordedDot + (2 * NotRecordedRing);
        public const double NotRecordedReach = NotRecordedOffset + NotRecordedRing;

        /// <summary>The header's row is as tall as its tallest button even when it holds none (WsNew: 56 with the border).</summary>
        public const double ContentMinHeight = 31;

        public static readonly Thickness Padding = new(PaddingHorizontal, PaddingVertical);
        public static readonly Thickness LocationPillPadding = new(BranchPillPaddingHorizontal, BranchPillPaddingVertical);

        public static readonly Thickness KeyCapPadding = new(KeyCapPaddingHorizontal, KeyCapPaddingVertical);

        /// <summary>Changes and Terminal (ThreadHeader, Main.dc.html): padding 5 10 inside a 1px border.</summary>
        public static readonly Thickness ToggleButtonPadding = new(ToggleButtonPaddingHorizontal, ToggleButtonPaddingVertical);

        /// <summary>The not-recorded dot's box reaches past the button's top right corner: a margin of minus this on those sides.</summary>
        public static readonly Thickness NotRecordedMargin = new(0, -NotRecordedReach, -NotRecordedReach, 0);
    }

    public static class Composer
    {
        public const double OuterPaddingTop = 8;
        public const double OuterPaddingHorizontal = 24;
        public const double OuterPaddingBottom = 16;
        public const double Radius = 12;
        public const double Border = 1;
        public const double PaddingTop = 12;
        public const double PaddingHorizontal = 14;
        public const double PaddingBottom = 10;
        public const double Gap = 10;
        public const double ChipGap = 8;
        public const double ChipRadius = 8;
        public const double ChipBorder = 1;
        public const double ChipPaddingVertical = 4;
        public const double ChipPaddingHorizontal = 9;
        public const double ChipInnerGap = 6;
        public const double ChevronSize = 10;
        public const double ChevronStroke = 3;

        /// <summary>A chosen workflow's icon on the agent chip (DQ-124, WorkflowRows): 12 px at 2.2.</summary>
        public const double ChipIconSize = 12;
        public const double ChipIconStroke = 2.2;
        public const double HintGap = 6;
        public const double SendButtonSize = 30;
        public const double SendButtonRadius = 8;
        public const double SendIconSize = 14;
        public const double SendIconStroke = 2.5;

        /// <summary>WsNew: the return icon in the key cap beside Start thread, 11 px at stroke 2.2 (delta 2026-12-01, item 3).</summary>
        public const double ReturnIconSize = 11;
        public const double ReturnIconStroke = 2.2;

        /// <summary>The new-thread form (WsNew): a wider top padding and gap, a 64px input, and a row under the box.</summary>
        public const double NewThreadMaxWidth = 820;
        public const double NewThreadPaddingTop = 14;
        public const double NewThreadGap = 12;
        public const double NewThreadInputMinHeight = 68;
        public const double NewThreadOuterGap = 8;
        public const double UnderRowPaddingHorizontal = 4;

        /// <summary>
        /// The reply form's input is one line of 14px text, 22.5 in the frame, and grows to six lines (spike S6): an <c>input</c> with the
        /// frame's own line height, 1.45, and 1px above and below.
        /// </summary>
        public const double ReplyInputMinHeight = 22.5;
        public const double ReplyInputMaxHeight = 123.8;
        public const double ReplyInputInsetVertical = 1;

        /// <summary>The new-thread form's input at six lines: the frame's <c>textarea</c>, with a line height of 1.6 and its 2px padding.</summary>
        public const double NewThreadInputMaxHeight = 138.4;
        public const double NewThreadInputInsetVertical = 2;

        /// <summary>The text view's own inset at the sides, which both of the frames' inputs have as padding.</summary>
        public const double InputInsetHorizontal = 2;

        /// <summary>PLACEHOLDER: the scroll bar the input shows at its maximum height is not drawn in any frame.</summary>
        public const double ScrollBarWidth = 6;
        public const double ScrollBarRadius = 3;

        public static readonly Thickness OuterPadding = new(OuterPaddingHorizontal, OuterPaddingTop, OuterPaddingHorizontal, OuterPaddingBottom);
        public static readonly Thickness ReplyPadding = new(PaddingHorizontal, PaddingTop, PaddingHorizontal, PaddingBottom);
        public static readonly Thickness NewThreadPadding = new(PaddingHorizontal, NewThreadPaddingTop, PaddingHorizontal, PaddingBottom);
        public static readonly Thickness ChipPadding = new(ChipPaddingHorizontal, ChipPaddingVertical);
        public static readonly Thickness UnderRowPadding = new(UnderRowPaddingHorizontal, 0);
    }

    /// <summary>The terminal drawer (WsTerminal; feature 0044) and the chips of its lines.</summary>
    public static class Terminal
    {
        /// <summary>DQ-9: 232 high at first, never under 140, at most 60 % of the window.</summary>
        public const double DefaultHeight = 232;
        public const double MinHeight = 140;

        /// <summary>In a drawer lower than this, "Send selection to thread" is in the foot's row: over it, the text would have under two lines left.</summary>
        public const double RoomySelectionHeight = 178;
        public const double MostOfWindow = 0.6;

        /// <summary>What the drawer leaves of the transcript above the composer, while the window has it to give.</summary>
        public const double TranscriptMinHeight = 80;

        public const double Border = 1;

        /// <summary>The splitter: the drawer's 1 px top border, 6 px to take hold of, 2 px of accent while it is held (DQ-9).</summary>
        public const double SplitterHeight = 6;
        public const double SplitterHeld = 2;

        /// <summary>How far one press of Up or Down moves the splitter.</summary>
        public const double SplitterStep = 16;

        /// <summary>The bar without its line, and every control in it, whatever is there (TerminalDrawer, DQ-402).</summary>
        public const double BarRowHeight = 36;
        public const double BarControlHeight = 24;
        public const double BarGap = 4;
        public const double TabGap = 6;
        public const double TabRadius = 6;
        public const double TabDot = 7;
        public const double TabMark = 10;
        public const double TabMarkStroke = 3;
        public const double TabLock = 10;
        public const double TabLockStroke = 2.5;
        public const double CloseIcon = 12;
        public const double CloseStroke = 2.5;
        public const double SmallButtonRadius = 6;
        public const double HeaderGap = 8;
        public const double FootGap = 14;
        public const double FontSize = 12;
        public const double LineHeight = 20.4;
        public const double TextPaddingVertical = 10;
        public const double TextPaddingHorizontal = 16;

        /// <summary>Over a shell's text in the lowest drawer, where there is nothing under it (TerminalDrawer, "At its lowest").</summary>
        public const double LowTextTop = 4;

        /// <summary>The cursor of the user's shell as the frame draws it; as a line under or beside a character, and round one that hasn't the keys (DQ-398).</summary>
        public const double ShellCursorWidth = 7;
        public const double ShellCursorHeight = 14;
        public const double ShellCursorLine = 2;
        public const double ShellCursorRing = 1;

        /// <summary>The thickness of an underline in the user's shell.</summary>
        public const double ShellLine = 1;

        /// <summary>The scroll bar of the user's shell (DQ-399): how far from the view's edge, and the least its thumb is.</summary>
        public const double ShellThumbMargin = 3;
        public const double ShellThumbLeast = 24;
        /// <summary>Split (WsTerminal): two tabs side by side, a line between them, and the accent over the one with the keys.</summary>
        public const double SplitGap = 1;
        public const double SplitAccent = 2;

        /// <summary>A shell's × in a box of its own, 8 after the name and 6 from the tab's right (TerminalDrawer, DQ-402).</summary>
        public const double ShellTabClose = 11;
        public const double ShellTabCloseStroke = 2.2;
        public const double ShellTabCloseHit = 16;
        public const double ShellTabCloseRight = 6;
        public const double ShellTabCloseGap = 8;

        /// <summary>"+" (TerminalDrawer): a 13 px cross in a box as wide as it is high.</summary>
        public const double NewIcon = 13;
        public const double NewStroke = 2;

        /// <summary>"Waiting for you" (TerminalDrawer, DQ-393): the top bar's needs-you mark in a pill.</summary>
        public const double WaitingGap = 6;

        /// <summary>A bar's height, for the size of the first shell, whose bar isn't there to measure.</summary>
        public const double BarHeight = 19;

        /// <summary>The menu of a shell keeps this far from the drawer's edges.</summary>
        public const double MenuMargin = 4;
        public const double ChipRadius = 8;
        public const double ChipGap = 8;

        /// <summary>How many lines of the message's chips are drawn at once, the half to show that there are more (the frame has one chip; the two and a half are the designer's, 2026-12-27).</summary>
        public const double ChipLines = 2.5;

        /// <summary>The space round a × in a tab, so it can be pressed: the lock's place, and as much again on each side.</summary>
        public const double TabCloseHit = 18;

        /// <summary>How long a tab's × stays after the pointer left the tab.</summary>
        public static readonly TimeSpan TabCloseLinger = TimeSpan.FromMilliseconds(100);
        public const double FadeWidth = 24;

        /// <summary>The mark at the view's right edge of a line that goes on past it.</summary>
        public const double MoreWidth = 16;

        /// <summary>What it leaves at the edge for the scroll bar that comes over the text.</summary>
        public const double MoreMargin = 10;

        /// <summary>Jump to the end (TerminalDrawer): a pill with an arrow, 18 from the right, clear of the scroll bar.</summary>
        public const double JumpIcon = 11;
        public const double JumpStroke = 2.4;
        public const double JumpGap = 6;
        public static readonly Thickness JumpMargin = new(0, 0, 18, 10);

        /// <summary>A shell's menu (TerminalDrawer, DQ-400), whose rows have no mark and no icon.</summary>
        public const double MenuWidth = 290;
        public const double ProblemGap = 6;

        public static readonly Thickness BarPadding = new(12, 0);
        public static readonly Thickness TabPadding = new(10, 0);
        public static readonly Thickness ShellTabPadding = new(10, 0, ShellTabCloseGap + ShellTabCloseHit + ShellTabCloseRight, 0);
        public static readonly Thickness ShellTabCloseMargin = new(0, 0, ShellTabCloseRight, 0);
        public static readonly Thickness MaximisePadding = new(9, 0);
        public static readonly Thickness WaitingPadding = new(11, 0);
        public static readonly Thickness JumpPadding = new(11, 3);
        public static readonly Thickness ClosePadding = new(6, 0);

        /// <summary>"Run again in my shell" on a command's bar (WsTerminal).</summary>
        public static readonly Thickness RunAgainPadding = new(8, 2);

        /// <summary>What Saffron says of the shells: a row under the place's heading (TerminalDrawer, DQ-404).</summary>
        public const double NoticeRadius = 8;
        public const double NoticeGap = 8;
        public const double NoticeMark = 13;
        public const double NoticeMarkStroke = 2.2;
        public static readonly Thickness NoticeMargin = new(12, 6, 12, 0);
        public static readonly Thickness NoticePadding = new(10, 5, 8, 5);

        /// <summary>The drawer with nothing in it (TerminalDrawer, DQ-392).</summary>
        public const double EmptyGap = 12;
        public static readonly Thickness OpenShellPadding = new(10, 5);
        public static readonly Thickness HeaderPadding = new(16, 6, 16, 0);
        public static readonly Thickness TextPadding = new(TextPaddingHorizontal, TextPaddingVertical);
        public static readonly Thickness SelectionPadding = new(16, 0, 16, 10);
        public static readonly Thickness FootSelectionPadding = new(16, 0);
        public static readonly Thickness TextMargin = new(0, TextPaddingVertical, 0, 0);
        public static readonly Thickness SendPadding = new(10, 4);
        public static readonly Thickness FootPadding = new(16, 5);
        public static readonly Thickness ChipPadding = new(10, 4, 8, 4);
        public static readonly Thickness ChipRemovePadding = new(2, 0);

        /// <summary>A sent message's chip has no ×, so its sides are alike (DQ-395).</summary>
        public static readonly Thickness SentChipPadding = new(10, 4);
    }

    /// <summary>
    /// In place of the composer when a project's folder is missing (Projects.dc.html, "A thread in a missing project"):
    /// a card with a 1 px border, radius 12, <c>surface</c>, padding 14, gap 12; a 16 px warn triangle at stroke 2; the
    /// path in Geist Mono 12.
    /// </summary>
    public static class MissingProject
    {
        public const double Border = 1;
        public const double Radius = 12;
        public const double PaddingAll = 14;
        public const double Gap = 12;
        public const double IconSize = 16;
        public const double IconStroke = 2;
        public const double PathFontSize = 12;

        public static readonly Thickness Padding = new(PaddingAll);
    }

    /// <summary>
    /// A tooltip (DQ-92, frame Details): 12 px title-ink on panel-bg, 1 px border, radius 6, padding 4 by 8, the keys 10 px
    /// after the name; 6 px under its control; the popover's shadow at a third of its size, pop-shadow at 0 6 18.
    /// </summary>
    public static class Tooltip
    {
        public const double Gap = 6;
        public const double KeysGap = 10;
        public const double Border = 1;
        public const double Radius = 6;
        public const double PaddingVertical = 4;
        public const double PaddingHorizontal = 8;
        public const double ShadowOffsetY = 6;
        public const double ShadowBlur = 18;

        /// <summary>
        /// The widest a tooltip is drawn; a longer name wraps (infosec review of the third round, L-3). Not in the frame: a
        /// design question for the designer, recorded in ADR 0049.
        /// </summary>
        public const double MaxWidth = 360;

        /// <summary>A link's site (ReplyMarkdown, DQ-369): radius 8, padding 5 10.</summary>
        public const double SiteRadius = 8;

        public static readonly Thickness SitePadding = new(10, 5);

        public static readonly Thickness Padding = new(PaddingHorizontal, PaddingVertical);
    }

    /// <summary>
    /// CommitMessages, "The review rule" (DQ-201, DQ-218): the box at radius 10 and padding 12 14, its parts 10 apart; a reviewer's agent, 150 wide, its condition and
    /// Remove, 8 apart; the info mark, 13 at stroke 2.2, 8 before its words.
    /// </summary>
    public static class RuleEditor
    {
        public const double Border = 1;
        public const double Radius = 10;
        public static readonly Thickness Padding = new(14, 12);
        public const double Gap = 10;
        public const double RowGap = 8;
        public const double ProblemGap = 4;
        public const double AgentWidth = 150;

        /// <summary>A name before "· project": what is left of 150 after the padding, the mark and the chevron. A longer one is cut short.</summary>
        public const double NameWidth = 62;

        /// <summary>A name alone: what is left of 150 after the padding and the chevron.</summary>
        public const double NameAloneWidth = 110;
        public const double FieldPaddingVertical = 6;
        public const double FieldPaddingHorizontal = 10;
        public static readonly Thickness AgentPadding = new(FieldPaddingHorizontal, 0);

        /// <summary>The width is given to what is in the border: the backend's border sizes to its content (Saffron.Platform.Linux, gap 1).</summary>
        public const double AgentInside = AgentWidth - (2 * (FieldPaddingHorizontal + Border));
        public const double AgentGap = 4;
        public const double FieldRadius = 8;

        /// <summary>A 12 px line in padding 6 and the border, as the browser draws the frame's field.</summary>
        public const double FieldHeight = 30;
        public const double ChevronSize = 10;
        public const double ChevronStroke = 3;
        public const double RemoveSize = 26;
        public const double RemoveIcon = 12;
        public const double RemoveStroke = 2.2;
        public const double InfoSize = 13;
        public const double InfoStroke = 2.2;
        public const double InfoGap = 8;
        public static readonly Thickness InfoMargin = new(0, 3, 0, 0);
    }

    /// <summary>
    /// The popover a chevron chip opens (DQ-48, DQ-61; Projects.dc.html): <c>panel-bg</c>, a 1 px border, radius 10,
    /// <c>pop-shadow</c> at 0 12 32, 4 px padding, 240 to 360 wide (delta 2026-12-07: past that, second lines wrap) and
    /// at most 360 tall; rows 32 px, radius 7, padding 7 9, a 13 px check column.
    /// </summary>
    public static class Popover
    {
        public const double MinWidth = 240;
        public const double MaxWidth = 360;
        public const double MaxHeight = 360;

        /// <summary>The agent chip's list, as WorkflowRows draws it at its real size (DQ-124): 340, its rows 330.</summary>
        public const double AgentListWidth = 340;

        public const double Radius = 10;
        public const double Border = 1;
        public const double Padding = 4;
        public const double RowGap = 1;
        public const double ShadowOffsetY = 12;
        public const double ShadowBlur = 32;

        /// <summary>The gap between the anchor chip and the surface: the frame's 6 px column gap.</summary>
        public const double AnchorGap = 6;

        public const double RowMinHeight = 32;
        public const double RowRadius = 7;
        public const double RowPaddingVertical = 7;
        public const double RowPaddingHorizontal = 9;
        public const double RowGapInside = 8;
        public const double CheckSize = 13;
        public const double CheckStroke = 2.6;
        public const double IconSize = 13;
        public const double IconStroke = 2;
        public const double DetailTop = 1;
        public const double DetailGap = 5;
        public const double WarnIconSize = 11;
        public const double WarnIconStroke = 2.2;
        public const double WarnIconTop = 2;

        /// <summary>The triangle of a row that can't be chosen (LoopsAndStages, DQ-208): 12, and 6 to the reason.</summary>
        public const double QuietWarnIconSize = 12;
        public const double QuietDetailGap = 6;

        /// <summary>A row that can't be chosen: its words at 55% (WorkflowRows, DQ-124).</summary>
        public const double DimmedOpacity = 0.55;

        public const double SectionMarginTop = 6;
        public const double SectionMarginBottom = 2;
        public const double SectionPaddingHorizontal = 9;

        public const double SeparatorHeight = 1;
        public const double SeparatorMargin = 4;

        public const double FilterMarginSide = 2;
        public const double FilterMarginBottom = 4;
        public const double FilterPaddingVertical = 6;
        public const double FilterPaddingHorizontal = 9;
        public const double FilterRadius = 8;
        public const double FilterBorder = 1;
        public const double FilterGap = 8;
        public const double FilterIconSize = 12;
        public const double FilterIconStroke = 2;

        /// <summary>The filter's text line: 12 px at the inherited 1.45.</summary>
        public const double FilterTextHeight = 17.4;

        /// <summary>The filter block's height with its margins, taken from the list's scroll height.</summary>
        public const double FilterBlockHeight = FilterMarginSide + FilterMarginBottom + (2 * (FilterPaddingVertical + FilterBorder)) + FilterTextHeight;

        /// <summary>The surface's minimum width less its border and padding: what its content is held to.</summary>
        public const double ContentMinWidth = MinWidth - (2 * (Border + Padding));

        /// <summary>The rows' scroll height: the surface's maximum less its border and padding.</summary>
        public const double ListMaxHeight = MaxHeight - (2 * (Border + Padding));

        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness SectionMargin = new(SectionPaddingHorizontal, SectionMarginTop, SectionPaddingHorizontal, SectionMarginBottom);

        /// <summary>A note at the list's end (DQ-118, SkillsDetails): 5 above, 9 at the sides, 7 below.</summary>
        public const double NotePaddingTop = 5;
        public static readonly Thickness NotePadding = new(RowPaddingHorizontal, NotePaddingTop, RowPaddingHorizontal, RowPaddingVertical);

        /// <summary>The list's line when there is nothing to choose (DQ-118, SkillsDetails): 8 by 9.</summary>
        public const double EmptyPaddingVertical = 8;
        public static readonly Thickness EmptyPadding = new(RowPaddingHorizontal, EmptyPaddingVertical);
        public static readonly Thickness SeparatorMargins = new(0, SeparatorMargin);
        public static readonly Thickness FilterMargin = new(FilterMarginSide, FilterMarginSide, FilterMarginSide, FilterMarginBottom);
        public static readonly Thickness FilterPadding = new(FilterPaddingHorizontal, FilterPaddingVertical);
        public static readonly Thickness DetailMargin = new(0, DetailTop, 0, 0);
        public static readonly Thickness WarnIconMargin = new(0, WarnIconTop, 0, 0);
    }

    /// <summary>
    /// The new-thread form's states beside the chips (Projects.dc.html; DQ-15, DQ-53, DQ-54): the line under the chips,
    /// the static chip, the spinner in Start thread and the first-run card above a disabled composer (FirstRun.dc.html).
    /// </summary>
    public static class NewThreadStates
    {
        /// <summary>
        /// A refused start's line (WorkflowRows, "A start that is refused"): a 12 px cross at stroke 3 in danger, 3 down and 8
        /// before the words.
        /// </summary>
        public const double RefusalCrossSize = 12;
        public const double RefusalCrossStroke = 3;
        public const double RefusalCrossTop = 3;
        public const double RefusalCrossGap = 8;

        public static readonly Thickness RefusalCrossMargin = new(0, RefusalCrossTop, RefusalCrossGap, 0);

        /// <summary>A static chip: the chip's padding and border width, the border transparent (DQ-20, DQ-53).</summary>
        public const double StaticChipIconSize = 12;
        public const double StaticChipIconStroke = 2.2;

        /// <summary>The chip's padding with its transparent 1 px border folded in, so a static chip is as big as a button chip.</summary>
        public static readonly Thickness StaticChipPadding = new(
            Composer.ChipPaddingHorizontal + Composer.ChipBorder, Composer.ChipPaddingVertical + Composer.ChipBorder);

        public const double SpinnerSize = 14;

        /// <summary>The spinner's path data is drawn in a 14-unit box (<c>IconPaths.Spinner</c>).</summary>
        public const double SpinnerViewBox = 14;
        public const double SpinnerStroke = 2;

        /// <summary>The disabled composer and the read-only text while a worktree is made (DQ-15, DQ-54).</summary>
        public const double DimmedOpacity = 0.5;

        /// <summary>When "Large checkouts can take a minute." joins the line (DQ-54).</summary>
        public static readonly TimeSpan SlowWorktreeAfter = TimeSpan.FromSeconds(5);

        public const double LineGap = 8;

        public const double CardRadius = 12;
        public const double CardBorder = 1;
        public const double CardPaddingVertical = 16;
        public const double CardPaddingHorizontal = 18;
        public const double CardGap = 16;
        public const double CardTextGap = 2;
        public const double CardIconTile = 36;
        public const double CardIconTileRadius = 10;
        public const double CardIconSize = 16;
        public const double CardIconStroke = 2;

        /// <summary>The gap between the card and the composer under it.</summary>
        public const double CardToComposer = 10;

        public static readonly Thickness CardPadding = new(CardPaddingHorizontal, CardPaddingVertical);

        /// <summary>Open Providers, filled: a text button's padding with its transparent 1 px border folded in.</summary>
        public static readonly Thickness FilledButtonPadding = new(
            TextButton.PaddingHorizontal + TextButton.Border, TextButton.PaddingVertical + TextButton.Border);
    }

    /// <summary>The 28px mark and one line in the middle of an empty thread (WsNew).</summary>
    public static class EmptyState
    {
        public const double MarkSize = 28;
        public const double MarkStroke = 1.5;

        /// <summary>The crocus, single colour in the secondary ink at 80% (WsNew, delta 2026-12-01).</summary>
        public const double MarkOpacity = 0.8;
        public const double Gap = 8;
        public const double Padding = 24;
    }

    /// <summary>
    /// A start-up page and a destination that is not built (frame Dialogs, DQ-24 and DQ-25): centred, the 40px mark at
    /// 50% or the rail icon at 80%, 10 between, a sentence at most 360 wide, the buttons 4 further down.
    /// </summary>
    public static class StartupPage
    {
        public const double MarkSize = 40;
        public const double MarkOpacity = 0.5;
        public const double IconStroke = 1.5;
        public const double IconOpacity = 0.8;
        public const double Gap = 10;
        public const double Padding = 20;
        public const double SentenceMaxWidth = 360;
        public const double ButtonsTopMargin = 4;

        public static readonly Thickness ButtonsMargin = new(0, ButtonsTopMargin, 0, 0);
    }

    /// <summary>The transcript (Main, section "Thread").</summary>
    public static class Transcript
    {
        public const double PaddingTop = 20;
        public const double PaddingHorizontal = 24;
        public const double PaddingBottom = 8;
        public const double RowGap = 14;
        public const double ListItemGap = 4;
        public const double ListIndent = 22;
        public const double BubbleMaxWidthFraction = 0.78;
        public const double BubbleRadius = 10;
        public const double BubbleBorder = 1;
        public const double BubblePaddingVertical = 10;
        public const double BubblePaddingHorizontal = 14;
        public const double InlineCodeSize = 12.5;

        /// <summary>An image's address after its link (RunAnswers, DQ-515).</summary>
        public const double ImageAddressSize = 12;
        public const double ErrorGap = 8;

        /// <summary>A row not yet measured is assumed this tall: a paragraph of two or three lines.</summary>
        public const double RowEstimate = 60;

        /// <summary>Rows are realised this far above and below what is in view (spike S2).</summary>
        public const double Overscan = 300;

        public static readonly Thickness BubblePadding = new(BubblePaddingHorizontal, BubblePaddingVertical);
        public static readonly Thickness RowPadding = new(PaddingHorizontal, 0, PaddingHorizontal, RowGap);
        public static readonly Thickness ListItemPadding = new(PaddingHorizontal, 0, PaddingHorizontal, ListItemGap);
        public static readonly Thickness ListPadding = new(0, PaddingTop, 0, 0);
    }

    /// <summary>What a reply's blocks add to the thread's own sizes (feature 0041; ReplyMarkdown, DQ-360 to DQ-365).</summary>
    public static class Reply
    {
        /// <summary>A quote's bar, and how far what is in the quote is moved for it.</summary>
        public const double QuoteBar = 3;
        public const double QuoteStep = 15;

        /// <summary>A list item's marker that is wider than the indent keeps this from the words.</summary>
        public const double MarkerGap = 6;

        public const double RuleLine = 1;
        public const double RuleWidth = 120;
        public const double RuleHeight = 9;

        public const double InfoGap = 4;
        public static readonly Thickness CodePadding = new(14, 10);

        private const double CodeInHeading1 = 15.5;
        private const double CodeInHeading2 = 14;

        /// <summary>Code among a heading's words, as much smaller than them as in a paragraph.</summary>
        public static double CodeSizeInHeading(int level) => level switch { 1 => CodeInHeading1, 2 => CodeInHeading2, _ => Transcript.InlineCodeSize };
    }

    /// <summary>A table in a reply (feature 0041, AC-10; ReplyMarkdown, DQ-366 and DQ-367).</summary>
    public static class ReplyTable
    {
        public const double CellPaddingHorizontal = 10;
        public const double CellPaddingVertical = 6;
        public const double Line = 1;

        /// <summary>No column whose text wants more is narrower; with too many of them the table scrolls sideways.</summary>
        public const double SmallestColumn = 120;

        /// <summary>A row of one line, more or less: how high a table not yet measured is taken to be.</summary>
        public const double RowGuess = 36;

        /// <summary>The room under a table that scrolls, for its bar.</summary>
        public const double BarRoom = 10;

        /// <summary>How far Left and Right scroll it.</summary>
        public const double SidewaysStep = 60;

        /// <summary>"Copied" 8 right of the table (DQ-518), or over its top right where there is no room (ReplyMarkdown, DQ-367).</summary>
        public const double CopiedGap = 8;
        public const double CopiedRight = 8;
        public const double CopiedTop = 7;
        public const double CopiedRadius = 6;
        public static readonly Thickness CopiedPadding = new(8, 1);
    }

    /// <summary>Selecting text across a thread (DELTA-2026-12-27-text-selection).</summary>
    public static class TextSelection
    {
        /// <summary>A pointer that moved further than this from where it was pressed is selecting; until then it is pressing.</summary>
        public const double PressReach = 8;

        /// <summary>How fast the thread moves with the pointer past its edge, in pixels a second: at the edge, more for each pixel past it, and at most.</summary>
        public const double ScrollSpeed = 120;
        public const double ScrollSpeedPerPixel = 16;
        public const double ScrollSpeedMost = 4800;

        /// <summary>What Saffron says of a copy (DQ-463), over the end of the place it was made in: the mark is 13 at stroke 2.2, 8 before the words.</summary>
        public static readonly Thickness NoticeMargin = new(16, 0, 16, 12);

        /// <summary>While a dialog is open: 12 from the window's upper edge (DQ-494).</summary>
        public static readonly Thickness NoticeOverDialogMargin = new(16, 12, 16, 0);

        /// <summary>In a thread it is 8 above the message box, which is what the box has above it.</summary>
        public static readonly Thickness NoticeOverMessageMargin = new(16, 0, 16, NoticeOverMessage - Composer.OuterPaddingTop);
        public static readonly Thickness NoticePadding = new(12, 7);
        public const double NoticeOverMessage = 8;
        public const double NoticeGap = 8;
        public const double NoticeMark = 13;
        public const double NoticeMarkStroke = 2.2;
        public const double NoticeBorder = 1;
        public const double NoticeRadius = 8;
    }

    /// <summary>
    /// The tool box (Main lines 163 to 169, WsFailed lines 88 to 90): consecutive tool calls share one box, 1px
    /// border, radius 10, term-bg, padding 10 by 14, rows 3 apart, Geist Mono 12.5 at line height 1.6. Each
    /// call is its own fixed-height row of the virtual list (feature 0002, section 6.2).
    /// </summary>
    public static class ToolBox
    {
        public const double Border = 1;
        public const double Radius = 10;
        public const double PaddingVertical = 10;
        public const double PaddingHorizontal = 14;
        public const double Gap = 3;

        /// <summary>The characters what a search looked for keeps, however long where it looked is (DQ-512).</summary>
        public const int LeastPattern = 8;

        /// <summary>From what the agent was told of a refusal to what only the user is (DQ-534).</summary>
        public const double ReasonGap = 8;

        /// <summary>From a box to what comes after it, as over it (DQ-431).</summary>
        public const double GapUnder = Transcript.RowGap;

        /// <summary>
        /// How far a row that goes on from another lies over it. The rows meet at whole pixels, which are parts of the screen's own at 125 and 150%: two edges that
        /// each cover a part of one pixel let the background through. The fill goes further, over the edge of the border's colour under it.
        /// </summary>
        public const double Overlap = 1;
        public const double FillOverlap = 2;

        /// <summary>Under an opened call's boxes when another row follows: the ring of the last one, and what the next row lies over.</summary>
        public const double GapUnderBoxes = ButtonStates.FocusRingGap + ButtonStates.FocusRingWidth + FillOverlap;

        /// <summary>12.5px at line height 1.6.</summary>
        public const double LineHeight = 20;
        public const double NameColumn = 40;

        /// <summary>The most characters of a tool's name that are drawn: the longest of the CLI's own (infosec over e79b6919, L-3). One of over five makes its row's column wider.</summary>
        public const int LongestName = 12;
        public const double ColumnGap = 12;

        /// <summary>From the box's outer edge to its text: the border and the padding.</summary>
        public const double Inset = Border + PaddingVertical;
        public const double SideInset = Border + PaddingHorizontal;

        /// <summary>The target's size: what the characters that fit are counted in (DQ-30).</summary>
        public const double TargetFontSize = 12.5;

        /// <summary>Geist Mono's advance: every glyph is 600 of the font's 1000 units, so a character is 0.6 em wide (DQ-30).</summary>
        public const double MonoAdvanceEm = 0.6;

        /// <summary>
        /// States, DQ-31/39: the tail under a row, 11.5px in lines of 17 (not the 17.25 of line height 1.5: a row is never a fraction of a pixel high,
        /// DELTA-2026-12-27-tool-rows), 1 above and 4 under, indented 52 (the name's
        /// column and its gap), behind a 2px border-color rule with 10 between the rule and the text.
        /// </summary>
        public const double TailLineHeight = 17;
        public const double TailMarginTop = 1;
        public const double TailMarginBottom = 4;
        public const double TailRule = 2;
        public const double TailRuleGap = 10;
        public const double TailIndent = NameColumn + ColumnGap;

        /// <summary>States: the mark before a running or waiting row's word, 6 before it: a 7px dot, a 6px diamond (radius 1).</summary>
        public const double StatusMarkGap = 6;
        public const double WorkingDot = 7;
        public const double WaitingDiamond = 6;
        public const double WaitingDiamondRadius = 1;

        /// <summary>
        /// The status word's size, as Text.ToolStatus draws it (TextStyles carries it for the style; kept here because the
        /// status column and the opened output's width are counted in it): the word is never cut (feature 0022, AC-7).
        /// </summary>
        public const double StatusFontSize = 11.5;

        /// <summary>How far lower the words at a row's right are drawn than in its middle: their smaller type then ends on the command's baseline (DELTA-2026-12-27-tool-rows).</summary>
        public const double StatusDrop = 2;

        /// <summary>A command row's hover, pressed and focus fill.</summary>
        public const double RowRadius = 6;

        /// <summary>
        /// Feature 0022, AC-3 (CommandRows, DQ-226): a command's opened output under its line and tail, from where the target starts, 4 under them and 6 over what comes next:
        /// a surface ground, a 1px border-color line, corners of 8, 8 by 12 inside, its lines the tail's (11.5 in 17), at most 320 high with its own scroll. Its foot, in Geist 12
        /// at 1.6 with 5 by 12 around it, under a line of its own.
        /// </summary>
        public const double OutputMaxHeight = 320;
        public const double OutputBorder = 1;
        public const double OutputPaddingVertical = 8;
        public const double OutputPaddingHorizontal = 12;
        public const double OutputRadius = 8;
        public const double OutputMarginTop = 4;
        public const double OutputMarginBottom = 6;
        public const double OutputFootPadding = 5;
        public const double OutputFootLine = 19.2;
        public const double OutputFootHeight = OutputBorder + (2 * OutputFootPadding) + OutputFootLine;

        /// <summary>One of the lines under a command Saffron didn't run (CommandRows, DQ-228): Geist 12.5 at 1.5.</summary>
        public const double WhyLineHeight = 18.75;

        /// <summary>The most characters of the second of them: it can hold a path. All of it is in the opened row.</summary>
        public const int LongestWhy = 160;

        /// <summary>
        /// "network" (CommandRows, DQ-231): Geist 11 at 1.5 on surface-raised with 1 by 8 around it, fully rounded. The word is 42.845 wide by its font; a pixel more for how
        /// the letters are placed.
        /// </summary>
        public const double PillPaddingVertical = 1;
        public const double PillPaddingHorizontal = 8;
        public const double PillWidth = 44 + (2 * PillPaddingHorizontal);

        /// <summary>Between the input and the result of an opened call of a connection's tool.</summary>
        public const double BoxGap = 8;
    }

    /// <summary>The failure card (WsFailed lines 91 to 99): 1px danger border, radius 10, padding 14, gap 10.</summary>
    public static class FailureCard
    {
        public const double Border = 1;
        public const double Radius = 10;
        public const double Padding = 14;
        public const double Gap = 10;
        public const double TitleGap = 10;
        public const double ButtonGap = 8;

        /// <summary>Retry: no border, radius 8, padding 7 by 12, 13px semibold on the primary fill.</summary>
        public const double PrimaryRadius = 8;
        public const double PrimaryPaddingVertical = 7;
        public const double PrimaryPaddingHorizontal = 12;

        public static readonly Thickness PrimaryPadding = new(PrimaryPaddingHorizontal, PrimaryPaddingVertical);
    }

    /// <summary>
    /// A loop's earlier rounds folded into one row (WsRounds, "Rounds 1 and 2"): a 1px border-color box, radius 10, padding
    /// 9 by 12; a 12px chevron at stroke 2.5, the words, and the count in Geist Mono 11 at the right, 10 apart.
    /// </summary>
    public static class RoundsFold
    {
        public const double Border = 1;
        public const double Radius = 10;
        public const double PaddingVertical = 9;
        public const double PaddingHorizontal = 12;
        public const double Gap = 10;
        public const double ChevronSize = 12;
        public const double ChevronStroke = 2.5;

        public static readonly Thickness Padding = new(PaddingHorizontal, PaddingVertical);
    }

    /// <summary>
    /// What a workflow's question cards (feature 0016) add to the approval card's metrics, which they otherwise share: the
    /// rounds card (WsRounds) and the sign-off card (ThreadCards, DQ-10).
    /// </summary>
    public static class QuestionCard
    {
        /// <summary>
        /// What a blocked agent said (LoopsAndStages, DQ-236): its label 5 over the box, a <see cref="ReadBox"/> with no border and no heading of its own. At most eight and
        /// a half lines are shown at once, and as many as in any other such box where the window is <see cref="HighWindow"/> or higher (feature 0047, DQ-479). It stands over Saffron's
        /// sentence and the buttons, which have to be in view with it: it gives way to them, down to three lines.
        /// </summary>
        public const double SaidGap = 5;
        public const double SaidMostHeight = 188;
        public const double SaidMostInAHighWindow = ReadBox.MostHeight;
        public const double SaidLeastHeight = ReadBox.TextBottom + (3 * SaidLine);
        public const double HighWindow = 800;

        /// <summary>12.5px at line height 1.6.</summary>
        private const double SaidLine = 20;

        /// <summary>A command to accept (CommandCards, DQ-237): under a 1px line, padding 6, its name in 58 and its line 10 after that.</summary>
        public const double CommandRule = 1;
        public const double CommandNameWidth = 58;
        public const double CommandGap = 10;
        public static readonly Thickness CommandPadding = new(0, 6);

        /// <summary>
        /// The sign-off card's Approve and Stop: padding 6 by 12 inside a 1px border with no colour, drawn as padding 7 by 13
        /// and no border, so the button is the same size.
        /// </summary>
        public static readonly Thickness BorderedPadding =
            new(ApprovalCard.RaisedPaddingHorizontal + ApprovalCard.RaisedBorder, ApprovalCard.RaisedPaddingVertical + ApprovalCard.RaisedBorder);

        /// <summary>
        /// The sign-off card's diamond has no margin (ThreadCards), unlike the approval and rounds cards' 2px each side: the
        /// mark's 10px box is drawn in the frame's 7px slot, overhanging it by 1.5 each side.
        /// </summary>
        public static readonly Thickness GateMarkMargin = new(-SidePanel.DiamondOverhang, 0);

        /// <summary>The line after "Take over in the terminal" (TerminalMessages, DQ-411): a 13px mark of stroke 2.2, 3 lower than the line, and 8 to its words.</summary>
        public const double TakenOverGap = 8;
        public const double TakenOverIconSize = 13;
        public const double TakenOverIconStroke = 2.2;
        public static readonly Thickness TakenOverIconMargin = new(0, 3, 0, 0);
    }

    /// <summary>
    /// A text from outside in a box of its own (ConnectionsUse): 1px border, radius 8, a heading in padding 6 by 12, the text in 9 by 12 and at most 320 high, with its bar
    /// in room of its own beside it.
    /// </summary>
    public static class ReadBox
    {
        public const double Border = 1;
        public const double Radius = 8;
        public const double HeadingGap = 8;
        public const double MostHeight = 320;

        /// <summary>What an arrow key scrolls: two lines.</summary>
        public const double Step = 40;

        public static readonly Thickness HeadingPadding = new(12, 6);
        /// <summary>The room under the text is <see cref="TextBottom"/>, a part of its own.</summary>
        public static readonly Thickness TextPadding = new(12, TextBottom, 12, 0);
        public static readonly Thickness TextPaddingBesideBar = new(12, TextBottom, 12 + ReplyTable.BarRoom, 0);

        /// <summary>The room over the text, and under it.</summary>
        public const double TextBottom = 9;
    }

    /// <summary>
    /// The approval card (WsApproval lines 94 to 103; feature 0003, section 6.2): 1px accent border, radius 10, padding
    /// 14, gap 10; the command in a term-bg box; Allow once as Retry, Always allow and Deny raised; the filler.
    /// </summary>
    public static class ApprovalCard
    {
        /// <summary>Between why the card is the user's, the model's words and what it refused (feature 0046; no frame, DQ-530).</summary>
        public const double AnswerGap = 4;

        /// <summary>Between where a network card's command starts and the note on the last commit, in the line under it (RunAnswers, DQ-513).</summary>
        public const double UnderCommandGap = 14;

        /// <summary>A connection's card (ConnectionsUse): "Tool" and its name, 10 apart; its input's box.</summary>
        public const double ToolGap = 10;
        public static readonly Thickness InputPadding = new(12, 9);

        /// <summary>Between "Input" with its Copy and the box under it (DQ-421).</summary>
        public const double InputHeadingGap = 5;

        public const double Border = 1;
        public const double Radius = 10;
        public const double Padding = 14;
        public const double Gap = 10;
        public const double TitleGap = 10;

        /// <summary>The frame's diamond is a 7px square with a 2px margin each side: an 11px slot for the mark's 10px box.</summary>
        public const double MarkSideMargin = 2;
        public const double MarkSlot = Marks.Diamond + (2 * MarkSideMargin);

        /// <summary>A network card (CommandCards, DQ-232): the agent's words 10 after a 2px rule; the list of what it reaches 18 in, each after a 5px dot, 3 from the lines around it.</summary>
        public const double SaidRule = 2;
        public const double SaidGap = 10;
        public const double ReachGap = 3;
        public const double ReachIndent = 18;
        public const double ReachDot = 5;
        public static readonly Thickness ReachDotMargin = new(4, 8, 0, 0);

        public const double CommandRadius = 8;
        public const double CommandPaddingVertical = 8;
        public const double CommandPaddingHorizontal = 12;

        public const double ButtonGap = 8;

        /// <summary>Always allow and Deny: 1px border, radius 8, padding 6 by 12, on the raised surface.</summary>
        public const double RaisedBorder = 1;
        public const double RaisedRadius = 8;
        public const double RaisedPaddingVertical = 6;
        public const double RaisedPaddingHorizontal = 12;

        /// <summary>"The agent is paused", or "1 more waiting" in its place (DQ-38): flex 1, at least 120 wide, right-aligned.</summary>
        public const double PausedMinWidth = 120;

        /// <summary>The rule's own line (ThreadCards, DQ-36): a 12px shield at stroke 2.2, 6 before the sentence.</summary>
        public const double RuleGap = 6;
        public const double RuleIconSize = 12;
        public const double RuleIconStroke = 2.2;

        /// <summary>The pressed button's spinner (ThreadCards, DQ-46): 12px, 6 before the label.</summary>
        public const double SpinnerSize = 12;
        public const double SpinnerGap = 6;

        public static readonly Thickness MarkMargin = new((MarkSlot - SidePanel.DiamondBox) / 2, 0);
        public static readonly Thickness CommandPadding = new(CommandPaddingHorizontal, CommandPaddingVertical);
        public static readonly Thickness RaisedPadding = new(RaisedPaddingHorizontal, RaisedPaddingVertical);
    }

    /// <summary>
    /// Streaming (ThreadSingle, DQ-17): the model line 6 above the reply's first block, the "Claude" and "· sonnet" words
    /// 4 apart (a space); three 6px dots 5 apart, 12 under the tail block (the reply's 10 and the dots' own 2), pulsing over
    /// 1.2 s, each 0.2 s after the last, from 0.25 to 1 opacity; Interrupted's 11px square at stroke 2.2, 6 before its word.
    /// </summary>
    public static class Streaming
    {
        public const double ModelLineGap = 6;
        public const double ModelWordGap = 4;
        public const double Dot = 6;
        public const double DotGap = 5;
        public const double DotsTop = 12;
        public const uint PulseMilliseconds = 1200;
        public const uint PulseStaggerMilliseconds = 200;
        public const double PulseLow = 0.25;
        public const double InterruptedIconSize = 11;
        public const double InterruptedIconStroke = 2.2;
        public const double InterruptedGap = 6;

        /// <summary>The header's status (DQ-17): a 7px dot in warn, 6 before "Working" in 12px warn.</summary>
        public const double HeaderDot = 7;
        public const double HeaderGap = 6;
    }

    /// <summary>
    /// A workflow step's header row (Main.dc.html lines 133 to 139 and 146 to 151; feature 0013, section 6): its parts 10 apart,
    /// a 1px rule filling the space before the outcome. Handed off and Done: an 11px check at stroke 3, 5 before the word.
    /// Failed: a 12px cross at stroke 3, 6 before the word, as the frame's danger outcome.
    /// </summary>
    public static class StepHeader
    {
        public const double Gap = 10;
        public const double Rule = 1;
        public const double CheckSize = 11;
        public const double CheckStroke = 3;
        public const double CheckGap = 5;
        public const double CrossSize = 12;
        public const double CrossStroke = 3;
        public const double CrossGap = 6;

        /// <summary>A running step (Main.dc.html line 150): a 7px dot in warn, 5 before "Working" in 12px warn.</summary>
        public const double WorkingDot = 7;
        public const double WorkingGap = 5;

        /// <summary>Under the line, what a search for the project's commands that found none means (CommandRows, DQ-239).</summary>
        public const double NoteGap = 4;
    }

    /// <summary>The Retried divider (States, DQ-33): 8 between its parts, a 12px icon at stroke 2, a 1px rule, the note 4 under it and 20 in.</summary>
    public static class RetriedRow
    {
        public const double Gap = 8;
        public const double IconSize = 12;
        public const double IconStroke = 2;
        public const double Rule = 1;
        public const double NoteGap = 4;
        public const double NoteIndent = 20;

        /// <summary>A sentence that leaves the rule less than this wraps instead.</summary>
        public const double RuleLeast = 12;
    }

    /// <summary>
    /// A commit's row in the transcript (feature 0020, DQ-217; no frame): the Retried divider's look, the first line taking the room
    /// left and cut at its end, the branch at most 200 wide; the marks and the steps-ran summary on the note line under it (reviewer of
    /// stream B, Major 3).
    /// </summary>
    public static class CommitRow
    {
        public const double BranchMostWidth = 200;
    }

    /// <summary>
    /// What an agent returned (ThreadReturned and AgentsSheet, DQ-86): a 1px box, radius 10, on surface-alt. The header row:
    /// padding 8 10 8 14, its parts 10 apart, a 1px rule under it; the { } JSON toggle 1px, radius 7, padding 2 by 8. Each
    /// field: a 150 column for the name and the value 12 after it, padding 8 by 14, a 1px rule above every field but the
    /// first; the name 2 down. A one_of value's mark is 11 (the diamond 7), 7 before the word; paths 2 apart.
    /// </summary>
    public static class ReturnedBlock
    {
        public const double Border = 1;
        public const double Radius = 10;
        public const double HeaderGap = 10;
        public const double ToggleBorder = 1;
        public const double ToggleRadius = 7;
        public const double ToggleGap = 6;
        public const double NameColumn = 150;
        public const double ColumnGap = 12;
        public const double FieldPaddingVertical = 8;
        public const double FieldPaddingHorizontal = 14;
        public const double NameTop = 2;
        public const double Rule = 1;
        public const double MarkSize = 11;
        public const double MarkStroke = 3;
        public const double MarkGap = 7;
        public const double LineGap = 2;

        /// <summary>A literal inside an object's line: Geist Mono 12.5 in the line's body text.</summary>
        public const double MonoSize = 12.5;

        public static readonly Thickness HeaderPadding = new(14, 8, 10, 8);
        public static readonly Thickness TogglePadding = new(8, 2);
        public static readonly Thickness FieldPadding = new(FieldPaddingHorizontal, FieldPaddingVertical);

        /// <summary>DQ-100 (Details): the JSON view's padding, 10 by 14 and 12 at the foot, so its first character sits where the names did.</summary>
        public static readonly Thickness JsonPadding = new(FieldPaddingHorizontal, 10, FieldPaddingHorizontal, 12);
    }

    /// <summary>
    /// DQ-101 (Details): every link. Underlined at rest; hovered or pressed, a 2 px underline; the focus ring 2 px out at
    /// radius 3. The underline is drawn under the words, <see cref="UnderlineLift"/> above the foot of their line box.
    /// </summary>
    public static class Link
    {
        public const double FocusRadius = 3;
        public const double UnderlineRest = 1;
        public const double UnderlineHover = 2;
        public const double UnderlineLift = 2;
    }

    /// <summary>
    /// The end of a turn whose changes weren't recorded (ChangesPanel, DQ-75): as the Retried divider, a 12px warn
    /// triangle at stroke 2.2, the sentence and Why 12px, the rule and the time, 8 apart.
    /// </summary>
    public static class NotRecordedRow
    {
        public const double IconSize = 12;
        public const double IconStroke = 2.2;
    }

    /// <summary>
    /// The Events view of the right-hand panel (DQ-16, docs/design/ThreadSingle.dc.html, aside "Events"): rows 30 high,
    /// 16 in from the panel's edges, the seq, the time, the kind and the fields 10 apart, all Geist Mono 12; a filter
    /// field 16 in, 10 above the list.
    /// </summary>
    public static class EventLog
    {
        public const double RowHeight = 30;
        public const double RowPaddingHorizontal = 16;
        public const double ColumnGap = 10;

        /// <summary>The seq column, 36 (ThreadSingle, answered 2026-12-07): five digits of Geist Mono 12.</summary>
        public const double SeqColumn = 36;
        public const double TimeColumn = 62;

        /// <summary>The frame draws 108 (the answer says 120, which is 108 and most of the gap after it).</summary>
        public const double KindColumn = 108;
        public const double BorderWidth = 1;

        public const double FilterPaddingBottom = 10;
        public const double FilterFieldPaddingVertical = 6;
        public const double FilterFieldPaddingHorizontal = 10;
        public const double FilterFieldRadius = 8;
        public const double FilterFieldBorder = 1;
        public const double FilterIconSize = 13;
        public const double FilterIconStroke = 2;
        public const double FilterIconGap = 8;

        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, 0);
        public static readonly Thickness FilterPadding = new(DiffPanel.HeaderPaddingHorizontal, 0, DiffPanel.HeaderPaddingHorizontal, FilterPaddingBottom);
        public static readonly Thickness FilterFieldPadding = new(FilterFieldPaddingHorizontal, FilterFieldPaddingVertical);
    }

    /// <summary>The changes in the whole window beside the rail (feature 0050, AC-6; DQ-541; frame ChangesWindow).</summary>
    public static class ChangesWindow
    {
        public const double HeaderGap = 12;
        public static readonly Thickness HeaderPadding = new(20, 10);

        /// <summary>The header's row: the Commit button's 33, there or not.</summary>
        public const double HeaderRowHeight = 33;

        public const double FilesWidth = 300;

        /// <summary>The files in a window of the smallest width; between that and where the panel stands beside the thread they are this wide too.</summary>
        public const double FilesWidthNarrow = 220;
        public const double NarrowBelowWindowWidth = DiffPanel.OverlayBelowWindowWidth;

        /// <summary>The list's 12 by 8 inside its 1 px border. Its foot is under the last row's gap.</summary>
        public static readonly Thickness FilesMargin = new(8, 12, 8 + DiffPanel.BorderWidth, 12 - DiffPanel.FileGap);

        /// <summary>What stands over the list, or under it: the list's padding is between them.</summary>
        public static readonly Thickness StatusPadding = new(16, 12, 16, 0);
        public static readonly Thickness CommitPadding = new(12, 6);

        /// <summary>A diff line: 12.5 px at line height 1.7, 20 px each side.</summary>
        public const double DiffLineSize = 12.5;
        public const double DiffLineHeight = DiffLineSize * 1.7;
        public const double DiffLinePaddingHorizontal = 20;

        /// <summary>A file's header over its lines: 34 high with a 1 px line over it and under it, 10 between its parts, an 11 px chevron at stroke 2.6, the letter in 10.</summary>
        public const double FileHeaderHeight = 34;
        public const double FileHeaderGap = 10;
        public const double FileHeaderChevron = 11;
        public const double FileHeaderChevronStroke = 2.6;
        public const double FileHeaderMark = 10;
        public const double FileHeaderPathSize = 12;

        /// <summary>The space over a file's lines and under them.</summary>
        public const double FileSpace = 8;

        /// <summary>The gap between two hunks: 11 px at line height 1.7 between 4 and 4, a dashed line each side of its words, 10 from them.</summary>
        public const double GapHeight = (11 * 1.7) + 8;
        public const double GapSpace = 10;

        /// <summary>No frame: in place of a file that couldn't be read, its sentence and Try again.</summary>
        public const double FailedHeight = 40;

        /// <summary>How far from the view a file is read, in heights of the view: before it comes, and behind it.</summary>
        public const double ReadsAhead = 1;

        /// <summary>The bar of a request that waits (AC-6a).</summary>
        public const double BarGap = 10;
        public static readonly Thickness BarPadding = new(20, 8);
        public const double Diamond = 7;
        public const double DiamondRadius = 1;
        public const double DiamondRotation = 45;
        public static readonly Thickness DiamondMargin = new(1, 0);
        public static readonly Thickness ShowItPadding = new(10, 5);
    }

    /// <summary>
    /// The Changes panel beside a thread (docs/design/Main.dc.html lines 189 to 218; feature 0005, section 10.1).
    /// </summary>
    public static class DiffPanel
    {
        /// <summary>The panel's width, its 1px left border included (line 189: box-sizing border-box): the default.</summary>
        public const double Width = 420;
        public const double BorderWidth = 1;

        /// <summary>DQ-9, DQ-71, DQ-81: the right panel is 360 to 640 wide.</summary>
        public const double MinimumWidth = 360;
        public const double MaximumWidth = 640;

        /// <summary>DQ-71, DQ-81: in a window narrower than this the panel overlays the thread instead of squeezing it.</summary>
        public const double OverlayBelowWindowWidth = 1180;

        /// <summary>DQ-91 (Details): over the thread, a shadow on the left edge only, -12 0 32 pop-shadow, beside its border.</summary>
        public const double OverlayShadowOffsetX = -12;
        public const double OverlayShadowBlur = 32;

        /// <summary>DQ-91 (Details): over the thread, a close button at the header's right, 26 by 26, radius 6, a 13 cross at 2.2 in text-secondary.</summary>
        public const double CloseButtonSize = 26;
        public const double CloseIconSize = 13;
        public const double CloseIconStroke = 2.2;

        public const double HeaderPaddingVertical = 12;
        public const double HeaderPaddingHorizontal = 16;
        public const double HeaderGap = 10;

        // The markup says 2 and the reference's own boxes say 1.5 (This round ends at 1329, Whole thread starts at 1330.5;
        // DQ-79). Text is placed on whole pixels here, so the labels are 77 and 92 wide for the reference's 76.5 and
        // 91.5: with a gap of 1 the group is 174 wide at 1250, This round at 1252 and Whole thread at 1330, each within
        // 1 px of its box; with 2 the group was 175 at 1249 and two boxes were off by 1.5 (review R4 of slice 2d).
        public const double ScopeGap = 1;
        public const double ScopeRadius = 8;
        public const double ScopePaddingAll = 2;
        public const double ScopeButtonRadius = 6;
        public const double ScopeButtonPaddingVertical = 3;
        public const double ScopeButtonPaddingHorizontal = 9;

        public const double FileListPaddingHorizontal = 8;
        public const double FileListPaddingBottom = 10;
        public const double FileGap = 2;
        public const double FileRowRadius = 7;
        public const double FileRowPaddingVertical = 5;
        public const double FileRowPaddingHorizontal = 8;
        public const double FileRowGap = 8;
        public const double FileMarkWidth = 12;

        /// <summary>The path's letters (Mono12): the row cuts it to what fits.</summary>
        public const double FilePathSize = 12;

        /// <summary>A row is its 12px text at the inherited 1.45 line height and its padding: 27.4.</summary>
        public const double FileRowHeight = (12 * 1.45) + (2 * FileRowPaddingVertical);

        /// <summary>What a row takes in the list: itself and the gap under it.</summary>
        public const double FileRowSlot = FileRowHeight + FileGap;

        public const double DiffLinePaddingHorizontal = 16;

        /// <summary>A diff line: 12px at line height 1.7 (line 202). 20.4, not rounded.</summary>
        public const double DiffLineHeight = 12 * 1.7;

        /// <summary>PLACEHOLDER (DQ-67, DQ-73): a state sentence in the diff area, and the lines above and under the file list.</summary>
        public const double SentencePaddingVertical = 10;
        public const double SentencePaddingHorizontal = 16;
        public const double NoteGap = 2;

        public static readonly Thickness HeaderPadding = new(HeaderPaddingHorizontal, HeaderPaddingVertical);
        public static readonly Thickness ScopePadding = new(ScopePaddingAll);
        public static readonly Thickness ScopeButtonPadding = new(ScopeButtonPaddingHorizontal, ScopeButtonPaddingVertical);

        /// <summary>The list's side padding. Its 10px foot is under the last row's gap, so the margin there is 8.</summary>
        public static readonly Thickness FileListMargin = new(FileListPaddingHorizontal, 0, FileListPaddingHorizontal, FileListPaddingBottom - FileGap);
        public static readonly Thickness FileRowPadding = new(FileRowPaddingHorizontal, FileRowPaddingVertical);
        public static readonly Thickness FileRowMargin = new(0, 0, 0, FileGap);
        public static readonly Thickness SentencePadding = new(SentencePaddingHorizontal, SentencePaddingVertical);
        public static readonly Thickness StatusPadding = new(HeaderPaddingHorizontal, 0, HeaderPaddingHorizontal, FileListPaddingBottom);
        public static readonly Thickness NotesPadding = new(HeaderPaddingHorizontal, 0, HeaderPaddingHorizontal, FileListPaddingBottom);

        /// <summary>
        /// Where the right panel goes in a window <paramref name="windowWidth"/> wide when <paramref name="asked"/> is the
        /// width it was given (DQ-71, DQ-81; feature 0050, AC-5): beside the thread, 360 to 640 and no more than leaves the thread
        /// its own least width of <paramref name="area"/>, which the two share; or, under 1180, at its default width over the
        /// thread, so the composer keeps the thread's width. It never narrows to fit under 360.
        /// </summary>
        public static RightPanelPlacement Place(double windowWidth, double asked, double area = double.PositiveInfinity) =>
            windowWidth < OverlayBelowWindowWidth ? new(Width, true) : new(Math.Clamp(asked, MinimumWidth, MostWidthIn(area)), false);

        /// <summary>What the thread keeps beside the panel: what it has in the narrowest window that has them side by side, with the side panel open.</summary>
        public const double ThreadMinimumWidth = OverlayBelowWindowWidth - Rail.Width - SidePanel.Width - Width;

        /// <summary>The widest the panel gets where the thread and it share <paramref name="area"/>.</summary>
        public static double MostWidthIn(double area) => Math.Clamp(area - ThreadMinimumWidth, MinimumWidth, MaximumWidth);

        /// <summary>Feature 0050, AC-5: what is taken hold of at the panel's left edge, as the drawer's splitter is; and what an arrow key moves it.</summary>
        public const double SplitterWidth = Terminal.SplitterHeight;
        public const double SplitterHeld = Terminal.SplitterHeld;
        public const double SplitterStep = Terminal.SplitterStep;

        /// <summary>Feature 0050, AC-6 (DQ-541): the last button of the panel's header, 30 by 30, a 15 px icon at stroke 2, no edge. It doesn't make the header higher.</summary>
        public const double WholeButtonSize = 30;
        public const double WholeIconSize = 15;
        public const double WholeIconStroke = 2;

        /// <summary>The header's padding with that button in it: the row is 30 high for the scope's 27.5, and what is in it stands where the frame has it.</summary>
        public static readonly Thickness ChangesHeaderPadding = new(HeaderPaddingHorizontal, HeaderPaddingVertical - ((WholeButtonSize - ScopeHeight) / 2));
        private const double ScopeHeight = 27.5;

        /// <summary>Between the close button and that one, so that a panel over the thread has room for both beside the scope.</summary>
        public const double HeaderButtonGap = 4;

        /// <summary>Where the header has no room for all of it, the scope is under the rest.</summary>
        public static readonly Thickness ScopeUnderMargin = new(0, HeaderGap, 0, 0);

        /// <summary>The file list's height for <paramref name="rows"/> rows in view.</summary>
        public static double FileListHeight(int rows) => rows * FileRowSlot;

        /// <summary>
        /// One column of a diff line: Geist Mono's advance is 600 of its 1000 units (assets/fonts/GeistMono-Regular.ttf),
        /// 7.2 at 12 px. The diff is as wide as its widest line in columns (DQ-70).
        /// </summary>
        public const double MonoAdvance = 12 * 0.6;

        /// <summary>DQ-74: a hidden character's tag, Geist Mono 10 on a 15 px line, padding 0 3, margin 0 1, radius 3 (ChangesPanel).</summary>
        public const double TagRadius = 3;
        public const double TagPaddingHorizontal = 3;
        public const double TagMarginHorizontal = 1;
        public const double TagLineHeight = 15;

        /// <summary>The widest tag, "U+E0041": seven columns at 10 px, its padding and margins; less the one column its U+FFFD took.</summary>
        public const double TagExtraWidth = (7 * 10 * 0.6) + (2 * TagPaddingHorizontal) + (2 * TagMarginHorizontal) - MonoAdvance;

        public static readonly Thickness TagPadding = new(TagPaddingHorizontal, 0);
        public static readonly Thickness TagMargin = new(TagMarginHorizontal, 0);

        /// <summary>How far Left and Right move the diff sideways: eight columns (DQ-70).</summary>
        public const double SidewaysStep = 8 * MonoAdvance;

        /// <summary>DQ-70: the fade at the diff's right edge while anything is cut.</summary>
        public const double FadeWidth = 24;

        /// <summary>The dashes of a later hunk's divider, a line each side of "Line 214" (DQ-69, as ChangesWindow draws it).</summary>
        public const double DividerDash = 3;
        public const double DividerStroke = 1;

        /// <summary>DQ-73: a note under the list: a 12 px info icon at stroke 2.2, 2 px down, 6 before the line.</summary>
        public const double NoteIconSize = 12;
        public const double NoteIconStroke = 2.2;
        public const double NoteIconGap = 6;
        public static readonly Thickness NoteIconMargin = new(0, 2, 0, 0);

        /// <summary>DQ-67: the sentence where the diff would be, a 14 px spinner 8 before it while something is happening.</summary>
        public const double SentenceSpinnerSize = 14;
        public const double SentenceGap = 8;

        /// <summary>DQ-67: Open Providers under the sentence: a raised button, padding 4 9, 12 px, 6 below the sentence.</summary>
        public static readonly Thickness SmallButtonPadding = new(9, 4);
        public const double SentenceButtonGap = 6;

        /// <summary>DQ-7: the scope group with nothing to list.</summary>
        public const double DisabledOpacity = 0.5;

        /// <summary>The width of a line of <paramref name="columns"/> monospace columns with <paramref name="tags"/> tags, its 16 px each side included.</summary>
        public static double DiffWidthOf(int columns, int tags) => (2 * DiffLinePaddingHorizontal) + (columns * MonoAdvance) + (tags * TagExtraWidth);

        /// <summary>How wide that line is in the whole window, whose letters and sides are larger. The tags are as they are here; they only make it a little wider.</summary>
        public static double WholeWidthOf(double width) =>
            width <= 0 ? 0 : (2 * ChangesWindow.DiffLinePaddingHorizontal) + ((width - (2 * DiffLinePaddingHorizontal)) * ChangesWindow.DiffLineSize / 12);
    }

    /// <summary>Settings: providers (docs/design/Providers.dc.html).</summary>
    /// <summary>The Agents and skills destination (docs/design/Agents.dc.html; feature 0010).</summary>
    public static class Agents
    {
        public const double HeaderPaddingTop = 18;
        public const double HeaderPaddingHorizontal = 24;
        public const double HeaderPaddingBottom = 14;
        public const double HeaderGap = 12;
        public const double TitleGap = 12;
        public const double ViewGroupPaddingAll = 2;
        public const double ViewGroupGap = 2;
        public const double ViewGroupRadius = 8;
        public const double ViewButtonRadius = 6;
        public const double ViewButtonPaddingVertical = 4;
        public const double ViewButtonPaddingHorizontal = 10;
        public const double BodyPadding = 24;
        public const double FieldGap = 6;

        /// <summary>
        /// The header is the frame's 66 tall and the "Agent file" label's row 17 (the frame's 17.4, whole), so the editor and
        /// every container above it sit on a whole pixel: GTK 4.22 repaints too little under an offset whose x is whole and
        /// whose y is not, and a selection left stale bands behind (2026-12-07; src/Saffron.Platform.Linux/README.md, gap 31).
        /// </summary>
        public const double HeaderHeight = 66;
        public const double FieldLabelHeight = 17;
        public const double EditorRadius = 10;
        public const double EditorBorder = 1;
        public const double EditorPaddingVertical = 12;
        public const double EditorPaddingHorizontal = 14;
        public const double EditorMinHeight = 96;
        public const double AsideWidth = 300;
        public const double AsidePaddingVertical = 18;
        public const double AsidePaddingHorizontal = 20;
        public const double AsideGap = 18;
        public const double AsideSectionGap = 8;
        public const double AsideDiskGap = 10;
        public const double AsideSectionPaddingTop = 16;
        public const double AsideButtonGap = 8;
        public const double SmallButtonPaddingVertical = 5;
        public const double SmallButtonPaddingHorizontal = 10;

        /// <summary>
        /// AgentsMarkdown (DQ-88): the editor's box pads 4 on the left, then a 3 px bar column and a 34 px number column whose
        /// numbers end 12 before the text; so the gutter is 41 wide, the bar at 4 and the numbers end at 29. Numbers at
        /// 0.7 opacity; a refused line tinted with danger at 12%.
        /// </summary>
        public const double GutterLeft = 4;
        public const double GutterBarWidth = 3;
        public const double GutterNumberColumn = 34;
        public const double GutterNumberGap = 12;
        public const double GutterWidth = GutterLeft + GutterBarWidth + GutterNumberColumn;
        public const double GutterNumberEnd = GutterWidth - GutterNumberGap;
        public const double GutterNumberOpacity = 0.7;
        public const double GutterTintOpacity = 0.12;

        /// <summary>The text starts after the gutter: the text view's own left padding is none.</summary>
        public const double EditorPaddingLeft = 0;

        /// <summary>The line under the editor (AgentsSheet, DQ-88): at least 33 tall, its parts 8 apart; a mark 7 before its words.</summary>
        public const double SaveLineMinHeight = 33;
        public const double SaveLineGap = 8;
        public const double SaveLineMarkGap = 7;
        public const double SaveLineDot = 7;
        public const double SaveLineIconSize = 12;
        public const double SaveLineIconTop = 2;

        /// <summary>The changed-on-disk strip with unsaved changes (SkillsDetails, DQ-128): 10 by 14, 10 apart, a 13 px warn icon.</summary>
        public const double DiskStripGap = 10;
        public const double DiskStripIconSize = 13;
        public const double DiskStripPaddingVertical = 10;
        public const double DiskStripPaddingHorizontal = 14;
        public static readonly Thickness DiskStripPadding = new(DiskStripPaddingHorizontal, DiskStripPaddingVertical);
        public const double SaveLineCrossStroke = 3;
        public const double SaveLineWarnStroke = 2.2;

        /// <summary>The side-panel row's accent dot while its file has changes (AgentsMarkdown).</summary>
        public const double RowDot = 7;

        /// <summary>
        /// The side panel's section headings (delta 2026-12-07, added after review): 12.5 at 600 in the title ink, the count
        /// 6 after in Geist Mono 11, on the heading's baseline: the count's line box sits half a pixel above the heading's
        /// foot. The first heading 4 below the panel's title, each 4 above its list.
        /// </summary>
        public const double SectionHeadingTop = 4;
        public const double SectionHeadingBottom = 4;
        public const double SectionHeadingGap = 6;
        public const double SectionCountBaseline = 0.5;

        /// <summary>A 1 px border-color line between Agents, Skills and the import, inset 9, 10 above and below.</summary>
        public const double SectionDividerHeight = 1;
        public const double SectionDividerInset = 9;
        public const double SectionDividerSpace = 10;

        public static readonly Thickness FirstSectionHeadingMargin = new(0, SectionHeadingTop, 0, SectionHeadingBottom);
        public static readonly Thickness SectionHeadingMargin = new(0, 0, 0, SectionHeadingBottom);

        /// <summary>The heading's box spans the list's width; its words sit 9 in, as a row's do.</summary>
        public static readonly Thickness SectionHeadingPadding = new(SidePanel.RowPaddingHorizontal, 0);
        public static readonly Thickness SectionCountMargin = new(0, 0, 0, SectionCountBaseline);
        public static readonly Thickness SectionDividerMargin = new(SectionDividerInset, SectionDividerSpace);

        public static readonly Thickness SaveLineIconMargin = new(0, SaveLineIconTop, 0, 0);

        public static readonly Thickness HeaderPadding = new(HeaderPaddingHorizontal, HeaderPaddingTop, HeaderPaddingHorizontal, HeaderPaddingBottom);
        public static readonly Thickness ViewGroupPadding = new(ViewGroupPaddingAll);
        public static readonly GridLength FieldLabelRow = new(FieldLabelHeight);
        public static readonly Thickness ViewButtonPadding = new(ViewButtonPaddingHorizontal, ViewButtonPaddingVertical);
        public static readonly Thickness SmallButtonPadding = new(SmallButtonPaddingHorizontal, SmallButtonPaddingVertical);
        /// <summary>The frame's aside is border-box: its 1px left border is inside the 300, so its content starts 21 in.</summary>
        public static readonly Thickness AsidePadding = new(AsidePaddingHorizontal + 1, AsidePaddingVertical, AsidePaddingHorizontal, AsidePaddingVertical);
        public static readonly Thickness AsideSectionPadding = new(0, AsideSectionPaddingTop, 0, 0);
    }

    /// <summary>A skill's page on the Agents and skills destination (Skills.dc.html; feature 0011).</summary>
    public static class Skills
    {
        /// <summary>The header keeps the agent header's height with no button in it: 18 + a 33 px button + 14.</summary>
        public const double HeaderMinHeight = Agents.HeaderPaddingTop + 33 + Agents.HeaderPaddingBottom;

        /// <summary>The body's blocks are 20 apart; the label row's own 6 is under it already.</summary>
        public const double SectionGap = 20;
        public const double CarriedGap = 8;
        public const double ChipGap = 6;
        public const double ChipPaddingVertical = 3;
        public const double ChipPaddingHorizontal = 10;
        public const double ChipRadius = 999;
        public const double ChipBorder = 1;

        /// <summary>The files column: 220 wide (DQ-110, was 180) with its 1 px right border inside, 8 padding, rows 2 apart.</summary>
        public const double FilesWidth = 220;
        public const double FilesPadding = 8;
        public const double FilesGap = 2;
        public const double FilesLabelMarginTop = 2;
        public const double FilesLabelMarginBottom = 4;
        public const double FileRowPaddingVertical = 5;
        public const double FileRowPaddingHorizontal = 8;
        public const double FileRowRadius = 7;
        public const double AddFileMarginTop = 4;

        /// <summary>A file Saffron can't open (DQ-138): the 11 px warn triangle, 6 before its path.</summary>
        public const double FileRowGap = 6;
        public const double FileWarnSize = 11;
        public const double FileWarnStroke = 2.2;

        /// <summary>Add a file's box (DQ-109): the label, box and hint 4 apart, 2 in from the column's sides.</summary>
        public const double AddFileGap = 4;
        public const double AddFilePaddingHorizontal = 2;

        /// <summary>A small field's box (SkillsDetails): 7 by 10 inside a 1 px border, radius 8.</summary>
        public const double SmallFieldPaddingVertical = 7;
        public const double SmallFieldPaddingHorizontal = 10;
        public const double SmallFieldRadius = 8;
        public const double SmallFieldBorder = 1;

        /// <summary>Export after it worked (DQ-117): a 12 px ok check, 6 before "Exported".</summary>
        public const double ExportedGap = 6;
        public const double ExportedCheckSize = 12;
        public const double ExportedCheckStroke = 3;

        /// <summary>Import while the address is fetched (DQ-116): the filled button's 6 by 12 at 0.85.</summary>
        public const double FetchingOpacity = 0.85;
        public static readonly Thickness FetchingPadding = new(TextButton.PaddingHorizontal, TextButton.PaddingVertical);

        /// <summary>A code file's path in Safety's sentence (DQ-120): Geist Mono 11.5.</summary>
        public const double ScriptsPathSize = 11.5;

        public const double AsideWidth = 320;
        public const double ImportGap = 8;
        public const double OptionPaddingVertical = 10;
        public const double OptionPaddingHorizontal = 12;
        public const double OptionRadius = 10;
        public const double OptionGap = 10;
        public const double OptionTextGap = 1;
        public const double ChevronSize = 12;
        public const double ChevronStroke = 2.5;

        /// <summary>A chip keeps 6 to its right and under it, so wrapped rows are 6 apart; the block's own margin takes the last 6 back.</summary>
        public static readonly Thickness ChipMargin = new(0, 0, ChipGap, ChipGap);
        public static readonly Thickness CarriedMargin = new(0, 0, 0, SectionGap - Agents.FieldGap - ChipGap);
        public static readonly Thickness ChipPadding = new(ChipPaddingHorizontal, ChipPaddingVertical);
        public static readonly Thickness FilesColumnPadding = new(FilesPadding, FilesPadding, FilesPadding + 1, FilesPadding);
        public static readonly Thickness FilesLabelMargin = new(FileRowPaddingHorizontal, FilesLabelMarginTop, FileRowPaddingHorizontal, FilesLabelMarginBottom);
        public static readonly Thickness FileRowPadding = new(FileRowPaddingHorizontal, FileRowPaddingVertical);
        public static readonly Thickness AddFileMargin = new(0, AddFileMarginTop, 0, 0);
        public static readonly Thickness AddFilePadding = new(AddFilePaddingHorizontal, 0);
        public static readonly Thickness OptionPadding = new(OptionPaddingHorizontal, OptionPaddingVertical);

        /// <summary>The Add chip (feature 0012): the carried chips' shape with a dashed text-secondary border.</summary>
        public const double AddChipDash = 3;

        /// <summary>Safety's row (Skills.dc.html line 132): the words, 12 to the switch; the title and sentence 2 apart.</summary>
        public const double SafetyRowGap = 12;
        public const double SafetyTextGap = 2;

        /// <summary>The switch (SkillsDetails, DQ-121): 36 by 20, a 16 px thumb inside 2 px of padding, both round.</summary>
        public const double SwitchWidth = 36;
        public const double SwitchHeight = 20;
        public const double SwitchThumb = 16;
        public const double SwitchInset = 2;
        public const double SwitchRadius = SwitchHeight / 2;
        public const double SwitchThumbRadius = SwitchThumb / 2;

        /// <summary>The Git address boxes under From a Git address (DQ-116): 8 apart, as the import's options.</summary>
        public const double GitBoxGap = ImportGap;

        /// <summary>The aside's 11 px section labels are 16 tall in the frame (normal line height); GTK draws the line 15.</summary>
        public const double SectionLabelHeight = 16;

        /// <summary>
        /// Duplicate to Export: the frame's 12, less the pixel GTK adds by rounding each button's width up to a whole pixel
        /// (84.x and 66.x in the frame), so the pair keeps the frame's left edge.
        /// </summary>
        public const double HeaderButtonGap = Agents.HeaderGap - 1;

        public static readonly Thickness SwitchPadding = new(SwitchInset);
        public static readonly Microsoft.Maui.Controls.DoubleCollection AddChipDashes = [AddChipDash, AddChipDash];
    }

    public static class Providers
    {
        public const double HeaderPaddingTop = 18;
        public const double HeaderPaddingHorizontal = 24;
        public const double HeaderPaddingBottom = 14;
        public const double HeaderGap = 4;
        public const double ContentPadding = 24;
        public const double ContentGap = 16;
        public const double ContentMaxWidth = 760;
        public const double CardRadius = 10;
        public const double CardBorder = 1;
        public const double CardHeaderPaddingVertical = 14;
        public const double RowPaddingVertical = 12;
        public const double RowPaddingHorizontal = 16;
        public const double CardHeaderGap = 10;
        public const double RowGap = 12;
        public const double CredentialTextGap = 2;
        public const double BadgePaddingVertical = 3;
        public const double BadgePaddingHorizontal = 7;
        public const double StatusGap = 6;
        public const double StatusTickSize = 11;

        /// <summary>The Git row's Checking spinner (frame Details, DQ-105): 12 px, a 24-unit box at stroke 2.4.</summary>
        public const double CheckingSpinnerSize = 12;
        public const double CheckingSpinnerViewBox = 24;
        public const double CheckingSpinnerStroke = 2.4;
        public const double ModelChipGap = 6;
        public const double ModelChipPaddingVertical = 3;
        public const double ModelChipPaddingHorizontal = 10;
        public const double ModelChipBorder = 1;
        public const double FieldHeight = 34;
        public const double FieldPaddingVertical = 8;
        public const double FieldPaddingHorizontal = 10;
        public const double FieldRadius = 8;
        public const double FieldBorder = 1;

        /// <summary>docs/design/ProvidersCard.dc.html: the program and Git rows' name and path lines, 2 apart, as the credential row's.</summary>
        public const double RuntimeLineGap = 2;

        /// <summary>ProvidersCard: the row's lines, its sentence and its buttons, 8 apart (DQ-29).</summary>
        public const double RuntimeBlockGap = 8;

        /// <summary>ProvidersCard: the version follows the name 4 px on (<c>margin-left: 4px</c>).</summary>
        public const double RuntimeVersionGap = 4;

        /// <summary>ProvidersCard, DQ-12: the entry block's label, field row and line, 8 apart; the field and its buttons 8 apart.</summary>
        public const double EntryGap = 8;

        /// <summary>ProvidersCard, DQ-14: the data line, padding 10 by 16, the info icon 8 before the text.</summary>
        public const double DataLinePaddingVertical = 10;
        public const double DataLineGap = 8;

        /// <summary>The info icon: 13 px as the frame draws it (the answer's text says 12), stroke 2, 1 px down.</summary>
        public const double InfoIconSize = 13;
        public const double InfoIconStroke = 2;
        public const double InfoIconNudge = 1;

        /// <summary>
        /// ProvidersCard, "Tools Saffron runs" (delta 2026-12-07, item 8): the group's label 10 px further down than the
        /// cards' gap, then 8 to its card.
        /// </summary>
        public const double ToolsLabelTop = 10;
        public const double ToolsGap = 8;

        public static readonly Thickness ToolsLabelMargin = new(0, ToolsLabelTop, 0, 0);

        public static readonly Thickness DataLinePadding = new(RowPaddingHorizontal, DataLinePaddingVertical);
        public static readonly Thickness InfoIconMargin = new(0, InfoIconNudge, 0, 0);

        public static readonly Thickness HeaderPadding = new(HeaderPaddingHorizontal, HeaderPaddingTop, HeaderPaddingHorizontal, HeaderPaddingBottom);
        public static readonly Thickness CardHeaderPadding = new(RowPaddingHorizontal, CardHeaderPaddingVertical);
        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);
        public static readonly Thickness BadgePadding = new(BadgePaddingHorizontal, BadgePaddingVertical);
        public static readonly Thickness ModelChipPadding = new(ModelChipPaddingHorizontal, ModelChipPaddingVertical);
    }

    /// <summary>Text-only buttons (Pause, Replace token, Disconnect): 13px medium, 1px border, radius 8, padding 6 by 12.</summary>
    public static class TextButton
    {
        public const double PaddingVertical = 6;
        public const double PaddingHorizontal = 12;
        public static readonly Thickness Padding = new(PaddingHorizontal, PaddingVertical);
        public const double Radius = 8;
        public const double Border = 1;
        public const double FontSize = 13;
        public const double Gap = 8;

        /// <summary>A connection's Restart and Remove (Connections): 12 px in 5 by 10.</summary>
        public const double SmallPaddingVertical = 5;
        public const double SmallPaddingHorizontal = 10;
        public static readonly Thickness SmallPadding = new(SmallPaddingHorizontal, SmallPaddingVertical);
        public const double SmallFontSize = 12;

        /// <summary>A settings row's buttons (SettingsProjectCommands, SettingsSandbox): 12 px in 4 by 9.</summary>
        public const double TinyPaddingVertical = 4;
        public const double TinyPaddingHorizontal = 9;
    }

    /// <summary>PLACEHOLDER (DQ-9): the minimum window size is not decided.</summary>
    public static class MinimumWindow
    {
        public const double Width = 960;
        public const double Height = 640;
    }

    /// <summary>The status marks (docs/design/WsStates.dc.html).</summary>
    public static class Marks
    {
        public const double Dot = 8;
        public const double RingStroke = 1.5;
        public const double BarWidth = 8;
        public const double BarHeight = 2;
        public const double Diamond = 7;
        public const double DiamondRadius = 1;
        public const double Glyph = 12;
        public const double GlyphStroke = 3;

        /// <summary>ManyThreads, DQ-261: a thread the user stopped, a hollow square with a line of 1.5.</summary>
        public const double Square = 8;
        public const double SquareStroke = 1.5;
        public const double SquareRadius = 1;

        /// <summary>ProvidersCard, "Git older than 2.35.2": the warn triangle beside the status, 12 px at stroke 2.2.</summary>
        public const double Caution = 12;
        public const double CautionStroke = 2.2;
    }

    /// <summary>
    /// A dialog drawn inside the window over the scrim (docs/design/Dialogs.dc.html): 440 wide (520 where three answers
    /// sit on one row, DQ-50), radius 12, a 1px border, padding 18 by 20, 10 between its parts and 6 more above the
    /// buttons, which are 8 apart; the shadow is 0 12px 32px pop-shadow.
    /// </summary>
    public static class Dialog
    {
        public const double Width = 440;
        public const double WideWidth = 520;

        /// <summary>CommitMessages: the GitHub token (DQ-253) and a worktree that stays (DQ-279), and Commit without review? (DQ-203).</summary>
        public const double MediumWidth = 480;
        public const double ReviewWidth = 460;
        public const double Radius = 12;
        public const double Border = 1;
        public const double PaddingVertical = 18;
        public const double PaddingHorizontal = 20;
        public const double Gap = 10;
        public const double ButtonsTopMargin = 6;
        public const double ButtonGap = 8;
        public const double ShadowOffsetY = 12;
        public const double ShadowBlur = 32;

        /// <summary>A warning row: the 14px warn triangle at stroke 2.2, 2 down, 8 before the words.</summary>
        public const double WarningGap = 8;
        public const double WarningIconSize = 14;
        public const double WarningIconStroke = 2.2;
        public const double WarningIconTop = 2;

        /// <summary>A literal in a warning, such as a branch: Geist Mono 12 in a 13px line.</summary>
        public const double MonoSize = 12;

        /// <summary>PLACEHOLDER: no frame draws the dialog in a window narrower than it; it keeps this much room each side.</summary>
        public const double WindowMargin = 16;

        /// <summary>
        /// DQ-253: a field's label over its box, 6 apart, then its hint and why the last one was not taken; the box the Providers page's field, 34 high. Before it,
        /// what the token has to allow: a box padded 9 by 12, its rows 3 apart, their two parts 10.
        /// </summary>
        public const double FieldGap = 6;
        public const double FieldHeight = 34;
        public const double ProblemIconSize = 13;
        public const double ProblemIconStroke = 2.2;
        public const double FactsRadius = 8;
        public const double FactsGap = 3;
        public const double FactGap = 10;
        public static readonly Thickness FactsPadding = new(12, 9);

        public static readonly Thickness Padding = new(PaddingHorizontal, PaddingVertical);
        public static readonly Thickness ButtonsMargin = new(0, ButtonsTopMargin, 0, 0);

        /// <summary>The spinner before what is under way (TerminalMessages, DQ-408).</summary>
        public const double WorkingIconSize = 13;
        public const double WorkingGap = 9;

        /// <summary>A point of several (TerminalMessages, DQ-405): its words 18 in, its bullet before them.</summary>
        public const double PointIndent = 18;
        public static readonly Thickness PointMarkMargin = new(0, 0, 7, 0);
        public static readonly Thickness WarningIconMargin = new(0, WarningIconTop, 0, 0);
    }

    /// <summary>
    /// The file view (WorkflowCards, "Opening a path a step returned"; DQ-193, DQ-543): 80% of the window wide, 720 to 1200, and at most 80% of it high.
    /// Its header is the path in Geist Mono 13 at 500, "Read-only" 12 secondary and a 28 by 28 Close (a 13 px cross at
    /// stroke 2.2; its radius 6 is the Segment variant's), 10 apart, padded 12 by 16, over a 1 px border-color rule; the
    /// text below is padded 12 16 16 on term-bg, one row per line, and scrolls (DQ-198). A refusal is the 440 dialog with the path as its title
    /// (DQ-194).
    /// </summary>
    public static class FileView
    {
        /// <summary>The narrowest and the widest the dialog is, and its share of the window between them (feature 0050, AC-10; DQ-543).</summary>
        public const double LeastWidth = 720;
        public const double MostWidth = 1200;
        public const double WidthShare = 0.8;
        public const double HeightShare = 0.8;

        /// <summary>The widest a drawn file's text is, in the middle; its source takes the whole width (AC-11). A row has the transcript's space at its sides.</summary>
        public const double FormattedWidth = 720;
        public const double FormattedRowWidth = FormattedWidth + (2 * Transcript.PaddingHorizontal);
        public const double FormattedBottom = Transcript.PaddingTop;

        /// <summary>Round why a Markdown file is only its source, under the title.</summary>
        public static readonly Thickness WhyMargin = new(HeaderPaddingHorizontal, 0, HeaderPaddingHorizontal, HeaderPaddingVertical);

        /// <summary>The dialog's width: a window can be too narrow for the least of it.</summary>
        public static double WidthIn(double windowWidth) => Math.Min(Math.Clamp(windowWidth * WidthShare, LeastWidth, MostWidth), Math.Max(0, windowWidth - (2 * Dialog.WindowMargin)));
        public const double HeaderGap = 10;
        public const double HeaderPaddingVertical = 12;
        public const double HeaderPaddingHorizontal = 16;
        public const double CloseSize = 28;
        public const double CloseIconSize = 13;
        public const double CloseIconStroke = 2.2;
        public const double Rule = 1;
        public const double TextTop = 12;
        public const double TextSide = 16;
        public const double TextBottom = 16;

        /// <summary>The header row's height: the Close button and its padding.</summary>
        public const double HeaderHeight = CloseSize + (2 * HeaderPaddingVertical);

        public static readonly Thickness HeaderPadding = new(HeaderPaddingHorizontal, HeaderPaddingVertical);
        /// <summary>A line's sides: the text's 16 each side; the 12 above and 16 below are the list's insets (DQ-198).</summary>
        public static readonly Thickness LinePadding = new(TextSide, 0, TextSide, 0);

        /// <summary>The height assumed for a line not yet measured: Geist Mono 12.5 at line height 1.7.</summary>
        public const double LineEstimate = 21.25;

        /// <summary>How tall the text may be before it scrolls: 80% of the window, less the header, its rule and the box's borders.</summary>
        public static double TextMaxHeight(double windowHeight) => Math.Max(0, (windowHeight * HeightShare) - HeaderHeight - Rule - (2 * Dialog.Border));

        /// <summary>The text's height: its lines' (with the insets), at most <see cref="TextMaxHeight"/>.</summary>
        /// <param name="under">What stands between the title and the text.</param>
        public static double TextHeight(double linesHeight, double windowHeight, double under = 0) => Math.Min(linesHeight, Math.Max(0, TextMaxHeight(windowHeight) - under));
    }

    /// <summary>A question with a text to read (feature 0045; TerminalMessages): the wide dialog, the text on term-bg as a link's address, at most fourteen lines high.</summary>
    public static class TextDialog
    {
        public const double TextInset = 8;
        public const double TextMost = 312;
    }

    /// <summary>
    /// The dialog before a reply's link is opened (feature 0041, AC-11; ReplyMarkdown, DQ-370): the wide dialog's width; a caption 5 over the
    /// address on term-bg, 9 by 12 inside, radius 8, at most ten lines high and never under two, whatever else there is to say.
    /// </summary>
    public static class LinkDialog
    {
        public const double Width = 600;

        /// <summary>Only where nothing less leaves the buttons in the window: the smallest window has 64 on each side of it.</summary>
        public const double WidestWidth = 832;

        /// <summary>ReplyMarkdown, DQ-370: the parts are 12 apart with the buttons among them; a caption beside its words has 84 and 10 after it.</summary>
        public const double Gap = 12;
        public const double TightGap = 10;
        public const double CaptionWidth = 84;
        public const double CaptionColumnGap = 10;

        /// <summary>A line of 13 at 1.5.</summary>
        public const double RowLine = 19.5;
        public const double AddressBorder = 1;
        public const double CaptionGap = 5;
        public const double AddressRadius = 8;
        public const double AddressPaddingVertical = 9;
        public const double AddressPaddingHorizontal = 12;
        public const double AddressLine = 20;

        /// <summary>The mark before a warning and before why the browser wasn't opened: 13, 3 down.</summary>
        public const double MarkSize = 13;
        public static readonly Thickness MarkMargin = new(0, 3, 0, 0);

        /// <summary>What a page keeps of the one before: a line as it is drawn, 20 high, or one could be cut in both.</summary>
        public const double AddressPageKeeps = 21;

        public const double AddressMost = (10 * AddressLine) + (2 * AddressPaddingVertical);
        public const double AddressLeast = (2 * AddressLine) + (2 * AddressPaddingVertical);

        /// <summary>The same for any other text a dialog scrolls, and the gap to what is said under it.</summary>
        public const double TextLeast = 48;
        public const double TextGap = 2;

        public static readonly Thickness AddressPadding = new(AddressPaddingHorizontal, AddressPaddingVertical);

        /// <summary>How the dialog is laid out, the sheet's way first: the next is for when the address has less room than its least, as in the smallest window.</summary>
        public static readonly IReadOnlyList<(double Width, double Gap, double AddressLeast)> Fits = [(Width, Gap, AddressLeast), (Width, TightGap, TextLeast), (WidestWidth, TightGap, TextLeast)];
    }

    /// <summary>The dialog before a sign-in opens the browser (feature 0043; ConnectionsUse, DQ-380): 520 wide, with its details in a framed area of their own.</summary>
    public static class SignInDialog
    {
        public const double LineGap = 8;

        /// <summary>The details get the room the window has; this bounds them in a large one.</summary>
        public const double DetailsMost = 460;
        public const double FactLabelWidth = 110;
        public const double FactGap = 12;
        public static readonly Thickness DetailsPadding = new(12, 10);
    }

    /// <summary>
    /// The import dialog (docs/design/AgentsSheet.dc.html, DQ-87): 600 wide, one row per finding with a 1px border-light rule
    /// above, padding 7 0; a 14px mark at stroke 2.2 in a 16 column, the count in at least 22, 10 apart; a 12px chevron at
    /// stroke 2.4; the names 2 under and 52 in; the list 4 under the body and the note 4 under the list when there is one.
    /// </summary>
    public static class ImportDialog
    {
        public const double Width = 600;
        public const double RuleWidth = 1;
        /// <summary>The simplified preview's three rows pad 9 above and below (DQ-87 simplified).</summary>
        public const double RowPaddingVertical = 9;
        public const double RowGap = 10;
        public const double MarkColumn = 16;
        public const double MarkSize = 14;
        public const double MarkStroke = 2.2;
        public const double CountWidth = 22;

        /// <summary>Counts below this fit in <see cref="CountWidth"/> in Geist Mono 12 (three digits).</summary>
        public const int CountFitsBelow = 1000;
        public const double ChevronSize = 12;
        public const double ChevronStroke = 2.4;
        public const double NamesTop = 2;
        public const double NamesIndent = 52;
        public const double ListTop = 4;

        /// <summary>
        /// The checkbox under the rows (DQ-87 simplified): 4 more above it, a 16 px box with radius 4, 1 down, filled with
        /// primary and an 11 px tick in primary-fg at 3.2 when on, a 1 px border-color edge when off; its words 10 after,
        /// the line under them 2 below.
        /// </summary>
        public const double CheckTop = 4;
        public const double CheckBox = 16;
        public const double CheckRadius = 4;
        public const double CheckBoxTop = 1;
        public const double CheckEdge = 1;
        public const double CheckTick = 11;
        public const double CheckTickStroke = 3.2;
        public const double CheckGap = 10;
        public const double CheckLineGap = 2;

        /// <summary>A literal in the sentence (a folder, a skill): Geist Mono 12.5 in the title ink.</summary>
        public const double LiteralSize = 12.5;

        public static readonly Thickness RowPadding = new(0, RowPaddingVertical);
        public static readonly Thickness NamesMargin = new(NamesIndent, NamesTop, 0, 0);
        public static readonly Thickness ListMargin = new(0, ListTop, 0, 0);
        public static readonly Thickness CheckMargin = new(0, CheckTop, 0, 0);
        public static readonly Thickness CheckBoxMargin = new(0, CheckBoxTop, 0, 0);
    }

    /// <summary>
    /// A small menu drawn inside the window (docs/design/Dialogs.dc.html, the ⋯ menu): 240 wide, panel-bg, a 1px border,
    /// radius 10, 4 padding, rows 1 apart with radius 7 and padding 7 by 9, a 13 column for a check, a 13 icon, the words
    /// and a key cap, 8 apart. It opens 4 below its button, right edges aligned (answers of 2026-12-07).
    /// </summary>
    public static class PopupMenu
    {
        /// <summary>240 at every width, Events and its key cap included (Details, Dialogs; DQ-89).</summary>
        public const double Width = 240;

        /// <summary>ThreadHeader: a 1 px border-color line between groups, 4 above and below.</summary>
        public const double SeparatorHeight = 1;
        public const double SeparatorMarginVertical = 4;
        public const double Radius = 10;
        public const double Border = 1;
        public const double PaddingAll = 4;
        public const double RowGap = 1;
        public const double RowRadius = 7;
        public const double RowPaddingVertical = 7;
        public const double RowPaddingHorizontal = 9;
        public const double RowItemGap = 8;
        public const double CheckColumn = 13;
        public const double IconSize = 13;
        public const double IconStroke = 2;
        public const double AnchorGap = 4;

        public static readonly Thickness Padding = new(PaddingAll);
        public static readonly Thickness RowPadding = new(RowPaddingHorizontal, RowPaddingVertical);

        /// <summary>The ⋯ menu 4 under its ⋯ button, right edges aligned, measured from the header's top.</summary>
        public static readonly Thickness ThreadMenuMargin = new(0, ThreadHeader.PaddingVertical + ThreadHeader.ContentMinHeight + AnchorGap, ThreadHeader.PaddingHorizontal, 0);

        public static readonly Thickness SeparatorMargin = new(0, SeparatorMarginVertical);

        /// <summary>The least room between a menu opened where the user pressed and the edge of what it is drawn in.</summary>
        public const double WindowMargin = Terminal.MenuMargin;

        /// <summary>A menu of words and keys alone (TerminalDrawer, DQ-400).</summary>
        public const double PlainGap = 24;
        public static readonly Thickness PlainPadding = new(6);
        public static readonly Thickness PlainRowPadding = new(10, 6);
        public static readonly Thickness PlainSeparatorMargin = new(4, 5);
    }

    /// <summary>
    /// The workflow strip under a workflow thread's header (Main; StagesDetails, DQ-188, DQ-189 and DQ-221): surface-alt, 46 high
    /// with its border, 20 at each side, 10 between its parts, a 1 px border under it (Main). "Workflow" in 11 px 500 capitals; pills of 12 px with 3 by 10 padding, a 1 px border
    /// and the full radius, the mark 6 before the name, joined by an 18 by 1 rule; the loop's 13 px icon 6 before its
    /// sentence; the round; a 1 by 20 divider; the Conversation | Stages switch (padding 2, radius 8, 2 between its
    /// buttons, which pad 3 by 10 at radius 6); Open report, padding 4 by 10 in a 1 px border at radius 8.
    /// </summary>
    public static class WorkflowStrip
    {
        /// <summary>DQ-221: the strip's whole height, its border included, whatever stands in it.</summary>
        public const double Height = 46;
        public const double PaddingHorizontal = 20;
        public const double Gap = 10;
        public const double BorderWidth = 1;
        public const double RowHeight = Height - BorderWidth;
        public const double PillPaddingVertical = 3;
        public const double PillPaddingHorizontal = 10;
        public const double PillBorder = 1;
        public const double PillGap = 6;
        public const double PillMark = 11;
        public const double RuleWidth = 18;
        public const double RuleHeight = 1;
        public const double LoopIconSize = 13;
        public const double LoopIconStroke = 2;
        public const double LoopGap = 6;
        public const double DividerWidth = 1;
        public const double DividerHeight = 20;
        public const double SwitchPaddingAll = 2;
        public const double SwitchGap = 2;
        public const double SwitchRadius = 8;
        public const double SwitchButtonRadius = 6;
        public const double SwitchButtonPaddingVertical = 3;
        public const double SwitchButtonPaddingHorizontal = 10;
        public const double ReportPaddingVertical = 4;
        public const double ReportPaddingHorizontal = 10;
        public const double ReportBorder = 1;
        public const double ReportRadius = 8;

        /// <summary>DQ-189: a 24 px fade at each edge of the pills that has more, as the diff's (DQ-70).</summary>
        public const double FadeWidth = 24;

        public static readonly Thickness Padding = new(PaddingHorizontal, 0);
        public static readonly Thickness PillPadding = new(PillPaddingHorizontal, PillPaddingVertical);
        public static readonly Thickness SwitchPadding = new(SwitchPaddingAll);
        public static readonly Thickness SwitchButtonPadding = new(SwitchButtonPaddingHorizontal, SwitchButtonPaddingVertical);
        public static readonly Thickness ReportPadding = new(ReportPaddingHorizontal, ReportPaddingVertical);

        /// <summary>The gap before a part that follows another in the row.</summary>
        public static readonly Thickness GapBefore = new(Gap, 0, 0, 0);
    }

    /// <summary>
    /// The Stages view in place of the thread's middle and right panes (RunView; StagesDetails, DQ-190 and DQ-191). The list
    /// is 320 wide on surface-alt with a 1 px border at its right, padding 12 by 10, rows 2 apart: 7 by 9 padding at radius
    /// 7, the mark 10 before the name (13 px 500) and the label (12 px secondary); a section's title in 10 px 700 capitals,
    /// 10 above and 2 below, 9 in. Rows in a loop or an if go 12 further in than their title, a title 12 further per level
    /// (DQ-190). The detail: its title block padded 16 24 12, the tabs 12 after it, padding 4 by 10 at radius 6 in a group
    /// of padding 2 at radius 8; under it the body, padding 4 24 20, the Result tab's two columns 24 apart (flex 3 1 360 and
    /// 2 1 280), the fields above What happened next 16 under them; the JSON block a 1 px border at radius 10, its title
    /// row 8 by 14 over a 1 px rule, the text 12 by 14 in Geist Mono 12 at 1.65 on term-bg.
    /// </summary>
    public static class Stages
    {
        public const double ListWidth = 320;
        public const double ListBorder = 1;
        public const double ListPaddingVertical = 12;
        public const double ListPaddingHorizontal = 10;
        public const double RowGap = 2;
        public const double RowRadius = 7;
        public const double RowPaddingVertical = 7;
        public const double RowPaddingRight = 9;
        public const double RowItemGap = 10;

        /// <summary>DQ-190: a row or a title outside every block sits 9 in; each level of nesting 12 more.</summary>
        public const double IndentBase = 9;
        public const double IndentStep = 12;
        public const double TitleMarginTop = 10;
        public const double TitleMarginBottom = 2;

        public const double DetailHeaderGap = 12;
        public const double DetailTitleGap = 2;
        public const double TabsPaddingAll = 2;
        public const double TabsGap = 2;
        public const double TabsRadius = 8;
        public const double TabRadius = 6;
        public const double TabPaddingVertical = 4;
        public const double TabPaddingHorizontal = 10;
        public const double BodyGap = 24;
        public const double ResultLeftBasis = 360;
        public const double ResultLeftGrow = 3;
        public const double ResultRightBasis = 280;
        public const double ResultRightGrow = 2;
        public const double ResultLeftGap = 16;
        public const double CardBorder = 1;
        public const double CardRadius = 10;
        public const double CardGap = 6;
        public const double NextLineGap = 4;
        public const double JsonTitleGap = 10;
        public const double JsonMark = 12;
        public const double JsonMarkGap = 6;
        public const double GivenGap = 3;
        public const double GivenRadius = 8;

        /// <summary>
        /// The Done row's headline, a line under its name (review of 3206997, Major 2; DQ-207, as built): this far below the name.
        /// </summary>
        public const double RowNoteGap = 2;

        /// <summary>A headline against the change (LoopsAndStages, DQ-207): the warn triangle at 12, stroke 2.2, 3 lower than the line, and 6 to its words.</summary>
        public const double NoteIcon = 12;
        public const double NoteIconStroke = 2.2;
        public static readonly Thickness NoteIconMargin = new(0, 3, 6, 0);

        /// <summary>What happened next's condition and result: Geist Mono 12 (DQ-192).</summary>
        public const double MonoSize = 12;

        public static readonly Thickness ListPadding = new(ListPaddingHorizontal, ListPaddingVertical);
        public static readonly Thickness DetailHeaderPadding = new(24, 16, 24, 12);
        public static readonly Thickness TabsPadding = new(TabsPaddingAll);
        public static readonly Thickness TabPadding = new(TabPaddingHorizontal, TabPaddingVertical);
        public static readonly Thickness BodyPadding = new(24, 4, 24, 20);
        public static readonly Thickness CardPadding = new(14, 12);
        public static readonly Thickness JsonTitlePadding = new(14, 8);
        public static readonly Thickness JsonPadding = new(14, 12);
        public static readonly Thickness GivenPadding = new(12, 10);
        public static readonly Thickness RowNoteMargin = new(0, RowNoteGap, 0, 0);

        /// <summary>A row's padding at <paramref name="indent"/> from the list's inner edge.</summary>
        public static Thickness RowPadding(double indent) => new(indent, RowPaddingVertical, RowPaddingRight, RowPaddingVertical);

        /// <summary>A section title's margin and padding at <paramref name="indent"/>.</summary>
        public static Thickness TitleMargin(double indent) => new(indent, TitleMarginTop, RowPaddingRight, TitleMarginBottom);

        /// <summary>
        /// The Result tab's two columns in <paramref name="width"/> (the body inside its padding), as CSS lays out flex 3 1
        /// 360 and 2 1 280 with a 24 gap: the JSON box's 280 is its content, so with its 1 px border it starts at 282. Free
        /// room grows them 3 to 2; too little shrinks each by its start, neither below nothing. Each is the outer width.
        /// </summary>
        public static (double Left, double Right) ResultColumns(double width)
        {
            double rightBasis = ResultRightBasis + (2 * CardBorder);
            double free = width - BodyGap - ResultLeftBasis - rightBasis;
            if (free >= 0)
            {
                double grow = ResultLeftGrow + ResultRightGrow;
                return (ResultLeftBasis + (free * ResultLeftGrow / grow), rightBasis + (free * ResultRightGrow / grow));
            }

            double scaled = ResultLeftBasis + rightBasis;
            return (Math.Max(0, ResultLeftBasis + (free * ResultLeftBasis / scaled)), Math.Max(0, rightBasis + (free * rightBasis / scaled)));
        }
    }

    /// <summary>
    /// A refusal in its parts (CommitMessages, DQ-277): the mark 9 before the words, 4 down (the triangle 3); what happened, the setting, what to do and Why 5 apart;
    /// Why's chevron 10 at 2.6, 4 before the word; the button 3 further down.
    /// </summary>
    public static class Refusal
    {
        public const double MarkGap = 9;
        public const double CrossSize = 12;
        public const double CrossStroke = 3;
        public const double WarnSize = 13;
        public const double WarnStroke = 2.2;
        public static readonly Thickness MarkMargin = new(0, 4, 0, 0);
        public const double Gap = 5;
        public const double ChevronSize = 10;
        public const double ChevronStroke = 2.6;
        public const double ChevronGap = 4;
        public const double LiteralSize = 12;
        public static readonly Thickness ActionMargin = new(0, 3, 0, 0);

        /// <summary>The points of a refusal, 10 under its sentence (RunAnswers, DQ-440).</summary>
        public static readonly Thickness PointsMargin = new(0, 10, 0, 0);
    }

    /// <summary>A sentence with a mark before it (CommitPanel): the mark's slot 12 by 18, 8 before the sentence; a literal in it at 12.</summary>
    public static class StatusLine
    {
        public const double MarkWidth = 12;
        public const double MarkHeight = 18;
        public const double GlyphSize = 11;
        public const double Gap = 8;
        public const double LiteralSize = 12;

        /// <summary>A line without a mark, under the words of the others (DQ-445).</summary>
        public static readonly Thickness UnderWords = new(MarkWidth + Gap, 0, 0, 0);
    }

    /// <summary>
    /// The Commit panel (feature 0020; WsDone lines 113 to 139), 420 wide as the diff panel. Sizes the frame does not draw (the
    /// reviewers, the rule, the report row, the status strip) follow its body's rhythm and are provisional (DQ-210 onwards).
    /// </summary>
    public static class CommitPanel
    {
        public static readonly Thickness HeaderPadding = new(16, 12);
        public const double HeaderGap = 10;

        /// <summary>View the whole diff is a button with a browser's padding, 1 6, round its 12 px words (WsDone: 116.5 by 19.5).</summary>
        public static readonly Thickness LinkPadding = new(6, 1);
        public const double LinkHeight = 19.5;

        /// <summary>The file list: padding 0 8 10; a row 3 8, gap 8, its mark 12 wide.</summary>
        public static readonly Thickness FileListPadding = new(8, 0, 8, 10);
        public static readonly Thickness FileRowPadding = new(8, 3);
        public const double FileRowGap = 8;
        public const double FileMarkWidth = 12;

        /// <summary>The body: padding 14 16, gap 14, under a 1 px rule.</summary>
        public static readonly Thickness BodyPadding = new(16, 14);
        public const double BodyGap = 14;
        public const double Rule = 1;

        /// <summary>The message: label, box and hint 6 apart; the box min 104 high, radius 8, padding 8 10.</summary>
        public const double MessageGap = 6;

        /// <summary>ManyThreads, DQ-268: between "Not drafted yet." and its link.</summary>
        public const double DraftOfferGap = 8;
        public const double MessageMinHeight = 104;
        public const double MessageRadius = 8;
        public const double MessageBorder = 1;
        public static readonly Thickness MessagePadding = new(10, 8);

        /// <summary>
        /// The box's whole height: the textarea's 104 inside its padding and border, 122 as WsDone draws it. Fixed, as a textarea
        /// with resize none is; a longer message scrolls inside it.
        /// </summary>
        public const double MessageBoxHeight = MessageMinHeight + (2 * 8) + (2 * MessageBorder);

        /// <summary>The least the body keeps when the strips under it are high: the whole message box with a gap over and under it.</summary>
        public const double BodyMinHeight = MessageBoxHeight + (2 * MessageGap);

        /// <summary>What an arrow key scrolls the strips: two lines.</summary>
        public const double StripStep = 36;

        /// <summary>A switch row: the words 1 apart, the switch 12 to their right, 36 by 20, its thumb 16, inset 2.</summary>
        public const double SwitchRowGap = 12;
        public const double SwitchWordsGap = 1;
        public const double SwitchWidth = 36;
        public const double SwitchHeight = 20;
        public const double SwitchThumb = 16;
        public const double SwitchRadius = SwitchHeight / 2;
        public const double SwitchThumbRadius = SwitchThumb / 2;
        public static readonly Thickness SwitchPadding = new(2);

        /// <summary>A command in a caption (CommitPanel, "No push here").</summary>
        public const double CaptionLiteralSize = 11.5;

        /// <summary>CommitPanel: what belongs to a switch hangs 12 in from a 2 px rule under it, its parts 10 apart.</summary>
        public const double GroupRule = 2;
        public const double GroupIndent = 12;
        public const double GroupGap = 10;

        /// <summary>The footer: padding 10 16, gap 8; the primary button padding 7 12, radius 8.</summary>
        public static readonly Thickness FooterPadding = new(16, 10);
        public const double FooterGap = 8;
        public static readonly Thickness PrimaryPadding = new(12, 7);

        /// <summary>The primary button as WsDone draws it: 13 px words at 1.45 inside 7 and 7, 33 high.</summary>
        public const double PrimaryHeight = 33;
        public const double ButtonRadius = 8;

        /// <summary>CommitPanel: a strip over the footer, on surface-alt under a 1 px rule, padding 10 16, its lines 5 apart; its two answers 4 apart, padding 4 8.</summary>
        public static readonly Thickness StripPadding = new(16, 10);
        public const double StripGap = 5;
        public const double StripAnswersGap = 4;
        public static readonly Thickness StripAnswerPadding = new(8, 4);

        /// <summary>CommitPanel: a section of the body, its title and lines 6 apart; the draft pill, padding 1 7, 8 after its link; the progress's mark, 12 at stroke 2.4.</summary>
        public const double SectionGap = 6;
        public const double DraftPillGap = 8;
        public static readonly Thickness DraftPillPadding = new(7, 1);
        public const double ProgressMark = 12;
        public const double ProgressStroke = 2.4;
        public const double ProgressGap = 8;
        public const double SectionButtonsGap = 8;

        /// <summary>
        /// The pull request's body box (CommitPanel, "Ready, with a pull request"): as the commit message's, 70 inside its padding.
        /// </summary>
        public const double PullRequestBodyHeight = 70 + (2 * 8) + (2 * MessageBorder);

        /// <summary>Provisional (DQ-250): the pull request's title field, the Providers page's field, 34 high.</summary>
        public const double PullRequestTitleHeight = 34;
    }
}
